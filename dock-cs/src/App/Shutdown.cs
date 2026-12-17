using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using VioletDock.App;

namespace VioletDock {
  public static partial class Program {
    static bool exiting;

    static void DeletePidFile() {
      try { File.Delete(Path.Combine(AppContext.BaseDirectory, "dock.pid")); } catch { }
    }

    static void StopTimer(DispatcherTimer t) {
      if (t == null) return;
      try { t.Stop(); } catch { }
    }

    static void ExitDock() {
      if (exiting) return;
      exiting = true;
      Log.Write("exit requested");
      CleanShutdown();
      try { if (Application.Current != null) Application.Current.Shutdown(); } catch { }
      Environment.Exit(0);
    }

    /// <summary>Releases the instance mutex, starts a fresh copy of the executable and
    /// exits this one. The old implementation labelled this "Reload dock" but only
    /// exited, so the dock disappeared unless an external watchdog restarted it.</summary>
    static void RestartDock() {
      if (exiting) return;
      exiting = true;
      Log.Write("restart requested");
      CleanShutdown();
      try {
        if (instanceMutex != null && ownsMutex) {
          instanceMutex.ReleaseMutex();
          ownsMutex = false;
        }
      } catch (Exception ex) {
        Log.Write("mutex release failed: " + ex.Message);
      }
      try {
        var exe = Environment.ProcessPath;
        var psi = new ProcessStartInfo(exe);
        psi.WorkingDirectory = AppContext.BaseDirectory;
        psi.UseShellExecute = false;
        Process.Start(psi);
        Log.Write("restarted: " + exe);
      } catch (Exception ex) {
        Log.Write("restart failed: " + ex.Message);
        try { MessageBox.Show("重启 Dock 失败: " + ex.Message, "Violet Dock", MessageBoxButton.OK, MessageBoxImage.Error); } catch { }
      }
      Environment.Exit(0);
    }

    static void CleanShutdown() {
      try { RemoveTrayIcon(); } catch { }
      StopTimer(mainTick);
      StopTimer(openTimer);
      StopTimer(prefetchTimer);
      StopTimer(hoverTimer);
      StopTimer(fadeTimer);
      StopTimer(shrinkTimer);
      StopTimer(magTimer);
      StopTimer(fsTimer);
      StopTimer(scrollTimer);
      StopTimer(slideTimer);
      StopTimer(settleTimer);
      StopTimer(trayRetryTimer);
      try {
        foreach (var kv in popupHideTimers) { try { kv.Value.Stop(); } catch { } }
        popupHideTimers.Clear();
      } catch { }
      try { System.Windows.Media.CompositionTarget.Rendering -= OnRenderTick; } catch { }
      try { if (thumbHost != null) { thumbHost.Content = null; thumbHost.Close(); thumbHost = null; } } catch { }
      try { if (panel != null) { panel.Content = null; panel.Close(); panel = null; } } catch { }
      try { if (menu != null) { menu.Content = null; menu.Close(); menu = null; } } catch { }
      try { if (settingsWin != null) { settingsWin.Close(); settingsWin = null; } } catch { }
      DeletePidFile();
    }

    static void OnRenderTick(object sender, EventArgs e) { UpdateMagnify(); }
  }
}
