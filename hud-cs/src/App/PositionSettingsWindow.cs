using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace VioletHud {
  /// <summary>General HUD settings window: placement, displays and background motion.</summary>
  public static class PositionSettingsWindow {
    static Window win;
    static SettingsController controller;

    public static void ShowOrActivate() {
      if (win != null && win.IsVisible) { win.Activate(); return; }
      try {
        controller = new SettingsController();
        win = controller.Build();
        win.Closed += (s, e) => { win = null; controller = null; };
        win.Show();
        win.Activate();
      } catch (Exception ex) {
        Log.Write("settings window failed: " + ex.Message);
      }
    }

    public static void CloseIfOpen() {
      try { win?.Close(); } catch { }
      win = null;
      controller = null;
    }

    internal static void RefreshDisplays(List<MonRect> monitors) => controller?.RefreshDisplays(monitors);

    sealed class SettingsController {
      static readonly FontFamily UiFont =
        new FontFamily("Segoe UI Variable Display, Segoe UI, Microsoft YaHei UI");
      static readonly Color Bg = Color.FromRgb(0x0B, 0x08, 0x13);
      static readonly Color SidebarBg = Color.FromRgb(0x12, 0x0D, 0x20);
      static readonly Color TextColor = Color.FromRgb(0xEC, 0xE9, 0xF6);
      static readonly Color DimColor = Color.FromRgb(0x9C, 0x93, 0xC4);
      static readonly Color FaintColor = Color.FromRgb(0x69, 0x61, 0x80);
      static readonly Color Accent = Color.FromRgb(0xA0, 0x6B, 0xFF);

      List<MonRect> monitors = HudApi.Monitors();
      StackPanel monitorList;
      HudPositionSettings draft;
      int selectedMonitor;
      int selectedPage;
      bool syncing;

      Slider scaleSlider, marginSlider, wavePeriodSlider, bgFpsSlider;
      TextBlock scaleValue, marginValue, summaryText, hintText;
      TextBlock wavePeriodValue, bgFpsValue, backgroundHint;
      ScrollViewer pageScroll;
      StackPanel pagePosition, pageBackground;

      readonly List<Border> monitorRows = new List<Border>();
      readonly List<TextBlock> monitorTexts = new List<TextBlock>();
      readonly List<Border> anchorRows = new List<Border>();
      readonly List<TextBlock> anchorTexts = new List<TextBlock>();
      readonly Border[] modeRows = new Border[2];
      readonly TextBlock[] modeTitles = new TextBlock[2];
      readonly TextBlock[] modeDescs = new TextBlock[2];
      readonly Border[] effectRows = new Border[3];
      readonly TextBlock[] effectTitles = new TextBlock[3];
      readonly TextBlock[] effectDescs = new TextBlock[3];
      readonly string[] effects = {
        HudBackgroundFactory.Waves, HudBackgroundFactory.Solid, HudBackgroundFactory.None,
      };
      readonly Border[] navRows = new Border[2];
      readonly TextBlock[] navTexts = new TextBlock[2];
      readonly string[] anchors = HudPlacement.AnchorKeys;

      public Window Build() {
        var win = new Window {
          Title = "Violet HUD 设置",
          Width = 920, Height = 820,
          MinWidth = 880, MinHeight = 760,
          ResizeMode = ResizeMode.NoResize,
          WindowStartupLocation = WindowStartupLocation.CenterScreen,
          Background = new SolidColorBrush(Bg),
          Foreground = new SolidColorBrush(TextColor),
          FontFamily = UiFont,
          ShowInTaskbar = true,
          Topmost = true,
        };
        win.PreviewKeyDown += (s, e) => {
          if (e.Key == Key.Escape) { win.Close(); e.Handled = true; }
        };

        var root = new Grid { Background = new SolidColorBrush(Bg) };
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
        root.ColumnDefinitions.Add(new ColumnDefinition());
        root.Children.Add(Sidebar());

        var main = new Grid { Margin = new Thickness(28, 22, 28, 18) };
        main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        pageScroll = new ScrollViewer {
          VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
          HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
          Background = new SolidColorBrush(Bg),
          Focusable = false,
        };
        var pages = new StackPanel { Orientation = Orientation.Vertical };
        pagePosition = BuildPositionPage();
        pageBackground = BuildBackgroundPage();
        pages.Children.Add(pagePosition);
        pages.Children.Add(pageBackground);
        pageScroll.Content = pages;
        Grid.SetRow(pageScroll, 0);
        main.Children.Add(pageScroll);

        var footer = BuildFooter(win);
        Grid.SetRow(footer, 1);
        main.Children.Add(footer);

        Grid.SetColumn(main, 1);
        root.Children.Add(main);
        win.Content = root;

        RefreshDisplays(monitors);
        SelectPage(0);
        return win;
      }

      Border Sidebar() {
        var side = new Border {
          Background = new SolidColorBrush(SidebarBg),
          BorderBrush = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)),
          BorderThickness = new Thickness(0, 0, 1, 0),
          Padding = new Thickness(18, 24, 18, 18),
        };
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var brand = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(4, 0, 0, 32) };
        var brandLine = new StackPanel { Orientation = Orientation.Horizontal };
        brandLine.Children.Add(new Border {
          Width = 8, Height = 8, CornerRadius = new CornerRadius(4),
          Background = new SolidColorBrush(Accent), Margin = new Thickness(0, 0, 8, 0),
          VerticalAlignment = VerticalAlignment.Center,
        });
        brandLine.Children.Add(Text("VIOLET", 14, TextColor, FontWeights.SemiBold));
        brand.Children.Add(brandLine);
        var brandSub = Text("HUD 控制面板", 10, FaintColor, FontWeights.Normal);
        brandSub.Margin = new Thickness(16, 4, 0, 0);
        brand.Children.Add(brandSub);
        Grid.SetRow(brand, 0);
        grid.Children.Add(brand);

        var nav = new StackPanel { Orientation = Orientation.Vertical };
        nav.Children.Add(NavRow("位置与屏幕", 0));
        nav.Children.Add(NavRow("背景与性能", 1));
        Grid.SetRow(nav, 1);
        grid.Children.Add(nav);

        var note = Text("更改即时生效\r\n并自动保存", 10, FaintColor, FontWeights.Normal);
        note.LineHeight = 17;
        Grid.SetRow(note, 3);
        grid.Children.Add(note);

        side.Child = grid;
        return side;
      }

      Border NavRow(string label, int index) {
        var tb = Text(label, 13, TextColor, FontWeights.Normal);
        var row = RowShell(tb);
        row.Margin = new Thickness(0, 0, 0, 6);
        row.MouseLeftButtonUp += (s, e) => {
          if (syncing) return;
          SelectPage(index);
        };
        navRows[index] = row;
        navTexts[index] = tb;
        return row;
      }

      StackPanel BuildPositionPage() {
        var page = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0, 0, 16, 0) };
        PageHeader(page, "位置与屏幕",
          "选择显示器、吸附方向和边距。HUD 大小同时决定可用的边框留白空间。");

        var monitorContent = new StackPanel { Orientation = Orientation.Vertical };
        monitorContent.Children.Add(SectionTitle("显示屏幕"));
        monitorList = new StackPanel { Orientation = Orientation.Vertical };
        monitorContent.Children.Add(new ScrollViewer {
          VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
          HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
          MaxHeight = 180,
          Margin = new Thickness(0, 8, 0, 0),
          Content = monitorList,
        });
        page.Children.Add(Card(monitorContent));

        var anchorContent = new StackPanel { Orientation = Orientation.Vertical };
        anchorContent.Children.Add(SectionTitle("吸附位置"));
        var anchorRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        for (int i = 0; i < anchors.Length; i++) {
          var tb = Text(HudPlacement.AnchorLabels[i], 12, TextColor, FontWeights.Normal);
          var row = RowShell(tb);
          row.Width = 126;
          row.Margin = new Thickness(i == 0 ? 0 : 8, 0, 0, 0);
          tb.HorizontalAlignment = HorizontalAlignment.Center;
          int index = i;
          row.MouseLeftButtonUp += (s, e) => {
            if (syncing) return;
            draft.Anchor = anchors[index];
            Apply();
          };
          anchorRows.Add(row);
          anchorTexts.Add(tb);
          anchorRow.Children.Add(row);
        }
        anchorContent.Children.Add(anchorRow);
        var anchorHint = Text("上 / 下：水平居中；左 / 右：垂直居中。", 11, DimColor, FontWeights.Normal);
        anchorHint.Margin = new Thickness(0, 8, 0, 0);
        anchorContent.Children.Add(anchorHint);
        page.Children.Add(Card(anchorContent));

        var sizeContent = new StackPanel { Orientation = Orientation.Vertical };
        sizeContent.Children.Add(RowLabel("HUD 大小", out scaleValue));
        scaleSlider = new Slider {
          Minimum = 25, Maximum = 100, SmallChange = 1, LargeChange = 5,
          TickFrequency = 1, IsSnapToTickEnabled = true,
          Margin = new Thickness(0, 6, 0, 0),
          VerticalAlignment = VerticalAlignment.Center,
        };
        scaleSlider.ValueChanged += (s, e) => {
          if (syncing) return;
          draft.ScalePercent = e.NewValue;
          Apply();
        };
        sizeContent.Children.Add(scaleSlider);
        var sizeHint = Text("100% 时铺满屏幕；缩小后才有空间设置边框距离。", 11, DimColor, FontWeights.Normal);
        sizeHint.Margin = new Thickness(0, 6, 0, 0);
        sizeHint.TextWrapping = TextWrapping.Wrap;
        sizeContent.Children.Add(sizeHint);
        page.Children.Add(Card(sizeContent));

        var marginContent = new StackPanel { Orientation = Orientation.Vertical };
        marginContent.Children.Add(RowLabel("距屏幕边缘", out marginValue));
        marginSlider = new Slider {
          Minimum = 0, Maximum = 0, SmallChange = 1, LargeChange = 10,
          TickFrequency = 1, IsSnapToTickEnabled = true,
          Margin = new Thickness(0, 6, 0, 0),
          VerticalAlignment = VerticalAlignment.Center,
        };
        marginSlider.ValueChanged += (s, e) => {
          if (syncing) return;
          draft.MarginDip = e.NewValue;
          Apply();
        };
        marginContent.Children.Add(marginSlider);
        hintText = Text("", 11, DimColor, FontWeights.Normal);
        hintText.Margin = new Thickness(0, 6, 0, 0);
        hintText.TextWrapping = TextWrapping.Wrap;
        marginContent.Children.Add(hintText);
        page.Children.Add(Card(marginContent));

        summaryText = Text("", 11, DimColor, FontWeights.Normal);
        summaryText.Margin = new Thickness(0, 0, 0, 12);
        page.Children.Add(summaryText);
        return page;
      }

      StackPanel BuildBackgroundPage() {
        var page = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0, 0, 16, 0) };
        PageHeader(page, "背景与性能",
          "背景与 HUD 前景分层渲染，可独立替换背景效果；下面控制背景刷新与开销。");

        var effectContent = new StackPanel { Orientation = Orientation.Vertical };
        effectContent.Children.Add(SectionTitle("背景效果"));
        var effectGrid = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        for (int i = 0; i < 3; i++) effectGrid.ColumnDefinitions.Add(new ColumnDefinition());
        string[] effectLabel = { "OS Waves", "纯色", "透明" };
        string[] effectDescription = { "波浪 + 呼吸光", "深紫纯色", "透出桌面 / 其他壁纸" };
        for (int i = 0; i < 3; i++) {
          var title = Text(effectLabel[i], 13, TextColor, FontWeights.SemiBold);
          var desc = Text(effectDescription[i], 11, DimColor, FontWeights.Normal);
          desc.Margin = new Thickness(0, 4, 0, 0);
          var content = new StackPanel { Orientation = Orientation.Vertical };
          content.Children.Add(title);
          content.Children.Add(desc);
          var tile = RowShell(content);
          tile.Padding = new Thickness(12, 12, 12, 12);
          tile.Margin = new Thickness(i == 0 ? 0 : 4, 0, i == 2 ? 0 : 4, 0);
          int index = i;
          tile.MouseLeftButtonUp += (s, e) => {
            if (syncing) return;
            draft.BackgroundEffect = effects[index];
            Apply();
          };
          effectRows[i] = tile;
          effectTitles[i] = title;
          effectDescs[i] = desc;
          Grid.SetColumn(tile, i);
          effectGrid.Children.Add(tile);
        }
        effectContent.Children.Add(effectGrid);
        var effectHint = Text("背景层可独立替换；透明模式会去掉背景层，仅保留 HUD 前景。",
          11, DimColor, FontWeights.Normal);
        effectHint.Margin = new Thickness(0, 8, 0, 0);
        effectHint.TextWrapping = TextWrapping.Wrap;
        effectContent.Children.Add(effectHint);
        page.Children.Add(Card(effectContent));

        var modeContent = new StackPanel { Orientation = Orientation.Vertical };
        modeContent.Children.Add(SectionTitle("背景模式"));
        var modeGrid = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        modeGrid.ColumnDefinitions.Add(new ColumnDefinition());
        modeGrid.ColumnDefinitions.Add(new ColumnDefinition());
        string[] modeLabel = { "动态", "静态" };
        string[] modeDescription = { "波浪缓动 + 呼吸光", "画面固定，不刷新背景" };
        for (int i = 0; i < 2; i++) {
          var title = Text(modeLabel[i], 13, TextColor, FontWeights.SemiBold);
          var desc = Text(modeDescription[i], 11, DimColor, FontWeights.Normal);
          desc.Margin = new Thickness(0, 4, 0, 0);
          var content = new StackPanel { Orientation = Orientation.Vertical };
          content.Children.Add(title);
          content.Children.Add(desc);
          var tile = RowShell(content);
          tile.Margin = new Thickness(i == 0 ? 0 : 6, 0, i == 0 ? 6 : 0, 0);
          tile.Padding = new Thickness(14, 12, 14, 12);
          int index = i;
          tile.MouseLeftButtonUp += (s, e) => {
            if (syncing) return;
            if (draft.BackgroundEffect != HudBackgroundFactory.Waves) return;
            draft.BackgroundStatic = index == 1;
            Apply();
          };
          modeRows[i] = tile;
          modeTitles[i] = title;
          modeDescs[i] = desc;
          Grid.SetColumn(tile, i);
          modeGrid.Children.Add(tile);
        }
        modeContent.Children.Add(modeGrid);
        var modeHint = Text("静态模式会同时停止波浪和呼吸光；速度和帧率设置会保留，切回动态后继续生效。",
          11, DimColor, FontWeights.Normal);
        modeHint.Margin = new Thickness(0, 8, 0, 0);
        modeHint.TextWrapping = TextWrapping.Wrap;
        modeContent.Children.Add(modeHint);
        page.Children.Add(Card(modeContent));

        var paramsContent = new StackPanel { Orientation = Orientation.Vertical };
        var paramsTitle = SectionTitle("波浪与刷新");
        paramsTitle.Margin = new Thickness(0, 0, 0, 12);
        paramsContent.Children.Add(paramsTitle);

        paramsContent.Children.Add(RowLabel("波浪周期", out wavePeriodValue));
        wavePeriodSlider = new Slider {
          Minimum = HudPositionSettings.MinWavePeriodSeconds,
          Maximum = HudPositionSettings.MaxWavePeriodSeconds,
          SmallChange = 30, LargeChange = 120,
          TickFrequency = 30, IsSnapToTickEnabled = true,
          Margin = new Thickness(0, 6, 0, 0),
          VerticalAlignment = VerticalAlignment.Center,
        };
        wavePeriodSlider.ValueChanged += (s, e) => {
          if (syncing) return;
          draft.WavePeriodSeconds = e.NewValue;
          Apply();
        };
        paramsContent.Children.Add(wavePeriodSlider);
        var waveHint = Text("数值越大越慢；默认 600 秒一圈（10 分钟）。下波按比例同步放慢。",
          11, DimColor, FontWeights.Normal);
        waveHint.Margin = new Thickness(0, 6, 0, 14);
        waveHint.TextWrapping = TextWrapping.Wrap;
        paramsContent.Children.Add(waveHint);

        paramsContent.Children.Add(RowLabel("背景刷新率", out bgFpsValue));
        bgFpsSlider = new Slider {
          Minimum = HudPositionSettings.MinBackgroundFps,
          Maximum = HudPositionSettings.MaxBackgroundFps,
          SmallChange = 1, LargeChange = 5,
          TickFrequency = 1, IsSnapToTickEnabled = true,
          Margin = new Thickness(0, 6, 0, 0),
          VerticalAlignment = VerticalAlignment.Center,
        };
        bgFpsSlider.ValueChanged += (s, e) => {
          if (syncing) return;
          draft.BackgroundFps = (int)Math.Round(e.NewValue);
          Apply();
        };
        paramsContent.Children.Add(bgFpsSlider);
        backgroundHint = Text("", 11, DimColor, FontWeights.Normal);
        backgroundHint.Margin = new Thickness(0, 6, 0, 0);
        backgroundHint.TextWrapping = TextWrapping.Wrap;
        paramsContent.Children.Add(backgroundHint);
        page.Children.Add(Card(paramsContent));

        var info = Text("提示：纯色与透明不参与波浪动画。OS Waves 的波浪与呼吸光共用同一个刷新时钟；优先降低 GPU 时，可用“静态”或保持低刷新率。透明背景需要逐像素合成，GPU 开销通常高于不透明背景。",
          11, DimColor, FontWeights.Normal);
        info.TextWrapping = TextWrapping.Wrap;
        info.Margin = new Thickness(4, 0, 4, 12);
        page.Children.Add(info);
        return page;
      }

      void PageHeader(StackPanel page, string title, string subtitle) {
        page.Children.Add(Text(title, 24, TextColor, FontWeights.SemiBold));
        var sub = Text(subtitle, 12, DimColor, FontWeights.Normal);
        sub.Margin = new Thickness(0, 6, 0, 18);
        sub.TextWrapping = TextWrapping.Wrap;
        page.Children.Add(sub);
      }

      TextBlock SectionTitle(string text) => Text(text, 13, TextColor, FontWeights.SemiBold);

      Border BuildFooter(Window owner) {
        var footer = new Border {
          BorderBrush = new SolidColorBrush(Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF)),
          BorderThickness = new Thickness(0, 1, 0, 0),
          Margin = new Thickness(0, 8, 0, 0),
          Padding = new Thickness(0, 14, 0, 0),
        };
        var grid = new Grid();
        grid.Children.Add(Text("修改会立即应用并自动保存。", 11, DimColor, FontWeights.Normal));
        var close = new Border {
          Width = 96, Height = 34, CornerRadius = new CornerRadius(9),
          Background = new SolidColorBrush(Accent), BorderBrush = new SolidColorBrush(Accent),
          BorderThickness = new Thickness(1), Cursor = Cursors.Hand,
          HorizontalAlignment = HorizontalAlignment.Right,
          Child = Text("完成", 12, Color.FromRgb(0x15, 0x0C, 0x24), FontWeights.SemiBold),
        };
        ((TextBlock)close.Child).HorizontalAlignment = HorizontalAlignment.Center;
        ((TextBlock)close.Child).VerticalAlignment = VerticalAlignment.Center;
        close.MouseLeftButtonUp += (s, e) => owner.Close();
        grid.Children.Add(close);
        footer.Child = grid;
        return footer;
      }

      public void RefreshDisplays(List<MonRect> displays) {
        monitors = displays;
        monitorRows.Clear();
        monitorTexts.Clear();
        monitorList.Children.Clear();
        if (monitors.Count == 0)
          monitorList.Children.Add(Text("没有检测到显示器", 12, DimColor, FontWeights.Normal));
        for (int i = 0; i < monitors.Count; i++) {
          var monitor = monitors[i];
          string label = $"屏幕 {i + 1} · {monitor.Width}×{monitor.Height} · {monitor.Scale * 100:0}%";
          if (monitor.Primary) label += " · 主屏";
          var title = Text(label, 12, TextColor, FontWeights.Normal);
          var row = RowShell(title);
          row.MouseLeftButtonUp += (s, e) => {
            if (syncing) return;
            draft.MonitorId = monitor.Id;
            draft.MonitorIndex = -1;
            Apply();
          };
          monitorRows.Add(row);
          monitorTexts.Add(title);
          monitorList.Children.Add(row);
        }
        SyncWith(Program.GetPositionSettings());
      }

      void SelectPage(int index) {
        selectedPage = index == 1 ? 1 : 0;
        if (pagePosition != null) {
          pagePosition.Visibility = selectedPage == 0 ? Visibility.Visible : Visibility.Collapsed;
          pageBackground.Visibility = selectedPage == 1 ? Visibility.Visible : Visibility.Collapsed;
        }
        pageScroll?.ScrollToTop();
        for (int i = 0; i < navRows.Length; i++) StyleNav(navRows[i], navTexts[i], i == selectedPage);
      }

      void Apply() {
        if (syncing) return;
        draft.WavePeriodSeconds = wavePeriodSlider.Value;
        draft.BackgroundFps = (int)Math.Round(bgFpsSlider.Value);
        var applied = Program.ApplyPositionSettings(draft);
        SyncWith(applied);
      }

      void SyncWith(HudPositionSettings applied) {
        syncing = true;
        draft = applied.Clone();
        selectedMonitor = HudPlacement.SelectMonitor(monitors, draft);
        scaleSlider.Value = draft.ScalePercent;
        scaleValue.Text = $"{draft.ScalePercent:0}%";
        double maxMargin = selectedMonitor >= 0
          ? HudPlacement.MaxMarginDip(monitors[selectedMonitor], draft) : 0;
        marginSlider.Maximum = Math.Max(0, maxMargin);
        double margin = Math.Max(0, Math.Min(maxMargin, draft.MarginDip));
        marginSlider.Value = margin;
        marginSlider.IsEnabled = maxMargin > 0.01;
        marginValue.Text = $"{margin:0} px";
        hintText.Text = maxMargin <= 0.01
          ? "当前大小已铺满这个方向；先调小 HUD 大小，才能设置边框距离。"
          : $"当前最多可留 {maxMargin:0} px。";

        wavePeriodSlider.Value = Math.Max(wavePeriodSlider.Minimum,
          Math.Min(wavePeriodSlider.Maximum, draft.WavePeriodSeconds));
        wavePeriodValue.Text = $"{draft.WavePeriodSeconds:0} 秒";
        bgFpsSlider.Value = Math.Max(bgFpsSlider.Minimum,
          Math.Min(bgFpsSlider.Maximum, draft.BackgroundFps));
        bgFpsValue.Text = $"{draft.BackgroundFps} fps";
        bool isStatic = draft.BackgroundStatic;
        bool osWaves = draft.BackgroundEffect == HudBackgroundFactory.Waves;
        wavePeriodSlider.IsEnabled = osWaves && !isStatic;
        bgFpsSlider.IsEnabled = osWaves && !isStatic;
        for (int i = 0; i < 2; i++) {
          modeRows[i].IsEnabled = osWaves;
          modeRows[i].Opacity = osWaves ? 1.0 : 0.45;
        }
        backgroundHint.Text = !osWaves
          ? "当前背景效果没有动画参数；切换到 OS Waves 后可继续调节。"
          : isStatic
            ? "静态模式：背景不刷新；参数保留，切回动态后继续生效。"
            : "动态模式：每秒刷新次数越少，GPU 占用越低。默认 1 fps 为低占用档。";

        if (selectedMonitor >= 0) {
          var wr = HudPlacement.WindowRect(monitors[selectedMonitor], draft, out _);
          var m = monitors[selectedMonitor];
          summaryText.Text = $"当前窗口：{wr.Width}×{wr.Height} px  ·  屏幕：{m.Width}×{m.Height} px @{m.Scale * 100:0}%";
        } else summaryText.Text = "";
        RefreshChoices();
        syncing = false;
      }

      void RefreshChoices() {
        for (int i = 0; i < monitorRows.Count; i++) StyleChoice(monitorRows[i], monitorTexts[i], i == selectedMonitor);
        for (int i = 0; i < anchorRows.Count; i++) StyleChoice(anchorRows[i], anchorTexts[i], anchors[i] == draft.Anchor);
        for (int i = 0; i < 3; i++) {
          bool selected = effects[i] == draft.BackgroundEffect;
          StyleChoice(effectRows[i], effectTitles[i], selected);
          StyleChoice(effectRows[i], effectDescs[i], selected, true);
        }
        StyleChoice(modeRows[0], modeTitles[0], !draft.BackgroundStatic);
        StyleChoice(modeRows[1], modeTitles[1], draft.BackgroundStatic);
        StyleChoice(modeRows[0], modeDescs[0], !draft.BackgroundStatic, true);
        StyleChoice(modeRows[1], modeDescs[1], draft.BackgroundStatic, true);
      }

      void StyleChoice(Border row, TextBlock text, bool selected, bool description = false) {
        row.Background = new SolidColorBrush(selected
          ? Color.FromArgb(0x44, Accent.R, Accent.G, Accent.B)
          : Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF));
        row.BorderBrush = new SolidColorBrush(selected
          ? Color.FromArgb(0x99, Accent.R, Accent.G, Accent.B)
          : Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
        text.Foreground = new SolidColorBrush(description
          ? (selected ? DimColor : FaintColor)
          : (selected ? TextColor : DimColor));
      }

      void StyleNav(Border row, TextBlock text, bool selected) {
        if (row == null) return;
        row.Background = new SolidColorBrush(selected
          ? Color.FromArgb(0x38, Accent.R, Accent.G, Accent.B)
          : Color.FromArgb(0x00, 0, 0, 0));
        row.BorderBrush = new SolidColorBrush(selected
          ? Color.FromArgb(0x88, Accent.R, Accent.G, Accent.B)
          : Color.FromArgb(0x00, 0, 0, 0));
        text.Foreground = new SolidColorBrush(selected ? TextColor : DimColor);
      }

      Border RowShell(UIElement child) => new Border {
        Padding = new Thickness(12, 8, 12, 8),
        CornerRadius = new CornerRadius(9),
        BorderThickness = new Thickness(1),
        Background = new SolidColorBrush(Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF)),
        BorderBrush = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)),
        Cursor = Cursors.Hand,
        Child = child,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        Margin = new Thickness(0, 0, 0, 6),
      };

      Border Card(UIElement child) => new Border {
        Background = new SolidColorBrush(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF)),
        BorderBrush = new SolidColorBrush(Color.FromArgb(0x1E, 0xFF, 0xFF, 0xFF)),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(14),
        Padding = new Thickness(16),
        Margin = new Thickness(0, 0, 0, 12),
        Child = child,
      };

      Grid RowLabel(string label, out TextBlock value) {
        var grid = new Grid();
        var title = Text(label, 13, TextColor, FontWeights.SemiBold);
        title.HorizontalAlignment = HorizontalAlignment.Left;
        value = Text("", 12, TextColor, FontWeights.SemiBold);
        value.HorizontalAlignment = HorizontalAlignment.Right;
        grid.Children.Add(title);
        grid.Children.Add(value);
        return grid;
      }

      TextBlock Text(string text, double size, Color color, FontWeight weight) {
        var t = new TextBlock {
          Text = text, FontFamily = UiFont, FontSize = size,
          Foreground = new SolidColorBrush(color), FontWeight = weight,
        };
        Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
        return t;
      }
    }
  }
}
