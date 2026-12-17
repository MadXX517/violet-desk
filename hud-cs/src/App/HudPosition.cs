using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace VioletHud {
  /// <summary>Persisted HUD placement and background settings.</summary>
  public class HudPositionSettings {
    public const double MinWavePeriodSeconds = 60;
    public const double MaxWavePeriodSeconds = 1800;
    public const double DefaultWavePeriodSeconds = 600;
    public const int MinBackgroundFps = 1;
    public const int MaxBackgroundFps = 30;
    public const int DefaultBackgroundFps = 1;

    public int MonitorIndex { get; set; } = -1; // Read old position files.
    public string MonitorId { get; set; }
    public string Anchor { get; set; } = "top";  // top / bottom / left / right
    public double MarginDip { get; set; } = 0;   // distance from the selected screen edge
    public double ScalePercent { get; set; } = 100; // HUD window size relative to the full display

    // Background motion. The old build ran continuously at display refresh;
    // these controls let the settings window choose a low-frequency animated
    // background or freeze it completely.
    public string BackgroundEffect { get; set; } = HudBackgroundFactory.Waves;
    public bool BackgroundStatic { get; set; } = false;
    public double WavePeriodSeconds { get; set; } = DefaultWavePeriodSeconds; // upper wave loop period
    public int BackgroundFps { get; set; } = DefaultBackgroundFps;           // background update rate

    public HudPositionSettings Clone() => (HudPositionSettings)MemberwiseClone();

    public void Normalize() {
      Anchor = string.IsNullOrWhiteSpace(Anchor) ? "top" : Anchor.Trim().ToLowerInvariant();
      if (Anchor != "top" && Anchor != "bottom" && Anchor != "left" && Anchor != "right")
        Anchor = "top";
      if (double.IsNaN(ScalePercent) || double.IsInfinity(ScalePercent)) ScalePercent = 100;
      ScalePercent = Math.Max(25, Math.Min(100, ScalePercent));
      if (double.IsNaN(MarginDip) || double.IsInfinity(MarginDip)) MarginDip = 0;
      MarginDip = Math.Max(0, Math.Min(2000, MarginDip));
      BackgroundEffect = string.IsNullOrWhiteSpace(BackgroundEffect)
        ? HudBackgroundFactory.Waves : BackgroundEffect.Trim().ToLowerInvariant();
      if (BackgroundEffect != HudBackgroundFactory.Waves &&
          BackgroundEffect != HudBackgroundFactory.Solid &&
          BackgroundEffect != HudBackgroundFactory.None)
        BackgroundEffect = HudBackgroundFactory.Waves;
      if (double.IsNaN(WavePeriodSeconds) || double.IsInfinity(WavePeriodSeconds)) WavePeriodSeconds = DefaultWavePeriodSeconds;
      WavePeriodSeconds = Math.Max(MinWavePeriodSeconds, Math.Min(MaxWavePeriodSeconds, WavePeriodSeconds));
      BackgroundFps = Math.Max(MinBackgroundFps, Math.Min(MaxBackgroundFps, BackgroundFps));
    }

    static string FilePath => Path.Combine(
      Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VioletHud", "position.json");

    public static HudPositionSettings Load() {
      try {
        if (File.Exists(FilePath)) {
          string json = File.ReadAllText(FilePath);
          var s = JsonSerializer.Deserialize<HudPositionSettings>(json,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
          if (s != null) { s.Normalize(); return s; }
        }
      } catch (Exception ex) {
        Log.Write("position load failed: " + ex.Message);
      }
      return new HudPositionSettings();
    }

    public void Save() {
      try {
        Normalize();
        string dir = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this,
          new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, FilePath, true);
      } catch (Exception ex) {
        Log.Write("position save failed: " + ex.Message);
      }
    }
  }

  /// <summary>Pure geometry for positioning the HUD window inside a monitor.</summary>
  public static class HudPlacement {
    public static readonly string[] AnchorKeys = { "top", "bottom", "left", "right" };
    public static readonly string[] AnchorLabels = { "上边", "下边", "左边", "右边" };

    public static int SelectMonitor(List<MonRect> monitors, HudPositionSettings settings) {
      if (monitors.Count == 0) return -1;
      if (!string.IsNullOrEmpty(settings.MonitorId)) {
        int match = monitors.FindIndex(m => string.Equals(m.Id, settings.MonitorId, StringComparison.OrdinalIgnoreCase));
        if (match >= 0) return match;
        int primary = monitors.FindIndex(m => m.Primary);
        return primary >= 0 ? primary : 0;
      }
      if (settings.MonitorIndex >= 0 && settings.MonitorIndex < monitors.Count)
        return settings.MonitorIndex;
      int secondary = monitors.FindIndex(m => !m.Primary);
      return secondary >= 0 ? secondary : 0;
    }

    internal static bool SameMonitor(MonRect first, MonRect second) {
      return first != null && second != null &&
        string.Equals(first.Id, second.Id, StringComparison.OrdinalIgnoreCase) &&
        first.L == second.L && first.T == second.T && first.R == second.R && first.B == second.B &&
        first.Primary == second.Primary && first.Scale == second.Scale;
    }

    public static string LabelFor(string anchor) {
      for (int i = 0; i < AnchorKeys.Length; i++)
        if (AnchorKeys[i] == anchor) return AnchorLabels[i];
      return AnchorLabels[0];
    }

    static void SizeFor(MonRect monitor, double scalePercent, out int width, out int height) {
      double f = Math.Max(0.25, Math.Min(1.0, scalePercent / 100.0));
      width = Math.Max(1, (int)Math.Round(monitor.Width * f));
      height = Math.Max(1, (int)Math.Round(monitor.Height * f));
    }

    public static double MaxMarginDip(MonRect monitor, HudPositionSettings s) {
      s.Normalize();
      SizeFor(monitor, s.ScalePercent, out int w, out int h);
      double maxPx = (s.Anchor == "left" || s.Anchor == "right")
        ? monitor.Width - w : monitor.Height - h;
      if (monitor.Scale <= 0) return 0;
      return Math.Max(0, maxPx / monitor.Scale);
    }

    public static MonRect WindowRect(MonRect monitor, HudPositionSettings s, out double effectiveMarginDip) {
      s.Normalize();
      SizeFor(monitor, s.ScalePercent, out int w, out int h);
      bool horizontalAnchor = s.Anchor == "left" || s.Anchor == "right";
      double maxMarginPx = horizontalAnchor ? monitor.Width - w : monitor.Height - h;
      double marginPx = Math.Max(0, Math.Min(maxMarginPx, s.MarginDip * monitor.Scale));
      int x, y;
      switch (s.Anchor) {
        case "bottom":
          x = monitor.L + (monitor.Width - w) / 2;
          y = monitor.B - h - (int)Math.Round(marginPx);
          break;
        case "left":
          x = monitor.L + (int)Math.Round(marginPx);
          y = monitor.T + (monitor.Height - h) / 2;
          break;
        case "right":
          x = monitor.R - w - (int)Math.Round(marginPx);
          y = monitor.T + (monitor.Height - h) / 2;
          break;
        default: // top
          x = monitor.L + (monitor.Width - w) / 2;
          y = monitor.T + (int)Math.Round(marginPx);
          break;
      }
      effectiveMarginDip = monitor.Scale > 0 ? marginPx / monitor.Scale : 0;
      return new MonRect { L = x, T = y, R = x + w, B = y + h, Scale = monitor.Scale, Primary = monitor.Primary };
    }
  }
}
