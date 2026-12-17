using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

// Port of the brush helpers and Set-RowHighlight.
namespace VioletDock {
  public static partial class Program {
    /// <summary>
    /// Port of Set-RowHighlight: a brush colour cannot be animated in place, so rows get
    /// their own SolidColorBrush and the colour eases between transparent and the accent.
    /// </summary>
    static void SetRowHighlight(Border row, bool on, Color accent) {
      try {
        var br = row.Background as SolidColorBrush;
        if (br == null || br.IsFrozen) {
          br = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
          row.Background = br;
        }
        var to = on ? accent : Color.FromArgb(0, 0, 0, 0);
        var an = new ColorAnimation(to, TimeSpan.FromMilliseconds(on ? 120 : 150));
        br.BeginAnimation(SolidColorBrush.ColorProperty, an);
      } catch { }
    }
  }
}