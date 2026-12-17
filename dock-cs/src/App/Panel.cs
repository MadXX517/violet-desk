using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using VioletDock.App;

// Port of New-FloatWindow / Get-Border / Invoke-PopupShow / Invoke-PopupHide /
// Hide-Panel / Show-Panel.
namespace VioletDock {
  public static partial class Program {
    static Window panel;
    static Panel panelCanvas;
    static Border panelBorder;
    static Grid panelHost;
    static List<PanelRow> panelRows;
    static double panelContentH;
    static double panelMaxContent;
    static double panelScroll;
    static ScrollBar panelScrollBar;
    static bool panelScrollSyncing;
    static double panelScrollMax;
    static bool panelShown;
    static string panelForKey;
    static long panelSuppressUntil;
    static long hideAt;

    sealed class PanelRow { public FrameworkElement row; public double h; public double y; }

    static readonly Dictionary<Window, DispatcherTimer> popupHideTimers = new Dictionary<Window, DispatcherTimer>();

    static void CancelPopupHide(Window w) {
      if (w == null) return;
      DispatcherTimer t;
      if (popupHideTimers.TryGetValue(w, out t)) {
        try { t.Stop(); } catch { }
        popupHideTimers.Remove(w);
      }
    }

    /// <summary>Port of New-FloatWindow.</summary>
    static Window NewFloatWindow() {
      var w = new Window();
      w.WindowStyle = WindowStyle.None;
      w.AllowsTransparency = true;
      w.Background = Brushes.Transparent;
      w.Topmost = true;
      w.ShowInTaskbar = false;
      w.ResizeMode = ResizeMode.NoResize;
      w.ShowActivated = false;
      w.WindowStartupLocation = WindowStartupLocation.Manual;
      w.SizeToContent = SizeToContent.WidthAndHeight;
      w.Left = -20000;
      w.Top = -20000;
      w.SourceInitialized += delegate(object s, EventArgs e) {
        try {
          var h = new WindowInteropHelper((Window)s).Handle;
          GlassApi.RoundCorners(h, 2);
        } catch { }
      };
      return w;
    }

    /// <summary>Port of Get-Border.</summary>
    static Border GetBorder() {
      var b = new Border();
      b.CornerRadius = new CornerRadius(14);
      b.BorderThickness = new Thickness(1);
      b.BorderBrush = AccentBrush(0x4C);
      b.Background = GlassBrush(0xF5);
      return b;
    }

    /// <summary>Port of Invoke-PopupShow: fade plus a small rise on the content root.</summary>
    static void InvokePopupShow(Window w, FrameworkElement content) {
      try {
        CancelPopupHide(w);
        content.Opacity = 0;
        var tr = new TranslateTransform(0, 8);
        content.RenderTransform = tr;
        var ms = TimeSpan.FromMilliseconds(180 * cfg.AnimScale);
        var ea = new CubicEase();
        ea.EasingMode = EasingMode.EaseOut;
        var oa = new DoubleAnimation(0.0, 1.0, ms);
        oa.EasingFunction = ea;
        content.BeginAnimation(UIElement.OpacityProperty, oa);
        var ta = new DoubleAnimation(8.0, 0.0, ms);
        ta.EasingFunction = ea;
        tr.BeginAnimation(TranslateTransform.YProperty, ta);
      } catch { }
    }

    /// <summary>Port of Invoke-PopupHide: fade out, then hide the window from a timer.</summary>
    static void InvokePopupHide(Window w, FrameworkElement content) {
      try {
        if (w == null || content == null) return;
        var ms = TimeSpan.FromMilliseconds(200 * cfg.AnimScale);
        var ea = new CubicEase();
        ea.EasingMode = EasingMode.EaseIn;
        var oa = new DoubleAnimation(content.Opacity, 0.0, ms);
        oa.EasingFunction = ea;
        content.BeginAnimation(UIElement.OpacityProperty, oa);
        var tr = content.RenderTransform as TranslateTransform;
        if (tr != null) {
          var ta = new DoubleAnimation(tr.Y, 10.0, ms);
          ta.EasingFunction = ea;
          tr.BeginAnimation(TranslateTransform.YProperty, ta);
        }
        CancelPopupHide(w);
        var timer = new DispatcherTimer();
        timer.Interval = TimeSpan.FromMilliseconds(240 * cfg.AnimScale);
        popupHideTimers[w] = timer;
        timer.Tick += delegate {
          timer.Stop();
          DispatcherTimer current;
          if (popupHideTimers.TryGetValue(w, out current) && ReferenceEquals(current, timer)) {
            popupHideTimers.Remove(w);
            try { w.Hide(); } catch { }
          }
        };
        timer.Start();
      } catch {
        try { w.Hide(); } catch { }
      }
    }

    /// <summary>Port of Hide-Panel.</summary>
    /// <summary>Keeps the panel's scrollbar in step with the manual canvas offset. The
    /// value is inverted: canvas Y grows as older rows scroll into view, which moves the
    /// thumb up, so the bar reads like a normal scrollbar.</summary>
    static void SyncPanelScrollBar() {
      if (panelScrollBar == null) return;
      panelScrollSyncing = true;
      try {
        panelScrollBar.Maximum = panelScrollMax;
        panelScrollBar.ViewportSize = panelMaxContent;
        panelScrollBar.LargeChange = Math.Max(40, panelMaxContent * 0.9);
        panelScrollBar.Visibility = panelScrollMax > 0.5 ? Visibility.Visible : Visibility.Collapsed;
        panelScrollBar.Value = Math.Max(0, panelScrollMax - panelScroll);
      } catch { }
      panelScrollSyncing = false;
    }
    static void HidePanel() {
      if (panel != null) InvokePopupHide(panel, panel.Content as FrameworkElement);
      // The script clears panelFor and the anchor here (it writes the anchor reset twice,
      // once either side of panelSuppressUntil).
      panelFor = null;
      panelAnchorCx = 0;
      panelAnchorCy = 0;
      panelAnchorTop = 0;
      panelAnchorBottom = 0;
      panelAnchorLeft = 0;
      panelAnchorRight = 0;
      panelAnchorValid = false;
      panelSuppressUntil = 0;
      panelShown = false;
      hideAt = 0;
    }

    static int panelAnchorCx;
    static int panelAnchorCy;
    static int panelAnchorTop;
    static int panelAnchorBottom;
    static int panelAnchorLeft;
    static int panelAnchorRight;
    static string panelEdge = "bottom";
    static bool panelAnchorValid;
    static FrameworkElement closingRow;
    static DispatcherTimer fadeTimer;
    static DispatcherTimer shrinkTimer;
    static double panelRebase;
    static long hideGraceUntil;

    static int PanelGlassHeightPx() {
      try {
        var sc = dpiScale <= 0 ? 1.0 : dpiScale;
        var dip = Math.Min(panelContentH + 18, panelMaxContent + 16);
        if (dip > 8) return (int)Math.Ceiling(dip * sc);
        if (panelBorder != null && panelBorder.ActualHeight > 8) return (int)Math.Ceiling(panelBorder.ActualHeight * sc);
      } catch { }
      return 0;
    }

    static void PositionPanelAtAnchor(int pw, int ph) {
      if (panel == null || !panelAnchorValid || pw <= 8 || ph <= 8) return;
      var scR = dpiScale <= 0 ? 1.0 : dpiScale;
      int x, y;
      var minX = target.L + 8;
      var maxX = target.R - 8 - pw;
      if (maxX < minX) maxX = minX;

      if (panelEdge == "left" || panelEdge == "right") {
        x = panelEdge == "left" ? panelAnchorRight + 8 : panelAnchorLeft - 8 - pw;
        if (x < minX) x = minX;
        if (x > maxX) x = maxX;
        // The tall fixed frame extends beyond the screen; its glass is Top-aligned and
        // centred on the hovered tile, so only the glass height participates in clamping.
        var glassPx = PanelGlassHeightPx();
        if (glassPx <= 8) glassPx = ph;
        y = panelAnchorCy - glassPx / 2;
        var minY = target.T + 8;
        var maxY = target.B - 8 - glassPx;
        if (maxY < minY) maxY = minY;
        if (y < minY) y = minY;
        if (y > maxY) y = maxY;
      } else if (panelEdge == "top") {
        x = panelAnchorCx - pw / 2;
        if (x < minX) x = minX;
        if (x > maxX) x = maxX;
        var glassPx = PanelGlassHeightPx();
        if (glassPx <= 8) glassPx = ph;
        y = panelAnchorBottom + 8;
        var minY = target.T + 8;
        var maxY = target.B - 8 - glassPx;
        if (maxY < minY) maxY = minY;
        if (y < minY) y = minY;
        if (y > maxY) y = maxY;
      } else {
        x = panelAnchorCx - pw / 2;
        y = panelAnchorTop - ph - 8;
        var minY = target.T + 8;
        var maxY = target.B - 8 - ph;
        if (maxY < minY) maxY = minY;
        if (x < minX) x = minX;
        if (x > maxX) x = maxX;
        if (y < minY) y = minY;
        if (y > maxY) y = maxY;
      }
      panel.Left = x / scR;
      panel.Top = y / scR;
      var h = new WindowInteropHelper(panel).Handle;
      if (h != IntPtr.Zero) DockApi.Move(h, x, y);
    }

    /// <summary>Port of Reposition-Panel: re-anchor after the glass shrank.</summary>
    static void RepositionPanel() {
      try {
        if (panel == null || !panelAnchorValid) return;
        panel.UpdateLayout();
        var h = new WindowInteropHelper(panel).Handle;
        if (h == IntPtr.Zero) return;
        var pw = DockApi.WidthOf(h);
        var ph = DockApi.HeightOf(h);
        PositionPanelAtAnchor(pw, ph);
      } catch { }
    }

    /// <summary>Port of Close-PanelRow: the row fades in place, then the glass contracts
    /// from its top edge while rows above the gap move down by exactly one row height.</summary>
    static void ClosePanelRow(Border r) {
      if (r == null) return;
      try { DockApi.Close((IntPtr)r.Tag); } catch { }

      // Freeze the window at its current height so it cannot shrink under us; the glass
      // is animated explicitly below.
      var holdH = 0.0;
      try { if (panel != null) holdH = panel.ActualHeight; } catch { }
      if (holdH > 0) {
        try {
          if (panel != null) { panel.SizeToContent = SizeToContent.Manual; panel.Height = holdH; }
        } catch { }
      }

      var fadeMs = (int)(120 * cfg.AnimScale);
      try {
        var eaF = new CubicEase();
        eaF.EasingMode = EasingMode.EaseOut;
        var fa = new DoubleAnimation(r.Opacity, 0.0, TimeSpan.FromMilliseconds(fadeMs));
        fa.EasingFunction = eaF;
        r.BeginAnimation(UIElement.OpacityProperty, fa);
      } catch { }

      closingRow = r;
      if (fadeTimer != null) fadeTimer.Stop();
      fadeTimer = new DispatcherTimer();
      fadeTimer.Interval = TimeSpan.FromMilliseconds(fadeMs + 20);
      fadeTimer.Tick += delegate {
        fadeTimer.Stop();
        var rowF = closingRow;
        closingRow = null;
        var rows = panelRows;
        var canvas = panelCanvas;
        if (rows == null || canvas == null) { HidePanel(); return; }

        var idx = -1;
        for (int i9 = 0; i9 < rows.Count; i9++) {
          if (rows[i9].row == rowF) { idx = i9; break; }
        }
        if (idx < 0) return;

        var oldSum = panelContentH;
        var removedH = rows[idx].h;
        rows.RemoveAt(idx);
        try { canvas.Children.Remove(rowF); } catch { }

        if (rows.Count == 0) {
          panelSuppressUntil = NowMs() + 500;
          HidePanel();
          return;
        }
        hideAt = 0;
        hideGraceUntil = NowMs() + 900;

        var newSum = 0.0;
        foreach (var e9 in rows) newSum += e9.h;

        // Bottom-anchored targets measured from the canvas top, which stays at the old
        // height while the glass contracts: rows below the gap keep their Y, the rows
        // above move down by exactly the removed row height.
        var run9 = 0.0;
        var targets = new double[rows.Count];
        for (int i9 = rows.Count - 1; i9 >= 0; i9--) {
          run9 += rows[i9].h;
          targets[i9] = oldSum - run9;
        }

        var dur = TimeSpan.FromMilliseconds(170 * cfg.AnimScale);
        for (int i9 = 0; i9 < rows.Count; i9++) {
          var e9 = rows[i9];
          var from9 = e9.y;
          var to9 = targets[i9];
          e9.y = to9;
          if (Math.Abs(to9 - from9) < 0.5) continue;
          try {
            var ea9 = new CubicEase();
            ea9.EasingMode = EasingMode.EaseOut;
            var an9 = new DoubleAnimation(from9, to9, dur);
            an9.EasingFunction = ea9;
            e9.row.BeginAnimation(Canvas.TopProperty, an9);
          } catch { }
        }

        // The glass loses the same height at its TOP edge (it is bottom-aligned), so its
        // bottom edge never moves.
        if (panelBorder != null) {
          try {
            var bd = panelBorder;
            var eaB = new CubicEase();
            eaB.EasingMode = EasingMode.EaseOut;
            var anB = new DoubleAnimation(bd.ActualHeight, bd.ActualHeight - removedH, dur);
            anB.EasingFunction = eaB;
            bd.BeginAnimation(FrameworkElement.HeightProperty, anB);
          } catch { }
        }

        panelContentH = newSum;
        panelScrollMax = Math.Max(0.0, newSum - panelMaxContent);
        SyncPanelScrollBar();
        if (panelScroll > panelScrollMax) {
          panelScroll = panelScrollMax;
          var tr0 = panelCanvas.RenderTransform as TranslateTransform;
          if (tr0 != null) tr0.Y = panelScroll;
        }
        // Rows were animated in OLD-canvas coordinates; at settle the canvas shrinks to
        // the new total, so every Y is re-based by this delta.
        panelRebase = oldSum - newSum;

        if (shrinkTimer != null) shrinkTimer.Stop();
        shrinkTimer = new DispatcherTimer();
        shrinkTimer.Interval = TimeSpan.FromMilliseconds(200 * cfg.AnimScale);
        shrinkTimer.Tick += delegate {
          shrinkTimer.Stop();
          try {
            if (panelCanvas != null) panelCanvas.Height = panelContentH;
            if (panelRows != null) {
              foreach (var entZ in panelRows) {
                try {
                  entZ.row.BeginAnimation(Canvas.TopProperty, null);
                  var yy = entZ.y - panelRebase;
                  Canvas.SetTop(entZ.row, yy);
                  entZ.y = yy;
                } catch { }
              }
            }
            if (panel != null) {
              if (panelBorder != null) {
                panelBorder.BeginAnimation(FrameworkElement.HeightProperty, null);
                panelBorder.Height = double.NaN;
                panelBorder.InvalidateMeasure();
              }
              panel.SizeToContent = SizeToContent.Manual;
              panel.UpdateLayout();
            }
          } catch { }
          RepositionPanel();
        };
        shrinkTimer.Start();
      };
      fadeTimer.Start();
    }
    /// <summary>Port of Show-Panel.</summary>
    static void ShowPanel(FrameworkElement owner, GroupInfo group) {
      if (NowMs() < panelSuppressUntil) return;
      HidePanel();
      // The tile menu and the preview panel never coexist.
      HideMenu();

      // Rows are positioned explicitly in a Canvas: with a StackPanel every removal
      // reflows the survivors instantly and no animation can hide that jump.
      var rowsModel = new List<PanelRow>();

      foreach (var w in group.windows) {
        var hwnd = w.Handle;

        var row = new Border();
        row.Background = Brushes.Transparent;
        row.CornerRadius = new CornerRadius(8);
        row.Padding = new Thickness(6);
        row.Margin = new Thickness(0, 0, 0, 4);
        row.Tag = hwnd;
        row.Cursor = System.Windows.Input.Cursors.Hand;

        var inner = new StackPanel();
        inner.Orientation = Orientation.Vertical;

        var thumbHost = new Grid();
        thumbHost.Width = cfg.ThumbWidth;
        thumbHost.Height = cfg.ThumbHeight;

        var isMin = DockApi.Minimized(hwnd);
        var thumb = GetThumbnail(hwnd);
        if (thumb != null) {
          var img = new Image();
          img.Source = thumb;
          img.Opacity = 0;
          var fa = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(cfg.AnimFadeMs * cfg.AnimScale));
          var eaF = new CubicEase();
          eaF.EasingMode = EasingMode.EaseOut;
          fa.EasingFunction = eaF;
          img.BeginAnimation(UIElement.OpacityProperty, fa);
          img.Width = cfg.ThumbWidth;
          img.Height = cfg.ThumbHeight;
          img.Stretch = Stretch.UniformToFill;
          thumbHost.Children.Add(img);
        } else {
          var phPanel = new StackPanel();
          phPanel.HorizontalAlignment = HorizontalAlignment.Center;
          phPanel.VerticalAlignment = VerticalAlignment.Center;
          var ico = GetIconSource(w.ExePath);
          if (ico != null) {
            var ii = new Image();
            ii.Source = ico;
            ii.Width = 40;
            ii.Height = 40;
            ii.Opacity = 0.8;
            phPanel.Children.Add(ii);
          }
          var phText = new TextBlock();
          phText.Text = isMin ? "minimized" : "no preview";
          phText.Foreground = GetBrush("#7A7294");
          phText.FontSize = 11;
          phText.HorizontalAlignment = HorizontalAlignment.Center;
          phText.Margin = new Thickness(0, 8, 0, 0);
          phPanel.Children.Add(phText);
          thumbHost.Children.Add(phPanel);
        }

        var close = new Border();
        close.Width = 22;
        close.Height = 22;
        close.CornerRadius = new CornerRadius(11);
        close.Background = GetBrush("#B3140F22");
        close.BorderThickness = new Thickness(1);
        close.BorderBrush = AccentBrush(0x4C);
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.VerticalAlignment = VerticalAlignment.Top;
        close.Margin = new Thickness(0, 2, 2, 0);
        close.Cursor = System.Windows.Input.Cursors.Hand;
        close.Tag = row;
        var bx = new TextBlock();
        bx.Text = ((char)0x2715).ToString();
        bx.FontSize = 10;
        bx.Foreground = GetBrush("#E4DEFA");
        bx.HorizontalAlignment = HorizontalAlignment.Center;
        bx.VerticalAlignment = VerticalAlignment.Center;
        close.Child = bx;
        close.MouseEnter += delegate(object s, System.Windows.Input.MouseEventArgs e) { ((Border)s).Background = GetBrush("#E6C2453F"); };
        close.MouseLeave += delegate(object s, System.Windows.Input.MouseEventArgs e) { ((Border)s).Background = GetBrush("#B3140F22"); };
        close.MouseLeftButtonUp += delegate(object s, System.Windows.Input.MouseButtonEventArgs e) {
          e.Handled = true;
          var r = (s as Border).Tag as Border;
          if (r == null) return;
          ClosePanelRow(r);
        };
        thumbHost.Children.Add(close);
        inner.Children.Add(thumbHost);

        var cap = new TextBlock();
        cap.Text = w.Title;
        cap.TextTrimming = TextTrimming.CharacterEllipsis;
        cap.Width = cfg.ThumbWidth;
        cap.Margin = new Thickness(0, 4, 0, 0);
        cap.FontSize = 12;
        cap.Foreground = GetBrush("#CFC8EA");
        inner.Children.Add(cap);

        row.Child = inner;
        row.MouseEnter += delegate(object s, System.Windows.Input.MouseEventArgs e) { SetRowHighlight((Border)s, true, AccentColor(0x26)); };
        row.MouseLeave += delegate(object s, System.Windows.Input.MouseEventArgs e) { SetRowHighlight((Border)s, false, AccentColor(0x33)); };
        // Preview row menu: move the window to the dock's monitor, minimize, or close.
        row.MouseRightButtonUp += delegate(object s, System.Windows.Input.MouseButtonEventArgs e) {
          e.Handled = true;
          // A menu opened from a preview row belongs to the panel: keep the panel alive
          // while the pointer travels over that menu.
          menuFromRow = true;
          var hw = (IntPtr)((Border)s).Tag;
          var items = new List<MenuItem2>();
          items.Add(Item("Move to this display", delegate(object d) {
            var h2 = (IntPtr)d;
            if (h2 != IntPtr.Zero) MoveWindowToThisDisplay(h2);
          }, hw));
          items.Add(Item("Minimize", delegate(object d) {
            var h2 = (IntPtr)d;
            if (h2 != IntPtr.Zero) { try { DockApi.Minimize(h2); } catch { } }
          }, hw));
          items.Add(Item("Close window", delegate(object d) {
            var h2 = (IntPtr)d;
            if (h2 != IntPtr.Zero) { try { DockApi.Close(h2); } catch { } }
          }, hw));
          int mx = 0, my = 0;
          DockApi.CursorPos(ref mx, ref my);
          ShowMenu(items, mx, my);
        };
        row.MouseLeftButtonUp += delegate(object s, System.Windows.Input.MouseButtonEventArgs e) {
          var r = (Border)s;
          DockApi.Activate((IntPtr)r.Tag);
          // Activate out explicitly: activation changes the bar signature and the ticker
          // would otherwise hide the window without the fade.
          HidePanel();
        };

        // Measure before parenting: the row height drives every position below.
        var measW = (double)(cfg.ThumbWidth + 12);
        var measSize = new Size(measW, double.PositiveInfinity);
        try { row.Measure(measSize); } catch { }
        var rowH = 0.0;
        try { rowH = row.DesiredSize.Height; } catch { }
        if (rowH <= 0) rowH = 0;
        var ent = new PanelRow();
        ent.row = row;
        ent.h = rowH;
        ent.y = 0.0;
        rowsModel.Add(ent);
      }

      var sumH = 0.0;
      foreach (var e0 in rowsModel) sumH += e0.h;

      var canvas = new Canvas();
      canvas.Margin = new Thickness(8);
      canvas.Width = cfg.ThumbWidth + 12;
      canvas.Height = sumH;
      canvas.VerticalAlignment = VerticalAlignment.Bottom;
      var run0 = 0.0;
      for (int i0 = rowsModel.Count - 1; i0 >= 0; i0--) {
        var e0 = rowsModel[i0];
        run0 += e0.h;
        e0.y = sumH - run0;
        Canvas.SetTop(e0.row, e0.y);
        canvas.Children.Add(e0.row);
      }

      panelRows = rowsModel;
      panelCanvas = canvas;
      panelContentH = sumH;

      // The panel grows with the number of windows; above the space over the bar it must
      // scroll, otherwise the top rows land off-screen.
      var scP = dpiScale;
      if (scP <= 0) scP = 1.0;
      var maxPanelH = (int)(((target.B - target.T) / scP) - cfg.Height - 48);
      if (maxPanelH < 220) maxPanelH = 220;

      var border2 = GetBorder();
      border2.ClipToBounds = true;
      border2.MaxHeight = maxPanelH + 16;
      panelMaxContent = maxPanelH;
      panelScrollMax = Math.Max(0.0, sumH - maxPanelH);
      panelScroll = 0.0;
      canvas.RenderTransform = new TranslateTransform(0, 0);
      border2.Child = canvas;

      var host2 = new Grid();
      var panelEdgeLocal = cfg.Edge;
      panelEdge = panelEdgeLocal;
      border2.VerticalAlignment = panelEdgeLocal == "bottom" ? VerticalAlignment.Bottom : VerticalAlignment.Top;
      host2.Children.Add(border2);
      host2.PreviewMouseWheel += delegate(object s, System.Windows.Input.MouseWheelEventArgs e) {
        var v = panelScroll + (e.Delta / 3.0);
        if (v < 0) v = 0;
        if (v > panelScrollMax) v = panelScrollMax;
        panelScroll = v;
        var tr = panelCanvas.RenderTransform as TranslateTransform;
        if (tr != null) tr.Y = v;
        SyncPanelScrollBar();
        e.Handled = true;
      };
      panelScrollBar = new ScrollBar();
      panelScrollBar.Orientation = Orientation.Vertical;
      panelScrollBar.Minimum = 0;
      panelScrollBar.SmallChange = 30;
      panelScrollBar.Margin = new Thickness(0, 8, 3, 8);
      ApplyScrollStyle(panelScrollBar);
      panelScrollBar.ValueChanged += delegate(object s, RoutedPropertyChangedEventArgs<double> e) {
        if (panelScrollSyncing) return;
        panelScroll = panelScrollMax - e.NewValue;
        if (panelScroll < 0) panelScroll = 0;
        var tr2 = panelCanvas != null ? panelCanvas.RenderTransform as TranslateTransform : null;
        if (tr2 != null) tr2.Y = panelScroll;
      };
      host2.Children.Add(panelScrollBar);
      SyncPanelScrollBar();

      panelBorder = border2;
      panelHost = host2;

      if (panel == null) panel = NewFloatWindow();
      // The close animation can leave the window in Manual sizing (height held); reset it
      // or the next open keeps the old height.
      // The window keeps a CONSTANT size: a layered window that resizes re-composites,
      // and the thumbnails blink once. The glass grows and shrinks inside this fixed
      // frame instead, exactly like the bar does.
      try {
        panel.SizeToContent = SizeToContent.Manual;
        panel.Width = cfg.ThumbWidth + 28;
        panel.Height = maxPanelH + 32;
      } catch { }
      panel.Content = host2;
      panel.Show();
      InvokePopupShow(panel, host2);

      panel.UpdateLayout();

      // Match the frame width to the glass so centring stays correct.
      try {
        var bw0 = panelBorder.ActualWidth;
        if (bw0 > 8 && Math.Abs(bw0 - panel.Width) > 0.5) {
          panel.Width = bw0;
          panel.UpdateLayout();
        }
      } catch { }

      var h = new WindowInteropHelper(panel).Handle;
      // The script measures the window here; in this port GetWindowRect still reports the
      // previous height at this point (measured 1188px while the frame was already 1426px),
      // which put the panel 238px too low. The script's own comment says the frame keeps a
      // constant size, so use the size that was just assigned.
      var scM = dpiScale;
      if (scM <= 0) scM = 1.0;
      var pw = (int)Math.Round(panel.Width * scM);
      var ph = (int)Math.Round(panel.Height * scM);

      var tl = owner.PointToScreen(new Point(0, 0));
      var br2 = owner.PointToScreen(new Point(owner.ActualWidth, owner.ActualHeight));
      // Anchor by screen rectangle, not by tile element: Update-Bar rebuilds tiles
      // whenever a window opens or closes, which orphans the element the panel was
      // opened from. All four edges use the same anchors; PositionPanelAtAnchor applies
      // the edge-specific direction and clamps the frame to the monitor.
      panelAnchorCx = (int)((tl.X + br2.X) / 2);
      panelAnchorCy = (int)((tl.Y + br2.Y) / 2);
      panelAnchorTop = (int)tl.Y;
      panelAnchorBottom = (int)br2.Y;
      panelAnchorLeft = (int)tl.X;
      panelAnchorRight = (int)br2.X;
      panelAnchorValid = true;
      PositionPanelAtAnchor(pw, ph);

      panelForKey = group.key;
      panelFor = owner;
      hideAt = 0;
      panelShown = true;
      hideAt = 0;
    }
  }
}