using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace VioletHud {
  /// <summary>
  /// Single-line text element with CSS-like letter-spacing (Tracking in em) and
  /// optional explicit CSS line-box height. TextBlock's layout/render members
  /// are sealed, so this is a small standalone FrameworkElement.
  /// </summary>
  public sealed class TrackedText : FrameworkElement {
    string _text = "";
    double _tracking;
    double _lineBoxHeight = double.NaN;
    double _fontSize = 12;
    FontFamily _fontFamily = new FontFamily("Segoe UI");
    FontWeight _fontWeight = FontWeights.Normal;
    FontStyle _fontStyle = FontStyles.Normal;
    FontStretch _fontStretch = FontStretches.Normal;
    Brush _foreground = Brushes.Black;
    bool _tabularDigits = true;

    static readonly Dictionary<string, double> _tabularWidths = new Dictionary<string, double>();

    /// <summary>Use fixed-width digits (the web sets font-variant-numeric: tabular-nums globally).</summary>
    public bool TabularDigits {
      get => _tabularDigits;
      set { if (_tabularDigits == value) return; _tabularDigits = value; InvalidateMeasure(); InvalidateVisual(); }
    }

    public string Text {
      get => _text;
      set {
        if (_text == value) return;
        _text = value ?? "";
        InvalidateMeasure(); InvalidateVisual();
      }
    }
    /// <summary>CSS em letter-spacing. 0.3 = 0.3em between (and after) characters.</summary>
    public double Tracking {
      get => _tracking;
      set { if (_tracking.Equals(value)) return; _tracking = value; InvalidateMeasure(); InvalidateVisual(); }
    }
    /// <summary>Explicit CSS line box height; NaN/0 means the font's natural height.</summary>
    public double LineBoxHeight {
      get => _lineBoxHeight;
      set { if (_lineBoxHeight.Equals(value)) return; _lineBoxHeight = value; InvalidateMeasure(); InvalidateVisual(); }
    }
    public double FontSize {
      get => _fontSize;
      set { if (_fontSize.Equals(value)) return; _fontSize = value; InvalidateMeasure(); InvalidateVisual(); }
    }
    public FontFamily FontFamily {
      get => _fontFamily;
      set { if (Equals(_fontFamily, value)) return; _fontFamily = value; InvalidateMeasure(); InvalidateVisual(); }
    }
    public FontWeight FontWeight {
      get => _fontWeight;
      set { if (_fontWeight == value) return; _fontWeight = value; InvalidateMeasure(); InvalidateVisual(); }
    }
    public FontStyle FontStyle {
      get => _fontStyle;
      set { if (_fontStyle == value) return; _fontStyle = value; InvalidateMeasure(); InvalidateVisual(); }
    }
    public FontStretch FontStretch {
      get => _fontStretch;
      set { if (_fontStretch == value) return; _fontStretch = value; InvalidateMeasure(); InvalidateVisual(); }
    }
    public Brush Foreground {
      get => _foreground;
      set { if (ReferenceEquals(_foreground, value)) return; _foreground = value ?? Brushes.Black; InvalidateVisual(); }
    }

    struct Glyph {
      public FormattedText Text;
      public double Advance;
      public double DrawOffset;
    }

    double TabularDigitWidth() {
      string key = _fontFamily.Source + "|" + _fontSize.ToString("R", CultureInfo.InvariantCulture) + "|" +
        _fontWeight.ToOpenTypeWeight();
      lock (_tabularWidths) {
        if (_tabularWidths.TryGetValue(key, out double cached)) return cached;
      }
      // Ask WPF's own OpenType tnum layout for 10 tabular zeros, then use the
      // resulting per-digit advance for every ASCII digit. This matches Chrome
      // (measured clock widths agree after applying the CSS letter-spacing).
      var probe = new TextBlock {
        FontFamily = _fontFamily, FontSize = _fontSize, FontWeight = _fontWeight,
        FontStyle = _fontStyle, FontStretch = _fontStretch, Text = "0000000000",
      };
      Typography.SetNumeralAlignment(probe, FontNumeralAlignment.Tabular);
      probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
      double width = probe.DesiredSize.Width / 10.0;
      lock (_tabularWidths) { _tabularWidths[key] = width; }
      return width;
    }

    List<Glyph> BuildGlyphs(out double ascent, out double descent) {
      var list = new List<Glyph>();
      ascent = 0;
      descent = 0;
      if (string.IsNullOrEmpty(_text)) return list;

      double pixelsPerDip = 1.0;
      try {
        var dpi = VisualTreeHelper.GetDpi(this);
        if (dpi.PixelsPerDip > 0) pixelsPerDip = dpi.PixelsPerDip;
      } catch { }

      var typeface = new Typeface(_fontFamily, _fontStyle, _fontWeight, _fontStretch);
      double spacing = _tracking * _fontSize;
      double tabDigit = _tabularDigits && _text.IndexOfAny("0123456789".ToCharArray()) >= 0
        ? TabularDigitWidth() : 0;
      var e = StringInfo.GetTextElementEnumerator(_text);
      while (e.MoveNext()) {
        string s = e.GetTextElement();
        if (string.IsNullOrEmpty(s)) continue;
        var ft = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
          typeface, _fontSize, _foreground, pixelsPerDip);
        ascent = Math.Max(ascent, ft.Baseline);
        descent = Math.Max(descent, ft.Height - ft.Baseline);
        double own = ft.WidthIncludingTrailingWhitespace;
        bool digit = s.Length == 1 && s[0] >= '0' && s[0] <= '9';
        double slot = digit ? tabDigit : own;
        list.Add(new Glyph {
          Text = ft,
          Advance = slot + spacing,
          DrawOffset = digit ? (slot - own) / 2.0 : 0,
        });
      }
      return list;
    }

    Size BuildSize(out List<Glyph> glyphs, out double ascent, out double descent) {
      glyphs = BuildGlyphs(out ascent, out descent);
      if (glyphs.Count == 0) return new Size(0, 0);
      double width = 0;
      foreach (var g in glyphs) width += g.Advance;
      double natural = ascent + descent;
      double lineHeight = double.IsNaN(_lineBoxHeight) || _lineBoxHeight <= 0
        ? natural : _lineBoxHeight;
      return new Size(Math.Max(0, width), Math.Max(lineHeight, 0));
    }

    /// <summary>Baseline offset from the top edge after the chosen line box.</summary>
    public double BaselineFromTop() {
      BuildSize(out _, out double ascent, out double descent);
      double natural = ascent + descent;
      double lineHeight = double.IsNaN(_lineBoxHeight) || _lineBoxHeight <= 0
        ? natural : _lineBoxHeight;
      return (lineHeight - natural) / 2.0 + ascent;
    }

    protected override Size MeasureOverride(Size constraint) {
      return BuildSize(out _, out _, out _);
    }

    protected override void OnRender(DrawingContext dc) {
      var size = BuildSize(out var glyphs, out double ascent, out double descent);
      if (glyphs.Count == 0) return;
      double natural = ascent + descent;
      double lineHeight = size.Height;
      double baseline = (lineHeight - natural) / 2.0 + ascent;
      double x = 0;
      foreach (var g in glyphs) {
        dc.DrawText(g.Text, new Point(x + g.DrawOffset, baseline - g.Text.Baseline));
        x += g.Advance;
      }
    }
  }
}
