using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VioletDock.App;

// Violet Dock: a lightweight Windows desktop dock built with WPF and Win32.
namespace VioletDock {
  public static partial class Program {
    // --- script variables -------------------------------------------------
    static string configPath;
    static Config cfg;
    static MonRect target;
    static Window win;
    static ScrollViewer scroll;
    static StackPanel barEl;
    static FrameworkElement bgEl;
    static Border rootBorderEl;
    static double dpiScale;
    static double sysDpi;
    static int winWpx;
    static int barHpx;
    static bool hidden;
    static DispatcherTimer mainTick;
    static int dockX;
    static int dockY;
    static IntPtr dockHwnd;
    static System.Windows.Interop.HwndSourceHook htHook;
    static Mutex instanceMutex;
    static bool ownsMutex;

    [STAThread]
    public static void Main(string[] args) {
      Dpi.Enable();

      var here = AppContext.BaseDirectory;
      configPath = Path.Combine(here, "config.json");

      using (instanceMutex = new Mutex(false, @"Global\VioletDockInstance")) {
        bool owned = false;
        try { owned = instanceMutex.WaitOne(0); } catch (AbandonedMutexException) { owned = true; }
        // Do not touch dock.log before owning the mutex: a second instance used to
        // truncate the running instance's log and then exit.
        if (!owned) return;
        ownsMutex = true;
        Log.Init(Path.Combine(here, "dock.log"));
        Log.Write("=== start ===");
        // Window actions (activate/close/minimize/move) are refused by the OS when this
        // process runs below the target window's integrity level, so record the level.
        try { Log.Write("elevated=" + Environment.IsPrivilegedProcess); } catch { }

        cfg = Config.Load(configPath);

        target = ResolveTargetMonitor();
        if (target == null) { Log.Write("no monitor found"); return; }

        var xaml = BuildXaml();
        var reader = new System.Xml.XmlNodeReader(LoadXml(xaml));
        win = (Window)XamlReader.Load(reader);

        var rootB = win.Content as FrameworkElement;
        if (rootB != null) rootB.ClipToBounds = false;

        rootBorderEl = win.FindName("Root") as Border;
        if (rootBorderEl != null) rootBorderEl.ClipToBounds = false;

        scroll = win.FindName("Scroll") as ScrollViewer;
        barEl = win.FindName("Bar") as StackPanel;
        var hostG = win.Content as Panel;
        if (hostG != null && hostG.Children.Count > 0) bgEl = hostG.Children[0] as FrameworkElement;
        ApplyDockLayout();
        ApplyBarTheme();

        win.SourceInitialized += delegate {
          var h0init = new System.Windows.Interop.WindowInteropHelper(win).Handle;
          dockHwnd = h0init;
          var src = PresentationSource.FromVisual(win);
          if (src != null) dpiScale = src.CompositionTarget.TransformToDevice.M11;
          if (dpiScale <= 0) dpiScale = 1.0;
          sysDpi = Dpi.SystemDpi();
          // The window is permanently taller than the bar so magnified icons have room.
          // That headroom must not swallow clicks meant for the windows behind it, so the
          // strip above the bar answers HTTRANSPARENT and the click falls through.
          var htSrc = System.Windows.Interop.HwndSource.FromHwnd(h0init);
          if (htSrc != null) {
            htHook = HitTestHook;
            htSrc.AddHook(htHook);
            Log.Write("nchittest hook installed");
          }
          Log.Write("source-initialized (no window acrylic) dpi=" + dpiScale.ToString("0.##") + " sys=" + sysDpi.ToString("0.##"));
          // Window-level acrylic paints the whole window rectangle, including the headroom
          // reserved for magnified icons, which showed up as a tall empty rounded box. The
          // bar background is drawn by the Root border in WPF instead.
          GlassApi.RoundCorners(h0init, 2);
          GlassApi.DarkTitlebar(h0init);
          InitTray(h0init);
          // The window is created on the primary monitor (125%), but the bar lives on the
          // secondary (150%). Move it there first in physical pixels so Windows switches
          // its DPI, then lay it out in DIP at the monitor's real scale. Positioning
          // before the switch used the 125% value and left the bar 341px off.
          win.Dispatcher.BeginInvoke(new Action(delegate {
            var h0 = new System.Windows.Interop.WindowInteropHelper(win).Handle;
            int rx, ry, rw, rh;
            GetDockWindowRect(WindowThicknessPx(), false, out rx, out ry, out rw, out rh);
            DockApi.SetRect(h0, rx, ry, rw, rh);

            // The window is now on the target monitor, so the composition target reports
            // ITS dpi. Read it once here instead of from a DpiChanged handler: assigning
            // the geometry re-raises DpiChanged, and that handler rebuilt the frame on
            // every event until the dispatcher had no time left for anything else.
            win.Dispatcher.BeginInvoke(new Action(delegate {
              ReadDpiScaleFromWindow();
              barHpx = 0;
              ApplyDockLayout();
              SetBarFrame(0);
              UpdateBgWidth();
            }), DispatcherPriority.Background);
          }), DispatcherPriority.Background);
          mainTick = new DispatcherTimer();
          var tick = mainTick;
          tick.Interval = TimeSpan.FromSeconds(1);
          tick.Tick += delegate {
            try {
              // Cooperative stop: the stop script only has to drop this flag.
              PanelTick();
              // Refresh the pid file every tick; a stale file was what made "stop" unreliable.
              try { System.IO.File.WriteAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "dock.pid"), System.Diagnostics.Process.GetCurrentProcess().Id.ToString(), System.Text.Encoding.ASCII); } catch { }
              UpdateBar();
              UpdateFullscreen();
              UpdateClock();
            } catch (Exception ex) {
              Log.Write("TICK ERROR: " + ex.Message);
            }
          };
          tick.Start();
          win.SizeChanged += delegate { CenterDock(); };
          if (scroll != null) {
            scroll.PreviewMouseWheel += delegate(object s, System.Windows.Input.MouseWheelEventArgs e) {
              if (IsVerticalDock()) AnimateScrollToVertical(scroll.VerticalOffset - (e.Delta / 2.0));
              else AnimateScrollTo(scroll.HorizontalOffset - (e.Delta / 2.0));
              e.Handled = true;
            };
          }
          StartHoverTimer();
          win.Dispatcher.BeginInvoke(new Action(delegate { UpdateBar(); DrainRemoveQueue(); }), DispatcherPriority.Background);
        };

        // Port of the script's vsync driver: CompositionTarget.Rendering fires once per
        // presented frame, which is what the scale lerp needs.
        // Port of the bar's own context menu.
        win.MouseRightButtonUp += delegate(object s, System.Windows.Input.MouseButtonEventArgs e) {
          e.Handled = true;
          menuFromRow = false;
          var items = new List<MenuItem2>();
          items.Add(Item("Reload dock", delegate(object d) { RestartDock(); }, null));
          items.Add(Item("Position & settings…", delegate(object d) { ShowSettings(); }, null));
          items.Add(Item("Exit", delegate(object d) { ExitDock(); }, null));
          int mx = 0, my = 0;
          DockApi.CursorPos(ref mx, ref my);
          ShowMenu(items, mx, my);
        };
        StartAnimDriver();

        // Close the helper windows and stop every timer before the main window goes: a
        // leftover DWM host or timer kept the process alive and unkillable (measured:
        // taskkill reported "Access is denied" on a windowless instance).
        win.Closing += delegate { CleanShutdown(); };
        // Port of the script's Loaded log and dispatcher exception guard: an unhandled
        // exception used to kill the dock silently, with nothing in dock.log.
        win.Loaded += delegate { Log.Write("loaded"); };
        win.Dispatcher.UnhandledException += delegate(object s, DispatcherUnhandledExceptionEventArgs e) {
          try { Log.Write("UNHANDLED: " + e.Exception.GetType().Name + ": " + e.Exception.Message); } catch { }
          e.Handled = true;
        };

        // The script refreshes the clock and the bar once before the dialog, so the first
        // painted frame already has tiles.
        UpdateClock();
        UpdateBar();

        win.ShowDialog();
      }
      DeletePidFile();
      Log.Write("exit");
    }

    /// <summary>Port of the WM_NCHITTEST hook: the headroom above the bar answers
    /// HTTRANSPARENT so clicks fall through to the windows behind it.</summary>
    static IntPtr HitTestHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) {
      if ((trayMsg != 0 && msg == trayMsg) || (taskbarCreatedMsg != 0 && msg == taskbarCreatedMsg)) {
        HandleTrayMessage(msg, lParam, ref handled);
        if (handled) return IntPtr.Zero;
      }
      if (msg == 0x84) {
        var lp = lParam.ToInt64();
        var sx = (int)(lp & 0xFFFF);
        var sy = (int)((lp >> 16) & 0xFFFF);
        if (sx >= 32768) sx -= 65536;
        if (sy >= 32768) sy -= 65536;
        if (barHpx > 0) {
          int gl, gt, gr, gb;
          bool lengthValid;
          GetVisibleGlassRect(out gl, out gt, out gr, out gb, out lengthValid);
          // Everything outside the visible glass - the magnification headroom, the
          // empty ends beside the bar, and the transparent frame - falls through.
          bool outside;
          if (lengthValid) {
            outside = (sx < gl - 2 || sx > gr + 2 || sy < gt - 2 || sy > gb + 2);
          } else {
            // The glass length is not measured yet; only test the thickness axis.
            outside = IsVerticalDock()
              ? (sx < gl - 2 || sx > gr + 2)
              : (sy < gt - 2 || sy > gb + 2);
          }
          if (outside) {
            handled = true;
            return new IntPtr(-1);      // HTTRANSPARENT
          }
        }
      }
      handled = false;
      return IntPtr.Zero;
    }
    /// <summary>Port of Set-BarFrame: same arithmetic, same inputs.</summary>
    static void SetBarFrame(int wpx) {
      try {
        var h = new System.Windows.Interop.WindowInteropHelper(win).Handle;
        if (h == IntPtr.Zero) return;

        var sc = dpiScale;
        if (sc <= 0) sc = 1.0;
        var sd = sysDpi;
        if (sd <= 0) sd = 1.0;

        if (barHpx <= 0) barHpx = WindowThicknessPx();

        int x, y, w, ht;
        GetDockWindowRect(barHpx, hidden, out x, out y, out w, out ht);

        // Everything in DIP at the monitor's own scale: WPF then converts back to exactly
        // the physical pixel rectangle.
        win.Left = x / sc;
        win.Top = y / sc;
        win.Width = w / sc;
        win.Height = ht / sc;

        dockX = x;
        dockY = y;
        winWpx = w;
        winHpx = ht;

        var r = DockApi.RectOf(h);
        Log.Write(string.Format("bar frame {0},{1} {2}x{3} | actual {4},{5} {6}x{7}",
          x, y, w, ht, r[0], r[1], r[2] - r[0], r[3] - r[1]));
      } catch (Exception ex) {
        Log.Write("bar frame failed: " + ex.Message);
      }
    }

    static System.Xml.XmlDocument LoadXml(string xaml) {
      var doc = new System.Xml.XmlDocument();
      doc.LoadXml(xaml);
      return doc;
    }

    static string BuildXaml() {
      // The clock is always in the tree; ShowClock only toggles its visibility so the
      // settings window can enable it without rebuilding the whole window.
      var clockBlock = "<Border x:Name=\"ClockHost\" VerticalAlignment=\"Center\" Margin=\"6,0,4,0\" Visibility=\""
        + (cfg.ShowClock ? "Visible" : "Collapsed")
        + "\"><TextBlock x:Name=\"Clock\" Foreground=\"#E4DCF7\" FontSize=\"13\"/></Border>";
      var maxBarWidth = (int)(target.Width - (cfg.InsetX * 2));

      var sb = new StringBuilder();
      sb.Append("<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"\n");
      sb.Append("        xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"\n");
      sb.Append("        WindowStyle=\"None\" AllowsTransparency=\"True\" Background=\"Transparent\"\n");
      sb.Append("        Topmost=\"True\" ShowInTaskbar=\"False\" ResizeMode=\"NoResize\"\n");
      sb.Append("        WindowStartupLocation=\"Manual\" SizeToContent=\"Manual\" Width=\"600\" Height=\"").Append(cfg.Height).Append("\">\n");
      sb.Append("  <Grid VerticalAlignment=\"Bottom\">\n");
      sb.Append("  <Border x:Name=\"Bg\" CornerRadius=\"16\" BorderBrush=\"#4CA06BFF\" BorderThickness=\"1\">\n");
      sb.Append("    <Border.Background>\n");
      sb.Append("      <LinearGradientBrush StartPoint=\"0,0\" EndPoint=\"0,1\">\n");
      sb.Append("        <GradientStop Color=\"#F2181230\" Offset=\"0\"/>\n");
      sb.Append("        <GradientStop Color=\"#F60C0819\" Offset=\"1\"/>\n");
      sb.Append("      </LinearGradientBrush>\n");
      sb.Append("    </Border.Background>\n");
      sb.Append("  </Border>\n");
      sb.Append("  <Border x:Name=\"Root\" Background=\"Transparent\">\n");
      sb.Append("    <ScrollViewer x:Name=\"Scroll\" HorizontalScrollBarVisibility=\"Hidden\"\n");
      sb.Append("                  VerticalScrollBarVisibility=\"Disabled\" MaxWidth=\"").Append(maxBarWidth).Append("\">\n");
      sb.Append("      <StackPanel x:Name=\"Bar\" Orientation=\"Horizontal\" HorizontalAlignment=\"Center\"\n");
      sb.Append("                  VerticalAlignment=\"Center\" Margin=\"10,6\">\n");
      sb.Append("        <StackPanel x:Name=\"Pinned\" Orientation=\"Horizontal\" VerticalAlignment=\"Center\"/>\n");
      sb.Append("        <Rectangle x:Name=\"PinnedSep\" Width=\"1\" Margin=\"10,14\" Fill=\"#335A4F7A\"/>\n");
      sb.Append("        <StackPanel x:Name=\"Tasks\" Orientation=\"Horizontal\" VerticalAlignment=\"Center\"/>\n");
      sb.Append(clockBlock);
      sb.Append("\n      </StackPanel>\n");
      sb.Append("    </ScrollViewer>\n");
      sb.Append("  </Border>\n");
      sb.Append("  </Grid>\n");
      sb.Append("</Window>\n");
      return sb.ToString();
    }
  }
}