using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using VioletDock.App;

namespace VioletDock {
  /// <summary>Runtime theme helpers. cfg.Accent / cfg.Tint are the single source of
  /// truth for the bar, tiles, popup borders and custom scrollbars.</summary>
  public static partial class Program {
    static readonly Color DefaultAccent = Color.FromRgb(0xA0, 0x6B, 0xFF);
    static readonly Color DefaultTint = Color.FromArgb(0xCC, 0x1A, 0x12, 0x30);

    internal static Color ParseColor(string raw, Color fallback) {
      try {
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        var s = raw.Trim();
        if (s[0] != '#') s = "#" + s;
        return (Color)ColorConverter.ConvertFromString(s);
      } catch {
        return fallback;
      }
    }

    internal static Color AccentColor(byte alpha) {
      var c = cfg != null ? ParseColor(cfg.Accent, DefaultAccent) : DefaultAccent;
      return Color.FromArgb(alpha, c.R, c.G, c.B);
    }

    internal static SolidColorBrush AccentBrush(byte alpha) {
      var b = new SolidColorBrush(AccentColor(alpha));
      b.Freeze();
      return b;
    }

    internal static Color GlassColor(byte alpha) {
      var c = cfg != null ? ParseColor(cfg.Tint, DefaultTint) : DefaultTint;
      return Color.FromArgb(alpha, c.R, c.G, c.B);
    }

    internal static SolidColorBrush GlassBrush(byte alpha) {
      var b = new SolidColorBrush(GlassColor(alpha));
      b.Freeze();
      return b;
    }

    internal static Color Darken(Color c, double factor, byte alpha) {
      return Color.FromArgb(alpha,
        (byte)Math.Max(0, Math.Min(255, Math.Round(c.R * factor))),
        (byte)Math.Max(0, Math.Min(255, Math.Round(c.G * factor))),
        (byte)Math.Max(0, Math.Min(255, Math.Round(c.B * factor))));
    }

    internal static string ColorHex(Color c, bool includeAlpha) {
      if (includeAlpha || c.A != 255) {
        return "#" + c.A.ToString("X2") + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
      }
      return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
    }

    static LinearGradientBrush BarBackgroundBrush() {
      var c = cfg != null ? ParseColor(cfg.Tint, DefaultTint) : DefaultTint;
      var top = Color.FromArgb(c.A, c.R, c.G, c.B);
      var bottom = Darken(c, 0.52, c.A);
      var b = new LinearGradientBrush(top, bottom, 90);
      b.Freeze();
      return b;
    }

    /// <summary>Applies accent/tint to the main bar surface. Called at startup and after
    /// the settings window saves.</summary>
    internal static void ApplyBarTheme() {
      try {
        if (win == null) return;
        var bg = win.FindName("Bg") as Border;
        if (bg != null) {
          bg.BorderBrush = AccentBrush(0x4C);
          bg.Background = BarBackgroundBrush();
        }
        var sep = win.FindName("PinnedSep") as FrameworkElement;
        if (sep is System.Windows.Shapes.Rectangle) {
          ((System.Windows.Shapes.Rectangle)sep).Fill = AccentBrush(0x33);
        }
        var clock = win.FindName("ClockHost") as FrameworkElement;
        if (clock != null) clock.Visibility = cfg.ShowClock ? Visibility.Visible : Visibility.Collapsed;
      } catch (Exception ex) {
        Log.Write("apply theme failed: " + ex.Message);
      }
    }
  }
}
