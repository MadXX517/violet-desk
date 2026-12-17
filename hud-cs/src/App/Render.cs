using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;

namespace VioletHud {
  // Arc geometry helpers and text format helpers.
  public static class Render {
    // Arc starts at 150° (bottom-left), sweeps clockwise 240°.
    // WPF angles: 0° = right (+x), 90° = down (+y).
    public const double ARC_START = 150;
    public const double ARC_SWEEP = 240;
    public const double CX = 150, CY = 150;
    public const double R_OUTER = 125; // temperature ring
    public const double R_INNER = 102; // load thin ring

    static Point Polar(double cx, double cy, double r, double deg) {
      double rad = deg * Math.PI / 180;
      return new Point(cx + r * Math.Cos(rad), cy + r * Math.Sin(rad));
    }

    // Build a Path.Data for a partial arc (fraction 0..1 of ARC_SWEEP degrees).
    public static Geometry ArcGeometry(double cx, double cy, double r, double fraction) {
      double sweep = Math.Max(0, Math.Min(1, fraction)) * ARC_SWEEP;
      if (sweep < 0.5) return Geometry.Empty;
      if (sweep > 359.9) sweep = 359.9;

      var start = Polar(cx, cy, r, ARC_START);
      var end   = Polar(cx, cy, r, ARC_START + sweep);

      var seg = new ArcSegment {
        Point           = end,
        Size            = new Size(r, r),
        RotationAngle   = 0,
        IsLargeArc      = sweep > 180,
        SweepDirection  = SweepDirection.Clockwise,
        IsStroked       = true,
      };
      var fig = new PathFigure { StartPoint = start, IsClosed = false };
      fig.Segments.Add(seg);
      var pg = new PathGeometry();
      pg.Figures.Add(fig);
      return pg;
    }

    // Track (full 240° arc, used as the background ring).
    public static Geometry TrackGeometry(double cx, double cy, double r)
      => ArcGeometry(cx, cy, r, 1.0);

    // ── format helpers ──────────────────────────────────────────────────────

    static bool Bad(double? v) => v == null || !double.IsFinite(v.Value);

    public static string Temp(double? v)  => Bad(v) ? "—"  : ((int)Math.Round(v.Value)).ToString();
    public static string Pct(double? v)   => Bad(v) ? "—"  : ((int)Math.Round(v.Value)).ToString();
    public static string Mhz(double? v)   => Bad(v) ? "—"  : ((int)Math.Round(v.Value)) + " MHz";
    public static string Watt(double? v)  => Bad(v) ? "—"  : v.Value.ToString("0.0") + " W";
    public static string Volt(double? v)  => Bad(v) ? "—"  : v.Value.ToString("0.000") + " V";
    public static string Mb(double? v) {
      if (Bad(v)) return "—";
      double n = v.Value;
      return n >= 1024 ? (n / 1024).ToString("0.0") + " GB" : Math.Round(n).ToString("0") + " MB";
    }
    public static string Bps(double? v) {
      if (Bad(v)) return "—";
      double n = Math.Max(0, v.Value);
      string[] u = { "B/s", "KB/s", "MB/s", "GB/s" };
      int i = 0;
      while (n >= 1024 && i < u.Length - 1) { n /= 1024; i++; }
      return (n >= 100 || i == 0 ? ((int)n).ToString() : n.ToString("0.0")) + " " + u[i];
    }

    // Human-readable byte count (cumulative traffic, not rate): B → KB → MB → GB
    public static string Bytes(double? v) {
      if (Bad(v)) return "—";
      double n = Math.Max(0, v.Value);
      if (n < 1024)        return $"{(int)n} B";
      if (n < 1048576)     return $"{n/1024.0:0.0} KB";
      if (n < 1073741824)  return $"{n/1048576.0:0.0} MB";
      return $"{n/1073741824.0:0.00} GB";
    }
  }
}