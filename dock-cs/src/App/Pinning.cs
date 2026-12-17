using System;
using System.Collections.Generic;
using System.IO;
using VioletDock.App;

// Port of Save-Config and the pin/unpin actions.
namespace VioletDock {
  public static partial class Program {
    /// <summary>Serializes the whitelisted config values through System.Text.Json so
    /// quotes, backslashes and culture-specific decimals can never corrupt the file.</summary>
    static bool SaveConfig() {
      try {
        if (!pinnedInit) {
          pinnedInit = true;
          pinnedOrder.Clear();
          pinnedOrder.AddRange(cfg.Pinned);
        }
        var output = new Dictionary<string, object>();
        foreach (var key in Config.Keys) {
          output[key] = string.Equals(key, "pinned", StringComparison.OrdinalIgnoreCase)
            ? new List<string>(pinnedOrder)
            : cfg.Values[key];
        }
        Config.WriteJson(configPath, output);
        Log.Write("config saved");
        return true;
      } catch (Exception ex) {
        Log.Write("config save failed: " + ex.Message);
        return false;
      }
    }

    static bool IsPinned(string exePath) {
      if (string.IsNullOrEmpty(exePath)) return false;
      foreach (var p in pinnedOrder) {
        if (string.Equals(p, exePath, StringComparison.OrdinalIgnoreCase)) return true;
      }
      return false;
    }

    static void AddPinnedApp(string exePath) {
      if (string.IsNullOrEmpty(exePath) || IsPinned(exePath)) return;
      pinnedOrder.Add(exePath);
      SaveConfig();
      lastSig = null;          // force Update-Bar to rebuild both sections
      UpdateBar();
    }

    static void RemovePinned(string exePath) {
      if (string.IsNullOrEmpty(exePath)) return;
      for (int i = pinnedOrder.Count - 1; i >= 0; i--) {
        if (string.Equals(pinnedOrder[i], exePath, StringComparison.OrdinalIgnoreCase)) pinnedOrder.RemoveAt(i);
      }
      SaveConfig();
      lastSig = null;
      UpdateBar();
    }
  }
}