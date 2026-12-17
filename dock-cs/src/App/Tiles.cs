using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using VioletDock.App;

// Port of Get-IconSource / New-Tile / Update-Bar.
namespace VioletDock {
  public static partial class Program {
    static readonly Dictionary<string, ImageSource> iconCache = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);
    static readonly List<string> pinnedOrder = new List<string>();
    static readonly Dictionary<string, FrameworkElement> pinnedTileMap = new Dictionary<string, FrameworkElement>();
    static readonly Dictionary<string, Grid> taskTileMap = new Dictionary<string, Grid>();

    static Brush GetBrush(string hex) {
      var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
      b.Freeze();
      return b;
    }

    sealed class ScrollAnim { public double from, to; public long t0; public bool vertical; }
    static ScrollAnim scrollAnim;
    static DispatcherTimer scrollTimer;

    /// <summary>Eases the bar's horizontal (default) or vertical scroll offset over
    /// AnimScrollMs; the axis matches the dock edge.</summary>
    static void AnimateScrollTo(double to) { AnimateScrollTo(to, false); }
    static void AnimateScrollToVertical(double to) { AnimateScrollTo(to, true); }
    static void AnimateScrollTo(double to, bool vertical) {
      if (scroll == null) return;
      var fromO = vertical ? scroll.VerticalOffset : scroll.HorizontalOffset;
      if (Math.Abs(fromO - to) < 1) return;
      var sa = new ScrollAnim();
      sa.from = fromO; sa.to = to; sa.t0 = NowMs(); sa.vertical = vertical;
      scrollAnim = sa;
      if (scrollTimer != null) scrollTimer.Stop();
      scrollTimer = new DispatcherTimer();
      scrollTimer.Interval = TimeSpan.FromMilliseconds(15);
      scrollTimer.Tick += delegate {
        var a = scrollAnim;
        if (a == null) return;
        var el = NowMs() - a.t0;
        var tt = Math.Min(1.0, el / (double)cfg.AnimScrollMs);
        var ease = 1 - Math.Pow(1 - tt, 3);
        if (scroll != null) {
          if (a.vertical) scroll.ScrollToVerticalOffset(a.from + (a.to - a.from) * ease);
          else scroll.ScrollToHorizontalOffset(a.from + (a.to - a.from) * ease);
        }
        if (tt >= 1.0) { scrollTimer.Stop(); scrollAnim = null; }
      };
      scrollTimer.Start();
    }
    /// <summary>Port of Get-IconSource: 256px shell icon, cached per executable.</summary>
    static ImageSource GetIconSource(string exePath) {
      if (string.IsNullOrEmpty(exePath)) return null;
      ImageSource cached;
      if (iconCache.TryGetValue(exePath, out cached)) return cached;

      IntPtr h = IntPtr.Zero;
      try {
        h = Icons.Jumbo(exePath);
        if (h == IntPtr.Zero) h = Icons.ForFile(exePath);
        if (h == IntPtr.Zero) return null;
        var src = Imaging.CreateBitmapSourceFromHIcon(h, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        src.Freeze();
        iconCache[exePath] = src;
        return src;
      } catch {
        return null;
      } finally {
        if (h != IntPtr.Zero) { try { Icons.DestroyIcon(h); } catch { } }
      }
    }

    static Border MakeBadge(int count, bool animate) {
      var badge = new Border();
      badge.Background = AccentBrush(0xE6);
      badge.CornerRadius = new CornerRadius((int)(cfg.BadgeH / 2));
      badge.MinWidth = cfg.BadgeH;
      badge.Height = cfg.BadgeH;
      badge.Padding = new Thickness(5, 0, 5, 0);
      badge.HorizontalAlignment = HorizontalAlignment.Right;
      badge.VerticalAlignment = VerticalAlignment.Top;
      var bt = new TextBlock();
      bt.Text = count.ToString();
      bt.FontSize = Math.Max(10, (int)Math.Round(cfg.IconSize * 0.22));
      bt.Foreground = GetBrush("#150C24");
      bt.HorizontalAlignment = HorizontalAlignment.Center;
      bt.VerticalAlignment = VerticalAlignment.Center;
      badge.Child = bt;
      var bs = new ScaleTransform(0.3, 0.3);
      badge.RenderTransform = bs;
      badge.RenderTransformOrigin = new Point(0.5, 0.5);
      if (animate) {
        var ba = new DoubleAnimation(0.3, 1.0, TimeSpan.FromMilliseconds(cfg.AnimBadgeMs * cfg.AnimScale));
        var ease = new BackEase();
        ease.EasingMode = EasingMode.EaseOut;
        ba.EasingFunction = ease;
        bs.BeginAnimation(ScaleTransform.ScaleXProperty, ba);
        bs.BeginAnimation(ScaleTransform.ScaleYProperty, ba);
      } else {
        bs.ScaleX = 1.0;
        bs.ScaleY = 1.0;
      }
      return badge;
    }

    static Ellipse MakeAttentionDot() {
      var dot = new Ellipse();
      dot.Width = 8;
      dot.Height = 8;
      dot.Fill = GetBrush("#FFB454");
      dot.HorizontalAlignment = HorizontalAlignment.Left;
      dot.VerticalAlignment = VerticalAlignment.Top;
      dot.Margin = new Thickness(2, 2, 0, 0);
      dot.RenderTransform = new ScaleTransform(1.0, 1.0);
      dot.RenderTransformOrigin = new Point(0.5, 0.5);
      var da = new DoubleAnimation(1.0, 0.25, TimeSpan.FromMilliseconds(Math.Max(200, cfg.AnimPulseMs / 2 * cfg.AnimScale)));
      da.AutoReverse = true;
      da.RepeatBehavior = RepeatBehavior.Forever;
      dot.BeginAnimation(UIElement.OpacityProperty, da);
      return dot;
    }
    /// <summary>Port of Update-Clock: the clock text is re-rendered from clockFormat.</summary>
    static void UpdateClock() {
      var host = win.FindName("ClockHost") as FrameworkElement;
      if (host != null) host.Visibility = cfg.ShowClock ? Visibility.Visible : Visibility.Collapsed;
      var clock = win.FindName("Clock") as TextBlock;
      if (clock == null) return;
      try { clock.Text = DateTime.Now.ToString(cfg.ClockFormat); } catch { }
    }

    static void UpdateTileTooltip(FrameworkElement tile, string title) {
      if (string.IsNullOrEmpty(title)) { tile.ToolTip = null; return; }
      var tip = tile.ToolTip as ToolTip;
      var box = tip != null ? tip.Content as Border : null;
      var tb = box != null ? box.Child as TextBlock : null;
      if (tb != null) { tb.Text = title; return; }
      tile.ToolTip = NewToolTip(title);
    }

    /// <summary>Port of New-ToolTip: the template is replaced, not just the colours,
    /// because the default chrome ignores Background on some themes.</summary>
    static ToolTip NewToolTip(string text) {
      if (string.IsNullOrEmpty(text)) return null;
      var box = new Border();
      box.Background = GlassBrush(0xF2);
      box.BorderBrush = AccentBrush(0x59);
      box.BorderThickness = new Thickness(1);
      box.CornerRadius = new CornerRadius(6);
      box.Padding = new Thickness(9, 5, 9, 5);
      var tb = new TextBlock();
      tb.Text = text;
      tb.FontSize = 12;
      tb.Foreground = GetBrush("#E6E0F5");
      box.Child = tb;

      var tmpl = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(
        "<ControlTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><ContentPresenter/></ControlTemplate>");
      var tip = new ToolTip();
      tip.Template = tmpl;
      tip.Content = box;
      tip.HasDropShadow = false;
      tip.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;
      tip.VerticalOffset = -4;
      return tip;
    }
    /// <summary>Port of New-Tile, including hover/preview, click, context menu and pin drag.</summary>
    static Grid NewTile(GroupInfo group, string pinPath) {
      var tile = new Grid();
      tile.Width = cfg.TileSize;
      tile.Height = cfg.TileSize;
      tile.Margin = TileMargin();
      tile.Cursor = System.Windows.Input.Cursors.Hand;
      tile.Background = Brushes.Transparent;
      tile.Tag = group;
      if (!string.IsNullOrEmpty(pinPath)) { tile.Uid = pinPath; AttachPinnedDrag(tile); }
      var tip = NewToolTip(group.title);
      if (tip != null) tile.ToolTip = tip;
      ToolTipService.SetInitialShowDelay(tile, 700);

      var scale = new ScaleTransform(1.0, 1.0);
      tile.RenderTransform = scale;
      tile.RenderTransformOrigin = TileOrigin();
      tile.HorizontalAlignment = HorizontalAlignment.Center;
      tile.VerticalAlignment = VerticalAlignment.Center;

      var img = GetIconSource(group.exe);
      if (img != null) {
        var pic = new Image();
        pic.Source = img;
        pic.Width = cfg.IconSize;
        pic.Height = cfg.IconSize;
        pic.Stretch = Stretch.Uniform;
        pic.HorizontalAlignment = HorizontalAlignment.Center;
        pic.VerticalAlignment = VerticalAlignment.Center;
        tile.Children.Add(pic);
      } else {
        var tb = new TextBlock();
        tb.Text = group.title.Length > 0 ? group.title.Substring(0, 1) : "?";
        tb.FontSize = cfg.IconSize * 0.6;
        tb.Foreground = GetBrush("#CFC8EA");
        tb.HorizontalAlignment = HorizontalAlignment.Center;
        tb.VerticalAlignment = VerticalAlignment.Center;
        tile.Children.Add(tb);
      }

      if (group.windows.Count > 1) {
        var badge = MakeBadge(group.windows.Count, true);
        tile.Children.Add(badge);
      }

      if (group.attention) {
        var dot = new Ellipse();
        dot.Width = 8;
        dot.Height = 8;
        dot.Fill = GetBrush("#FFB454");
        dot.HorizontalAlignment = HorizontalAlignment.Left;
        dot.VerticalAlignment = VerticalAlignment.Top;
        dot.Margin = new Thickness(2, 2, 0, 0);
        dot.RenderTransform = new ScaleTransform(1.0, 1.0);
        dot.RenderTransformOrigin = new Point(0.5, 0.5);
        var da = new DoubleAnimation(1.0, 0.25, TimeSpan.FromMilliseconds(Math.Max(200, cfg.AnimPulseMs / 2 * cfg.AnimScale)));
        da.AutoReverse = true;
        da.RepeatBehavior = RepeatBehavior.Forever;
        dot.BeginAnimation(UIElement.OpacityProperty, da);
        tile.Children.Add(dot);
      }

      var underline = new Rectangle();
      underline.Width = Math.Max(14, cfg.IconSize / 2);
      underline.Height = group.active ? 4 : 3;
      underline.RadiusX = 2;
      underline.RadiusY = 2;
      underline.Fill = AccentBrush(group.active ? (byte)0xE6 : (byte)0x80);
      underline.HorizontalAlignment = HorizontalAlignment.Center;
      underline.VerticalAlignment = VerticalAlignment.Bottom;
      underline.Margin = new Thickness(0, 0, 0, 4);
      tile.Children.Add(underline);

      if (group.allMinimized) {
        var oa = new DoubleAnimation(1.0, cfg.AnimMinOpacity, TimeSpan.FromMilliseconds(cfg.AnimFadeMs * cfg.AnimScale));
        var ease2 = new CubicEase();
        ease2.EasingMode = EasingMode.EaseOut;
        oa.EasingFunction = ease2;
        tile.BeginAnimation(UIElement.OpacityProperty, oa);
      }

      // Delay-then-open on the tile itself: this is the mechanism that works across the
      // separate preview window, unlike Popup placement targets.
      tile.MouseEnter += delegate(object s, System.Windows.Input.MouseEventArgs e) {
        if (!((s as FrameworkElement).Tag is GroupInfo)) return;
        // already showing this tile's panel: do not rebuild it on re-entry
        if (panelFor == s && panelShown) { hideAt = 0; return; }
        openTile = s as FrameworkElement;
        hoverAt = NowMs();
        if (openTimer != null) openTimer.Stop();

        // Warm the thumbnail cache during the hover delay. Capturing at open time blocked
        // the panel for 160ms per minimized window. Only the expensive path is warmed:
        // a visible window is captured with PrintWindow in a few ms.
        if (prefetchTimer != null) prefetchTimer.Stop();
        prefetchTimer = new DispatcherTimer();
        prefetchTimer.Interval = TimeSpan.FromMilliseconds(150);
        prefetchTimer.Tick += delegate {
          if (prefetchTimer != null) prefetchTimer.Stop();
          var pt = openTile;
          if (pt == null) return;
          var pg = pt.Tag as GroupInfo;
          if (pg == null) return;
          try {
            foreach (var pw in pg.windows) {
              if (pw.Minimized) GetThumbnail(pw.Handle);
            }
          } catch { }
        };
        prefetchTimer.Start();

        openTimer = new DispatcherTimer();
        openTimer.Interval = TimeSpan.FromMilliseconds(cfg.HoverDelayMs);
        openTimer.Tick += delegate {
          if (openTimer != null) openTimer.Stop();
          var tg = openTile;
          if (tg == null) return;

          // Re-check the cursor before opening: sweeping the pointer across the bar enters
          // several tiles in quick succession and each pending timer would otherwise still
          // fire, flashing a preview for every app passed over.
          int pcx = 0, pcy = 0;
          DockApi.CursorPos(ref pcx, ref pcy);
          if (FindTileAt(pcx, pcy) != tg) return;

          if (menu != null && menu.IsVisible) return;
          ShowPanel(tg, tg.Tag as GroupInfo);
        };
        openTimer.Start();
      };
      tile.MouseLeave += delegate(object s, System.Windows.Input.MouseEventArgs e) {
        if (openTimer != null) openTimer.Stop();
        hideAt = NowMs() + cfg.HideGraceMs;
      };
      // Port of the tile context menu: the first entry mirrors the taskbar (it carries
      // the app name and brings the app forward), then the window-level actions.
      tile.MouseRightButtonUp += delegate(object s, System.Windows.Input.MouseButtonEventArgs e) {
        e.Handled = true;
        var g = (s as FrameworkElement).Tag as GroupInfo;
        if (g == null) return;
        // The app menu and the preview panel do not coexist.
        menuFromRow = false;
        HidePanel();
        var items = new List<MenuItem2>();
        var appName = string.IsNullOrEmpty(g.exe) ? "Activate" : System.IO.Path.GetFileNameWithoutExtension(g.exe);
        items.Add(Item(appName, delegate(object d) {
          var gg = d as GroupInfo;
          if (gg == null) return;
          foreach (var w in gg.windows) { try { if (DockApi.Minimized(w.Handle)) DockApi.Restore(w.Handle); } catch { } }
          try { DockApi.Activate(gg.windows[0].Handle); } catch { }
        }, g));
        items.Add(Item("Move to this display", delegate(object d) {
          var gg = d as GroupInfo;
          if (gg == null) return;
          Log.Write("act move-group n=" + gg.windows.Count);
          foreach (var w in gg.windows) MoveWindowToThisDisplay(w.Handle);
        }, g));
        items.Add(Item("Minimize all", delegate(object d) {
          var gg = d as GroupInfo;
          if (gg == null) return;
          foreach (var w in gg.windows) { try { DockApi.Minimize(w.Handle); } catch { } }
        }, g));
        items.Add(Item("Close all", delegate(object d) {
          var gg = d as GroupInfo;
          if (gg == null) return;
          foreach (var w in gg.windows) { try { DockApi.Close(w.Handle); } catch { } }
        }, g));
        if (!string.IsNullOrEmpty(g.exe)) {
          items.Add(Item("Run as administrator", delegate(object d) {
            var p = d as string;
            if (!string.IsNullOrEmpty(p)) { try { DockApi.RunAs(p); } catch { } }
          }, g.exe));
        }
        if (!string.IsNullOrEmpty(g.exe)) {
          if (IsPinned(g.exe)) {
            items.Add(Item("Unpin from dock", delegate(object d) { RemovePinned(d as string); }, g.exe));
          } else {
            items.Add(Item("Pin to dock", delegate(object d) { AddPinnedApp(d as string); }, g.exe));
          }
        }
        int cx = 0, cy = 0;
        DockApi.CursorPos(ref cx, ref cy);
        ShowMenu(items, cx, cy);
      };
      tile.MouseLeftButtonUp += delegate(object s, System.Windows.Input.MouseButtonEventArgs e) {
        // A drag that just ended must not also activate the window.
        if (drag != null && drag.moved) return;
        var g = (s as FrameworkElement).Tag as GroupInfo;
        if (g == null || g.windows.Count == 0) return;
        // Single window: activate. Multi-window opens the preview panel, which is not
        // ported yet, so it falls back to activating the group's first window.
        if (g.windows.Count == 1) {
          DockApi.Activate(g.windows[0].Handle);
          HidePanel();
        } else {
          ShowPanel(s as FrameworkElement, g);
        }
      };
      return tile;
    }

    /// <summary>Port of Patch-Tile: update an existing tile in place.</summary>
    static void PatchTile(Grid tile, GroupInfo group) {
      tile.Tag = group;

      // underline: last child that is a Rectangle
      Rectangle ul = null;
      foreach (var ch in tile.Children) {
        var r = ch as Rectangle;
        if (r != null) ul = r;
      }
      if (ul != null) {
        ul.Fill = AccentBrush(group.active ? (byte)0xE6 : (byte)0x80);
        ul.Height = group.active ? 4 : 3;
      }
      UpdateTileTooltip(tile, group.title);

      // badge: first Border child
      Border existingBadge = null;
      foreach (var ch in tile.Children) {
        var b = ch as Border;
        if (b != null) { existingBadge = b; break; }
      }
      if (group.windows.Count > 1) {
        if (existingBadge != null) {
          var txt = existingBadge.Child as TextBlock;
          if (txt != null) txt.Text = group.windows.Count.ToString();
        } else {
          var badge = MakeBadge(group.windows.Count, true);
          tile.Children.Insert(Math.Max(0, tile.Children.Count - 1), badge);
        }
      } else if (existingBadge != null) {
        tile.Children.Remove(existingBadge);
      }

      // attention dot: first Ellipse child
      Ellipse existingDot = null;
      foreach (var ch in tile.Children) {
        var e = ch as Ellipse;
        if (e != null) { existingDot = e; break; }
      }
      if (group.attention && existingDot == null) {
        tile.Children.Insert(Math.Max(0, tile.Children.Count - 1), MakeAttentionDot());
      } else if (!group.attention && existingDot != null) {
        tile.Children.Remove(existingDot);
      }

      var targetOp = group.allMinimized ? cfg.AnimMinOpacity : 1.0;
      if (Math.Abs(tile.Opacity - targetOp) > 0.01) {
        var oa = new DoubleAnimation(tile.Opacity, targetOp, TimeSpan.FromMilliseconds(cfg.AnimFadeMs * cfg.AnimScale));
        var ease = new CubicEase();
        ease.EasingMode = EasingMode.EaseOut;
        oa.EasingFunction = ease;
        tile.BeginAnimation(UIElement.OpacityProperty, oa);
      }
    }

    /// <summary>Port of Update-Bar: pinned rebuild + diff update for the tasks section.</summary>
    static void UpdateBar() {
      try {
        if (!pinnedInit) {
          pinnedInit = true;
          pinnedOrder.Clear();
          pinnedOrder.AddRange(cfg.Pinned);
        }

        var groups = GetGroups();
        var sb = new System.Text.StringBuilder();
        foreach (var g in groups) {
          sb.Append(g.key).Append('|').Append(g.windows.Count).Append('|').Append(g.active).Append('|')
            .Append(g.attention).Append('|').Append(g.allMinimized).Append('|')
            .Append(g.title.Length).Append(':').Append(g.title).Append(';');
        }
        var sig = sb.ToString();
        if (sig == lastSig) return;
        lastSig = sig;

        // A window closing (the panel's own close button does exactly that) changes the
        // signature on the next tick. Hiding unconditionally there killed the panel the
        // user was still pointing at, which is why it vanished right after a close. Note:
        // this runs after the tiles were rebuilt, so panelFor may already be an orphaned
        // element; the decision therefore rests on the rows still present and the pointer
        // being inside the panel.
        var keepPanel = false;
        if (panelShown) {
          try {
            var rows2 = panelRows != null ? panelRows.Count : 0;
            int cx0 = 0, cy0 = 0;
            DockApi.CursorPos(ref cx0, ref cy0);
            var prect = GetWinRect(panel);
            if (rows2 > 0 && prect != null && InRect(cx0, cy0, prect)) keepPanel = true;
          } catch { }
        }
        if (!keepPanel) HidePanel();

        var pinSet = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var pp in pinnedOrder) if (!string.IsNullOrEmpty(pp)) pinSet[pp.ToLowerInvariant()] = true;

        var pinnedPanel = win.FindName("Pinned") as Panel;
        var tasksPanel = win.FindName("Tasks") as Panel;
        var sep = win.FindName("PinnedSep") as FrameworkElement;

        // ---- pinned section: rebuild (same as the script) ----
        if (pinnedPanel != null) {
          pinnedPanel.Children.Clear();
          pinnedTileMap.Clear();
          foreach (var path in pinnedOrder) {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) continue;
            GroupInfo match = null;
            foreach (var g in groups) {
              if (g.exe != null && string.Equals(g.exe, path, StringComparison.OrdinalIgnoreCase)) { match = g; break; }
            }
            if (match != null) {
              var tp = NewTile(match, path);
              pinnedPanel.Children.Add(tp);
              pinnedTileMap[path] = tp;
            } else {
              pinnedPanel.Children.Add(AddPinned(path));
            }
          }
        }

        // ---- tasks section: diff update ----
        var newGroups = new Dictionary<string, GroupInfo>();
        foreach (var g in groups) {
          if (g.exe != null && pinSet.ContainsKey(g.exe.ToLowerInvariant())) continue;
          newGroups[g.key] = g;
        }

        // remove tiles whose group disappeared: collapse width, fade, queue for removal
        var removed = new List<string>();
        foreach (var k in taskTileMap.Keys) if (!newGroups.ContainsKey(k)) removed.Add(k);
        foreach (var k in removed) {
          var tl = taskTileMap[k];
          taskTileMap.Remove(k);
          try {
            tl.IsHitTestVisible = false;
            tl.Tag = null;
            var verticalTile = IsVerticalDock();
            var wa = new DoubleAnimation(verticalTile ? tl.Height : tl.Width, 0.0, TimeSpan.FromMilliseconds(cfg.AnimWidthMs * cfg.AnimScale));
            var ease = new CubicEase();
            ease.EasingMode = EasingMode.EaseOut;
            wa.EasingFunction = ease;
            tl.BeginAnimation(verticalTile ? FrameworkElement.HeightProperty : FrameworkElement.WidthProperty, wa);
            var fa = new DoubleAnimation(tl.Opacity, 0.0, TimeSpan.FromMilliseconds(cfg.AnimFadeMs * cfg.AnimScale));
            tl.BeginAnimation(UIElement.OpacityProperty, fa);
            rmQueue.Add(new RemoveItem { tile = tl, panel = tasksPanel, at = NowMs() + (long)(cfg.AnimWidthMs * cfg.AnimScale) + 60 });
          } catch { }
        }

        foreach (var g in groups) {
          if (g.exe != null && pinSet.ContainsKey(g.exe.ToLowerInvariant())) continue;
          Grid existing;
          if (taskTileMap.TryGetValue(g.key, out existing)) {
            PatchTile(existing, g);
          } else {
            var tn = NewTile(g, null);
            if (tasksPanel != null) tasksPanel.Children.Add(tn);
            taskTileMap[g.key] = tn;
            // Grow the tile along the bar axis: horizontal docks animate width, vertical
            // docks animate height, so the icon and background expand together.
            var toOp = g.allMinimized ? cfg.AnimMinOpacity : 1.0;
            var verticalTile = IsVerticalDock();
            var toLen = verticalTile ? tn.Height : tn.Width;
            if (verticalTile) tn.Height = 0; else tn.Width = 0;
            tn.Opacity = 0;
            var wa = new DoubleAnimation(0.0, toLen, TimeSpan.FromMilliseconds(cfg.AnimWidthMs * cfg.AnimScale));
            var ease = new CubicEase();
            ease.EasingMode = EasingMode.EaseOut;
            wa.EasingFunction = ease;
            tn.BeginAnimation(verticalTile ? FrameworkElement.HeightProperty : FrameworkElement.WidthProperty, wa);
            var fa = new DoubleAnimation(0.0, toOp, TimeSpan.FromMilliseconds(cfg.AnimWidthMs * cfg.AnimScale));
            var ease2 = new CubicEase();
            ease2.EasingMode = EasingMode.EaseOut;
            fa.EasingFunction = ease2;
            tn.BeginAnimation(UIElement.OpacityProperty, fa);
          }
        }

        if (sep != null) {
          sep.Visibility = (pinnedPanel != null && pinnedPanel.Children.Count > 0 && tasksPanel != null && tasksPanel.Children.Count > 0)
            ? Visibility.Visible : Visibility.Collapsed;
        }

        // The painted surface follows the content.
        win.UpdateLayout();
        UpdateBgWidth();

        win.Dispatcher.BeginInvoke(new Action(delegate { SetBarFrame(0); }), DispatcherPriority.Background);
      } catch (Exception ex) {
        Log.Write("update bar failed: " + ex.Message);
      }
    }

    /// <summary>
    /// Port of the background-width sync: sum the laid-out widths so the surface tracks a
    /// tile's width animation instead of jumping to the final size. Width starts as NaN,
    /// and every comparison against NaN is false, which is why NaN is checked explicitly.
    /// </summary>
    static void UpdateBgWidth() {
      if (bgEl == null) return;
      var pinnedPanel = win.FindName("Pinned") as Panel;
      var tasksPanel = win.FindName("Tasks") as Panel;
      var vertical = IsVerticalDock();

      var lenDip = 20.0;
      var pc = pinnedPanel != null ? pinnedPanel.Children.Count : 0;
      var tc = tasksPanel != null ? tasksPanel.Children.Count : 0;
      if (pc > 0 && tc > 0) lenDip += 21;
      if (pinnedPanel != null) foreach (var c in pinnedPanel.Children) { var fe = c as FrameworkElement; if (fe != null) lenDip += (vertical ? fe.ActualHeight : fe.ActualWidth) + 4; }
      if (tasksPanel != null) foreach (var c in tasksPanel.Children) { var fe = c as FrameworkElement; if (fe != null) lenDip += (vertical ? fe.ActualHeight : fe.ActualWidth) + 4; }

      if (vertical) {
        var curH = bgEl.Height;
        if (lenDip > 24 && (double.IsNaN(curH) || Math.Abs(curH - lenDip) > 0.4)) bgEl.Height = lenDip;
        if (double.IsNaN(bgEl.Width) || Math.Abs(bgEl.Width - cfg.Height) > 0.4) bgEl.Width = cfg.Height;
      } else {
        var curW = bgEl.Width;
        if (lenDip > 24 && (double.IsNaN(curW) || Math.Abs(curW - lenDip) > 0.4)) bgEl.Width = lenDip;
        if (double.IsNaN(bgEl.Height) || Math.Abs(bgEl.Height - cfg.Height) > 0.4) bgEl.Height = cfg.Height;
      }
    }
    sealed class RemoveItem { public FrameworkElement tile; public Panel panel; public long at; }
    static readonly List<RemoveItem> rmQueue = new List<RemoveItem>();

    /// <summary>Drains tiles whose collapse animation finished (the script drains this
    /// from its render loop; the port drains it from the refresh timer).</summary>
    static void DrainRemoveQueue() {
      if (rmQueue.Count == 0) return;
      var now = NowMs();
      for (int i = rmQueue.Count - 1; i >= 0; i--) {
        var it = rmQueue[i];
        if (it.at > now) continue;
        try { if (it.panel != null) it.panel.Children.Remove(it.tile); } catch { }
        rmQueue.RemoveAt(i);
      }
    }
    static bool pinnedInit;
    static bool menuFromRow;
    static FrameworkElement openTile;
    static FrameworkElement panelFor;
    static DispatcherTimer openTimer;
    static DispatcherTimer prefetchTimer;
    static long hoverAt;

    /// <summary>Port of Add-Pinned: launcher tile for a pinned app that is not running.</summary>
    static Grid AddPinned(string path) {
      if (!System.IO.File.Exists(path)) return null;
      var name = System.IO.Path.GetFileNameWithoutExtension(path);
      var tile = new Grid();
      tile.Width = cfg.TileSize;
      tile.Height = cfg.TileSize;
      tile.Margin = TileMargin();
      tile.Cursor = System.Windows.Input.Cursors.Hand;
      tile.Background = Brushes.Transparent;
      tile.Tag = path;
      tile.Uid = path;
      var tip = NewToolTip(name);
      if (tip != null) tile.ToolTip = tip;
      tile.HorizontalAlignment = HorizontalAlignment.Center;
      tile.VerticalAlignment = VerticalAlignment.Center;
      tile.RenderTransform = new ScaleTransform(1.0, 1.0);
      tile.RenderTransformOrigin = TileOrigin();
      ToolTipService.SetInitialShowDelay(tile, 700);
      var img = GetIconSource(path);
      if (img != null) {
        var pic = new Image();
        pic.Source = img;
        pic.Width = cfg.IconSize;
        pic.Height = cfg.IconSize;
        pic.Stretch = Stretch.Uniform;
        pic.HorizontalAlignment = HorizontalAlignment.Center;
        pic.VerticalAlignment = VerticalAlignment.Center;
        tile.Children.Add(pic);
      }

      AttachPinnedDrag(tile);

      tile.MouseRightButtonUp += delegate(object s, System.Windows.Input.MouseButtonEventArgs e) {
        e.Handled = true;
        var pp = (s as FrameworkElement).Tag as string;
        menuFromRow = false;
        HidePanel();
        var items = new List<MenuItem2>();
        items.Add(Item("Open", delegate(object d) {
          var a = d as string;
          if (!string.IsNullOrEmpty(a)) { try { System.Diagnostics.Process.Start(a); } catch { } }
        }, pp));
        items.Add(Item("Open new window", delegate(object d) {
          var a = d as string;
          if (!string.IsNullOrEmpty(a)) { try { System.Diagnostics.Process.Start(a); } catch { } }
        }, pp));
        items.Add(Item("Run as administrator", delegate(object d) {
          var a = d as string;
          if (!string.IsNullOrEmpty(a)) { try { DockApi.RunAs(a); } catch { } }
        }, pp));
        items.Add(Item("Unpin", delegate(object d) { RemovePinned(d as string); }, pp));
        int mx = 0, cy = 0;
        DockApi.CursorPos(ref mx, ref cy);
        ShowMenu(items, mx, cy);
      };

      return tile;
    }
  }
}