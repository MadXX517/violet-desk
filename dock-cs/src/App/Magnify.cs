using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using VioletDock.App;

// Port of Update-Magnify: analytic tile centres, per-frame lerp toward the target scale.
namespace VioletDock {
  public static partial class Program {
    static bool anyScaled;

    static System.Windows.Threading.DispatcherTimer magTimer;

    /// <summary>Port of Start-AnimDriver. Every mode runs the same step function, so the
    /// presets cannot drift apart in behaviour; only how often the step runs differs.</summary>
    static void StartAnimDriver() {
      try {
        if (magTimer != null && magTimer.IsEnabled) magTimer.Stop();
        if (vsAttached) {
          try { System.Windows.Media.CompositionTarget.Rendering -= OnRenderTick; } catch { }
          vsAttached = false;
        }
        var rate = cfg.AnimRate;
        if (string.IsNullOrEmpty(rate)) rate = "vsync";
        if (rate == "vsync") {
          System.Windows.Media.CompositionTarget.Rendering += OnRenderTick;
          vsAttached = true;
          Log.Write("anim driver: vsync");
          return;
        }
        int ms;
        switch (rate) {
          case "30": ms = 33; break;
          case "60": ms = 17; break;
          case "120": ms = 8; break;
          case "unlimited": ms = 1; break;
          default: ms = Math.Max(8, cfg.MagTickMs); break;
        }
        // Default DispatcherTimer priority is Background, which is starved by the render
        // loop: a 17ms timer only fired ~31 times/s. Render priority keeps it in step.
        magTimer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Render);
        magTimer.Interval = TimeSpan.FromMilliseconds(ms);
        magTimer.Tick += delegate { try { UpdateMagnify(); } catch { } };
        magTimer.Start();
        Log.Write("anim driver: " + rate + " (" + ms + "ms)");
      } catch (Exception ex) {
        Log.Write("anim driver failed: " + ex.Message);
      }
    }

    static bool vsAttached;
    static void UpdateMagnify() {
      try {
        int cx = 0, cy = 0;
        DockApi.CursorPos(ref cx, ref cy);
        var vertical = IsVerticalDock();
        var sc = dpiScale <= 0 ? 1.0 : dpiScale;

        // Gate on the visible thickness band: vertical for top/bottom, horizontal for
        // left/right. Derived from monitor + edge offset so the headroom does not retrigger.
        int bandStart, bandEnd;
        GetEdgeBand(out bandStart, out bandEnd);
        var alongBand = vertical ? cx : cy;
        var nearBand = !hidden && alongBand >= bandStart - 6 && alongBand <= bandEnd + 6;

        UpdateBgWidth();
        DrainRemoveQueue();

        // Idle fast-path: pointer away and nothing scaled means no per-frame work.
        if (!nearBand && !anyScaled) return;

        var pinnedPanel = win.FindName("Pinned") as Panel;
        var tasksPanel = win.FindName("Tasks") as Panel;
        var tiles = new List<FrameworkElement>();
        if (pinnedPanel != null) foreach (var c in pinnedPanel.Children) { var fe = c as FrameworkElement; if (fe != null) tiles.Add(fe); }
        var pinnedCount = tiles.Count;
        if (tasksPanel != null) foreach (var c in tasksPanel.Children) { var fe = c as FrameworkElement; if (fe != null) tiles.Add(fe); }
        if (tiles.Count == 0) return;

        var hasSep = pinnedCount > 0 && tiles.Count > pinnedCount;
        // Use laid-out lengths along the bar axis so width animations and vertical stacks
        // both keep the analytic centres aligned with the real tiles.
        var contentDip = 20.0;
        foreach (var t2 in tiles) contentDip += (vertical ? t2.ActualHeight : t2.ActualWidth) + 4;
        if (hasSep) contentDip += 21;
        var alongWinPx = vertical
          ? (winHpx > 0 ? winHpx : target.Height)
          : (winWpx > 0 ? winWpx : target.Width);
        var axisWindowOrigin = vertical ? dockY : dockX;
        var scrollOffsetDip = scroll != null ? (vertical ? scroll.VerticalOffset : scroll.HorizontalOffset) : 0.0;
        var axisStartPx = axisWindowOrigin + (alongWinPx - contentDip * sc) / 2.0 - scrollOffsetDip * sc;
        var cursorAlong = vertical ? cy : cx;
        var left = 12.0;      // bar end margin (10) + first tile margin (2)

        var targets = new double[tiles.Count];
        for (int iIdx = 0; iIdx < tiles.Count; iIdx++) {
          if (iIdx == pinnedCount && hasSep) left += 21;
          var tileLen = vertical ? tiles[iIdx].ActualHeight : tiles[iIdx].ActualWidth;
          var centrePx = axisStartPx + (left + tileLen / 2.0) * sc;
          var d = Math.Abs(cursorAlong - centrePx);
          var want = 1.0;
          if (nearBand && d < cfg.AnimHoverRange) {
            var k = 1.0 - (d / cfg.AnimHoverRange);
            want = 1.0 + (cfg.AnimHoverScale - 1.0) * Math.Pow(k, 1.4);
          }
          targets[iIdx] = want;
          left += tileLen + 4;
        }

        var scaledAny = false;
        for (int i = 0; i < tiles.Count; i++) {
          var tl = tiles[i];
          var want = targets[i];
          // While dragging, the tile owns its transform (lift + follow); touching it here
          // replaces that TransformGroup every frame and kills the effect.
          if (drag != null && drag.item == tl) continue;
          var grp = tl.RenderTransform as TransformGroup;
          var st = (grp != null && grp.Children.Count > 0 ? grp.Children[0] as ScaleTransform : null) as ScaleTransform
                   ?? tl.RenderTransform as ScaleTransform;
          if (st == null) {
            st = new ScaleTransform(1.0, 1.0);
            tl.RenderTransform = st;
            tl.RenderTransformOrigin = TileOrigin();
          }
          var curS = st.ScaleX;
          var ns = curS + (want - curS) * 0.30;
          if (Math.Abs(ns - 1.0) < 0.006) ns = 1.0;
          if (ns != curS) { st.ScaleX = ns; st.ScaleY = ns; }
          if (ns != 1.0) scaledAny = true;
        }
        anyScaled = scaledAny;

        // --- Window thickness is constant ------------------------------------
        // Only repair the window frame when its perpendicular thickness drifted from
        // the configured headroom value. Edge/layout changes go through SetBarFrame.
        var hw = new System.Windows.Interop.WindowInteropHelper(win).Handle;
        if (hw == IntPtr.Zero) return;
        if (barHpx <= 0) barHpx = WindowThicknessPx();
        var r0 = DockApi.RectOf(hw);
        var currentThickness = vertical ? (r0[2] - r0[0]) : (r0[3] - r0[1]);
        if (Math.Abs(barHpx - currentThickness) < 1) return;
        SetBarFrame(0);
      } catch (Exception ex) {
        Log.Write("magnify failed: " + ex.Message);
      }
    }
  }
}