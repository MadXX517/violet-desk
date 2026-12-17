using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using VioletDock.App;

// Port of Move-WindowToThisDisplay.
namespace VioletDock {
  public static partial class Program {
    /// <summary>Keeps the dock snapped to the configured edge after a size change.
    /// Horizontal edges centre along width; vertical edges centre along height.</summary>
    static void CenterDock() {
      try {
        var h = new System.Windows.Interop.WindowInteropHelper(win).Handle;
        if (h == IntPtr.Zero) return;
        var w = DockApi.WidthOf(h);
        var ht = DockApi.HeightOf(h);
        if (w <= 32 || ht <= 8) return;
        var off = EdgeOffsetPx();
        int x, y;
        if (IsVerticalDock()) {
          x = cfg.Edge == "left" ? target.L + off : target.R - w - off;
          if (hidden) x = cfg.Edge == "left" ? target.L - w - 20 : target.R + 20;
          y = target.T + (target.Height - ht) / 2;
        } else {
          y = cfg.Edge == "top" ? target.T + off : target.B - ht - off;
          if (hidden) y = cfg.Edge == "top" ? target.T - ht - 20 : target.B + 20;
          x = target.L + (target.Width - w) / 2;
        }
        DockApi.Move(h, x, y);
        dockX = x;
        dockY = y;
        winWpx = w;
        winHpx = ht;
      } catch { }
    }
    static void MoveWindowToThisDisplay(IntPtr hwnd) {
      try {
        var h = hwnd;
        Log.Write("move request hwnd=" + h);
        if (h == IntPtr.Zero) { Log.Write("move skipped: zero hwnd"); return; }
        // A minimized window ignores the move visually, so restore it first as well.
        if (DockApi.Maximized(h) || DockApi.Minimized(h)) {
          DockApi.Restore(h);
          Thread.Sleep(180);
        }
        var r = DockApi.RectOf(h);
        var w = r[2] - r[0];
        var ht = r[3] - r[1];
        if (w <= 0 || ht <= 0) return;

        var availW = (int)target.Width - 80;
        var availH = (int)target.Height - 140;
        if (w > availW) { ht = (int)((long)ht * availW / w); w = availW; }
        if (ht > availH) { w = (int)((long)w * availH / ht); ht = availH; }

        var x = (int)(target.L + (target.Width - w) / 2.0);
        var y = (int)(target.T + 60);
        DockApi.SetRect(h, x, y, w, ht);
        Log.Write("moved hwnd=" + h + " to " + w + "x" + ht + " at " + x + "," + y);
      } catch (Exception ex) {
        Log.Write("move failed: " + ex.Message);
      }
    }
  }
}