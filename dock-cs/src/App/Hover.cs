using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using VioletDock.App;

// Port of Get-WinRect / In-Rect / Find-TileAt / Update-Hover, line for line.
namespace VioletDock {
  public static partial class Program {
    static long menuHideAt;
    static FrameworkElement hoverTile;
    static DispatcherTimer hoverTimer;

    /// <summary>Port of Get-WinRect: null when the window is missing or hidden.</summary>
    static int[] GetWinRect(Window w) {
      try {
        if (w == null) return null;
        if (!w.IsVisible) return null;
        var h = new System.Windows.Interop.WindowInteropHelper(w).Handle;
        if (h == IntPtr.Zero) return null;
        return DockApi.RectOf(h);
      } catch { return null; }
    }

    /// <summary>Port of In-Rect.</summary>
    static bool InRect(int x, int y, int[] r) {
      return x >= r[0] && x < r[2] && y >= r[1] && y < r[3];
    }

    /// <summary>Port of Find-TileAt: the tile under the cursor, groups and pinned alike.</summary>
    static FrameworkElement FindTileAt(int x, int y) {
      var tasks = win.FindName("Tasks") as Panel;
      var pinned = win.FindName("Pinned") as Panel;
      var all = new System.Collections.Generic.List<FrameworkElement>();
      if (tasks != null) foreach (var c in tasks.Children) { var fe = c as FrameworkElement; if (fe != null) all.Add(fe); }
      if (pinned != null) foreach (var c in pinned.Children) { var fe = c as FrameworkElement; if (fe != null) all.Add(fe); }

      foreach (var it in all) {
        try {
          // Two independent conversions: the tile's screen rectangle, and the point mapped
          // into the tile. PointFromScreen alone does not match on a scaled display.
          var tl = it.PointToScreen(new Point(0, 0));
          var br = it.PointToScreen(new Point(it.ActualWidth, it.ActualHeight));
          var l = (int)Math.Min(tl.X, br.X);
          var r = (int)Math.Max(tl.X, br.X);
          var tp = (int)Math.Min(tl.Y, br.Y);
          var bt = (int)Math.Max(tl.Y, br.Y);
          if (x >= l && x <= r && y >= tp && y <= bt) return it;
          var pt = it.PointFromScreen(new Point(x, y));
          if (pt.X >= 0 && pt.X <= it.ActualWidth && pt.Y >= 0 && pt.Y <= it.ActualHeight) return it;
        } catch { }
      }
      return null;
    }

    /// <summary>Port of Update-Hover.</summary>
    static void UpdateHover() {
      try {
        int cx = 0, cy = 0;
        DockApi.CursorPos(ref cx, ref cy);

        var selfH = new System.Windows.Interop.WindowInteropHelper(win).Handle;
        var inDock = InRect(cx, cy, DockApi.RectOf(selfH));

        var pr = panelShown ? GetWinRect(panel) : null;
        var inPanel = pr != null && InRect(cx, cy, pr);
        var mr = GetWinRect(menu);
        // The menu opens at the cursor, so the cursor sits exactly on its edge; a strict
        // test would read "outside" and close it immediately.
        var inMenu = mr != null && InRect(cx, cy, new int[] { mr[0] - 3, mr[1] - 3, mr[2] + 3, mr[3] + 3 });

        // The menu closes on a click outside it, or after a short delay once the cursor
        // leaves: a fast click can be missed by this 120ms sampler.
        if (mr != null) {
          if (inMenu) {
            menuHideAt = 0;
          } else if (DockApi.LeftDown()) {
            HideMenu();
          } else {
            if (menuHideAt == 0) menuHideAt = NowMs() + cfg.MenuGraceMs;
            else if (NowMs() >= menuHideAt) HideMenu();
          }
        }

        FrameworkElement hovered = null;
        if (inDock) hovered = FindTileAt(cx, cy);
        // The flyout only concerns running-window groups; pinned launchers carry a string.
        FrameworkElement overGroup = null;
        if (hovered != null && hovered.Tag is GroupInfo) overGroup = hovered;

        hoverTile = hovered;

        // Grace period on close: moving from the panel back towards the bar often crosses
        // the original tile, which would close and immediately reopen the panel.
        if (panelShown) {
          // Keep the panel while the menu is open: they are meant to coexist.
          if (overGroup != null || inPanel || (mr != null && menuFromRow) || NowMs() < hideGraceUntil) {
            hideAt = 0;
          } else {
            if (hideAt == 0) hideAt = NowMs() + cfg.HideGraceMs;
            if (NowMs() >= hideAt) {
              hideAt = 0;
              HidePanel();
            }
          }
        }
      } catch (Exception ex) {
        Log.Write("HOVER ERROR: " + ex.Message);
      }
    }

    static void StartHoverTimer() {
      if (hoverTimer != null) return;
      hoverTimer = new DispatcherTimer();
      hoverTimer.Interval = TimeSpan.FromMilliseconds(120);
      hoverTimer.Tick += delegate { UpdateHover(); };
      hoverTimer.Start();
      Log.Write("hover timer started");
    }
  }
}