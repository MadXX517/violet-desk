using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace VioletHud {
  /// <summary>
  /// Background renderer seam. The HUD foreground is built separately, so a
  /// different implementation can be dropped into the window without touching
  /// the HUD layout. IsOpaque lets the host choose the cheaper normal HWND path
  /// (transparent implementations switch to a per-pixel layered window).
  /// </summary>
  public interface IHudBackground : IDisposable {
    FrameworkElement Element { get; }
    bool IsOpaque { get; }
    Color FallbackColor { get; }
    void ApplySettings(HudPositionSettings settings);
  }

  public static class HudBackgroundFactory {
    public const string Waves = "waves";
    public const string Solid = "solid";
    public const string None = "none";

    public static IHudBackground Create(string effect, double width, double height,
        HudPositionSettings settings) {
      switch ((effect ?? "").Trim().ToLowerInvariant()) {
        case Solid: return new SolidHudBackground(width, height);
        case None: return new TransparentHudBackground(width, height);
        default: return new OsWavesHudBackground(width, height, settings);
      }
    }
  }

  /// <summary>The current Web-style OS Waves / scrim / breathing-glow background.</summary>
  public sealed class OsWavesHudBackground : IHudBackground {
    const double WaveLowerFactor = 680.0 / 600.0;
    const double GlowASeconds = 22;
    const double GlowBSeconds = 30;
    static readonly Color BaseColor = Color.FromRgb(0x43, 0x00, 0x76);

    readonly Canvas element;
    readonly double width, height;
    readonly List<(TranslateTransform Tr, double PeriodFactor)> waves = new();
    Ellipse glowA, glowB;
    readonly DispatcherTimer timer;
    HudPositionSettings settings;
    System.Diagnostics.Stopwatch clock;
    double phase;

    public FrameworkElement Element => element;
    public bool IsOpaque => true;
    public Color FallbackColor => BaseColor;

    public OsWavesHudBackground(double width, double height, HudPositionSettings settings) {
      this.width = width; this.height = height;
      this.settings = (settings ?? new HudPositionSettings()).Clone();
      this.settings.Normalize();
      element = new Canvas {
        Width = width, Height = height, IsHitTestVisible = false, ClipToBounds = true,
      };
      BuildLayers();
      timer = new DispatcherTimer();
      timer.Tick += OnTick;
      clock = System.Diagnostics.Stopwatch.StartNew();
      ApplySettings(this.settings);
    }

    void BuildLayers() {
      // waves-on: html --bg becomes brightness(.74) of rgb(91,0,160).
      element.Children.Add(new Rectangle {
        Width = width, Height = height, Fill = new SolidColorBrush(BaseColor),
        IsHitTestVisible = false,
      });

      // Stage radial washes.
      element.Children.Add(SoftEllipse(width * 0.50, -height * 0.10, 1250, 660,
        (0.0, Color.FromArgb(43, 120, 74, 255)), (0.62, Color.FromArgb(0, 120, 74, 255))));
      element.Children.Add(SoftEllipse(width * 0.06, height * 1.12, 950, 760,
        (0.0, Color.FromArgb(28, 90, 60, 200)), (0.60, Color.FromArgb(0, 90, 60, 200))));
      element.Children.Add(SoftEllipse(width * 0.94, height * 1.12, 950, 760,
        (0.0, Color.FromArgb(23, 160, 80, 220)), (0.60, Color.FromArgb(0, 160, 80, 220))));

      // OS Waves: two sine bands, upper drawn first, lower over it.
      AddWave(30, 15, 0.0, Color.FromRgb(70, 0, 114), 1.0);
      AddWave(56, 11, Math.PI * 0.62, Color.FromRgb(77, 0, 135), WaveLowerFactor);

      // .bgwaves::after top darkening.
      element.Children.Add(new Rectangle {
        Width = width, Height = height, IsHitTestVisible = false,
        Fill = new LinearGradientBrush(new GradientStopCollection {
          new GradientStop(Color.FromArgb(112, 6, 2, 14), 0.0),
          new GradientStop(Color.FromArgb(36, 6, 2, 14), 0.035),
          new GradientStop(Color.FromArgb(0, 6, 2, 14), 0.09),
          new GradientStop(Color.FromArgb(0, 6, 2, 14), 1.0),
        }, new Point(0, 0), new Point(0, 1)),
      });

      // .bgscrim: radial center scrim + vertical darkening.
      element.Children.Add(new Rectangle {
        Width = width, Height = height, IsHitTestVisible = false,
        Fill = new RadialGradientBrush {
          Center = new Point(0.5, 0.42), GradientOrigin = new Point(0.5, 0.42),
          RadiusX = 1.18, RadiusY = 0.86, MappingMode = BrushMappingMode.RelativeToBoundingBox,
          GradientStops = {
            new GradientStop(Color.FromArgb(20, 8, 6, 13), 0.0),
            new GradientStop(Color.FromArgb(128, 8, 6, 13), 0.72),
            new GradientStop(Color.FromArgb(189, 8, 6, 13), 1.0),
          },
        },
      });
      element.Children.Add(new Rectangle {
        Width = width, Height = height, IsHitTestVisible = false,
        Fill = new LinearGradientBrush(new GradientStopCollection {
          new GradientStop(Color.FromArgb(77, 8, 6, 13), 0.0),
          new GradientStop(Color.FromArgb(36, 8, 6, 13), 0.38),
          new GradientStop(Color.FromArgb(148, 8, 6, 13), 1.0),
        }, new Point(0, 0), new Point(0, 1)),
      });

      // .glow-a / .glow-b: initial opacity matches the old animation's t=0.
      double ga = 0.72 * width;
      var glowA = SoftEllipse(width * 0.5, -0.04 * height + ga / 2, ga / 2, ga / 2,
        (0.0, Color.FromArgb(51, 124, 92, 255)),
        (0.38, Color.FromArgb(23, 100, 70, 220)),
        (0.58, Color.FromArgb(8, 80, 50, 190)),
        (0.72, Color.FromArgb(0, 80, 50, 190)));
      glowA.Opacity = 0.34;
      this.glowA = glowA;
      element.Children.Add(glowA);

      double gb = 0.54 * width;
      var glowB = SoftEllipse(0.21 * width, 1.20 * height - gb / 2, gb / 2, gb / 2,
        (0.0, Color.FromArgb(36, 150, 90, 255)),
        (0.38, Color.FromArgb(15, 120, 70, 220)),
        (0.62, Color.FromArgb(0, 120, 70, 220)));
      glowB.Opacity = 0.24;
      this.glowB = glowB;
      element.Children.Add(glowB);
    }

    static Ellipse SoftEllipse(double cx, double cy, double rx, double ry,
        params (double offset, Color color)[] stops) {
      var brush = new RadialGradientBrush {
        Center = new Point(0.5, 0.5), GradientOrigin = new Point(0.5, 0.5),
        RadiusX = 0.5, RadiusY = 0.5,
        MappingMode = BrushMappingMode.RelativeToBoundingBox,
      };
      foreach (var (offset, color) in stops) brush.GradientStops.Add(new GradientStop(color, offset));
      var e = new Ellipse { Width = rx * 2, Height = ry * 2, Fill = brush, IsHitTestVisible = false };
      Canvas.SetLeft(e, cx - rx);
      Canvas.SetTop(e, cy - ry);
      return e;
    }

    static Geometry WaveGeometry(double width, double height, double topPercent,
        double ampPercent, double phase) {
      const int steps = 192;
      var seg = new PolyLineSegment();
      Point first = new Point(0, 0);
      for (int i = 0; i <= steps; i++) {
        double t = i / (double)steps;
        double x = t * width;
        double y = (topPercent + ampPercent * Math.Sin(t * Math.PI * 4 + phase)) / 100.0 * height;
        var pt = new Point(x, y);
        if (i == 0) first = pt; else seg.Points.Add(pt);
      }
      var fig = new PathFigure { StartPoint = first, IsClosed = true };
      fig.Segments.Add(seg);
      fig.Segments.Add(new LineSegment(new Point(width, height), true));
      fig.Segments.Add(new LineSegment(new Point(0, height), true));
      var geo = new PathGeometry();
      geo.Figures.Add(fig);
      geo.Freeze();
      return geo;
    }

    void AddWave(double top, double amp, double phaseOffset, Color fill, double periodFactor) {
      var path = new Path {
        Data = WaveGeometry(width * 2, height, top, amp, phaseOffset),
        Fill = new SolidColorBrush(fill),
        IsHitTestVisible = false,
        RenderTransform = new TranslateTransform(0, 0),
      };
      element.Children.Add(path);
      var tr = (TranslateTransform)path.RenderTransform;
      waves.Add((tr, periodFactor));
    }

    public void ApplySettings(HudPositionSettings next) {
      settings = (next ?? new HudPositionSettings()).Clone();
      settings.Normalize();
      if (settings.BackgroundStatic) {
        if (clock != null) {
          phase += clock.Elapsed.TotalSeconds;
          clock = null;
        }
        timer.Stop();
        return;
      }
      timer.Interval = TimeSpan.FromSeconds(1.0 / Math.Max(
        HudPositionSettings.MinBackgroundFps,
        Math.Min(HudPositionSettings.MaxBackgroundFps, settings.BackgroundFps)));
      if (clock == null) clock = System.Diagnostics.Stopwatch.StartNew();
      if (!timer.IsEnabled) timer.Start();
    }

    void OnTick(object sender, EventArgs e) {
      if (settings.BackgroundStatic) return;
      if (clock == null) clock = System.Diagnostics.Stopwatch.StartNew();
      phase += clock.Elapsed.TotalSeconds;
      clock.Restart();
      Render(phase);
    }

    void Render(double t) {
      double basePeriod = Math.Max(HudPositionSettings.MinWavePeriodSeconds,
        Math.Min(HudPositionSettings.MaxWavePeriodSeconds, settings.WavePeriodSeconds));
      for (int i = 0; i < waves.Count; i++) {
        var (tr, factor) = waves[i];
        double seconds = Math.Max(1, basePeriod * factor);
        double p = (t / seconds) % 1.0;
        if (p < 0) p += 1.0;
        tr.X = -width * p;
      }
      if (glowA != null)
        glowA.Opacity = 0.45 - 0.11 * Math.Cos(t * 2 * Math.PI / GlowASeconds);
      if (glowB != null)
        glowB.Opacity = 0.33 - 0.09 * Math.Cos(t * 2 * Math.PI / GlowBSeconds);
    }

    public void Dispose() {
      timer.Stop();
      timer.Tick -= OnTick;
      waves.Clear();
    }
  }

  public sealed class SolidHudBackground : IHudBackground {
    public FrameworkElement Element { get; }
    public bool IsOpaque => true;
    public Color FallbackColor => Color.FromRgb(0x43, 0x00, 0x76);

    public SolidHudBackground(double width, double height) {
      var canvas = new Canvas {
        Width = width, Height = height, IsHitTestVisible = false, ClipToBounds = true,
      };
      canvas.Children.Add(new Rectangle {
        Width = width, Height = height, Fill = new SolidColorBrush(FallbackColor),
        IsHitTestVisible = false,
      });
      Element = canvas;
    }

    public void ApplySettings(HudPositionSettings settings) { }
    public void Dispose() { }
  }

  public sealed class TransparentHudBackground : IHudBackground {
    public FrameworkElement Element { get; }
    public bool IsOpaque => false;
    public Color FallbackColor => Colors.Transparent;

    public TransparentHudBackground(double width, double height) {
      Element = new Canvas {
        Width = width, Height = height, IsHitTestVisible = false, ClipToBounds = true,
      };
    }

    public void ApplySettings(HudPositionSettings settings) { }
    public void Dispose() { }
  }
}
