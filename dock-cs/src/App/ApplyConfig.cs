using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using VioletDock.App;

namespace VioletDock {
  /// <summary>Single path for applying a changed configuration to the live UI.
  /// Settings call this after committing a draft; startup uses the same layout helpers.</summary>
  public static partial class Program {
    internal static void ApplyConfigChanges() {
      try {
        // Stop an in-flight drag/settle: its captured tile may be replaced below.
        if (settleTimer != null) { try { settleTimer.Stop(); } catch { } }
        drag = null;
        dragSettle = null;
        if (openTimer != null) { try { openTimer.Stop(); } catch { } }
        if (prefetchTimer != null) { try { prefetchTimer.Stop(); } catch { } }
        if (fadeTimer != null) { try { fadeTimer.Stop(); } catch { } }
        if (shrinkTimer != null) { try { shrinkTimer.Stop(); } catch { } }

        HidePanel();
        HideMenu();

        var oldTarget = target;
        var resolved = ResolveTargetMonitor();
        if (resolved != null) target = resolved;
        var monitorChanged = !SameMonitor(oldTarget, target);

        if (monitorChanged) {
          // Move the real window onto the new monitor first so Windows/WPF switch DPI.
          // The actual layout is finished on the dispatcher after the DPI transition.
          MoveWindowRoughToTarget();
          win.Dispatcher.BeginInvoke(new Action(delegate {
            try {
              ReadDpiScaleFromWindow();
              ApplyConfigLayoutAndTiles();
              win.Dispatcher.BeginInvoke(new Action(delegate {
                try {
                  ReadDpiScaleFromWindow();
                  ApplyDockLayout();
                  UpdateBgWidth();
                  SetBarFrame(0);
                  Log.Write("monitor switch applied");
                } catch (Exception ex) { Log.Write("monitor relayout failed: " + ex.Message); }
              }), DispatcherPriority.Background);
            } catch (Exception ex) { Log.Write("monitor apply failed: " + ex.Message); }
          }), DispatcherPriority.Background);
          return;
        }

        ApplyConfigLayoutAndTiles();
      } catch (Exception ex) {
        Log.Write("apply config failed: " + ex.Message);
      }
    }

    static void MoveWindowRoughToTarget() {
      try {
        var h = new System.Windows.Interop.WindowInteropHelper(win).Handle;
        if (h == IntPtr.Zero) return;
        int x, y, w, ht;
        GetDockWindowRect(WindowThicknessPx(), false, out x, out y, out w, out ht);
        DockApi.SetRect(h, x, y, w, ht);
      } catch (Exception ex) {
        Log.Write("rough monitor move failed: " + ex.Message);
      }
    }

    static void ApplyConfigLayoutAndTiles() {
      ApplyDockLayout();
      ApplyBarTheme();
      UpdateClock();

      // Rebuild both tile sections with the new sizes/colours and orientation.
      var pinnedPanel = win.FindName("Pinned") as Panel;
      var tasksPanel = win.FindName("Tasks") as Panel;
      if (pinnedPanel != null) pinnedPanel.Children.Clear();
      if (tasksPanel != null) tasksPanel.Children.Clear();
      pinnedTileMap.Clear();
      taskTileMap.Clear();
      rmQueue.Clear();
      anyScaled = false;
      lastSig = null;
      barHpx = 0;

      win.UpdateLayout();
      UpdateBar();
      UpdateBgWidth();
      SetBarFrame(0);
      StartAnimDriver();
      Log.Write("config applied");
    }
  }
}
