using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using VioletDock.App;

// Port of New-MenuRow / Set-MenuRowState / Show-Menu / Hide-Menu.
namespace VioletDock {
  public static partial class Program {
    static Window menu;

    sealed class MenuItem2 {
      public string label;
      public object data;
      public Action<object> action;
    }

    static MenuItem2 Item(string label, Action<object> action, object data) {
      var m = new MenuItem2();
      m.label = label;
      m.action = action;
      m.data = data;
      return m;
    }

    /// <summary>Port of Set-MenuRowState: fill plus a 1px accent border fade.</summary>
    static void SetMenuRowState(Border row, bool on) {
      try {
        SetRowHighlight(row, on, AccentColor(0x33));
        var acc = AccentColor(0x99);
        var b = row.BorderBrush as SolidColorBrush;
        if (b == null || b.IsFrozen) {
          b = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
          row.BorderBrush = b;
        }
        var to = on ? acc : Color.FromArgb(0, 0, 0, 0);
        var an = new ColorAnimation(to, TimeSpan.FromMilliseconds(on ? 120 : 160));
        b.BeginAnimation(SolidColorBrush.ColorProperty, an);
      } catch { }
    }

    /// <summary>Port of New-MenuRow. The target travels on the row: reading it back from
    /// shared state across two handlers proved unreliable in the script.</summary>
    static Border NewMenuRow(string label, Action<object> action, object data) {
      var row = new Border();
      row.Background = Brushes.Transparent;
      row.CornerRadius = new CornerRadius(8);
      row.Padding = new Thickness(14, 8, 14, 8);
      row.Cursor = System.Windows.Input.Cursors.Hand;
      row.Margin = new Thickness(0, 1, 0, 1);
      row.BorderThickness = new Thickness(1);
      row.BorderBrush = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
      var txt = new TextBlock();
      txt.Text = label;
      txt.FontSize = 13;
      txt.Foreground = GetBrush("#E4DEFA");
      row.Child = txt;
      row.Tag = new object[] { action, data };
      row.MouseEnter += delegate(object s, System.Windows.Input.MouseEventArgs e) { SetMenuRowState((Border)s, true); };
      row.MouseLeave += delegate(object s, System.Windows.Input.MouseEventArgs e) { SetMenuRowState((Border)s, false); };
      row.MouseLeftButtonUp += delegate(object s, System.Windows.Input.MouseButtonEventArgs e) {
        var tag = ((Border)s).Tag as object[];
        HideMenu();
        if (tag != null) {
          var act = tag[0] as Action<object>;
          if (act != null) act(tag[1]);
        }
      };
      return row;
    }

    /// <summary>Port of Hide-Menu.</summary>
    static void HideMenu() {
      if (menu != null) InvokePopupHide(menu, menu.Content as FrameworkElement);
      // The script resets the deadline here; without it the poller re-arms from a past
      // deadline every tick and the 240ms fade-out timer is restarted before it fires.
      menuHideAt = 0;
    }

    /// <summary>Port of Show-Menu.</summary>
    static void ShowMenu(List<MenuItem2> items, int sx, int sy) {
      HideMenu();

      var stack = new StackPanel();
      stack.Margin = new Thickness(6);
      foreach (var it in items) stack.Children.Add(NewMenuRow(it.label, it.action, it.data));
      var border = GetBorder();
      border.Child = stack;

      if (menu == null) menu = NewFloatWindow();
      menu.Content = border;
      menu.Show();
      InvokePopupShow(menu, border);
      menu.UpdateLayout();

      var h = new WindowInteropHelper(menu).Handle;
      var mw = DockApi.WidthOf(h);
      var mh = DockApi.HeightOf(h);

      var x = sx;
      var y = sy;
      // Menus opened from the tray live on the primary monitor, which may not be the
      // dock's monitor. Clamp against the monitor that owns the cursor.
      var bounds = DockApi.MonitorAt(sx, sy);
      if (bounds == null) bounds = target;
      if ((x + mw) > (bounds.R - 8)) x = bounds.R - 8 - mw;
      if (x < bounds.L + 8) x = bounds.L + 8;
      if ((y + mh) > (bounds.B - 8)) y = sy - mh;
      if (y < bounds.T + 8) y = bounds.T + 8;

      // Same as the panel: the float window starts at -20000, so the DIP properties must
      // carry the target position or WPF's layout pass moves it back off-screen.
      var scM = dpiScale;
      if (scM <= 0) scM = 1.0;
      menu.Left = x / scM;
      menu.Top = y / scM;
      DockApi.Move(h, x, y);
    }
  }
}