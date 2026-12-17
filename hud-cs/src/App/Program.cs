using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Principal;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace VioletHud {
  public static partial class Program {
    // ── live UI elements ────────────────────────────────────────────────────
    static HwndSource  hudSource;
    static IntPtr      hudHwnd;
    static Canvas      root;          // foreground HUD design canvas
    static Canvas      scene;         // background + foreground design canvas, uniformly scaled
    static Canvas      backgroundHost;
    static IHudBackground currentBackground;
    static Canvas      hudHost;       // window-sized host; scene is scaled inside
    static MonRect     target;        // full selected monitor: design/layout coordinate space
    static MonRect     windowRect;    // physical HUD window rectangle inside target
    static MonRect     monitorNow;
    static HudPositionSettings positionSettings;
    static DispatcherTimer positionSaveTimer;
    static DispatcherTimer displayTimer;
    static List<MonRect> lastDisplays = new List<MonRect>();
    static double      dpi = 1.0;
    static SseClient   sseClient;
    static DispatcherTimer settleTimer;
    static SensorSnap lastSnap;
    static bool       lastLive;

    // rings
    static Path  cpuArc, cpuLoadArc, gpuArc, gpuLoadArc;

    // ring readout text
    static TrackedText cpuTempTb, cpuLoadTb;
    static TextBlock cpuTempUnitTb;
    static TrackedText gpuTempTb, gpuLoadTb;
    static TextBlock gpuTempUnitTb;

    // stats under rings
    static TrackedText cpuClockTb, cpuPowerTb, cpuVoltTb;
    static TrackedText gpuClockTb, gpuPowerTb, gpuMemClockTb;

    // clock / date
    static TrackedText clockHm, clockSec, dateTb;

    // dock
    static TextBlock memPctTb, memDetailTb, memSub2Tb, vramUsedTb, vramDetailTb, vramSub2Tb;
    static TextBlock netRxTb, netTxTb, diskReadTb, diskWriteTb;
    static TextBlock proxyNodeTb, proxyMetaTb, proxyPlaceProxyTb, proxyPlaceDirectTb;
    static Ellipse   modeBadgeDot;
    static TrackedText modeBadgeTb, gpuModeBadgeTb;

    // mem/vram progress bars
    static Border memBarFill, vramBarFill;
    static Border memBarTrack, vramBarTrack;

    // status (topbar right)
    static Ellipse   statusDot;
    static TrackedText statusTb;

    // connection-failure toast (web .toast)
    static Grid toastHost;
    static Border toastBorder;
    static TrackedText toastTb;
    static TranslateTransform toastTransform;
    static DispatcherTimer toastTimer;
    static int liveFailures;

    // hover panels
    static Border cpuDetailPanel, gpuDetailPanel;
    static TextBlock cpuDetailTempTb, gpuDetailTempTb;
    static GapWrapPanel cpuCoresPanel, gpuCoresPanel;
    static Canvas cpuSparkCanvas, gpuSparkCanvas;
    static Border memDetailPanel, vramDetailPanel;
    static TextBlock memDetailPhysTb, memDetailFreeTb, memDetailCommitTb, memDetailCacheTb;
    static TextBlock memDetailPoolTb, memDetailProcTb, memDetailDimmTb;
    static TextBlock vramDetailUsedTb, vramDetailFreeTb, vramDetailReservedTb, vramDetailClockTb, vramDetailLoadTb;
    static Border    proxyDetailPanel;
    static StackPanel proxyStatusRows, proxyProcsPanel;
    static TextBlock[] proxyStatusValues; // mode/tun, type, chain, delay, traffic, rate, proxy ip, proxy geo, direct ip, direct geo
    static TextBlock proxyProcsEmptyTb;

    // hover leave-delay timers (prevent flicker when mouse moves between hit zone and panel)
    static DispatcherTimer cpuLeaveTimer, gpuLeaveTimer, memLeaveTimer, vramLeaveTimer, proxyLeaveTimer;

    // pin / hover / keyboard-focus state and layout anchors
    static bool cpuPinned, gpuPinned, cpuHover, gpuHover, cpuFocus, gpuFocus;
    static Border cpuHitZone, gpuHitZone;
    static FrameworkElement memCell, vramCell, proxyCell;
    static Border dockSeparator;
    static StackPanel dockGridRef;
    static double dockTopY, cellTopY, dockWidthNow, cellWidthNow, cellGapNow;
    static double cpuXNow, gpuXNow, clusterTopNow, clusterHeightNow, detailTopNow, statsTopNow;
    static double ringSizeNow, cardWidthNow, cardGapNow, statsHeightNow, topbarHeightNow;
    static double memCellXNow, vramCellXNow, proxyCellXNow;

    // sparkline history (ring buffer, one entry per SSE snap, up to 15 min at 1 Hz)
    const int SPARK_MAX = 900;
    static readonly List<double> cpuTempHistory = new List<double>();
    static readonly List<double> gpuTempHistory = new List<double>();
    static Polyline cpuSparkLine, gpuSparkLine;
    static Polygon  cpuSparkArea, gpuSparkArea;

    // easing
    static double tCpuTemp, tCpuLoad, tGpuTemp, tGpuLoad;
    static double sCpuTemp, sCpuLoad, sGpuTemp, sGpuLoad;
    static DispatcherTimer easeTimer;
    static DispatcherTimer clockTimer;
    static bool firstRender = true;

    // Web CSS font stack. WPF resolves the comma-separated family list in order.
    static readonly FontFamily WEB_FONT =
      new FontFamily("Segoe UI Variable Display, Segoe UI, Microsoft YaHei UI");

    // ── accent & colours ────────────────────────────────────────────────────
    // css: --cpu-c1:#6f5bff --cpu-c2:#b98cff --gpu-c1:#9b5cff --gpu-c2:#eaa8ff
    static readonly Color CPU_C1 = Color.FromRgb(0x6F,0x5B,0xFF);
    static readonly Color CPU_C2 = Color.FromRgb(0xB9,0x8C,0xFF);
    static readonly Color GPU_C1 = Color.FromRgb(0x9B,0x5C,0xFF);
    static readonly Color GPU_C2 = Color.FromRgb(0xEA,0xA8,0xFF);
    static readonly Color ACCENT  = Color.FromRgb(0xA0,0x6B,0xFF);
    static readonly Color INK     = Color.FromRgb(0xEC,0xE9,0xF6);
    static readonly Color MUTED   = Color.FromRgb(0x82,0x7C,0x9C);
    static readonly Color FAINT   = Color.FromRgb(0x4B,0x45,0x60);
    static readonly Color WHITE2  = Color.FromRgb(0xDD,0xD7,0xEF);
    static readonly Color STAT_V  = Color.FromRgb(0xE6,0xE0,0xF3);
    static readonly Color STAT_L  = Color.FromRgb(0x6F,0x68,0x89);

    // ── SVG ring coords ────────────────────────────────────────────────────
    const double SVG   = 240;
    const double SVG_CX = 120, SVG_CY = 120;
    const double SVG_R_OUTER = 100, SVG_R_INNER = 82;
    // ticks: outer rim at r=116, inner minor=110, inner major=106
    const double TICK_OUTER = 116, TICK_MINOR = 110, TICK_MAJOR = 106;
    const int    TICK_COUNT = 41;

    [STAThread]
    public static void Main(string[] args) {
      Log.Init(System.IO.Path.Combine(AppContext.BaseDirectory, "hud.log"));
      Log.Write("=== start ===");
      Log.Write($"exe={Environment.ProcessPath}");

      string wsRoot = ResolveWorkspaceRoot(args);
      int integrityRid = HudApi.CurrentIntegrityRid();
      bool lowIntegrity = integrityRid >= 0 && integrityRid < 0x2000;
      bool elevated = IsAdministrator() && !lowIntegrity;
      Log.Write($"workspace={wsRoot ?? "(not found)"} elevated={elevated} integrity=0x{integrityRid:X}");

      // The exe manifest requests administrator rights, so a normal launch is
      // already elevated before Main runs. This guard only catches unusual
      // host setups (for example a stripped manifest or a Low-integrity copy);
      // no PowerShell helper is involved any more.
      if (!elevated) {
        Log.Write("not elevated (sensor driver and tray need the elevated manifest); exiting");
        return;
      }

      if (string.IsNullOrEmpty(wsRoot) ||
          !System.IO.File.Exists(System.IO.Path.Combine(wsRoot, "server", "index.mjs"))) {
        Log.Write("workspace root or server/index.mjs not found");
        return;
      }
      using var lifetime = HudLifetime.Acquire(wsRoot);
      if (lifetime == null) {
        Log.Write("HUD is already running for this workspace");
        return;
      }

      // Read optional nodePath and port overrides from config.json.
      // Precedence matches server/index.mjs: config.json, then HUD_PORT.
      string nodeOverride = null;
      int hudPort = 8787;
      int pollMs = 1000;
      try {
        var cfgPath = System.IO.Path.Combine(wsRoot, "config.json");
        if (System.IO.File.Exists(cfgPath)) {
          var txt = System.IO.File.ReadAllText(cfgPath).TrimStart('\uFEFF');
          using var doc = System.Text.Json.JsonDocument.Parse(txt);
          if (doc.RootElement.TryGetProperty("nodePath", out var np) &&
              np.ValueKind == System.Text.Json.JsonValueKind.String)
            nodeOverride = np.GetString();
          if (doc.RootElement.TryGetProperty("port", out var pp) &&
              pp.ValueKind == System.Text.Json.JsonValueKind.Number &&
              pp.TryGetInt32(out int configuredPort) &&
              configuredPort > 0 && configuredPort <= 65535)
            hudPort = configuredPort;
          if (doc.RootElement.TryGetProperty("pollMs", out var poll) &&
              poll.ValueKind == System.Text.Json.JsonValueKind.Number &&
              poll.TryGetInt32(out int interval) && interval > 0)
            pollMs = interval;
        }
      } catch { }
      if (int.TryParse(Environment.GetEnvironmentVariable("HUD_PORT"), out int envPort) &&
          envPort > 0 && envPort <= 65535)
        hudPort = envPort;

      NodeBackend.Init(wsRoot, nodeOverride, hudPort);
      positionSettings = HudPositionSettings.Load();
      var sampleTimeout = TimeSpan.FromMilliseconds(Math.Clamp(pollMs * 3L, 10000L, int.MaxValue));
      var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
      Action requestStop = () => app.Dispatcher.BeginInvoke(new Action(app.Shutdown));
      lifetime.Listen(requestStop);
      app.Startup += (s, e) => {
        NodeBackend.Start();
        NativeSensors.Start();
        RefreshDisplays();
        displayTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        displayTimer.Tick += (sender, _) => RefreshDisplays();
        displayTimer.Start();
        sseClient = new SseClient(NodeBackend.BaseUrl, OnSnap, OnLive, sampleTimeout);
        sseClient.Start();
        Tray.Install(
          onQuit: requestStop,
          onReconnect: () => sseClient?.Reconnect(),
          onPosition: () => Application.Current?.Dispatcher.BeginInvoke(
            new Action(PositionSettingsWindow.ShowOrActivate)));
      };
      app.Exit += (s, e) => {
        displayTimer?.Stop();
        PositionSettingsWindow.CloseIfOpen();
        try { positionSaveTimer?.Stop(); positionSettings?.Save(); } catch { }
        sseClient?.Stop();
        NativeSensors.Stop();
        Tray.Dispose();
        StopHudTimers();
        try { currentBackground?.Dispose(); currentBackground = null; } catch { }
        try { hudSource?.Dispose(); hudSource = null; } catch { }
        NodeBackend.Stop();
      };
      app.Run();
    }

    // ── workspace / elevation plumbing ──────────────────────────────────────

    static string ResolveWorkspaceRoot(string[] args) {
      try {
        string explicitRoot = null;
        var rootArg = args?.FirstOrDefault(a =>
          a.StartsWith("--root=", StringComparison.OrdinalIgnoreCase));
        if (rootArg != null) explicitRoot = rootArg.Substring("--root=".Length).Trim('"');
        if (string.IsNullOrWhiteSpace(explicitRoot))
          explicitRoot = Environment.GetEnvironmentVariable("HUD_ROOT");
        if (string.IsNullOrWhiteSpace(explicitRoot)) {
          var rootFile = System.IO.Path.Combine(AppContext.BaseDirectory, "root.txt");
          if (System.IO.File.Exists(rootFile))
            explicitRoot = System.IO.File.ReadAllText(rootFile).Trim().TrimStart('\uFEFF');
        }
        if (!string.IsNullOrWhiteSpace(explicitRoot)) {
          var full = System.IO.Path.GetFullPath(explicitRoot);
          if (System.IO.Directory.Exists(System.IO.Path.Combine(full, "server"))) return full;
        }

        // Workspace layout: <root>\hud-cs\bin\Release\net8.0-windows\*.exe
        var dir = AppContext.BaseDirectory;
        for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++) {
          if (System.IO.Directory.Exists(System.IO.Path.Combine(dir, "server"))) return dir;
          var parent = System.IO.Directory.GetParent(dir);
          if (parent == null) break;
          dir = parent.FullName;
        }
      } catch { }
      return null;
    }

    static bool IsAdministrator() {
      try {
        using (var identity = WindowsIdentity.GetCurrent())
          return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
      } catch {
        return false;
      }
    }

    // ── window ──────────────────────────────────────────────────────────────

    static void BuildWindow() {
      root = new Canvas { ClipToBounds = false };
      root.SetValue(TextElement.FontFamilyProperty, WEB_FONT);
      TextOptions.SetTextFormattingMode(root, TextFormattingMode.Ideal);
      TextOptions.SetTextRenderingMode(root, TextRenderingMode.Grayscale);
      Typography.SetNumeralAlignment(root, FontNumeralAlignment.Tabular);
      PlaceElements();

      // Background and foreground are separate visual layers in one window.
      // Opaque backgrounds use a normal HWND (no per-pixel layered-window
      // compositing overhead); transparent backgrounds switch to layered mode.
      double designW = target.Width / target.Scale;
      double designH = target.Height / target.Scale;
      try { currentBackground?.Dispose(); } catch { }
      currentBackground = HudBackgroundFactory.Create(
        positionSettings?.BackgroundEffect ?? HudBackgroundFactory.Waves,
        designW, designH, positionSettings ?? new HudPositionSettings());
      bool opaqueBackground = currentBackground.IsOpaque;

      // A standalone HwndSource avoids the WPF Window positioning loop:
      // HwndSource has no Left/Top property system; we own the HWND rectangle.
      var parameters = new HwndSourceParameters("VioletHudLayer") {
        WindowStyle = unchecked((int)(0x80000000u | 0x04000000u | 0x02000000u)),
        ExtendedWindowStyle = 0x00000080 | 0x08000000,
        PositionX = windowRect.L,
        PositionY = windowRect.T,
        Width = windowRect.Width,
        Height = windowRect.Height,
        UsesPerPixelOpacity = !opaqueBackground,
      };

      hudSource = new HwndSource(parameters);
      hudHwnd = hudSource.Handle;
      if (hudSource.CompositionTarget != null)
        hudSource.CompositionTarget.BackgroundColor = opaqueBackground ? Colors.Black : Colors.Transparent;
      Log.Write($"hwnd=0x{hudHwnd:X} created {windowRect.Width}x{windowRect.Height} background={currentBackground.GetType().Name} opaque={opaqueBackground}");

      dpi = 1.0;
      if (hudSource.CompositionTarget != null)
        dpi = hudSource.CompositionTarget.TransformToDevice.M11;
      if (dpi <= 0) dpi = 1.0;
      Log.Write($"dpi={dpi:0.##}");

      // The HUD is laid out in the monitor's full logical (CSS-pixel-equivalent)
      // space, then uniformly scaled into the movable window. Keeping a separate
      // scene means size/anchor changes never need to relayout the HUD.
      root.Width = designW;
      root.Height = designH;
      root.HorizontalAlignment = HorizontalAlignment.Left;
      root.VerticalAlignment = VerticalAlignment.Top;

      backgroundHost = new Canvas {
        Width = designW, Height = designH, IsHitTestVisible = false,
      };
      Panel.SetZIndex(backgroundHost, -100);
      if (currentBackground.Element != null) backgroundHost.Children.Add(currentBackground.Element);
      Canvas.SetLeft(backgroundHost, 0); Canvas.SetTop(backgroundHost, 0);

      scene = new Canvas { Width = designW, Height = designH, ClipToBounds = true };
      Canvas.SetLeft(root, 0); Canvas.SetTop(root, 0);
      scene.Children.Add(backgroundHost);
      scene.Children.Add(root);

      double hostW = windowRect.Width / dpi;
      double hostH = windowRect.Height / dpi;
      double scale = hostW > 0 && hostH > 0 && designW > 0 && designH > 0
        ? Math.Min(hostW / designW, hostH / designH) : 1.0;
      scene.RenderTransform = new ScaleTransform(scale, scale);

      hudHost = new Canvas {
        Width = hostW, Height = hostH, ClipToBounds = true,
      };
      if (opaqueBackground && currentBackground.FallbackColor.A > 0)
        hudHost.Background = new SolidColorBrush(currentBackground.FallbackColor);
      Canvas.SetLeft(scene, 0); Canvas.SetTop(scene, 0);
      hudHost.Children.Add(scene);
      hudSource.RootVisual = hudHost;
      Log.Write($"scene design={designW:0.#}x{designH:0.#} host={hostW:0.#}x{hostH:0.#} scale={scale:0.###}");

      // Show first, then set the final z-order. ShowWindow on a hidden window
      // may raise it; SetWindowPos(HWND_BOTTOM) afterwards keeps the HUD above
      // the wallpaper and below every normal window.
      HudApi.ShowNoActivate(hudHwnd);
      HudApi.AttachToDesktop(hudHwnd);
      HudApi.SetRect(hudHwnd, windowRect.L, windowRect.T, windowRect.Width, windowRect.Height);
      Log.Write($"setRect physpx {windowRect.L},{windowRect.T} {windowRect.Width}x{windowRect.Height} scale={target.Scale:0.##}");
      Log.Write($"actual hwnd rect: {HudApi.WindowRect(hudHwnd)}");

      settleTimer?.Stop();
      int settleTicks = 0;
      settleTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
      settleTimer.Tick += (ts, es) => {
        if (hudHwnd != IntPtr.Zero)
          HudApi.SetRect(hudHwnd, windowRect.L, windowRect.T, windowRect.Width, windowRect.Height);
        if (++settleTicks == 12) {
          Log.Write($"settled rect: {HudApi.WindowRect(hudHwnd)}");
          settleTimer.Stop();
        }
      };
      settleTimer.Start();

      Dispatcher.CurrentDispatcher.BeginInvoke(
        DispatcherPriority.ApplicationIdle, new Action(SaveScreenshot));
    }

    static void SaveScreenshot() {
      try {
        FrameworkElement visual = hudHost ?? (FrameworkElement)root;
        if (visual == null) return;
        var shotDpi = VisualTreeHelper.GetDpi(visual);
        int pixelW = (int)(visual.ActualWidth  * shotDpi.DpiScaleX);
        int pixelH = (int)(visual.ActualHeight * shotDpi.DpiScaleY);
        if (pixelW <= 0 || pixelH <= 0) return;

        var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(
          pixelW, pixelH,
          shotDpi.PixelsPerInchX, shotDpi.PixelsPerInchY,
          PixelFormats.Pbgra32);
        rtb.Render(visual);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
        string shotPath = System.IO.Path.Combine(
          System.IO.Path.GetDirectoryName(Log.Path) ?? ".", "hud-shot.png");
        using var fs = new System.IO.FileStream(shotPath, System.IO.FileMode.Create);
        enc.Save(fs);
        Log.Write("screenshot saved → " + shotPath);
      } catch (Exception ex) { Log.Write("screenshot failed: " + ex.Message); }
    }

    // ── placement / monitor switching ───────────────────────────────────────

    static void StopHudTimers() {
      void Stop(DispatcherTimer t) { try { t?.Stop(); } catch { } }
      Stop(clockTimer); Stop(easeTimer); Stop(sparkTimer); Stop(toastTimer);
      Stop(cpuLeaveTimer); Stop(gpuLeaveTimer); Stop(memLeaveTimer); Stop(vramLeaveTimer); Stop(proxyLeaveTimer);
      Stop(settleTimer);
      clockTimer = null; easeTimer = null; sparkTimer = null; toastTimer = null;
      cpuLeaveTimer = null; gpuLeaveTimer = null; memLeaveTimer = null; vramLeaveTimer = null; proxyLeaveTimer = null;
      settleTimer = null;
    }

    static void UpdateHudHostScale() {
      if (root == null || scene == null || hudHost == null || target == null || windowRect == null) return;
      if (dpi <= 0) dpi = 1.0;
      double designW = target.Width / target.Scale;
      double designH = target.Height / target.Scale;
      double hostW = Math.Max(1, windowRect.Width / dpi);
      double hostH = Math.Max(1, windowRect.Height / dpi);
      hudHost.Width = hostW;
      hudHost.Height = hostH;
      double s = designW > 0 && designH > 0 ? Math.Min(hostW / designW, hostH / designH) : 1.0;
      if (scene.RenderTransform is ScaleTransform st) {
        st.ScaleX = s; st.ScaleY = s;
      } else {
        scene.RenderTransform = new ScaleTransform(s, s);
      }
      root.Width = designW; root.Height = designH;
      scene.Width = designW; scene.Height = designH;
      if (backgroundHost != null) {
        backgroundHost.Width = designW;
        backgroundHost.Height = designH;
      }
      hudHost.UpdateLayout();
    }

    static void ApplyWindowRect() {
      if (hudHwnd == IntPtr.Zero) return;
      HudApi.SetRect(hudHwnd, windowRect.L, windowRect.T, windowRect.Width, windowRect.Height);
      UpdateHudHostScale();
      Log.Write($"window moved {windowRect.L},{windowRect.T} {windowRect.Width}x{windowRect.Height}");
    }

    internal static HudPositionSettings GetPositionSettings() {
      if (positionSettings == null) positionSettings = HudPositionSettings.Load();
      positionSettings.Normalize();
      return positionSettings.Clone();
    }

    internal static HudPositionSettings ApplyPositionSettings(HudPositionSettings draft) {
      if (draft == null) return GetPositionSettings();
      draft = draft.Clone();
      draft.Normalize();

      var monitors = HudApi.Monitors();
      int selected = HudPlacement.SelectMonitor(monitors, draft);
      if (selected < 0) return GetPositionSettings();
      var newMonitor = monitors[selected];
      var previous = positionSettings ?? GetPositionSettings();
      bool monitorChanged = !HudPlacement.SameMonitor(monitorNow, newMonitor);
      bool placementChanged = monitorChanged ||
        previous.Anchor != draft.Anchor ||
        Math.Abs(previous.ScalePercent - draft.ScalePercent) > 0.0001 ||
        Math.Abs(previous.MarginDip - draft.MarginDip) > 0.0001;
      bool effectChanged = previous.BackgroundEffect != draft.BackgroundEffect;

      // Set the new settings before any HUD rebuild: BuildWindow reads the
      // background effect and host-window opacity mode while reconstructing.
      positionSettings = draft;
      bool rebuild = monitorChanged || effectChanged;
      if (placementChanged || effectChanged)
        PlaceHud(newMonitor, draft, forceRebuild: effectChanged);
      if (!rebuild) currentBackground?.ApplySettings(draft);
      SchedulePositionSave();
      return positionSettings.Clone();
    }

    static void RefreshDisplays() {
      var monitors = HudApi.Monitors();
      if (monitors.Count == lastDisplays.Count &&
          monitors.Zip(lastDisplays, HudPlacement.SameMonitor).All(same => same))
        return;
      lastDisplays = monitors;
      int selected = HudPlacement.SelectMonitor(monitors, positionSettings);
      if (selected < 0) {
        if (hudHwnd != IntPtr.Zero) HudApi.Hide(hudHwnd);
        monitorNow = null;
      } else {
        var monitor = monitors[selected];
        if (string.IsNullOrEmpty(positionSettings.MonitorId)) {
          positionSettings.MonitorId = monitor.Id;
          positionSettings.MonitorIndex = -1;
          SchedulePositionSave();
        }
        if (!HudPlacement.SameMonitor(monitorNow, monitor)) PlaceHud(monitor, positionSettings);
      }
      PositionSettingsWindow.RefreshDisplays(monitors);
    }

    static void PlaceHud(MonRect newMonitor, HudPositionSettings settings, bool forceRebuild = false) {
      bool monitorChanged = !HudPlacement.SameMonitor(monitorNow, newMonitor);
      monitorNow = newMonitor;
      target = newMonitor;
      windowRect = HudPlacement.WindowRect(newMonitor, settings, out _);
      if (monitorChanged || forceRebuild) {
        RebuildHudForTarget();
      } else {
        ApplyWindowRect();
      }
    }

    static void SchedulePositionSave() {
      if (positionSaveTimer == null) {
        positionSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        positionSaveTimer.Tick += (s, e) => {
          positionSaveTimer.Stop();
          positionSettings?.Save();
        };
      }
      positionSaveTimer.Stop();
      positionSaveTimer.Start();
    }

    static void RebuildHudForTarget() {
      StopHudTimers();
      try { currentBackground?.Dispose(); } catch { }
      currentBackground = null;
      try { hudSource?.Dispose(); } catch { }
      hudSource = null; hudHwnd = IntPtr.Zero; hudHost = null; scene = null; backgroundHost = null;
      cpuPinned = gpuPinned = cpuHover = gpuHover = cpuFocus = gpuFocus = false;
      liveFailures = 0;
      firstRender = true;
      _lastArcSig = "";

      BuildWindow();
      StartTimers();
      if (lastSnap != null) ApplySnap(lastSnap);
      SetLive(lastLive);
    }

    // ── layout ──────────────────────────────────────────────────────────────

    // Background rendering lives in HudBackground.cs; foreground layout follows.

    static void PlaceElements() {
      double w = target.Width  / target.Scale;
      double h = target.Height / target.Scale;
      double ringDip = Clamp(300, Math.Max(h * 0.33, w * 0.20), 680);
      double sc      = ringDip / SVG;
      ringSizeNow = ringDip;

      // ── hover leave-delay timers ─────────────────────────────────────────
      cpuLeaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
      cpuLeaveTimer.Tick += (ts, es) => { cpuLeaveTimer.Stop(); if (!cpuPinned && !cpuHover && !cpuFocus) HidePanel(cpuDetailPanel, -10, 280); };
      gpuLeaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
      gpuLeaveTimer.Tick += (ts, es) => { gpuLeaveTimer.Stop(); if (!gpuPinned && !gpuHover && !gpuFocus) HidePanel(gpuDetailPanel, -10, 280); };
      memLeaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
      memLeaveTimer.Tick += (ts, es) => { memLeaveTimer.Stop(); HidePanel(memDetailPanel, 6, 220); };
      vramLeaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
      vramLeaveTimer.Tick += (ts, es) => { vramLeaveTimer.Stop(); HidePanel(vramDetailPanel, 6, 220); };
      proxyLeaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
      proxyLeaveTimer.Tick += (ts, es) => { proxyLeaveTimer.Stop(); HidePanel(proxyDetailPanel, 6, 220); };

      double topPadStage = Clamp(24, 0.04 * h, 52);
      double sidePad     = Clamp(32, 0.046 * w, 84);
      double botPadStage = Clamp(56, 0.064 * h, 92);
      double bodyGap     = Clamp(26, 0.046 * h, 62);
      double cardGap     = Clamp(16, 0.024 * h, 30);
      double clusterGapX = Clamp(20, 0.034 * w, 76);
      double statsGap    = Clamp(22, 0.03 * w, 60);
      double contentW    = w - 2 * sidePad;
      cardGapNow = cardGap;

      // ── topbar (built first: its real height feeds the body centering) ──
      topbarHeightNow = PlaceTopbar(w, h, topPadStage, sidePad);

      // ── center clock/date (built next: its auto width sets the 1fr gap) ──
      var clockHost = MakeCenterColumn(w, h, out double centerW, out double centerH);

      // CSS .cluster is 1fr auto 1fr with column-gap clamp(20px,3.4vw,76px).
      double trackW = Math.Max(0, (contentW - centerW - 2 * clusterGapX) / 2.0);
      cpuXNow = sidePad + trackW / 2.0;
      gpuXNow = w - sidePad - trackW / 2.0;

      // ── rings ────────────────────────────────────────────────────────────
      var cpuCanvas = MakeRingCanvas(sc, CPU_C1, CPU_C2, "CPU",
        out cpuArc, out cpuLoadArc, out cpuTempTb, out cpuTempUnitTb, out cpuLoadTb);
      var gpuCanvas = MakeRingCanvas(sc, GPU_C1, GPU_C2, "GPU",
        out gpuArc, out gpuLoadArc, out gpuTempTb, out gpuTempUnitTb, out gpuLoadTb);

      // ── stats rows ───────────────────────────────────────────────────────
      cpuClockTb = TT("—", StatValFs(h, w), STAT_V, 0.01); cpuPowerTb = TT("—", StatValFs(h, w), STAT_V, 0.01); cpuVoltTb = TT("—", StatValFs(h, w), STAT_V, 0.01);
      gpuClockTb = TT("—", StatValFs(h, w), STAT_V, 0.01); gpuPowerTb = TT("—", StatValFs(h, w), STAT_V, 0.01); gpuMemClockTb = TT("—", StatValFs(h, w), STAT_V, 0.01);
      var cpuStats = MakeStatsRow(w, h, new[] { (cpuClockTb,"平均频率"), (cpuPowerTb,"功耗"), (cpuVoltTb,"电压") }, statsGap);
      var gpuStats = MakeStatsRow(w, h, new[] { (gpuClockTb,"频率"), (gpuPowerTb,"功耗"), (gpuMemClockTb,"显存") }, statsGap);
      cpuStats.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
      gpuStats.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
      statsHeightNow = Math.Max(cpuStats.DesiredSize.Height, gpuStats.DesiredSize.Height);
      cardWidthNow = Math.Max(ringDip, Math.Max(cpuStats.DesiredSize.Width, gpuStats.DesiredSize.Width));
      clusterHeightNow = ringDip + cardGap + statsHeightNow;

      // ── hover details ────────────────────────────────────────────────────
      cpuDetailPanel = MakeDetailPanel(w, h, sc, true, out cpuSparkCanvas,
        out cpuDetailTempTb, out cpuSparkLine, out cpuSparkArea, out cpuCoresPanel);
      gpuDetailPanel = MakeDetailPanel(w, h, sc, false, out gpuSparkCanvas,
        out gpuDetailTempTb, out gpuSparkLine, out gpuSparkArea, out gpuCoresPanel);
      foreach (var p in new[] { cpuDetailPanel, gpuDetailPanel }) {
        p.Opacity = 0; p.Visibility = Visibility.Collapsed;
        p.RenderTransform = new TranslateTransform(0, -10);
        Panel.SetZIndex(p, 30);
      }

      // ── card hit zones (one per card, matching the complete .card box) ──
      cpuHitZone = new Border { Width = cardWidthNow, Height = clusterHeightNow,
        Background = Brushes.Transparent, IsHitTestVisible = true };
      gpuHitZone = new Border { Width = cardWidthNow, Height = clusterHeightNow,
        Background = Brushes.Transparent, IsHitTestVisible = true };
      Panel.SetZIndex(cpuHitZone, 10); Panel.SetZIndex(gpuHitZone, 10);

      // ── dock ─────────────────────────────────────────────────────────────
      double dockW = Math.Min(Math.Min(1600, w * 0.66), contentW);
      double cellGap = Clamp(20, 0.03 * w, 52);
      double padDockTop = Clamp(16, 0.024 * h, 26);
      double cellW = (dockW - 4 * cellGap) / 5.0;
      dockWidthNow = dockW; cellGapNow = cellGap; cellWidthNow = cellW;
      dockGridRef = new StackPanel { Orientation = Orientation.Horizontal, Width = dockW };
      double cellsHeight = BuildDock(w, h, sc, dockW, cellW, cellGap, padDockTop);
      double dockH = 1 + padDockTop + cellsHeight;
      double bodyH = h - topPadStage - botPadStage - topbarHeightNow;
      double totalH = clusterHeightNow + bodyGap + dockH;
      double centeredTop = topPadStage + topbarHeightNow + Math.Max(0, (bodyH - totalH) / 2.0);

      clusterTopNow = centeredTop;
      statsTopNow = centeredTop + ringDip + cardGap;
      detailTopNow = centeredTop + clusterHeightNow + 10;
      dockTopY = centeredTop + clusterHeightNow + bodyGap;
      cellTopY = dockTopY + 1 + padDockTop;

      Log.Write($"layout w={w:F0} h={h:F0} ring={ringDip:F0} topbarH={topbarHeightNow:F1} " +
                $"cluster={clusterHeightNow:F1} statsH={statsHeightNow:F1} dockH={dockH:F1} " +
                $"totalH={totalH:F1} top={centeredTop:F1} statsTop={statsTopNow:F1} " +
                $"detailTop={detailTopNow:F1} dockTop={dockTopY:F1} cellTop={cellTopY:F1} " +
                $"centerW={centerW:F2} cpuX={cpuXNow:F2} gpuX={gpuXNow:F2}");

      // ── position + add ───────────────────────────────────────────────────
      Canvas.SetTop(clockHost, centeredTop + (clusterHeightNow - centerH) / 2.0);
      root.Children.Add(clockHost);
      Panel.SetZIndex(clockHost, 5);

      Canvas.SetLeft(cpuCanvas, cpuXNow - ringDip / 2);
      Canvas.SetTop(cpuCanvas, centeredTop);
      Canvas.SetLeft(gpuCanvas, gpuXNow - ringDip / 2);
      Canvas.SetTop(gpuCanvas, centeredTop);
      root.Children.Add(cpuCanvas); root.Children.Add(gpuCanvas);
      Panel.SetZIndex(cpuCanvas, 5); Panel.SetZIndex(gpuCanvas, 5);

      Canvas.SetLeft(cpuStats, cpuXNow - cpuStats.DesiredSize.Width / 2);
      Canvas.SetTop(cpuStats, statsTopNow);
      Canvas.SetLeft(gpuStats, gpuXNow - gpuStats.DesiredSize.Width / 2);
      Canvas.SetTop(gpuStats, statsTopNow);
      root.Children.Add(cpuStats); root.Children.Add(gpuStats);
      Panel.SetZIndex(cpuStats, 5); Panel.SetZIndex(gpuStats, 5);

      foreach (var p in new[] { cpuDetailPanel, gpuDetailPanel }) root.Children.Add(p);
      Canvas.SetLeft(cpuDetailPanel, cpuXNow - cpuDetailPanel.Width / 2);
      Canvas.SetTop(cpuDetailPanel, detailTopNow);
      Canvas.SetLeft(gpuDetailPanel, gpuXNow - gpuDetailPanel.Width / 2);
      Canvas.SetTop(gpuDetailPanel, detailTopNow);

      // separator and cells sit above the background; panel z-indices are set in BuildDock.
      dockSeparator = new Border {
        Width = dockW, Height = 1,
        Background = new SolidColorBrush(Color.FromArgb(0x1A, 0x96, 0x82, 0xDC)),
      };
      Canvas.SetLeft(dockSeparator, (w - dockW) / 2);
      Canvas.SetTop(dockSeparator, dockTopY);
      Panel.SetZIndex(dockSeparator, 12);
      root.Children.Add(dockSeparator);

      Canvas.SetLeft(dockGridRef, (w - dockW) / 2);
      Canvas.SetTop(dockGridRef, cellTopY);
      Panel.SetZIndex(dockGridRef, 12);
      root.Children.Add(dockGridRef);

      var dockPanels = new[] { memDetailPanel, vramDetailPanel, proxyDetailPanel };
      foreach (var p in dockPanels) { root.Children.Add(p); Panel.SetZIndex(p, 20); }

      // The hit zones cover the remaining card boxes; they must sit below the
      // detail panels so panels can stay hovered / clickable.
      Canvas.SetLeft(cpuHitZone, cpuXNow - cardWidthNow / 2);
      Canvas.SetTop(cpuHitZone, centeredTop);
      Canvas.SetLeft(gpuHitZone, gpuXNow - cardWidthNow / 2);
      Canvas.SetTop(gpuHitZone, centeredTop);
      root.Children.Add(cpuHitZone); root.Children.Add(gpuHitZone);
      Panel.SetZIndex(cpuHitZone, 10); Panel.SetZIndex(gpuHitZone, 10);

      // ── wire CPU/GPU hover + click-to-pin (web: :hover, :focus-visible, pinned) ──
      // Keyboard focus mirrors the web card: Tab focuses a card, which opens
      // its detail (the window remains no-activate so it never steals focus
      // from the desktop unless the user explicitly focuses it).
      cpuHitZone.Focusable = true; KeyboardNavigation.SetIsTabStop(cpuHitZone, true);
      gpuHitZone.Focusable = true; KeyboardNavigation.SetIsTabStop(gpuHitZone, true);
      cpuHitZone.GotKeyboardFocus += (s, e) => { cpuFocus = true; cpuLeaveTimer.Stop(); ShowPanel(cpuDetailPanel, -10, 280); UpdateDockDim(); };
      cpuHitZone.LostKeyboardFocus += (s, e) => { cpuFocus = false; if (!cpuPinned && !cpuHover) cpuLeaveTimer.Start(); UpdateDockDim(); };
      gpuHitZone.GotKeyboardFocus += (s, e) => { gpuFocus = true; gpuLeaveTimer.Stop(); ShowPanel(gpuDetailPanel, -10, 280); UpdateDockDim(); };
      gpuHitZone.LostKeyboardFocus += (s, e) => { gpuFocus = false; if (!gpuPinned && !gpuHover) gpuLeaveTimer.Start(); UpdateDockDim(); };

      cpuHitZone.MouseEnter += (s, e) => { cpuHover = true; cpuLeaveTimer.Stop(); ShowPanel(cpuDetailPanel, -10, 280); UpdateDockDim(); };
      cpuHitZone.MouseLeave += (s, e) => { cpuHover = false; if (!cpuPinned) cpuLeaveTimer.Start(); UpdateDockDim(); };
      cpuHitZone.MouseLeftButtonDown += (s, e) => { TogglePin(true); e.Handled = true; };
      cpuDetailPanel.MouseEnter += (s, e) => { cpuHover = true; cpuLeaveTimer.Stop(); UpdateDockDim(); };
      cpuDetailPanel.MouseLeave += (s, e) => { cpuHover = false; if (!cpuPinned) cpuLeaveTimer.Start(); UpdateDockDim(); };
      cpuDetailPanel.MouseLeftButtonDown += (s, e) => { TogglePin(true); e.Handled = true; };

      gpuHitZone.MouseEnter += (s, e) => { gpuHover = true; gpuLeaveTimer.Stop(); ShowPanel(gpuDetailPanel, -10, 280); UpdateDockDim(); };
      gpuHitZone.MouseLeave += (s, e) => { gpuHover = false; if (!gpuPinned) gpuLeaveTimer.Start(); UpdateDockDim(); };
      gpuHitZone.MouseLeftButtonDown += (s, e) => { TogglePin(false); e.Handled = true; };
      gpuDetailPanel.MouseEnter += (s, e) => { gpuHover = true; gpuLeaveTimer.Stop(); UpdateDockDim(); };
      gpuDetailPanel.MouseLeave += (s, e) => { gpuHover = false; if (!gpuPinned) gpuLeaveTimer.Start(); UpdateDockDim(); };
      gpuDetailPanel.MouseLeftButtonDown += (s, e) => { TogglePin(false); e.Handled = true; };

      BuildToast(w, h);
    }

    static void BuildToast(double w, double h) {
      toastTb = TT("", 11, Color.FromRgb(0xF0, 0xC6, 0xD2), 0.06);
      toastTb.LineBoxHeight = 11 * (13.0 / 11.0);
      toastBorder = new Border {
        Child = toastTb,
        Padding = new Thickness(20, 9, 20, 9),
        CornerRadius = new CornerRadius(999),
        Background = new SolidColorBrush(Color.FromArgb(0xF0, 30, 14, 24)),
        BorderBrush = new SolidColorBrush(Color.FromArgb(0x4D, 224, 87, 122)),
        BorderThickness = new Thickness(1),
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Bottom,
        Margin = new Thickness(0, 0, 0, 18),
        Opacity = 0,
        IsHitTestVisible = false,
        RenderTransform = new TranslateTransform(0, 12),
      };
      toastTransform = (TranslateTransform)toastBorder.RenderTransform;
      toastHost = new Grid { Width = w, Height = h, IsHitTestVisible = false };
      toastHost.Children.Add(toastBorder);
      Panel.SetZIndex(toastHost, 200);
      root.Children.Add(toastHost);

      toastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(8000) };
      toastTimer.Tick += (s, e) => {
        toastTimer.Stop();
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var op = new DoubleAnimation(toastBorder.Opacity, 0, TimeSpan.FromMilliseconds(250)) { EasingFunction = ease };
        var y = new DoubleAnimation(toastTransform.Y, 12, TimeSpan.FromMilliseconds(250)) { EasingFunction = ease };
        toastBorder.BeginAnimation(UIElement.OpacityProperty, op);
        toastTransform.BeginAnimation(TranslateTransform.YProperty, y);
      };
    }

    static void ShowToast(string message) {
      if (toastBorder == null) return;
      toastTb.Text = message;
      toastTimer?.Stop();
      var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
      toastBorder.BeginAnimation(UIElement.OpacityProperty,
        new DoubleAnimation(toastBorder.Opacity, 1, TimeSpan.FromMilliseconds(250)) { EasingFunction = ease });
      toastTransform.BeginAnimation(TranslateTransform.YProperty,
        new DoubleAnimation(toastTransform.Y, 0, TimeSpan.FromMilliseconds(250)) { EasingFunction = ease });
      toastTimer?.Start();
    }

    // ── topbar (brand + badges + status) ────────────────────────────────────

    static double PlaceTopbar(double w, double h, double topPadStage, double sidePad) {
      double fs = Clamp(12, Math.Max(0.014 * h, 0.0066 * w), 19);
      double liveFs = Clamp(10, Math.Max(0.0115 * h, 0.0055 * w), 15);
      double contentW = w - 2 * sidePad;

      // Brand: dot + "VIOLET" with CSS .3em tracking and gap 12.
      var dot = new Ellipse {
        Width = 5, Height = 5,
        Fill = new SolidColorBrush(ACCENT),
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(0, 0, 12, 0),
      };
      dot.Effect = new DropShadowEffect { Color = ACCENT, BlurRadius = 12, ShadowDepth = 0, Opacity = 0.75 };
      double topLineH = fs * (20.0 / 14.938);
      var brandTb = TT("VIOLET", fs, Color.FromRgb(0xC2, 0xBB, 0xDC), 0.3);
      brandTb.FontWeight = FontWeights.Medium;
      brandTb.LineBoxHeight = topLineH;
      brandTb.VerticalAlignment = VerticalAlignment.Center;
      var brand = new StackPanel { Orientation = Orientation.Horizontal };
      brand.Children.Add(dot);
      brand.Children.Add(brandTb);

      // Flat status rail: a state-coloured dot + label, hairline separators,
      // then the live indicator.  No pill backgrounds or glowing borders.
      modeBadgeTb = TT("性能模式", fs, Color.FromRgb(0xCB, 0xBC, 0xF5), 0.10);
      modeBadgeTb.FontWeight = FontWeights.Medium;
      modeBadgeTb.LineBoxHeight = topLineH;
      modeBadgeDot = new Ellipse {
        Width = 5, Height = 5,
        Fill = new SolidColorBrush(Color.FromRgb(0xCB, 0xBC, 0xF5)),
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(0, 0, 9, 0),
      };
      var modeGroup = new StackPanel { Orientation = Orientation.Horizontal,
        VerticalAlignment = VerticalAlignment.Center };
      modeGroup.Children.Add(modeBadgeDot);
      modeGroup.Children.Add(modeBadgeTb);

      gpuModeBadgeTb = TT("显卡模式", fs, MUTED, 0.10);
      gpuModeBadgeTb.LineBoxHeight = topLineH;
      var gpuModeGroup = new StackPanel { Orientation = Orientation.Horizontal,
        VerticalAlignment = VerticalAlignment.Center };
      gpuModeGroup.Children.Add(gpuModeBadgeTb);

      // Live indicator: dot 4px, gap 7px.
      statusDot = new Ellipse {
        Width = 4, Height = 4,
        Fill = new SolidColorBrush(FAINT),
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(0, 0, 7, 0),
      };
      statusTb = TT("重连中", liveFs, FAINT, 0.20);
      statusTb.LineBoxHeight = liveFs * (16.0 / 12.2705);
      var statusRow = new StackPanel { Orientation = Orientation.Horizontal,
        VerticalAlignment = VerticalAlignment.Center };
      statusRow.Children.Add(statusDot);
      statusRow.Children.Add(statusTb);
      var liveBox = new Border { Padding = new Thickness(0), Child = statusRow,
        VerticalAlignment = VerticalAlignment.Center };

      var badgeRow = new StackPanel { Orientation = Orientation.Horizontal,
        VerticalAlignment = VerticalAlignment.Center };
      badgeRow.Children.Add(modeGroup);
      badgeRow.Children.Add(MakeBadgeSeparator(fs));
      badgeRow.Children.Add(gpuModeGroup);
      badgeRow.Children.Add(MakeBadgeSeparator(fs));
      badgeRow.Children.Add(liveBox);

      var topbar = new Grid { Width = contentW };
      topbar.Children.Add(brand);
      topbar.Children.Add(badgeRow);
      brand.HorizontalAlignment = HorizontalAlignment.Left;
      badgeRow.HorizontalAlignment = HorizontalAlignment.Right;
      brand.VerticalAlignment = VerticalAlignment.Center;
      badgeRow.VerticalAlignment = VerticalAlignment.Center;
      topbar.Measure(new Size(contentW, double.PositiveInfinity));
      double topbarH = topbar.DesiredSize.Height;
      Canvas.SetLeft(topbar, sidePad);
      Canvas.SetTop(topbar, topPadStage);
      Panel.SetZIndex(topbar, 15);
      root.Children.Add(topbar);
      return topbarH;
    }

    static Grid MakeCenterColumn(double w, double h, out double centerW, out double centerH) {
      double clockFs = Clamp(64, Math.Max(0.11 * h, 0.062 * w), 260);
      double secFs = clockFs * 0.29;
      double dateFs = Clamp(12, Math.Max(0.015 * h, 0.0072 * w), 20);
      double gap = Clamp(8, 0.012 * h, 16);

      var hm = new TrackedText {
        FontFamily = WEB_FONT, FontSize = clockFs, FontWeight = FontWeights.ExtraLight,
        Foreground = new SolidColorBrush(Color.FromRgb(0xF4, 0xF1, 0xFC)),
        Tracking = -0.05, LineBoxHeight = clockFs,
        Text = "--:--",
      };
      hm.Effect = new DropShadowEffect { Color = Color.FromRgb(0x96, 0x6E, 0xFF),
        BlurRadius = 70, ShadowDepth = 0, Opacity = 0.35 };
      var sec = new TrackedText {
        FontFamily = WEB_FONT, FontSize = secFs, FontWeight = FontWeights.Light,
        Foreground = new SolidColorBrush(MUTED),
        Tracking = 0, LineBoxHeight = secFs,
        Text = ":--",
      };
      sec.Effect = new DropShadowEffect { Color = Color.FromRgb(0x96, 0x6E, 0xFF),
        BlurRadius = 70, ShadowDepth = 0, Opacity = 0.35 };
      clockHm = hm; clockSec = sec;
      var date = TT("", dateFs, MUTED, 0.26);
      date.LineBoxHeight = dateFs * (21.0 / 16.005);
      date.HorizontalAlignment = HorizontalAlignment.Center;
      dateTb = date;
      UpdateClock();

      hm.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
      sec.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
      double baselineShift = hm.BaselineFromTop() - sec.BaselineFromTop();
      sec.Margin = new Thickness(secFs * 0.12, Math.Max(0, baselineShift), 0, 0);

      var clockRow = new StackPanel { Orientation = Orientation.Horizontal,
        HorizontalAlignment = HorizontalAlignment.Center };
      clockRow.Children.Add(hm);
      clockRow.Children.Add(sec);
      clockRow.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

      date.Margin = new Thickness(0, gap + 4, 0, 0);
      date.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

      var stack = new StackPanel { Orientation = Orientation.Vertical,
        HorizontalAlignment = HorizontalAlignment.Center };
      stack.Children.Add(clockRow);
      stack.Children.Add(date);
      stack.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
      centerW = Math.Max(clockRow.DesiredSize.Width, date.DesiredSize.Width);
      centerH = stack.DesiredSize.Height;

      var host = new Grid { Width = w, Height = centerH };
      host.Children.Add(stack);
      return host;
    }

    // ── ring canvas ─────────────────────────────────────────────────────────

    static Canvas MakeRingCanvas(double sc,
        Color c1, Color c2, string tagText,
        out Path arc, out Path loadArc,
        out TrackedText tempTb, out TextBlock tempUnitTb, out TrackedText loadTb) {

      double size = SVG * sc;
      double wV = target.Width / target.Scale, hV = target.Height / target.Scale;
      double tagFs = Clamp(11, Math.Max(0.0125 * hV, 0.006 * wV), 17);
      double tempFs = size * 0.29;
      double unitFs = tempFs * 0.25;
      double loadFs = size * 0.05;
      var cv = new Canvas { Width = size, Height = size };
      var xf = new ScaleTransform(sc, sc);

      // Tick marks (41 total, every 10th is major). Web has 1px for both.
      for (int i = 0; i < TICK_COUNT; i++) {
        double angle = (150 + 240.0 * i / (TICK_COUNT - 1)) * Math.PI / 180.0;
        bool major = (i % 10 == 0);
        double tickR = major ? TICK_MAJOR : TICK_MINOR;
        var line = new Line {
          X1 = SVG_CX + Math.Cos(angle) * tickR,
          Y1 = SVG_CY + Math.Sin(angle) * tickR,
          X2 = SVG_CX + Math.Cos(angle) * TICK_OUTER,
          Y2 = SVG_CY + Math.Sin(angle) * TICK_OUTER,
          Stroke = new SolidColorBrush(major
            ? Color.FromArgb(0x51, 0xBE, 0xAA, 0xFF)
            : Color.FromArgb(0x24, 0xB4, 0xA0, 0xFF)),
          StrokeThickness = 1.0,
          StrokeStartLineCap = PenLineCap.Round,
          StrokeEndLineCap   = PenLineCap.Round,
          RenderTransform = xf,
        };
        cv.Children.Add(line);
      }

      // Track outer (8px, rgba(255,255,255,0.05))
      cv.Children.Add(new Path {
        Stroke = new SolidColorBrush(Color.FromArgb(0x0D, 0xFF, 0xFF, 0xFF)),
        StrokeThickness = 8, StrokeStartLineCap = PenLineCap.Round,
        StrokeEndLineCap = PenLineCap.Round,
        Data = Render.ArcGeometry(SVG_CX, SVG_CY, SVG_R_OUTER, 1.0), RenderTransform = xf });
      // Track inner thin (2.5px, rgba(255,255,255,0.035))
      cv.Children.Add(new Path {
        Stroke = new SolidColorBrush(Color.FromArgb(0x09, 0xFF, 0xFF, 0xFF)),
        StrokeThickness = 2.5, Data = Render.ArcGeometry(SVG_CX, SVG_CY, SVG_R_INNER, 1.0),
        RenderTransform = xf });

      // Active arc outer (gradient c1→temp, fixed web glow #966eff @ 12px)
      var grad = new LinearGradientBrush();
      grad.StartPoint = new Point(0, 1); grad.EndPoint = new Point(1, 0);
      grad.GradientStops.Add(new GradientStop(c1, 0)); grad.GradientStops.Add(new GradientStop(c2, 1));
      arc = new Path {
        Stroke = grad, StrokeThickness = 8,
        StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
        RenderTransform = xf,
        Effect = new DropShadowEffect { Color = Color.FromRgb(0x96, 0x6E, 0xFF),
          BlurRadius = 12, ShadowDepth = 0, Opacity = 0.55 },
      };
      cv.Children.Add(arc);

      // Active inner thin (rgba(200,175,255,0.5))
      loadArc = new Path {
        Stroke = new SolidColorBrush(Color.FromArgb(0x80, 0xC8, 0xAF, 0xFF)),
        StrokeThickness = 2.5, StrokeStartLineCap = PenLineCap.Round,
        StrokeEndLineCap = PenLineCap.Round, RenderTransform = xf,
      };
      cv.Children.Add(loadArc);

      // Readout text: CSS flex column, gap 1px; tag .44em tracking + margin-left compensation.
      var tagTb = TT(tagText, tagFs, FAINT, 0.44);
      tagTb.Margin = new Thickness(tagFs * 0.44, 0, 0, 5);
      tagTb.HorizontalAlignment = HorizontalAlignment.Center;

      tempTb = new TrackedText {
        FontFamily = WEB_FONT, FontSize = tempFs, FontWeight = FontWeights.ExtraLight,
        Foreground = new SolidColorBrush(INK), Tracking = -0.04,
        LineBoxHeight = tempFs * 0.9, Text = "—",
        HorizontalAlignment = HorizontalAlignment.Center,
      };
      tempUnitTb = new TextBlock {
        FontFamily = WEB_FONT, FontSize = unitFs, FontWeight = FontWeights.Normal,
        Foreground = new SolidColorBrush(MUTED), Text = "°C",
        LineHeight = unitFs * 0.9, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
        Margin = new Thickness(unitFs * 0.2, unitFs * 0.55, 0, 0),
        VerticalAlignment = VerticalAlignment.Top,
      };
      var tempRow = new StackPanel { Orientation = Orientation.Horizontal,
        HorizontalAlignment = HorizontalAlignment.Center };
      tempRow.Children.Add(tempTb);
      tempRow.Children.Add(tempUnitTb);

      loadTb = new TrackedText {
        FontFamily = WEB_FONT, FontSize = loadFs, FontWeight = FontWeights.Normal,
        Foreground = new SolidColorBrush(Color.FromRgb(0xCD, 0xC6, 0xE4)),
        Tracking = 0.08, Text = "—",
      };
      var pctTb = TT("%", loadFs, FAINT, 0.08);
      pctTb.Margin = new Thickness(0, 0, loadFs * 0.3, 0);
      var usageTb = TT(" 占用", loadFs, MUTED, 0.08);
      var loadRow = new StackPanel { Orientation = Orientation.Horizontal,
        HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 3, 0, 0) };
      loadRow.Children.Add(loadTb);
      loadRow.Children.Add(pctTb);
      loadRow.Children.Add(usageTb);

      var host = new Grid { Width = size, Height = size };
      var inner = new StackPanel { Orientation = Orientation.Vertical,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment   = VerticalAlignment.Center };
      inner.Children.Add(tagTb);
      inner.Children.Add(tempRow);
      inner.Children.Add(loadRow);
      host.Children.Add(inner);
      Canvas.SetLeft(host, 0); Canvas.SetTop(host, 0);
      cv.Children.Add(host);

      return cv;
    }

    // ── hover detail panel ───────────────────────────────────────────────────

    static Border MakeDetailPanel(double w, double h, double sc, bool isCpu,
        out Canvas sparkCanvas, out TextBlock noteOrTempTb,
        out Polyline sparkLine, out Polygon sparkArea, out GapWrapPanel coresPanel) {
      _ = isCpu;
      double ringDip = SVG * sc;
      double panelW = ringDip + 170; // CSS width: calc(var(--ring-size) + 170px)
      double headFs = Clamp(13, Math.Max(0.016 * h, 0.0078 * w), 21);
      double fs = Clamp(12, Math.Max(0.014 * h, 0.0066 * w), 18);
      double contentW = panelW - 2 - 48; // border 1px + 24px horizontal padding

      var stack = new StackPanel { Orientation = Orientation.Vertical };

      var head = TT("温度 · 最近 15 分钟", headFs, Color.FromRgb(0x7A, 0x72, 0x96), 0.2);
      head.LineBoxHeight = headFs * (22.0 / 17.072);
      head.Margin = new Thickness(0, 0, 0, 10);
      stack.Children.Add(head);

      sparkArea = new Polygon {
        Fill = new SolidColorBrush(Color.FromArgb(0x29, 0x96, 0x6E, 0xFF)),
        StrokeThickness = 0, IsHitTestVisible = false,
      };
      sparkLine = new Polyline {
        Stroke = new SolidColorBrush(ACCENT), StrokeThickness = 1.5,
        StrokeLineJoin = PenLineJoin.Round, IsHitTestVisible = false,
      };
      sparkCanvas = new Canvas { Width = contentW, Height = 70, IsHitTestVisible = false };
      sparkCanvas.Children.Add(sparkArea);
      sparkCanvas.Children.Add(sparkLine);
      stack.Children.Add(sparkCanvas);

      coresPanel = new GapWrapPanel {
        ColumnGap = 8, RowGap = 5, Margin = new Thickness(0, 11, 0, 0),
        Visibility = Visibility.Collapsed,
      };
      stack.Children.Add(coresPanel);

      noteOrTempTb = new TextBlock {
        Text = "", FontFamily = WEB_FONT, Foreground = new SolidColorBrush(MUTED), FontSize = fs,
        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0),
        LineHeight = fs * 1.6, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
      };
      Typography.SetNumeralAlignment(noteOrTempTb, FontNumeralAlignment.Tabular);
      stack.Children.Add(noteOrTempTb);

      return new Border {
        Width           = panelW,
        CornerRadius    = new CornerRadius(14),
        BorderBrush     = new SolidColorBrush(Color.FromArgb(0x24, 0x96, 0x82, 0xDC)),
        BorderThickness = new Thickness(1),
        Background      = new SolidColorBrush(Color.FromArgb(0xF9, 0x0B, 0x08, 0x13)),
        Effect          = new DropShadowEffect { Color = Colors.Black, BlurRadius = 70,
          ShadowDepth = 24, Direction = 270, Opacity = 0.8 },
        Padding         = new Thickness(24, 20, 24, 22),
        Child           = stack,
        IsHitTestVisible = true,
      };
    }

    // ── dock ────────────────────────────────────────────────────────────────

    static double BuildDock(double w, double h, double sc, double dockW,
        double cellW, double cellGap, double padDockTop) {
      _ = sc; _ = padDockTop;
      double fs      = Clamp(15, Math.Max(0.020 * h, 0.0095 * w), 30); // .v
      double fsLabel = Clamp(11, Math.Max(0.0125 * h, 0.006 * w), 17); // .k
      double fsSub   = Clamp(12, Math.Max(0.014 * h, 0.0066 * w), 19); // .sub
      double fsSmall = Clamp(13, Math.Max(0.016 * h, 0.0078 * w), 23); // .v.small
      double left = (w - dockW) / 2;
      memCellXNow = left;
      vramCellXNow = left + cellW + cellGap;
      proxyCellXNow = left + 4 * (cellW + cellGap);

      // ── memory ───────────────────────────────────────────────────────────
      memPctTb = DockValTb(fs);
      memDetailTb = DockSubTb("—", fsSub);
      memSub2Tb = DockSubTb("—", fsSub);
      memBarTrack = new Border {
        Width = Math.Min(cellW, 190), Height = 3, CornerRadius = new CornerRadius(2),
        Background = new SolidColorBrush(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF)),
      };
      memBarFill = new Border {
        Height = 3, CornerRadius = new CornerRadius(2),
        Background = new LinearGradientBrush(CPU_C1, CPU_C2, 0) {
          MappingMode = BrushMappingMode.RelativeToBoundingBox },
      };
      memBarTrack.Child = memBarFill;
      memCell = MakeDockCellWithBar(cellW, fsLabel, "内存", memPctTb, " %",
        memBarTrack, memBarFill, memDetailTb, memSub2Tb);

      // ── vram ─────────────────────────────────────────────────────────────
      vramUsedTb = DockValTb(fs);
      vramDetailTb = DockSubTb("—", fsSub);
      vramSub2Tb = DockSubTb("—", fsSub);
      vramBarTrack = new Border {
        Width = Math.Min(cellW, 190), Height = 3, CornerRadius = new CornerRadius(2),
        Background = new SolidColorBrush(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF)),
      };
      vramBarFill = new Border {
        Height = 3, CornerRadius = new CornerRadius(2),
        Background = new LinearGradientBrush(GPU_C1, GPU_C2, 0) {
          MappingMode = BrushMappingMode.RelativeToBoundingBox },
      };
      vramBarTrack.Child = vramBarFill;
      vramCell = MakeDockCellWithBar(cellW, fsLabel, "显存", vramUsedTb, " GB",
        vramBarTrack, vramBarFill, vramDetailTb, vramSub2Tb);

      // ── network / disk ───────────────────────────────────────────────────
      netRxTb = DockValTb(fs); netTxTb = DockValTb(fs);
      diskReadTb = DockValTb(fs); diskWriteTb = DockValTb(fs);
      var downColor = Color.FromRgb(0xCD, 0xC6, 0xE6);
      var upColor   = Color.FromRgb(0x9A, 0x92, 0xB8);
      netRxTb.Foreground = new SolidColorBrush(downColor);
      diskReadTb.Foreground = new SolidColorBrush(downColor);
      netTxTb.Foreground = new SolidColorBrush(upColor);
      diskWriteTb.Foreground = new SolidColorBrush(upColor);
      var netCell = MakeDockCell2(cellW, fsLabel, "网络", "↓", netRxTb, "↑", netTxTb, fs, downColor, upColor);
      var diskCell = MakeDockCell2(cellW, fsLabel, "磁盘", "读", diskReadTb, "写", diskWriteTb, fs, downColor, upColor);

      // ── proxy ────────────────────────────────────────────────────────────
      proxyNodeTb = DockValTb(fsSmall);
      proxyMetaTb = DockSubTb("—", fsSub);
      proxyPlaceProxyTb = DockSubTb("代理 —", fsSub);
      proxyPlaceDirectTb = DockSubTb("直连 —", fsSub);
      var proxyCellBd = MakeDockCell(cellW, fsLabel, "代理", proxyNodeTb, "",
        proxyMetaTb, proxyPlaceProxyTb, proxyPlaceDirectTb);
      proxyCell = proxyCellBd;

      // ── detail panels ────────────────────────────────────────────────────
      memDetailPanel = MakeMemDetailPanel(w, h, out memDetailPhysTb, out memDetailFreeTb,
        out memDetailCommitTb, out memDetailCacheTb, out memDetailPoolTb, out memDetailProcTb, out memDetailDimmTb);
      vramDetailPanel = MakeVramDetailPanel(w, h, out vramDetailUsedTb, out vramDetailFreeTb,
        out vramDetailReservedTb, out vramDetailClockTb, out vramDetailLoadTb);
      proxyDetailPanel = MakeProxyDetailPanel(w, h);

      // ── wire hover ───────────────────────────────────────────────────────
      memCell.MouseEnter += (s, e) => { memLeaveTimer.Stop(); ShowDockPanel(memDetailPanel); };
      memCell.MouseLeave += (s, e) => { memLeaveTimer.Start(); };
      memDetailPanel.MouseEnter += (s, e) => memLeaveTimer.Stop();
      memDetailPanel.MouseLeave += (s, e) => memLeaveTimer.Start();

      vramCell.MouseEnter += (s, e) => { vramLeaveTimer.Stop(); ShowDockPanel(vramDetailPanel); };
      vramCell.MouseLeave += (s, e) => { vramLeaveTimer.Start(); };
      vramDetailPanel.MouseEnter += (s, e) => vramLeaveTimer.Stop();
      vramDetailPanel.MouseLeave += (s, e) => vramLeaveTimer.Start();

      proxyCell.MouseEnter += (s, e) => { proxyLeaveTimer.Stop(); ShowDockPanel(proxyDetailPanel); };
      proxyCell.MouseLeave += (s, e) => { proxyLeaveTimer.Start(); };
      proxyDetailPanel.MouseEnter += (s, e) => proxyLeaveTimer.Stop();
      proxyDetailPanel.MouseLeave += (s, e) => proxyLeaveTimer.Start();

      // ── assemble dock grid ───────────────────────────────────────────────
      dockGridRef.Children.Clear();
      FrameworkElement[] cells = { memCell, vramCell, netCell, diskCell, proxyCellBd };
      for (int i = 0; i < cells.Length; i++) {
        cells[i].Margin = new Thickness(i == 0 ? 0 : cellGap, 0, 0, 0);
        dockGridRef.Children.Add(cells[i]);
      }
      dockGridRef.Measure(new Size(dockW, double.PositiveInfinity));
      return dockGridRef.DesiredSize.Height;
    }

    static double FontBaseline(double fs, FontWeight weight, double lineHeight) {
      var ft = new FormattedText("Ag", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
        new Typeface(WEB_FONT, FontStyles.Normal, weight, FontStretches.Normal),
        fs, Brushes.Black, 1.0);
      return (lineHeight - ft.Height) / 2.0 + ft.Baseline;
    }

    static StackPanel MakeDockValueRow(TextBlock valueTb, string unit) {
      var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
      row.Children.Add(valueTb);
      if (!string.IsNullOrEmpty(unit)) {
        double unitFs = valueTb.FontSize * 0.78;
        var unitTb = new TextBlock {
          FontFamily = WEB_FONT, FontSize = unitFs, FontWeight = FontWeights.Light,
          Foreground = new SolidColorBrush(FAINT), Text = unit,
          VerticalAlignment = VerticalAlignment.Top,
          LineHeight = unitFs * 1.25, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
        };
        double valueBaseline = FontBaseline(valueTb.FontSize, FontWeights.Light, valueTb.FontSize * 1.25);
        double unitBaseline = FontBaseline(unitFs, FontWeights.Light, unitFs * 1.25);
        unitTb.Margin = new Thickness(0, Math.Max(0, valueBaseline - unitBaseline), 0, 0);
        row.Children.Add(unitTb);
      }
      return row;
    }

    static FrameworkElement MakeDockCellWithBar(double cellW, double fsLabel, string label,
        TextBlock valTb, string unit, Border barTrack, Border barFill, TextBlock sub1, TextBlock sub2) {
      var stack = new StackPanel { Orientation = Orientation.Vertical };
      stack.Children.Add(DockLabelTb(label, fsLabel));
      var vRow = MakeDockValueRow(valTb, unit);
      vRow.Margin = new Thickness(0, 6, 0, 0);
      stack.Children.Add(vRow);
      barTrack.Margin = new Thickness(0, 9, 0, 0);
      barFill.HorizontalAlignment = HorizontalAlignment.Left;
      barFill.Width = 0;
      stack.Children.Add(barTrack);
      sub1.Margin = new Thickness(0, 8, 0, 0);
      sub2.Margin = new Thickness(0, 8, 0, 0);
      stack.Children.Add(sub1);
      stack.Children.Add(sub2);
      return new Border { Width = cellW, Background = Brushes.Transparent, Child = stack };
    }

    static FrameworkElement MakeDockCell2(double cellW, double fsLabel, string label,
        string a, TextBlock aTb, string b, TextBlock bTb, double fs, Color ca, Color cb) {
      aTb.Foreground = new SolidColorBrush(ca);
      bTb.Foreground = new SolidColorBrush(cb);
      var stack = new StackPanel { Orientation = Orientation.Vertical };
      stack.Children.Add(DockLabelTb(label, fsLabel));
      var r1 = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
      var p1 = new TrackedText {
        FontFamily = WEB_FONT, FontSize = fs, Foreground = new SolidColorBrush(ca),
        LineBoxHeight = fs * 1.25, Tracking = 0, Text = a + " ",
      };
      r1.Children.Add(p1); r1.Children.Add(aTb);
      stack.Children.Add(r1);
      var r2 = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
      var p2 = new TrackedText {
        FontFamily = WEB_FONT, FontSize = fs, Foreground = new SolidColorBrush(cb),
        LineBoxHeight = fs * 1.25, Tracking = 0, Text = b + " ",
      };
      r2.Children.Add(p2); r2.Children.Add(bTb);
      stack.Children.Add(r2);
      return new Border { Width = cellW, Background = Brushes.Transparent, Child = stack };
    }

    static FrameworkElement MakeDockCell(double cellW, double fsLabel, string label,
        TextBlock valTb, string unit, TextBlock sub1, TextBlock sub2, TextBlock sub3) {
      var stack = new StackPanel { Orientation = Orientation.Vertical };
      stack.Children.Add(DockLabelTb(label, fsLabel));
      var vRow = MakeDockValueRow(valTb, unit);
      vRow.Margin = new Thickness(0, 6, 0, 0);
      stack.Children.Add(vRow);
      sub1.Margin = new Thickness(0, 8, 0, 0);
      sub2.Margin = new Thickness(0, 8, 0, 0);
      sub3.Margin = new Thickness(0, 8, 0, 0);
      stack.Children.Add(sub1); stack.Children.Add(sub2); stack.Children.Add(sub3);
      return new Border { Width = cellW, Background = Brushes.Transparent, Child = stack };
    }

    // ── dock hover panels ────────────────────────────────────────────────────

    static Border MakeDockRow(string label, out TextBlock value, double fs, bool first, bool chain = false) {
      var labelTb = TT(label, fs, Color.FromRgb(0x6A, 0x63, 0x84), 0.05);
      if (chain) {
        var vtb = new TextBlock {
          Text = "—", FontFamily = WEB_FONT, FontSize = fs, Foreground = new SolidColorBrush(WHITE2),
          TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Right,
          LineHeight = fs * 1.5, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
        };
        Typography.SetNumeralAlignment(vtb, FontNumeralAlignment.Tabular);
        value = vtb;
      } else {
        value = TB("—", fs, WHITE2);
        value.TextAlignment = TextAlignment.Right;
        value.LineHeight = fs * (25.0 / 18.6725);
        value.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
      }
      labelTb.LineBoxHeight = fs * (25.0 / 18.6725);
      value.Margin = new Thickness(24, 0, 0, 0);
      var grid = new Grid();
      grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
      grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
      Grid.SetColumn(labelTb, 0); Grid.SetColumn(value, 1);
      if (chain) { labelTb.VerticalAlignment = VerticalAlignment.Top; value.VerticalAlignment = VerticalAlignment.Top; }
      grid.Children.Add(labelTb);
      grid.Children.Add(value);
      var row = new Border {
        Child = grid, Padding = new Thickness(0, 7, 0, 7), Background = Brushes.Transparent,
      };
      if (!first) {
        row.BorderThickness = new Thickness(0, 1, 0, 0);
        row.BorderBrush = new SolidColorBrush(Color.FromArgb(0x0B, 0xFF, 0xFF, 0xFF));
      }
      return row;
    }

    static Border MakeDockShell(UIElement content, double w, bool wide) {
      double minW = wide
        ? Clamp(660, 0.54 * w, 960)
        : Clamp(240, 0.19 * w, 340);
      var shell = new Border {
        MinWidth = minW,
        Padding = wide ? new Thickness(26, 20, 26, 20) : new Thickness(24, 19, 24, 19),
        CornerRadius = new CornerRadius(16),
        BorderBrush = new SolidColorBrush(Color.FromArgb(0x1A, 0x96, 0x82, 0xDC)),
        BorderThickness = new Thickness(1),
        Background = new SolidColorBrush(Color.FromArgb(0xF9, 0x0B, 0x08, 0x13)),
        Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 60,
          ShadowDepth = 24, Direction = 270, Opacity = 0.6 },
        Child = content,
        Visibility = Visibility.Collapsed,
        Opacity = 0,
        IsHitTestVisible = true,
        RenderTransform = new TranslateTransform(0, 6),
      };
      if (wide) shell.Width = minW;
      return shell;
    }

    static Border MakeMemDetailPanel(double w, double h,
        out TextBlock physTb, out TextBlock freeTb, out TextBlock commitTb, out TextBlock cacheTb,
        out TextBlock poolTb, out TextBlock procTb, out TextBlock dimmTb) {
      double fs = Clamp(14, Math.Max(0.0175 * h, 0.0085 * w), 22);
      var stack = new StackPanel { Orientation = Orientation.Vertical };
      stack.Children.Add(MakeDockRow("物理内存", out physTb, fs, true));
      stack.Children.Add(MakeDockRow("可用", out freeTb, fs, false));
      stack.Children.Add(MakeDockRow("已提交", out commitTb, fs, false));
      stack.Children.Add(MakeDockRow("系统缓存", out cacheTb, fs, false));
      stack.Children.Add(MakeDockRow("分页 / 非分页池", out poolTb, fs, false));
      stack.Children.Add(MakeDockRow("进程 / 线程", out procTb, fs, false));
      stack.Children.Add(MakeDockRow("内存条", out dimmTb, fs, false));
      return MakeDockShell(stack, w, false);
    }

    static Border MakeVramDetailPanel(double w, double h,
        out TextBlock usedTb, out TextBlock freeTb, out TextBlock reservedTb,
        out TextBlock clockTb, out TextBlock loadTb) {
      double fs = Clamp(14, Math.Max(0.0175 * h, 0.0085 * w), 22);
      var stack = new StackPanel { Orientation = Orientation.Vertical };
      stack.Children.Add(MakeDockRow("已用 / 总量", out usedTb, fs, true));
      stack.Children.Add(MakeDockRow("空闲", out freeTb, fs, false));
      stack.Children.Add(MakeDockRow("驱动保留", out reservedTb, fs, false));
      stack.Children.Add(MakeDockRow("显存频率", out clockTb, fs, false));
      stack.Children.Add(MakeDockRow("控制器占用", out loadTb, fs, false));
      return MakeDockShell(stack, w, false);
    }

    static Border MakeProxyDetailPanel(double w, double h) {
      double fs = Clamp(14, Math.Max(0.0175 * h, 0.0085 * w), 22);
      double fsSm = Clamp(12, Math.Max(0.015 * h, 0.0072 * w), 19);
      double fsHead = Clamp(10, Math.Max(0.0115 * h, 0.0055 * w), 15);
      proxyStatusRows = new StackPanel { Orientation = Orientation.Vertical,
        Visibility = Visibility.Collapsed };
      proxyStatusValues = new TextBlock[10];
      string[] labels = {
        "模式 / TUN", "类型", "链路", "延迟", "会话流量", "实时速率",
        "代理出口", "代理属地", "直连出口", "直连属地",
      };
      for (int i = 0; i < labels.Length; i++) {
        proxyStatusRows.Children.Add(MakeDockRow(labels[i], out proxyStatusValues[i], fs, i == 0, i == 2));
      }

      var right = new StackPanel { Orientation = Orientation.Vertical };
      var headTb = TT("流量 Top 5 · 本次运行", fsHead, Color.FromRgb(0x6A, 0x63, 0x84), 0.16);
      headTb.LineBoxHeight = fsHead * (16.0 / 12.2705);
      var headBorder = new Border {
        Child = headTb, Padding = new Thickness(0, 0, 0, 7), Margin = new Thickness(0, 0, 0, 4),
        BorderThickness = new Thickness(0, 0, 0, 1),
        BorderBrush = new SolidColorBrush(Color.FromArgb(0x0F, 0xFF, 0xFF, 0xFF)),
      };
      right.Children.Add(headBorder);
      proxyProcsPanel = new StackPanel { Orientation = Orientation.Vertical };
      right.Children.Add(proxyProcsPanel);
      proxyProcsEmptyTb = TB("暂无流量", fsSm, Color.FromRgb(0x4B, 0x45, 0x60));
      right.Children.Add(proxyProcsEmptyTb);

      var cols = new Grid();
      cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.92, GridUnitType.Star) });
      cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
      cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });
      Grid.SetColumn(proxyStatusRows, 0); Grid.SetColumn(right, 2);
      cols.Children.Add(proxyStatusRows);
      cols.Children.Add(right);
      return MakeDockShell(cols, w, true);
    }

    // ── panel animation / pinning / dock dimming ─────────────────────────────

    static void ShowPanel(Border panel, double fromY, double durationMs) {
      if (panel == null) return;
      bool wasHidden = panel.Visibility != Visibility.Visible;
      if (panel.RenderTransform is not TranslateTransform tr) {
        tr = new TranslateTransform(0, fromY);
        panel.RenderTransform = tr;
      }
      panel.Visibility = Visibility.Visible;
      double startOpacity = wasHidden ? 0 : panel.Opacity;
      double startY = wasHidden ? fromY : tr.Y;
      if (wasHidden) {
        panel.BeginAnimation(UIElement.OpacityProperty, null);
        tr.BeginAnimation(TranslateTransform.YProperty, null);
        panel.Opacity = 0; tr.Y = fromY;
        startOpacity = 0; startY = fromY;
      }
      var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
      var op = new DoubleAnimation(startOpacity, 1, TimeSpan.FromMilliseconds(durationMs)) { EasingFunction = ease };
      var ty = new DoubleAnimation(startY, 0, TimeSpan.FromMilliseconds(durationMs)) { EasingFunction = ease };
      panel.BeginAnimation(UIElement.OpacityProperty, op);
      tr.BeginAnimation(TranslateTransform.YProperty, ty);
    }

    static void HidePanel(Border panel, double toY, double durationMs) {
      if (panel == null || panel.Visibility != Visibility.Visible) return;
      var tr = panel.RenderTransform as TranslateTransform;
      double startOpacity = panel.Opacity;
      double startY = tr?.Y ?? 0;
      var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
      var op = new DoubleAnimation(startOpacity, 0, TimeSpan.FromMilliseconds(durationMs)) { EasingFunction = ease };
      op.Completed += (s, e) => {
        panel.BeginAnimation(UIElement.OpacityProperty, null);
        panel.Opacity = 0;
        panel.Visibility = Visibility.Collapsed;
        if (tr != null) {
          tr.BeginAnimation(TranslateTransform.YProperty, null);
          tr.Y = toY;
        }
      };
      panel.BeginAnimation(UIElement.OpacityProperty, op);
      if (tr != null) {
        tr.BeginAnimation(TranslateTransform.YProperty,
          new DoubleAnimation(startY, toY, TimeSpan.FromMilliseconds(durationMs)) { EasingFunction = ease });
      }
    }

    static void TogglePin(bool cpu) {
      if (cpu) cpuPinned = !cpuPinned; else gpuPinned = !gpuPinned;
      if (cpu) {
        if (cpuPinned) ShowPanel(cpuDetailPanel, -10, 280);
        else if (!cpuHover) cpuLeaveTimer.Start();
      } else {
        if (gpuPinned) ShowPanel(gpuDetailPanel, -10, 280);
        else if (!gpuHover) gpuLeaveTimer.Start();
      }
      UpdateDockDim();
    }

    static void UpdateDockDim() {
      bool dim = cpuPinned || gpuPinned || cpuHover || gpuHover || cpuFocus || gpuFocus;
      AnimateElementOpacity(dockGridRef, dim ? 0.14 : 1.0, 280);
      AnimateElementOpacity(dockSeparator, dim ? 0.14 : 1.0, 280);
    }

    static void AnimateElementOpacity(UIElement el, double target, double ms) {
      if (el == null) return;
      double current = el.Opacity;
      if (Math.Abs(current - target) < 0.001) return;
      el.BeginAnimation(UIElement.OpacityProperty,
        new DoubleAnimation(current, target, TimeSpan.FromMilliseconds(ms)) {
          EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
    }

    static void PositionDockPanel(Border panel, bool measureOnly = false) {
      if (panel == null) return;
      bool wide = panel == proxyDetailPanel;
      bool wasVisible = panel.Visibility == Visibility.Visible;
      if (!wasVisible) panel.Visibility = Visibility.Visible;
      panel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
      double pw = double.IsNaN(panel.Width) ? panel.DesiredSize.Width : panel.Width;
      double ph = panel.DesiredSize.Height;
      if (measureOnly) {
        if (!wasVisible) panel.Visibility = Visibility.Collapsed;
        return;
      }
      if (wide) {
        double right = proxyCellXNow + cellWidthNow + 14;
        Canvas.SetLeft(panel, right - pw);
        Canvas.SetTop(panel, cellTopY - 14 - ph);
      } else {
        double cellX = panel == memDetailPanel ? memCellXNow : vramCellXNow;
        Canvas.SetLeft(panel, cellX - 16);
        Canvas.SetTop(panel, cellTopY - 14 - ph);
      }
      panel.Visibility = Visibility.Visible;
    }

    static void ShowDockPanel(Border panel) {
      if (panel == null) return;
      panel.Visibility = Visibility.Visible;
      PositionDockPanel(panel);
      ShowPanel(panel, 6, 220);
    }

    static void UpdateVisibleDockPanelPositions() {
      if (memDetailPanel != null && memDetailPanel.Visibility == Visibility.Visible) PositionDockPanel(memDetailPanel);
      if (vramDetailPanel != null && vramDetailPanel.Visibility == Visibility.Visible) PositionDockPanel(vramDetailPanel);
      if (proxyDetailPanel != null && proxyDetailPanel.Visibility == Visibility.Visible) PositionDockPanel(proxyDetailPanel);
    }

    // ── sparkline ────────────────────────────────────────────────────────────

    static void UpdateSparkline(Polyline line, Polygon area, List<double> history,
        double canvasW, double canvasH) {
      var nums = history.Where(v => double.IsFinite(v)).ToList();
      if (nums.Count < 3) { line.Points.Clear(); area.Points.Clear(); return; }
      const int maxPoints = 84;
      if (nums.Count > maxPoints) {
        double interval = (nums.Count - 1.0) / (maxPoints - 1);
        nums = Enumerable.Range(0, maxPoints).Select(i => nums[(int)Math.Round(i * interval)]).ToList();
      }
      double min = nums.Min(), max = nums.Max();
      double span = Math.Max(1, max - min);
      double stepX = canvasW / Math.Max(1, nums.Count - 1);
      // Web SVG viewBox is 240x56 with pad=4, stretched into 70px height.
      // In canvas DIP that is 4 * 70 / 56 = 5px.
      double pad = canvasH * (4.0 / 56.0);

      var pts = new PointCollection();
      for (int i = 0; i < nums.Count; i++) {
        double x = i * stepX;
        double y = pad + (1.0 - (nums[i] - min) / span) * (canvasH - pad * 2);
        pts.Add(new Point(x, y));
      }
      line.Points = pts;

      // Area = line + bottom-right + bottom-left
      var areaPts = new PointCollection(pts);
      areaPts.Add(new Point(canvasW, canvasH));
      areaPts.Add(new Point(0, canvasH));
      area.Points = areaPts;
    }

    // ── stats row ────────────────────────────────────────────────────────────

    static double StatValFs(double h, double w) => Clamp(16, Math.Max(0.019 * h, 0.0092 * w), 30);
    static double StatLblFs(double h, double w) => Clamp(11, Math.Max(0.013 * h, 0.0062 * w), 18);

    static StackPanel MakeStatsRow(double w, double h, (TrackedText tb, string label)[] cells, double gap) {
      double fs  = StatValFs(h, w);
      double fsL = StatLblFs(h, w);
      var row = new StackPanel { Orientation = Orientation.Horizontal };
      for (int i = 0; i < cells.Length; i++) {
        var (tb, label) = cells[i];
        tb.FontSize = fs; tb.FontWeight = FontWeights.Light;
        tb.LineBoxHeight = fs * (27.0 / 20.273);
        tb.Foreground = new SolidColorBrush(STAT_V);
        // value tracking is .01em in the CSS (already set by caller for TT).
        tb.HorizontalAlignment = HorizontalAlignment.Center;
        var cell = new StackPanel { Orientation = Orientation.Vertical, MinWidth = 88 };
        cell.Children.Add(tb);
        var lbl = TT(label, fsL, STAT_L, 0.24);
        lbl.LineBoxHeight = fsL * (19.0 / 13.871);
        lbl.HorizontalAlignment = HorizontalAlignment.Center;
        lbl.Margin = new Thickness(0, 6, 0, 0);
        cell.Children.Add(lbl);
        cell.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double cellW = Math.Max(88, cell.DesiredSize.Width);
        cell.Width = cellW;
        if (i > 0) cell.Margin = new Thickness(gap, 0, 0, 0);
        row.Children.Add(cell);
      }
      row.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
      return row;
    }

    // ── badge ────────────────────────────────────────────────────────────────

    static Border MakeBadgeSeparator(double fs) => new Border {
      Width = 1,
      Height = Math.Max(10, fs * 0.85),
      Background = new SolidColorBrush(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF)),
      Margin = new Thickness(14, 0, 14, 0),
      VerticalAlignment = VerticalAlignment.Center,
    };

    // ── small helpers ────────────────────────────────────────────────────────

    static double Clamp(double min, double v, double max) => Math.Max(min, Math.Min(max, v));

    /// <summary>Plain TextBlock with the web font explicitly set.</summary>
    static TextBlock TB(string text, double fs, Color color) {
      var tb = new TextBlock {
        Text = text, FontFamily = WEB_FONT, FontSize = fs,
        Foreground = new SolidColorBrush(color),
      };
      Typography.SetNumeralAlignment(tb, FontNumeralAlignment.Tabular);
      return tb;
    }

    /// <summary>Single-line TextBlock with CSS-like em letter spacing.</summary>
    static TrackedText TT(string text, double fs, Color color, double tracking = 0) => new TrackedText {
      Text = text, FontFamily = WEB_FONT, FontSize = fs,
      Foreground = new SolidColorBrush(color), Tracking = tracking,
    };

    static TextBlock DockValTb(double fs) {
      var tb = new TextBlock {
        Foreground = new SolidColorBrush(Color.FromRgb(0xDD,0xD7,0xEF)),
        FontSize = fs, FontWeight = FontWeights.Light, FontFamily = WEB_FONT,
        LineHeight = fs * 1.25, LineStackingStrategy = LineStackingStrategy.BlockLineHeight };
      Typography.SetNumeralAlignment(tb, FontNumeralAlignment.Tabular);
      return tb;
    }

    static TextBlock DockSubTb(string text, double fs) {
      var tb = new TextBlock {
        Text = text, Foreground = new SolidColorBrush(Color.FromRgb(0x6A, 0x63, 0x84)),
        FontSize = fs, FontFamily = WEB_FONT, TextTrimming = TextTrimming.CharacterEllipsis,
        TextWrapping = TextWrapping.NoWrap,
        LineHeight = fs * (20.0 / 14.938), LineStackingStrategy = LineStackingStrategy.BlockLineHeight };
      Typography.SetNumeralAlignment(tb, FontNumeralAlignment.Tabular);
      return tb;
    }

    static TrackedText DockLabelTb(string text, double fs) {
      var t = TT(text, fs, Color.FromRgb(0x6A,0x63,0x84), 0.26);
      t.LineBoxHeight = fs * (17.0 / 13.3375);
      return t;
    }

    static TrackedText DockUnitTb(string text, double fs) => TT(
      text, fs, FAINT, 0);

    static SolidColorBrush White() => new SolidColorBrush(WHITE2);
    static SolidColorBrush Muted() => new SolidColorBrush(MUTED);
  }
}
