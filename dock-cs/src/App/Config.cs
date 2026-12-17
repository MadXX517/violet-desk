using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows.Media;

namespace VioletDock.App {
  /// <summary>
  /// Configuration store. Only keys that exist in the defaults table are accepted;
  /// unknown keys are ignored. Invalid values fall back to the default for that key,
  /// and Derive clamps every numeric value to a safe range.
  /// </summary>
  public sealed class Config {
    public readonly Dictionary<string, object> Values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

    // Derived values, read by the UI. Derive() keeps them in sync with Values.
    public int Height;
    public int InsetX;
    public int EdgeOffset;
    public string Monitor;
    public string Edge;
    public int IconSize;
    public int TileSize;
    public bool ShowClock;
    public string ClockFormat;
    public string Accent;
    public string Tint;
    public int HoverDelayMs;
    public int HideGraceMs;
    public int MenuGraceMs;
    public int ThumbWidth;
    public int ThumbHeight;
    public int ThumbCacheMs;
    public int AttentionSec;
    public bool HideOnFullscreen;
    public bool HideOnMaximized;
    public int AnimWidthMs;
    public int AnimSlideMs;
    public int AnimScrollMs;
    public int AnimFadeMs;
    public double AnimHoverScale;
    public double AnimHoverRange;
    public double AnimMinOpacity;
    public int AnimPulseMs;
    public int AnimBadgeMs;
    public int MagTickMs;
    public string AnimRate;
    public double AnimScale;
    public int TintRgb;
    public int BadgeH;

    static readonly Lazy<List<string>> _keys = new Lazy<List<string>>(delegate {
      return new List<string>(CreateDefaults().Keys);
    });

    /// <summary>Canonical config key order, used for serialization and the settings UI.</summary>
    public static IReadOnlyList<string> Keys { get { return _keys.Value; } }

    /// <summary>Fresh defaults table (including a new pinned list).</summary>
    public static Dictionary<string, object> CreateDefaults() {
      var d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
      d["height"] = 72;
      d["insetX"] = 14;
      d["monitor"] = "auto";
      d["edge"] = "bottom";
      d["edgeOffset"] = 10;
      d["iconSize"] = 32;
      d["tileSize"] = 56;
      d["showClock"] = false;
      d["clockFormat"] = "HH:mm";
      d["accent"] = "#A06BFF";
      d["tint"] = "#CC1A1230";
      d["hoverDelayMs"] = 300;
      d["hideGraceMs"] = 260;
      d["menuGraceMs"] = 600;
      d["thumbWidth"] = 240;
      d["thumbHeight"] = 135;
      d["thumbCacheMs"] = 2500;
      d["attentionSec"] = 12;
      d["hideOnFullscreen"] = true;
      d["hideOnMaximized"] = true;
      d["animWidthMs"] = 180;
      d["animSlideMs"] = 200;
      d["animScrollMs"] = 150;
      d["animFadeMs"] = 160;
      d["animHoverScale"] = 1.30;
      d["animHoverRange"] = 120.0;
      d["animMinOpacity"] = 0.62;
      d["animPulseMs"] = 1600;
      d["animBadgeMs"] = 180;
      d["magTickMs"] = 16;
      d["animRate"] = "vsync";
      d["animScale"] = 1.0;
      d["pinned"] = new List<string> {
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
        @"C:\Program Files\Google\Chrome\Application\chrome.exe",
        @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Microsoft VS Code\Code.exe"),
        @"C:\Program Files\Microsoft VS Code\Code.exe"
      };
      return d;
    }

    public Config Clone() {
      var c = new Config();
      // Start from defaults so the whitelist is populated, then overlay this instance.
      var defaults = CreateDefaults();
      foreach (var kv in defaults) c.Values[kv.Key] = CloneValue(kv.Value);
      c.CopyValuesFrom(this, true);
      c.Derive();
      return c;
    }

    public void CopyValuesFrom(Config other, bool includePinned) {
      foreach (var kv in other.Values) {
        if (!Values.ContainsKey(kv.Key)) continue;
        if (!includePinned && string.Equals(kv.Key, "pinned", StringComparison.OrdinalIgnoreCase)) continue;
        Values[kv.Key] = CloneValue(kv.Value);
      }
    }

    public static Config Load(string configPath) {
      var defaults = CreateDefaults();
      var cfg = new Config();
      foreach (var kv in defaults) cfg.Values[kv.Key] = CloneValue(kv.Value);

      if (File.Exists(configPath)) {
        try {
          var raw = File.ReadAllText(configPath, Encoding.UTF8).TrimStart('\uFEFF');
          using (var doc = JsonDocument.Parse(raw)) {
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object) {
              bool hasEdgeOffset = false;
              int? legacyOffset = null;
              foreach (var p in root.EnumerateObject()) {
                // Older configs stored the edge gap as insetBottom. Keep that value as
                // the new edgeOffset when edgeOffset itself is absent.
                if (string.Equals(p.Name, "insetBottom", StringComparison.OrdinalIgnoreCase)) {
                  int legacy;
                  if (p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetInt32(out legacy)) legacyOffset = legacy;
                  continue;
                }
                if (!defaults.ContainsKey(p.Name)) {
                  Log.Write("config key ignored: " + p.Name);
                  continue;
                }
                if (string.Equals(p.Name, "edgeOffset", StringComparison.OrdinalIgnoreCase)) hasEdgeOffset = true;
                object parsed;
                if (TryFromJson(p.Value, defaults[p.Name], out parsed)) {
                  cfg.Values[p.Name] = parsed;
                } else {
                  Log.Write("config value invalid, using default: " + p.Name);
                }
              }
              if (!hasEdgeOffset && legacyOffset.HasValue) {
                cfg.Values["edgeOffset"] = legacyOffset.Value;
                Log.Write("config migrated insetBottom -> edgeOffset");
              }
            } else {
              Log.Write("config root is not an object, using defaults");
            }
          }
          Log.Write("config loaded from " + configPath);
        } catch (Exception ex) {
          Log.Write("config parse failed, using defaults: " + ex.Message);
        }
      } else {
        try {
          WriteJson(configPath, cfg.Values);
          Log.Write("config seeded at " + configPath);
        } catch (Exception ex) {
          Log.Write("config seed failed: " + ex.Message);
        }
      }

      try {
        cfg.Derive();
      } catch (Exception ex) {
        Log.Write("config derive failed, falling back to defaults: " + ex.Message);
        foreach (var kv in defaults) cfg.Values[kv.Key] = CloneValue(kv.Value);
        cfg.Derive();
      }
      return cfg;
    }

    public static void WriteJson(string path, Dictionary<string, object> values) {
      var json = JsonSerializer.Serialize(values, new JsonSerializerOptions { WriteIndented = true });
      var dir = Path.GetDirectoryName(path);
      if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
      var tmp = path + ".tmp";
      File.WriteAllText(tmp, json + Environment.NewLine, new UTF8Encoding(false));
      // File.Move(overwrite) is atomic enough for a single config file on Windows.
      File.Move(tmp, path, true);
    }

    public void Derive() {
      Height = ClampInt("height", 48, 240);
      InsetX = ClampInt("insetX", 0, 200);
      EdgeOffset = ClampInt("edgeOffset", 0, 120);
      Monitor = S("monitor").Trim();
      if (string.IsNullOrEmpty(Monitor)) Monitor = "auto";
      Values["monitor"] = Monitor;
      Edge = S("edge").Trim().ToLowerInvariant();
      if (Edge != "top" && Edge != "bottom" && Edge != "left" && Edge != "right") Edge = "bottom";
      Values["edge"] = Edge;
      IconSize = ClampInt("iconSize", 16, 128);
      TileSize = ClampInt("tileSize", 32, 160);
      if (IconSize > TileSize - 8) {
        IconSize = Math.Max(16, TileSize - 8);
        Values["iconSize"] = IconSize;
      }
      ShowClock = B("showClock");
      ClockFormat = S("clockFormat");
      if (string.IsNullOrWhiteSpace(ClockFormat)) {
        ClockFormat = "HH:mm";
        Values["clockFormat"] = ClockFormat;
      }
      Accent = NormalizeColor(S("accent"), "#A06BFF");
      Tint = NormalizeColor(S("tint"), "#CC1A1230");
      Values["accent"] = Accent;
      Values["tint"] = Tint;

      HoverDelayMs = ClampInt("hoverDelayMs", 0, 5000);
      HideGraceMs = ClampInt("hideGraceMs", 0, 5000);
      MenuGraceMs = ClampInt("menuGraceMs", 0, 5000);
      ThumbWidth = ClampInt("thumbWidth", 96, 640);
      ThumbHeight = ClampInt("thumbHeight", 54, 360);
      ThumbCacheMs = ClampInt("thumbCacheMs", 0, 60000);
      AttentionSec = ClampInt("attentionSec", 0, 3600);
      HideOnFullscreen = B("hideOnFullscreen");
      HideOnMaximized = B("hideOnMaximized");

      AnimWidthMs = ClampInt("animWidthMs", 0, 3000);
      AnimSlideMs = ClampInt("animSlideMs", 0, 3000);
      AnimScrollMs = ClampInt("animScrollMs", 0, 3000);
      AnimFadeMs = ClampInt("animFadeMs", 0, 3000);
      AnimHoverScale = ClampDouble("animHoverScale", 1.0, 2.5);
      AnimHoverRange = ClampDouble("animHoverRange", 0, 1000);
      AnimMinOpacity = ClampDouble("animMinOpacity", 0.1, 1.0);
      AnimPulseMs = ClampInt("animPulseMs", 100, 10000);
      AnimBadgeMs = ClampInt("animBadgeMs", 0, 3000);
      MagTickMs = ClampInt("magTickMs", 1, 100);

      AnimRate = S("animRate");
      if (AnimRate != "vsync" && AnimRate != "30" && AnimRate != "60" && AnimRate != "120" && AnimRate != "unlimited") {
        AnimRate = "vsync";
        Values["animRate"] = AnimRate;
      }

      AnimScale = D("animScale");
      if (double.IsNaN(AnimScale) || double.IsInfinity(AnimScale) || AnimScale <= 0) AnimScale = 1.0;
      if (AnimScale < 0.1) AnimScale = 0.1;
      if (AnimScale > 5.0) AnimScale = 5.0;
      Values["animScale"] = AnimScale;

      try {
        var t = Tint.TrimStart('#');
        TintRgb = Convert.ToInt32(t, 16);
      } catch { TintRgb = 0; }

      BadgeH = Math.Max(16, (int)Math.Round(IconSize * 0.38));
    }

    public List<string> Pinned { get { return Values["pinned"] as List<string> ?? new List<string>(); } }

    static object CloneValue(object v) {
      var list = v as List<string>;
      return list != null ? new List<string>(list) : v;
    }

    static bool TryFromJson(JsonElement e, object fallback, out object value) {
      value = null;
      if (fallback is int) {
        int i;
        if (e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out i)) { value = i; return true; }
        if (e.ValueKind == JsonValueKind.String && int.TryParse(e.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out i)) {
          value = i; return true;
        }
        return false;
      }
      if (fallback is double) {
        double d;
        if (e.ValueKind == JsonValueKind.Number && e.TryGetDouble(out d) && !double.IsNaN(d) && !double.IsInfinity(d)) {
          value = d; return true;
        }
        if (e.ValueKind == JsonValueKind.String &&
            double.TryParse(e.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out d) &&
            !double.IsNaN(d) && !double.IsInfinity(d)) {
          value = d; return true;
        }
        return false;
      }
      if (fallback is bool) {
        bool b;
        if (e.ValueKind == JsonValueKind.True || e.ValueKind == JsonValueKind.False) { value = e.GetBoolean(); return true; }
        if (e.ValueKind == JsonValueKind.String && bool.TryParse(e.GetString(), out b)) { value = b; return true; }
        return false;
      }
      if (fallback is string) {
        if (e.ValueKind != JsonValueKind.String) return false;
        value = e.GetString();
        return true;
      }
      var fallbackList = fallback as List<string>;
      if (fallbackList != null) {
        if (e.ValueKind != JsonValueKind.Array) return false;
        var list = new List<string>();
        foreach (var it in e.EnumerateArray()) {
          if (it.ValueKind != JsonValueKind.String) return false;
          list.Add(it.GetString());
        }
        value = list;
        return true;
      }
      return false;
    }

    static string NormalizeColor(string raw, string fallback) {
      try {
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        var s = raw.Trim();
        if (s[0] != '#') s = "#" + s;
        var c = (Color)ColorConverter.ConvertFromString(s);
        if (c.A == 255) return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
        return "#" + c.A.ToString("X2") + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
      } catch {
        return fallback;
      }
    }

    int ClampInt(string k, int min, int max) {
      int v;
      var o = Values[k];
      try { v = o == null ? min : Convert.ToInt32(o, CultureInfo.InvariantCulture); }
      catch { v = min; }
      if (v < min) v = min;
      if (v > max) v = max;
      Values[k] = v;
      return v;
    }

    double ClampDouble(string k, double min, double max) {
      double v;
      var o = Values[k];
      try { v = o == null ? min : Convert.ToDouble(o, CultureInfo.InvariantCulture); }
      catch { v = min; }
      if (double.IsNaN(v) || double.IsInfinity(v)) v = min;
      if (v < min) v = min;
      if (v > max) v = max;
      Values[k] = v;
      return v;
    }

    double D(string k) {
      try { return Convert.ToDouble(Values[k], CultureInfo.InvariantCulture); }
      catch { return 0; }
    }
    bool B(string k) { var o = Values[k]; return o is bool && (bool)o; }
    string S(string k) { var o = Values[k]; return o as string ?? ""; }
  }
}
