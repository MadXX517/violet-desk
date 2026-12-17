using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using VioletDock.App;

// Scrollbar in the dock's own style: a thin rounded accent thumb on a transparent track.
// The accent colour is injected at runtime so it follows cfg.Accent.
namespace VioletDock {
  public static partial class Program {
    const string ScrollStyleTemplate = @"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
       TargetType='ScrollBar'>
  <Setter Property='Background' Value='Transparent'/>
  <Setter Property='BorderThickness' Value='0'/>
  <Setter Property='Focusable' Value='False'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='ScrollBar'>
        <Grid Background='__TRACK__'>
          <Track x:Name='PART_Track' Orientation='{TemplateBinding Orientation}' IsDirectionReversed='True'>
            <Track.DecreaseRepeatButton>
              <RepeatButton Command='ScrollBar.PageUpCommand' Focusable='False'>
                <RepeatButton.Template>
                  <ControlTemplate TargetType='RepeatButton'>
                    <Border Background='#00000000'/>
                  </ControlTemplate>
                </RepeatButton.Template>
              </RepeatButton>
            </Track.DecreaseRepeatButton>
            <Track.Thumb>
              <Thumb>
                <Thumb.Template>
                  <ControlTemplate TargetType='Thumb'>
                    <Border x:Name='ThumbBox' CornerRadius='4' Background='__IDLE__'/>
                  </ControlTemplate>
                </Thumb.Template>
              </Thumb>
            </Track.Thumb>
            <Track.IncreaseRepeatButton>
              <RepeatButton Command='ScrollBar.PageDownCommand' Focusable='False'>
                <RepeatButton.Template>
                  <ControlTemplate TargetType='RepeatButton'>
                    <Border Background='#00000000'/>
                  </ControlTemplate>
                </RepeatButton.Template>
              </RepeatButton>
            </Track.IncreaseRepeatButton>
          </Track>
        </Grid>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
  <Style.Triggers>
    <Trigger Property='Orientation' Value='Vertical'>
      <Setter Property='Width' Value='8'/>
      <Setter Property='MinWidth' Value='8'/>
      <Setter Property='HorizontalAlignment' Value='Right'/>
    </Trigger>
    <Trigger Property='Orientation' Value='Horizontal'>
      <Setter Property='Height' Value='8'/>
      <Setter Property='MinHeight' Value='8'/>
      <Setter Property='VerticalAlignment' Value='Bottom'/>
    </Trigger>
  </Style.Triggers>
</Style>";

    static Color AccentFromConfig() {
      return ParseColor(cfg != null ? cfg.Accent : null, Color.FromRgb(0xA0, 0x6B, 0xFF));
    }

    static Style BuildScrollStyle(Color accent) {
      var track = ColorHex(Color.FromArgb(0x12, accent.R, accent.G, accent.B), true);
      var idle = ColorHex(Color.FromArgb(0x8C, accent.R, accent.G, accent.B), true);
      var xaml = ScrollStyleTemplate.Replace("__TRACK__", track).Replace("__IDLE__", idle);
      return (Style)System.Windows.Markup.XamlReader.Parse(xaml);
    }

    /// <summary>Applies an accent-aware scrollbar style and adds a hover highlight.</summary>
    static void ApplyScrollStyle(ScrollBar sb, Color accent) {
      if (sb == null) return;
      try {
        sb.Style = BuildScrollStyle(accent);
        sb.Margin = sb.Orientation == Orientation.Vertical
          ? new Thickness(0, 2, 2, 2)
          : new Thickness(2, 0, 2, 0);
        var hot = Color.FromArgb(0xCC, accent.R, accent.G, accent.B);
        var idleColor = Color.FromArgb(0x8C, accent.R, accent.G, accent.B);
        sb.MouseEnter += delegate { SetThumbBrush(sb, hot); };
        sb.MouseLeave += delegate { SetThumbBrush(sb, idleColor); };
        sb.Loaded += delegate { SetThumbBrush(sb, idleColor); };
      } catch (Exception ex) {
        Log.Write("scrollbar style failed: " + ex.Message);
      }
    }

    static void ApplyScrollStyle(ScrollBar sb) {
      ApplyScrollStyle(sb, AccentFromConfig());
    }

    static void SetThumbBrush(ScrollBar sb, Color color) {
      try {
        var thumb = FindChild<Thumb>(sb);
        if (thumb == null) return;
        var border = thumb.Template == null ? null : thumb.Template.FindName("ThumbBox", thumb) as Border;
        if (border != null) {
          var brush = new SolidColorBrush(color);
          brush.Freeze();
          border.Background = brush;
        }
      } catch { }
    }

    static T FindChild<T>(DependencyObject root) where T : DependencyObject {
      if (root == null) return null;
      int n = VisualTreeHelper.GetChildrenCount(root);
      for (int i = 0; i < n; i++) {
        var child = VisualTreeHelper.GetChild(root, i);
        var hit = child as T;
        if (hit != null) return hit;
        var deep = FindChild<T>(child);
        if (deep != null) return deep;
      }
      return null;
    }

    /// <summary>Styles every ScrollBar inside a ScrollViewer (the template creates them).</summary>
    static void StyleScrollViewer(ScrollViewer sv, Color accent) {
      if (sv == null) return;
      try {
        sv.ApplyTemplate();
        var found = new List<ScrollBar>();
        CollectScrollBars(sv, found);
        foreach (var sb in found) ApplyScrollStyle(sb, accent);
      } catch (Exception ex) {
        Log.Write("scrollviewer style failed: " + ex.Message);
      }
    }

    static void CollectScrollBars(DependencyObject root, List<ScrollBar> into) {
      int n = VisualTreeHelper.GetChildrenCount(root);
      for (int i = 0; i < n; i++) {
        var child = VisualTreeHelper.GetChild(root, i);
        var sb = child as ScrollBar;
        if (sb != null) into.Add(sb);
        else CollectScrollBars(child, into);
      }
    }
  }
}
