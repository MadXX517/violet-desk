using System;
using System.Windows;
using System.Windows.Controls;

namespace VioletHud {
  /// <summary>
  /// Horizontal wrapping panel with explicit column/row gaps, matching the
  /// web HUD's flex-wrap core-load strip.
  /// </summary>
  public sealed class GapWrapPanel : Panel {
    public static readonly DependencyProperty ColumnGapProperty = DependencyProperty.Register(
      nameof(ColumnGap), typeof(double), typeof(GapWrapPanel),
      new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty RowGapProperty = DependencyProperty.Register(
      nameof(RowGap), typeof(double), typeof(GapWrapPanel),
      new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double ColumnGap {
      get => (double)GetValue(ColumnGapProperty);
      set => SetValue(ColumnGapProperty, value);
    }
    public double RowGap {
      get => (double)GetValue(RowGapProperty);
      set => SetValue(RowGapProperty, value);
    }

    Size MeasureRows(Size available, bool arrange, Size finalSize) {
      double x = 0;
      double y = 0;
      double rowHeight = 0;
      double maxWidth = 0;
      double limit = double.IsInfinity(available.Width) ? double.PositiveInfinity : Math.Max(0, available.Width);
      int index = 0;
      foreach (UIElement child in InternalChildren) {
        if (child == null) continue;
        child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Size ds = child.DesiredSize;
        if (x > 0 && !double.IsInfinity(limit) && x + ds.Width > limit + 0.01) {
          maxWidth = Math.Max(maxWidth, x - ColumnGap);
          x = 0;
          y += rowHeight + RowGap;
          rowHeight = 0;
        }
        if (arrange) {
          child.Arrange(new Rect(x, y, ds.Width, ds.Height));
        }
        x += ds.Width + ColumnGap;
        rowHeight = Math.Max(rowHeight, ds.Height);
        index++;
      }
      if (index > 0) maxWidth = Math.Max(maxWidth, x - ColumnGap);
      double height = index > 0 ? y + rowHeight : 0;
      return new Size(maxWidth, height);
    }

    protected override Size MeasureOverride(Size availableSize) {
      return MeasureRows(availableSize, false, availableSize);
    }

    protected override Size ArrangeOverride(Size finalSize) {
      // Use the full final width as the wrapping limit. Returning the full
      // final size (rather than the used row width) makes this panel stretch
      // like the web's block-level .cores container.
      MeasureRows(finalSize, true, finalSize);
      return finalSize;
    }
  }
}
