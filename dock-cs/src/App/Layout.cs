using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using VioletDock.App;

namespace VioletDock {
  /// <summary>Edge-aware dock layout: top/bottom are horizontal bars, left/right are
  /// vertical bars. This file owns the screen geometry, edge-specific alignments and
  /// the monitor resolution used by every other module.</summary>
  public static partial class Program {
    static int winHpx;

    internal static bool IsVerticalDock() {
      return cfg != null && (cfg.Edge == "left" || cfg.Edge == "right");
    }

    internal static bool IsVerticalEdge(string edge) {
      return edge == "left" || edge == "right";
    }

    internal static int EdgeOffsetPx() {
      var sc = dpiScale <= 0 ? 1.0 : dpiScale;
      return (int)Math.Round(cfg.EdgeOffset * sc);
    }

    internal static int WindowThicknessPx() {
      var sc = dpiScale <= 0 ? 1.0 : dpiScale;
      return (int)Math.Ceiling((cfg.Height + (cfg.AnimHoverScale - 1.0) * cfg.TileSize + 44) * sc);
    }

    internal static Point TileOrigin() {
      if (cfg.Edge == "top") return new Point(0.5, 0.0);
      if (cfg.Edge == "left") return new Point(0.0, 0.5);
      if (cfg.Edge == "right") return new Point(1.0, 0.5);
      return new Point(0.5, 1.0);
    }

    internal static Thickness TileMargin() {
      return IsVerticalDock() ? new Thickness(0, 2, 0, 2) : new Thickness(2, 0, 2, 0);
    }

    internal static MonRect ResolveTargetMonitor() {
      var monitors = DockApi.Monitors();
      if (monitors == null || monitors.Count == 0) return target;
      var want = cfg.Monitor;
      if (!string.IsNullOrEmpty(want) && !string.Equals(want, "auto", StringComparison.OrdinalIgnoreCase)) {
        foreach (var m in monitors) {
          if (!string.IsNullOrEmpty(m.Device) && string.Equals(m.Device, want, StringComparison.OrdinalIgnoreCase)) return m;
        }
        Log.Write("configured monitor not found: " + want + ", using auto");
      }
      foreach (var m in monitors) if (!m.Primary) return m;
      return monitors[0];
    }

    internal static void ReadDpiScaleFromWindow() {
      try {
        var src = PresentationSource.FromVisual(win);
        if (src != null && src.CompositionTarget != null) {
          var v = src.CompositionTarget.TransformToDevice.M11;
          if (v > 0) dpiScale = v;
        }
      } catch { }
      if (dpiScale <= 0) dpiScale = 1.0;
    }

    /// <summary>Physical window rect for the current monitor, edge and thickness.
    /// offscreen=true puts the dock beyond the selected edge for full-screen hiding.</summary>
    internal static void GetDockWindowRect(int thicknessPx, bool offscreen, out int x, out int y, out int w, out int h) {
      var sc = dpiScale <= 0 ? 1.0 : dpiScale;
      var off = EdgeOffsetPx();
      if (IsVerticalDock()) {
        w = thicknessPx;
        h = target.Height;
        y = target.T;
        if (cfg.Edge == "left") x = target.L + off;
        else x = target.R - w - off;
        if (offscreen) x = cfg.Edge == "left" ? target.L - w - 20 : target.R + 20;
      } else {
        w = target.Width;
        h = thicknessPx;
        x = target.L;
        if (cfg.Edge == "top") y = target.T + off;
        else y = target.B - h - off;
        if (offscreen) y = cfg.Edge == "top" ? target.T - h - 20 : target.B + 20;
      }
    }

    /// <summary>Visible thickness band (the 72px bar inside the larger transparent window).</summary>
    internal static void GetEdgeBand(out int start, out int end) {
      var sc = dpiScale <= 0 ? 1.0 : dpiScale;
      var thick = (int)Math.Ceiling(cfg.Height * sc);
      var off = EdgeOffsetPx();
      if (cfg.Edge == "top") { start = target.T + off; end = start + thick; }
      else if (cfg.Edge == "bottom") { end = target.B - off; start = end - thick; }
      else if (cfg.Edge == "left") { start = target.L + off; end = start + thick; }
      else { end = target.R - off; start = end - thick; }
    }

    internal static int VisibleGlassLengthPx() {
      var sc = dpiScale <= 0 ? 1.0 : dpiScale;
      if (bgEl == null) return 0;
      var len = IsVerticalDock() ? bgEl.ActualHeight : bgEl.ActualWidth;
      return (int)Math.Round(len * sc);
    }

    /// <summary>Visible glass rectangle in physical screen pixels for hit-testing.
    /// lengthValid is false while the surface has not been measured yet.</summary>
    internal static void GetVisibleGlassRect(out int l, out int t, out int r, out int b, out bool lengthValid) {
      var sc = dpiScale <= 0 ? 1.0 : dpiScale;
      var thick = (int)Math.Ceiling(cfg.Height * sc);
      var len = VisibleGlassLengthPx();
      lengthValid = len > 8;
      if (IsVerticalDock()) {
        l = cfg.Edge == "left" ? dockX : dockX + winWpx - thick;
        r = l + thick;
        t = dockY + (winHpx - len) / 2;
        b = t + len;
      } else {
        t = cfg.Edge == "top" ? dockY : dockY + winHpx - thick;
        b = t + thick;
        l = dockX + (winWpx - len) / 2;
        r = l + len;
      }
    }

    /// <summary>Applies orientation, edge alignment, scroll viewport dimensions and tile
    /// margins. Safe to call before the first UpdateBar (startup) and after config changes.</summary>
    internal static void ApplyDockLayout() {
      if (win == null || cfg == null || target == null) return;
      var sc = dpiScale <= 0 ? 1.0 : dpiScale;
      var vertical = IsVerticalDock();
      var rootGrid = win.Content as Grid;
      if (rootGrid != null) {
        rootGrid.VerticalAlignment = VerticalAlignment.Stretch;
        rootGrid.HorizontalAlignment = HorizontalAlignment.Stretch;
      }

      var thicknessDip = cfg.Height + (cfg.AnimHoverScale - 1.0) * cfg.TileSize + 44;
      if (scroll != null) {
        scroll.ClipToBounds = false;
        scroll.MaxWidth = double.PositiveInfinity;
        scroll.MaxHeight = double.PositiveInfinity;
        if (vertical) {
          scroll.Width = thicknessDip;
          scroll.Height = Math.Max(80, target.Height / sc - 2 * cfg.InsetX);
          scroll.HorizontalAlignment = HorizontalAlignment.Center;
          scroll.VerticalAlignment = VerticalAlignment.Center;
          scroll.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
          scroll.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
        } else {
          scroll.Width = Math.Max(80, target.Width / sc - 2 * cfg.InsetX);
          scroll.Height = thicknessDip;
          scroll.HorizontalAlignment = HorizontalAlignment.Center;
          scroll.VerticalAlignment = cfg.Edge == "top" ? VerticalAlignment.Top : VerticalAlignment.Bottom;
          scroll.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
          scroll.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
        }
        try { scroll.ScrollToHorizontalOffset(0); scroll.ScrollToVerticalOffset(0); } catch { }
      }

      if (bgEl != null) {
        if (vertical) {
          bgEl.Width = cfg.Height;
          bgEl.Height = double.NaN;
          bgEl.HorizontalAlignment = cfg.Edge == "left" ? HorizontalAlignment.Left : HorizontalAlignment.Right;
          bgEl.VerticalAlignment = VerticalAlignment.Center;
        } else {
          bgEl.Width = double.NaN;
          bgEl.Height = cfg.Height;
          bgEl.HorizontalAlignment = HorizontalAlignment.Center;
          bgEl.VerticalAlignment = cfg.Edge == "top" ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        }
      }

      var pad = Math.Max(4.0, (cfg.Height - cfg.TileSize) / 2.0);
      if (barEl != null) {
        barEl.ClipToBounds = false;
        barEl.Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal;
        if (vertical) {
          barEl.Width = cfg.TileSize;
          barEl.Height = double.NaN;
          barEl.Margin = cfg.Edge == "left" ? new Thickness(pad, 10, 0, 10) : new Thickness(0, 10, pad, 10);
          barEl.HorizontalAlignment = cfg.Edge == "left" ? HorizontalAlignment.Left : HorizontalAlignment.Right;
          barEl.VerticalAlignment = VerticalAlignment.Center;
        } else {
          barEl.Width = double.NaN;
          barEl.Height = cfg.TileSize;
          barEl.Margin = cfg.Edge == "top" ? new Thickness(10, pad, 10, 0) : new Thickness(10, 0, 10, pad);
          barEl.HorizontalAlignment = HorizontalAlignment.Center;
          barEl.VerticalAlignment = cfg.Edge == "top" ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        }
      }

      var pinnedPanel = win.FindName("Pinned") as StackPanel;
      var tasksPanel = win.FindName("Tasks") as StackPanel;
      if (pinnedPanel != null) pinnedPanel.Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal;
      if (tasksPanel != null) tasksPanel.Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal;

      var sep = win.FindName("PinnedSep") as Rectangle;
      if (sep != null) {
        if (vertical) {
          sep.Width = Math.Max(14, cfg.TileSize - 28);
          sep.Height = 1;
          sep.Margin = new Thickness(14, 10, 14, 10);
          sep.HorizontalAlignment = HorizontalAlignment.Center;
          sep.VerticalAlignment = VerticalAlignment.Center;
        } else {
          sep.Width = 1;
          sep.Height = double.NaN;
          sep.Margin = new Thickness(10, 14, 10, 14);
          sep.HorizontalAlignment = HorizontalAlignment.Center;
          sep.VerticalAlignment = VerticalAlignment.Stretch;
        }
      }

      var clockHost = win.FindName("ClockHost") as FrameworkElement;
      if (clockHost != null) {
        if (vertical) {
          clockHost.Margin = new Thickness(0, 6, 0, 4);
          clockHost.HorizontalAlignment = HorizontalAlignment.Center;
          clockHost.VerticalAlignment = VerticalAlignment.Center;
        } else {
          clockHost.Margin = new Thickness(6, 0, 4, 0);
          clockHost.HorizontalAlignment = HorizontalAlignment.Center;
          clockHost.VerticalAlignment = VerticalAlignment.Center;
        }
      }

      var tileMargin = TileMargin();
      var origin = TileOrigin();
      if (pinnedPanel != null) foreach (var c in pinnedPanel.Children) { var fe = c as FrameworkElement; if (fe != null) { fe.Margin = tileMargin; if (drag == null) fe.RenderTransformOrigin = origin; } }
      if (tasksPanel != null) foreach (var c in tasksPanel.Children) { var fe = c as FrameworkElement; if (fe != null) { fe.Margin = tileMargin; if (drag == null) fe.RenderTransformOrigin = origin; } }
    }

    /// <summary>Recalculates target monitor and lays out synchronously. Monitor changes
    /// (which may also change DPI) are scheduled through ApplyConfigChanges.</summary>
    internal static void UpdateTargetMonitor() {
      var resolved = ResolveTargetMonitor();
      if (resolved != null) target = resolved;
    }

    internal static bool SameMonitor(MonRect a, MonRect b) {
      if (a == null || b == null) return false;
      if (a.L == b.L && a.T == b.T && a.Width == b.Width && a.Height == b.Height) {
        if (string.IsNullOrEmpty(a.Device) || string.IsNullOrEmpty(b.Device)) return true;
        return string.Equals(a.Device, b.Device, StringComparison.OrdinalIgnoreCase);
      }
      return false;
    }
  }
}
