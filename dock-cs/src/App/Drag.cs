using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using VioletDock.App;

// Port of Slide-Tile and Attach-PinnedDrag, adapted to the active dock orientation.
namespace VioletDock {
  public static partial class Program {
    sealed class DragState {
      public FrameworkElement item;
      public double startX, startY;
      public bool moved;
      public ScaleTransform sc;
      public TranslateTransform tr;
    }

    static DragState drag;
    static DragState dragSettle;
    static DispatcherTimer settleTimer;

    /// <summary>Neighbour slides back along the bar axis (X for horizontal docks,
    /// Y for vertical docks) from the direction it was pushed.</summary>
    static void SlideTile(FrameworkElement tile, double fromOffset) {
      try {
        var vertical = IsVerticalDock();
        TranslateTransform tr = null;
        var grp = tile.RenderTransform as TransformGroup;
        if (grp != null && grp.Children.Count >= 2) {
          tr = grp.Children[1] as TranslateTransform;
        } else {
          var sc = tile.RenderTransform as ScaleTransform ?? new ScaleTransform(1.0, 1.0);
          tr = new TranslateTransform(0, 0);
          var g2 = new TransformGroup();
          g2.Children.Add(sc);
          g2.Children.Add(tr);
          tile.RenderTransform = g2;
        }
        var ea = new CubicEase();
        ea.EasingMode = EasingMode.EaseOut;
        var an = new DoubleAnimation(fromOffset, 0.0, TimeSpan.FromMilliseconds(170 * cfg.AnimScale));
        an.EasingFunction = ea;
        if (vertical) {
          tr.Y = fromOffset;
          tr.BeginAnimation(TranslateTransform.YProperty, an);
        } else {
          tr.X = fromOffset;
          tr.BeginAnimation(TranslateTransform.XProperty, an);
        }
      } catch { }
    }

    /// <summary>Pinned drag/reorder: the primary axis follows the dock edge, the
    /// perpendicular offset is cosmetic and clamped.</summary>
    static void AttachPinnedDrag(FrameworkElement tile) {
      tile.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) {
        var el = (FrameworkElement)s;
        var pinnedPanel = win.FindName("Pinned") as Panel;
        if (pinnedPanel == null) return;
        var pos = e.GetPosition(pinnedPanel);
        var d = new DragState();
        d.item = el;
        d.startX = pos.X;
        d.startY = pos.Y;
        drag = d;
        try { el.CaptureMouse(); } catch { }
      };

      tile.MouseMove += delegate(object s, MouseEventArgs e) {
        var el = (FrameworkElement)s;
        if (drag == null || drag.item != el) return;
        var pinnedPanel = win.FindName("Pinned") as Panel;
        if (pinnedPanel == null) return;
        var vertical = IsVerticalDock();
        var pos = e.GetPosition(pinnedPanel);
        var dx = pos.X - drag.startX;
        var dy = pos.Y - drag.startY;
        var main = vertical ? dy : dx;

        if (!drag.moved) {
          if (Math.Abs(main) < 10) return;
          drag.moved = true;
          var grp = new TransformGroup();
          var sc = new ScaleTransform(1.14, 1.14);
          var tr = new TranslateTransform(vertical ? -7 : 0, vertical ? 0 : -7);
          grp.Children.Add(sc);
          grp.Children.Add(tr);
          el.RenderTransform = grp;
          el.RenderTransformOrigin = new Point(0.5, 0.5);
          el.Opacity = 0.92;
          Panel.SetZIndex(el, 500);
          drag.sc = sc;
          drag.tr = tr;
        }

        var cross = vertical ? dx : dy;
        var lift = -7 + cross;
        if (lift > 50) lift = 50;
        if (lift < -80) lift = -80;
        if (vertical) { drag.tr.X = lift; drag.tr.Y = main; }
        else { drag.tr.X = main; drag.tr.Y = lift; }

        var idx = pinnedPanel.Children.IndexOf(el);
        if (idx < 0) return;

        if (main > 0 && idx < pinnedPanel.Children.Count - 1) {
          var nb = pinnedPanel.Children[idx + 1] as FrameworkElement;
          if (nb == null) return;
          var nbLen = (vertical ? nb.ActualHeight : nb.ActualWidth) + 4;
          if (main > (nbLen / 2)) {
            pinnedPanel.Children.RemoveAt(idx);
            pinnedPanel.Children.Insert(idx + 1, el);
            SlideTile(nb, nbLen);
            if (vertical) { drag.startY += nbLen; drag.tr.Y = pos.Y - drag.startY; }
            else { drag.startX += nbLen; drag.tr.X = pos.X - drag.startX; }
          }
        } else if (main < 0 && idx > 0) {
          var nb = pinnedPanel.Children[idx - 1] as FrameworkElement;
          if (nb == null) return;
          var nbLen = (vertical ? nb.ActualHeight : nb.ActualWidth) + 4;
          if (main < (-nbLen / 2)) {
            pinnedPanel.Children.RemoveAt(idx);
            pinnedPanel.Children.Insert(idx - 1, el);
            SlideTile(nb, -nbLen);
            if (vertical) { drag.startY -= nbLen; drag.tr.Y = pos.Y - drag.startY; }
            else { drag.startX -= nbLen; drag.tr.X = pos.X - drag.startX; }
          }
        }
      };

      tile.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) {
        var el = (FrameworkElement)s;
        var wasDrag = drag != null && drag.moved;
        if (!wasDrag) {
          drag = null;
          dragSettle = null;
          settleTimer = null;
          try { el.ReleaseMouseCapture(); } catch { }
          // Launcher tiles carry the exe path; a plain click starts it.
          var path = el.Tag as string;
          if (path != null) { try { System.Diagnostics.Process.Start(path); } catch { } }
          return;
        }

        try { el.ReleaseMouseCapture(); } catch { }

        var pinnedPanel = win.FindName("Pinned") as Panel;
        var newOrder = new System.Collections.Generic.List<string>();
        if (pinnedPanel != null) {
          foreach (var c in pinnedPanel.Children) {
            var fe = c as FrameworkElement;
            if (fe != null && !string.IsNullOrEmpty(fe.Uid)) newOrder.Add(fe.Uid);
          }
        }

        // Dropped outside the visible bar band -> longer glide back.
        int cxS = 0, cyS = 0;
        DockApi.CursorPos(ref cxS, ref cyS);
        var scB = dpiScale <= 0 ? 1.0 : dpiScale;
        var offPx = EdgeOffsetPx();
        var thickPx = (int)Math.Ceiling(cfg.Height * scB);
        bool outside;
        if (IsVerticalDock()) {
          var left = cfg.Edge == "left" ? target.L + offPx : target.R - offPx - thickPx;
          var right = left + thickPx;
          outside = cxS < left - 24 || cxS > right + 24;
        } else {
          var top = cfg.Edge == "top" ? target.T + offPx : target.B - offPx - thickPx;
          var bottom = top + thickPx;
          outside = cyS < top - 24 || cyS > bottom + 24;
        }
        var dur = outside ? 320 : 150;

        var trObj = drag.tr;
        var scObj = drag.sc;
        if (trObj != null && scObj != null) {
          var ea = new CubicEase();
          ea.EasingMode = EasingMode.EaseOut;
          var ms = TimeSpan.FromMilliseconds(dur);
          var ax = new DoubleAnimation(trObj.X, 0.0, ms); ax.EasingFunction = ea;
          trObj.BeginAnimation(TranslateTransform.XProperty, ax);
          var ay = new DoubleAnimation(trObj.Y, 0.0, ms); ay.EasingFunction = ea;
          trObj.BeginAnimation(TranslateTransform.YProperty, ay);
          var a1 = new DoubleAnimation(scObj.ScaleX, 1.0, ms); a1.EasingFunction = ea;
          scObj.BeginAnimation(ScaleTransform.ScaleXProperty, a1);
          var a2 = new DoubleAnimation(scObj.ScaleY, 1.0, ms); a2.EasingFunction = ea;
          scObj.BeginAnimation(ScaleTransform.ScaleYProperty, a2);
        }

        // drag stays set until the glide finishes, so the magnification loop keeps
        // skipping this tile and does not overwrite its transform mid-flight.
        dragSettle = drag;
        var order = newOrder;
        if (settleTimer != null) settleTimer.Stop();
        settleTimer = new DispatcherTimer();
        settleTimer.Interval = TimeSpan.FromMilliseconds(dur + 40);
        settleTimer.Tick += delegate {
          settleTimer.Stop();
          var info = dragSettle;
          if (info != null && info.item != null) {
            try {
              info.item.RenderTransform = new ScaleTransform(1.0, 1.0);
              info.item.RenderTransformOrigin = TileOrigin();
              info.item.Opacity = 1.0;
              Panel.SetZIndex(info.item, 0);
            } catch { }
          }
          if (order != null && order.Count > 0) {
            pinnedOrder.Clear();
            pinnedOrder.AddRange(order);
            SaveConfig();
          }
          dragSettle = null;
          drag = null;
          lastSig = null;
          UpdateBar();
        };
        settleTimer.Start();
      };
    }
  }
}
