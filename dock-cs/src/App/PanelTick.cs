using System;
using System.IO;
using System.Windows;
using VioletDock.App;

// The script's ticker only checks the stop flag; closing the preview panel belongs to
// Update-Hover. Keeping a second dismissal rule here fought the hover poller: it had no
// notion of "pointer still on the bar" and closed the panel 260ms after it opened.
namespace VioletDock {
  public static partial class Program {
    static void PanelTick() {
      try {
        var flag = Path.Combine(AppContext.BaseDirectory, "stop.flag");
        if (File.Exists(flag)) {
          Log.Write("stop flag detected, closing");
          try { File.Delete(flag); } catch { }
          ExitDock();
        }
      } catch (Exception ex) {
        Log.Write("tick failed: " + ex.Message);
      }
    }
  }
}