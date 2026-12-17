using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using VioletDock.App;

// The settings window is a small, self-contained control panel. Every edit goes into a
// draft Config; the live bar/config remain untouched until "保存并应用" is pressed.
namespace VioletDock {
  public static partial class Program {
    static Window settingsWin;

    public static void ShowSettings() {
      if (settingsWin != null && settingsWin.IsVisible) {
        settingsWin.Activate();
        return;
      }
      try {
        HidePanel();
        HideMenu();
        var controller = new SettingsController(cfg.Clone());
        settingsWin = controller.CreateWindow();
        settingsWin.Show();
        int cx = 0, cy = 0;
        DockApi.CursorPos(ref cx, ref cy);
        var monitor = DockApi.MonitorAt(cx, cy);
        if (monitor == null) monitor = target;
        controller.AfterShow(monitor);
        Log.Write("settings opened");
      } catch (Exception ex) {
        Log.Write("settings failed: " + ex.Message);
      }
    }

    sealed class SettingsController {
      sealed class PageInfo {
        public string title;
        public string subtitle;
        public ScrollViewer scroll;
        public Border nav;
      }

      static readonly Color TextColor = Color.FromRgb(0xEA, 0xE5, 0xF7);
      static readonly Color DimColor = Color.FromRgb(0x9C, 0x93, 0xC4);
      static readonly Color ErrorColor = Color.FromRgb(0xFF, 0x7A, 0x8A);
      static readonly string[] AccentPalette = { "#A06BFF", "#4C9AFF", "#35D0BA", "#6EDB6E", "#FFB454", "#FF6B8A" };
      static readonly string[] TintPalette = { "#CC1A1230", "#CC12141B", "#CC0E2238", "#CC10251D", "#CC2B1A14" };

      readonly Config draft;
      readonly Color accent;
      readonly Color tint;
      readonly List<PageInfo> pages = new List<PageInfo>();
      readonly ImageSource[] previewIcons = new ImageSource[5];
      readonly List<Func<bool>> pendingColorCommits = new List<Func<bool>>();

      Window win;
      TextBlock titleText;
      TextBlock subtitleText;
      TextBlock statusText;
      StackPanel previewTiles;
      StackPanel previewInner;
      Border previewPill;
      TextBlock previewClock;
      Canvas positionCanvas;
      Border positionDockBar;
      TextBlock positionScreenLabel;
      int currentPage = -1;
      bool loading = true;
      bool dirty;

      public SettingsController(Config draft) {
        this.draft = draft;
        this.draft.Derive();
        accent = ParseColor(S("accent"), Color.FromRgb(0xA0, 0x6B, 0xFF));
        tint = ParseColor(S("tint"), Color.FromArgb(0xCC, 0x1A, 0x12, 0x30));

        var paths = new string[3];
        paths[0] = Environment.ProcessPath;
        paths[1] = System.IO.Path.Combine(Environment.SystemDirectory, "notepad.exe");
        paths[2] = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        for (int i = 0; i < paths.Length; i++) {
          if (!string.IsNullOrEmpty(paths[i])) {
            try { previewIcons[i] = GetIconSource(paths[i]); } catch { }
          }
        }
      }

      // ---- draft accessors -------------------------------------------------
      int I(string k) {
        try { return Convert.ToInt32(draft.Values[k], CultureInfo.InvariantCulture); } catch { return 0; }
      }
      double D(string k) {
        try { return Convert.ToDouble(draft.Values[k], CultureInfo.InvariantCulture); } catch { return 0; }
      }
      bool B(string k) { var o = draft.Values[k]; return o is bool && (bool)o; }
      string S(string k) { var o = draft.Values[k]; return o as string ?? ""; }

      static SolidColorBrush MakeBrush(Color c) {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
      }

      Color A(byte alpha) { return Color.FromArgb(alpha, accent.R, accent.G, accent.B); }
      Color G(byte alpha) { return Color.FromArgb(alpha, tint.R, tint.G, tint.B); }

      static string NormalizeColorText(string raw, bool withAlpha, out string normalized) {
        normalized = null;
        try {
          if (string.IsNullOrWhiteSpace(raw)) return null;
          var s = raw.Trim();
          if (s[0] != '#') s = "#" + s;
          var c = (Color)ColorConverter.ConvertFromString(s);
          normalized = ColorHex(c, withAlpha || c.A != 255);
          return normalized;
        } catch {
          return null;
        }
      }

      // ---- window ----------------------------------------------------------
      public Window CreateWindow() {
        win = new Window();
        win.WindowStyle = WindowStyle.None;
        win.AllowsTransparency = true;
        win.Background = Brushes.Transparent;
        win.Topmost = true;
        win.ShowInTaskbar = false;
        win.ResizeMode = ResizeMode.NoResize;
        win.SizeToContent = SizeToContent.Manual;
        win.WindowStartupLocation = WindowStartupLocation.Manual;
        win.Width = 940;
        win.Height = 640;
        win.ShowActivated = true;
        win.Title = "Violet Dock 设置";

        BuildPages();

        var rootGlass = new Border();
        rootGlass.CornerRadius = new CornerRadius(16);
        rootGlass.Background = MakeBrush(Color.FromArgb(0xFA, 0x10, 0x0C, 0x1E));
        rootGlass.BorderBrush = MakeBrush(A(0x4C));
        rootGlass.BorderThickness = new Thickness(1);
        rootGlass.Padding = new Thickness(12);

        var layout = new Grid();
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
        layout.ColumnDefinitions.Add(new ColumnDefinition());

        var sidebar = BuildSidebar();
        Grid.SetColumn(sidebar, 0);
        layout.Children.Add(sidebar);

        var right = new Grid();
        right.Margin = new Thickness(16, 2, 4, 2);
        right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        right.RowDefinitions.Add(new RowDefinition());
        right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = BuildHeader();
        Grid.SetRow(header, 0);
        right.Children.Add(header);

        // Page host: every page is a ScrollViewer; SelectPage toggles visibility.
        var pageHost = new Grid();
        Grid.SetRow(pageHost, 1);
        foreach (var p in pages) pageHost.Children.Add(p.scroll);
        right.Children.Add(pageHost);

        var footer = BuildFooter();
        Grid.SetRow(footer, 2);
        right.Children.Add(footer);

        Grid.SetColumn(right, 1);
        layout.Children.Add(right);
        rootGlass.Child = layout;
        win.Content = rootGlass;

        win.KeyDown += delegate(object s, KeyEventArgs e) {
          if (e.Key == Key.Escape) { win.Close(); e.Handled = true; }
          else if (e.Key == Key.S && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control) {
            Save(); e.Handled = true;
          }
        };
        win.Closed += delegate { settingsWin = null; };
        win.Loaded += delegate {
          SelectPage(currentPage < 0 ? 0 : currentPage);
        };

        loading = false;
        UpdatePreview();
        UpdatePositionPreview();
        SelectPage(0);
        return win;
      }

      public void AfterShow(MonRect monitor) {
        try {
          win.UpdateLayout();
          var h = new WindowInteropHelper(win).Handle;
          var sc = 1.0;
          var src = PresentationSource.FromVisual(win);
          if (src != null && src.CompositionTarget != null) sc = src.CompositionTarget.TransformToDevice.M11;
          if (sc <= 0) sc = 1.0;
          var pw = (int)Math.Round(win.ActualWidth * sc);
          var ph = (int)Math.Round(win.ActualHeight * sc);
          var x = monitor.L + (monitor.Width - pw) / 2;
          var y = monitor.T + (monitor.Height - ph) / 2;
          if (x < monitor.L + 8) x = monitor.L + 8;
          if (y < monitor.T + 8) y = monitor.T + 8;
          DockApi.Move(h, x, y);
          win.Left = x / sc;
          win.Top = y / sc;
          SelectPage(currentPage);
        } catch (Exception ex) {
          Log.Write("settings positioning failed: " + ex.Message);
        }
      }

      Border BuildSidebar() {
        var side = new Border();
        side.Background = MakeBrush(Color.FromArgb(0x66, 0x00, 0x00, 0x00));
        side.CornerRadius = new CornerRadius(13);
        side.Padding = new Thickness(14, 16, 14, 12);

        var sp = new StackPanel();
        var brand = Text("VIOLET DOCK", 10, A(0xD8), true);
        sp.Children.Add(brand);
        var title = Text("设置", 24, TextColor, true);
        title.Margin = new Thickness(0, 2, 0, 0);
        sp.Children.Add(title);
        var hint = Text("点选左侧分类，修改会先留在草稿里。", 11, DimColor, false);
        hint.TextWrapping = TextWrapping.Wrap;
        hint.Margin = new Thickness(0, 6, 0, 18);
        sp.Children.Add(hint);

        for (int i = 0; i < pages.Count; i++) {
          int index = i;
          var p = pages[i];
          var nav = new Border();
          nav.CornerRadius = new CornerRadius(9);
          nav.Padding = new Thickness(12, 9, 10, 9);
          nav.Margin = new Thickness(0, 2, 0, 2);
          nav.Cursor = Cursors.Hand;
          nav.Background = Brushes.Transparent;
          nav.BorderThickness = new Thickness(1);
          nav.BorderBrush = Brushes.Transparent;
          var row = new Grid();
          var label = Text(p.title, 13, TextColor, false);
          row.Children.Add(label);
          var chevron = Text("›", 15, DimColor, false);
          chevron.HorizontalAlignment = HorizontalAlignment.Right;
          row.Children.Add(chevron);
          nav.Child = row;
          nav.MouseEnter += delegate { if (index != currentPage) nav.Background = MakeBrush(Color.FromArgb(0x16, 255, 255, 255)); };
          nav.MouseLeave += delegate { if (index != currentPage) nav.Background = Brushes.Transparent; };
          nav.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { SelectPage(index); };
          p.nav = nav;
          sp.Children.Add(nav);
        }

        var spacer = new Border();
        spacer.Height = 1;
        spacer.Background = MakeBrush(Color.FromArgb(0x1F, 255, 255, 255));
        spacer.Margin = new Thickness(0, 18, 0, 12);
        sp.Children.Add(spacer);
        sp.Children.Add(Text("C# port · .NET 8 WPF", 10, DimColor, false));
        side.Child = sp;
        return side;
      }

      Grid BuildHeader() {
        var g = new Grid();
        g.Background = Brushes.Transparent;
        g.Margin = new Thickness(0, 2, 0, 0);
        g.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) {
          if (e.ButtonState == MouseButtonState.Pressed) { try { win.DragMove(); } catch { } }
        };
        var left = new StackPanel();
        titleText = Text("", 23, TextColor, true);
        left.Children.Add(titleText);
        subtitleText = Text("", 11, DimColor, false);
        subtitleText.Margin = new Thickness(0, 4, 0, 0);
        left.Children.Add(subtitleText);
        g.Children.Add(left);

        var close = new Border();
        close.Width = 32; close.Height = 30;
        close.CornerRadius = new CornerRadius(8);
        close.Background = MakeBrush(Color.FromArgb(0x14, 255, 255, 255));
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.VerticalAlignment = VerticalAlignment.Top;
        close.Cursor = Cursors.Hand;
        var xText = Text("✕", 12, TextColor, false);
        xText.HorizontalAlignment = HorizontalAlignment.Center;
        xText.VerticalAlignment = VerticalAlignment.Center;
        close.Child = xText;
        close.MouseEnter += delegate { close.Background = MakeBrush(A(0x38)); };
        close.MouseLeave += delegate { close.Background = MakeBrush(Color.FromArgb(0x14, 255, 255, 255)); };
        // Do not let the header's DragMove handler swallow the click: without this the
        // button starts a window drag on MouseDown and never receives MouseUp.
        close.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; };
        close.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; win.Close(); };
        g.Children.Add(close);
        return g;
      }

      Grid BuildFooter() {
        var g = new Grid();
        g.Margin = new Thickness(0, 8, 0, 2);
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        statusText = Text("尚无更改", 11, DimColor, false);
        statusText.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(statusText);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = MakeButton("取消", 76, false, delegate { win.Close(); });
        cancel.Margin = new Thickness(0, 0, 8, 0);
        buttons.Children.Add(cancel);
        var save = MakeButton("保存并应用", 112, true, Save);
        buttons.Children.Add(save);
        Grid.SetColumn(buttons, 1);
        g.Children.Add(buttons);
        return g;
      }

      // ---- page assembly ---------------------------------------------------
      void BuildPages() {
        var pos = new StackPanel();
        pos.Children.Add(BuildPositionPreviewCard());
        var edgeRows = new List<UIElement>();
        edgeRows.Add(SegmentedField("edge", "吸附边缘", "选择 Dock 停留的屏幕边缘；左右边缘会自动切换为竖向布局。", new string[] { "top", "bottom", "left", "right" }, new string[] { "↑ 顶部", "↓ 底部", "← 左侧", "→ 右侧" }, UpdatePositionAndDirty));
        edgeRows.Add(MonitorField("monitor", "显示屏幕", "自动会优先使用非主显示器；也可以固定到某台显示器。", UpdatePositionAndDirty));
        pos.Children.Add(MakeCard("屏幕与边缘", "切换后会立即重排 Dock，并保留当前主题和动画设置。", edgeRows));
        var offsetRows = new List<UIElement>();
        offsetRows.Add(SliderField("edgeOffset", "离边缘距离", "Dock 玻璃外沿到所选屏幕边缘的距离。", 0, 120, 1, true, "0", " px", UpdatePositionAndDirty));
        offsetRows.Add(SliderField("insetX", "两端留白", "栏体沿屏幕边缘方向两侧保留的空间。", 0, 200, 2, true, "0", " px", MarkDirty));
        pos.Children.Add(MakeCard("微调", "细调 Dock 贴边的距离和可用长度。", offsetRows));
        AddPage("位置", "吸附边缘、显示器与离边距离", pos);

        var acc = new StackPanel();
        acc.Children.Add(BuildPreviewCard());
        var colorRows = new List<UIElement>();
        colorRows.Add(ColorField("accent", "强调色", "选中状态、角标、菜单描边和滚动条都会使用这个颜色。", false, AccentPalette, UpdatePreviewAndDirty));
        colorRows.Add(ColorField("tint", "玻璃底色", "主栏和弹出面板的半透明背景色调；支持 AARRGGBB 透明度。", true, TintPalette, UpdatePreviewAndDirty));
        acc.Children.Add(MakeCard("颜色主题", "改动会即时显示在上方预览；保存后应用到整个 Dock。", colorRows));

        var sizeRows = new List<UIElement>();
        sizeRows.Add(SliderField("height", "栏体高度", "可见栏面的高度（像素）。", 48, 240, 2, true, "0", " px", UpdatePreviewAndDirty));
        sizeRows.Add(SliderField("tileSize", "图块大小", "每个应用图块的可点击区域。", 32, 160, 2, true, "0", " px", UpdatePreviewAndDirty));
        sizeRows.Add(SliderField("iconSize", "图标大小", "图标会被限制为不超过图块大小。", 16, 128, 2, true, "0", " px", UpdatePreviewAndDirty));
        acc.Children.Add(MakeCard("栏体尺寸", "修改后主栏会按新尺寸重新布局。", sizeRows));

        var clockRows = new List<UIElement>();
        clockRows.Add(ToggleField("showClock", "显示时钟", "在任务图块右侧显示当前时间。", UpdatePreviewAndDirty));
        clockRows.Add(TextField("clockFormat", "时间格式", "使用 .NET 日期格式，例如 HH:mm、HH:mm:ss 或 M月d日 HH:mm。", 150, UpdatePreviewAndDirty));
        acc.Children.Add(MakeCard("时钟", "不需要重启即可开关。", clockRows));
        AddPage("外观", "颜色、尺寸与时钟", acc);

        var behavior = new StackPanel();
        var hoverRows = new List<UIElement>();
        hoverRows.Add(SliderField("hoverDelayMs", "悬停延迟", "鼠标停在图块上多久后打开预览。", 0, 5000, 25, true, "0", " ms", MarkDirty));
        hoverRows.Add(SliderField("hideGraceMs", "离开宽限", "离开图块或面板后，延迟多久收起面板。", 0, 5000, 10, true, "0", " ms", MarkDirty));
        hoverRows.Add(SliderField("menuGraceMs", "菜单宽限", "鼠标离开菜单后保留多久，便于移入子项。", 0, 5000, 25, true, "0", " ms", MarkDirty));
        hoverRows.Add(SliderField("attentionSec", "提醒时长", "后台窗口标题变化后，橙色提醒点保留的时间。", 0, 3600, 1, true, "0", " s", MarkDirty));
        behavior.Children.Add(MakeCard("悬停与提醒", "控制交互节奏，不必反复试错改配置。", hoverRows));

        var hideRows = new List<UIElement>();
        hideRows.Add(ToggleField("hideOnFullscreen", "全屏时隐藏", "检测到当前显示器有全屏窗口时自动移出画面。", MarkDirty));
        hideRows.Add(ToggleField("hideOnMaximized", "最大化时隐藏", "最大化窗口也触发隐藏；适合只把 Dock 当成临时任务栏。", MarkDirty));
        behavior.Children.Add(MakeCard("自动隐藏", "副屏看视频或全屏游戏时可以自动让位。", hideRows));
        AddPage("行为", "悬停、提醒与自动隐藏", behavior);

        var thumbs = new StackPanel();
        var thumbRows = new List<UIElement>();
        thumbRows.Add(SliderField("thumbWidth", "缩略图宽度", "预览面板中每个窗口缩略图的宽度。", 96, 640, 10, true, "0", " px", MarkDirty));
        thumbRows.Add(SliderField("thumbHeight", "缩略图高度", "预览面板中每个窗口缩略图的高度。", 54, 360, 5, true, "0", " px", MarkDirty));
        thumbRows.Add(SliderField("thumbCacheMs", "缓存时长", "可见窗口的缩略图缓存时间；最小化窗口每次重新抓取。", 0, 60000, 250, true, "0", " ms", MarkDirty));
        thumbs.Children.Add(MakeCard("预览窗口", "下一次打开预览面板时生效。", thumbRows));
        AddPage("预览", "缩略图尺寸与缓存", thumbs);

        var anim = new StackPanel();
        var rateRows = new List<UIElement>();
        rateRows.Add(SegmentedField("animRate", "刷新方式", "vsync 跟随屏幕刷新；其它选项使用定时器步进。", new string[] { "vsync", "30", "60", "120", "unlimited" }, new string[] { "同步", "30", "60", "120", "不限" }, MarkDirty));
        rateRows.Add(SliderField("animScale", "动画总倍率", "所有动画时长乘以这个系数；1.0 为正常速度。", 0.1, 5.0, 0.05, false, "0.00", "×", MarkDirty));
        anim.Children.Add(MakeCard("驱动与速度", "让动画适配不同屏幕和机器。", rateRows));

        var magRows = new List<UIElement>();
        magRows.Add(SliderField("animHoverScale", "悬停放大倍数", "鼠标靠近时图块最大放大到多少。", 1.0, 2.5, 0.01, false, "0.00", "×", MarkDirty));
        magRows.Add(SliderField("animHoverRange", "放大影响范围", "鼠标距离图块中心多远内开始放大。", 0, 1000, 5, true, "0", " px", MarkDirty));
        magRows.Add(SliderField("animMinOpacity", "最小化透明度", "全部窗口最小化后图块的最低不透明度。", 0.1, 1.0, 0.02, false, "0.00", "", MarkDirty));
        anim.Children.Add(MakeCard("悬停放大", "让 Dock 的放大镜效果保持自然。", magRows));

        var timingRows = new List<UIElement>();
        timingRows.Add(SliderField("animWidthMs", "图块宽度过渡", "图块出现/消失时的宽度动画。", 0, 3000, 10, true, "0", " ms", MarkDirty));
        timingRows.Add(SliderField("animSlideMs", "全屏滑入滑出", "全屏隐藏和恢复时的滑动时长。", 0, 3000, 10, true, "0", " ms", MarkDirty));
        timingRows.Add(SliderField("animScrollMs", "横向滚动", "滚轮滚动的缓动时长。", 0, 3000, 10, true, "0", " ms", MarkDirty));
        timingRows.Add(SliderField("animFadeMs", "淡入淡出", "提示点和缩略图的渐显时间。", 0, 3000, 10, true, "0", " ms", MarkDirty));
        timingRows.Add(SliderField("animPulseMs", "提醒脉冲", "橙色提醒点的呼吸周期。", 100, 10000, 100, true, "0", " ms", MarkDirty));
        timingRows.Add(SliderField("animBadgeMs", "角标弹出", "窗口数量角标的弹出时间。", 0, 3000, 10, true, "0", " ms", MarkDirty));
        timingRows.Add(SliderField("magTickMs", "定时步进", "非 vsync 模式下的定时器间隔。", 1, 100, 1, true, "0", " ms", MarkDirty));
        anim.Children.Add(MakeCard("过渡时长", "各项动效的统一时间参数。", timingRows));
        AddPage("动画", "刷新方式、放大与过渡", anim);

        var advanced = new StackPanel();
        var fileRows = new List<UIElement>();
        var fileButtons = new StackPanel { Orientation = Orientation.Horizontal };
        var openCfg = MakeButton("打开配置文件", 128, false, delegate { try { Process.Start("notepad.exe", configPath); } catch { } });
        openCfg.Margin = new Thickness(0, 0, 8, 0);
        fileButtons.Children.Add(openCfg);
        var reload = MakeButton("重新加载 Dock", 128, false, delegate { RestartDock(); });
        fileButtons.Children.Add(reload);
        fileRows.Add(Row("配置文件", "高级排查入口。配置键有白名单，未知键会被忽略。", fileButtons));
        var exitBtn = MakeButton("退出 Dock", 128, false, delegate { ExitDock(); });
        fileRows.Add(Row("本次运行", "托盘图标右键也能退出；保存前不会改动当前配置文件。", exitBtn));
        advanced.Children.Add(MakeCard("配置与进程", "普通使用不需要打开 JSON 文件。", fileRows));

        var aboutRows = new List<UIElement>();
        aboutRows.Add(Row("运行环境", ".NET 8 · WPF · x64；窗口需要管理员权限才能操作其它进程的窗口。", new Border { Width = 1, Height = 1, Background = Brushes.Transparent }));
        aboutRows.Add(Row("设置应用方式", "保存会一次性写入 config.json，并即时刷新栏体、主题、时钟和已有图块。", new Border { Width = 1, Height = 1, Background = Brushes.Transparent }));
        advanced.Children.Add(MakeCard("关于", "Violet Dock C# port", aboutRows));
        AddPage("高级", "配置维护与进程控制", advanced);
      }

      void AddPage(string title, string subtitle, StackPanel content) {
        content.Margin = new Thickness(0, 0, 8, 0);
        var scroll = new ScrollViewer();
        scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        scroll.Margin = new Thickness(0, 8, 0, 4);
        scroll.Content = content;
        scroll.Visibility = Visibility.Collapsed;
        var p = new PageInfo();
        p.title = title; p.subtitle = subtitle; p.scroll = scroll;
        pages.Add(p);
      }

      void SelectPage(int index) {
        if (index < 0 || index >= pages.Count) return;
        currentPage = index;
        for (int i = 0; i < pages.Count; i++) {
          pages[i].scroll.Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
          var nav = pages[i].nav;
          if (nav == null) continue;
          if (i == index) {
            nav.Background = MakeBrush(A(0x2A));
            nav.BorderBrush = MakeBrush(A(0x80));
          } else {
            nav.Background = Brushes.Transparent;
            nav.BorderBrush = Brushes.Transparent;
          }
        }
        var cur = pages[index];
        if (titleText != null) titleText.Text = cur.title;
        if (subtitleText != null) subtitleText.Text = cur.subtitle;
        try {
          win.Dispatcher.BeginInvoke(new Action(delegate {
            try { StyleScrollViewer(cur.scroll, accent); } catch { }
          }), DispatcherPriority.Loaded);
        } catch { }
      }

      // ---- preview ---------------------------------------------------------
      Border BuildPreviewCard() {
        var card = new Border();
        card.Background = MakeBrush(Color.FromArgb(0x55, 0x00, 0x00, 0x00));
        card.CornerRadius = new CornerRadius(13);
        card.BorderThickness = new Thickness(1);
        card.BorderBrush = MakeBrush(Color.FromArgb(0x22, 255, 255, 255));
        card.Padding = new Thickness(14, 12, 14, 10);
        card.Height = 164;
        card.Margin = new Thickness(0, 2, 0, 10);

        var g = new Grid();
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition());
        var head = new Grid();
        head.Children.Add(Text("实时预览", 11, A(0xE6), true));
        var note = Text("仅预览外观；保存后才应用到真实 Dock", 10, DimColor, false);
        note.HorizontalAlignment = HorizontalAlignment.Right;
        head.Children.Add(note);
        g.Children.Add(head);

        previewPill = new Border();
        previewPill.CornerRadius = new CornerRadius(14);
        previewPill.BorderThickness = new Thickness(1);
        previewPill.HorizontalAlignment = HorizontalAlignment.Center;
        previewPill.VerticalAlignment = VerticalAlignment.Bottom;
        previewPill.Padding = new Thickness(10, 4, 10, 4);
        previewPill.Margin = new Thickness(0, 0, 0, 2);

        previewInner = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        previewTiles = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        previewInner.Children.Add(previewTiles);
        previewClock = Text("", 13, TextColor, false);
        previewClock.VerticalAlignment = VerticalAlignment.Center;
        previewClock.Margin = new Thickness(7, 0, 2, 0);
        previewInner.Children.Add(previewClock);
        previewPill.Child = previewInner;
        Grid.SetRow(previewPill, 1);
        g.Children.Add(previewPill);
        card.Child = g;
        return card;
      }

      LinearGradientBrush PreviewBrush(Color baseColor) {
        var top = Color.FromArgb(baseColor.A, baseColor.R, baseColor.G, baseColor.B);
        var bottom = Darken(baseColor, 0.52, baseColor.A);
        var b = new LinearGradientBrush(top, bottom, 90);
        b.Freeze();
        return b;
      }

      static bool IsVerticalEdgeValue(string edge) { return edge == "left" || edge == "right"; }

      void UpdatePreview() {
        if (previewPill == null) return;
        var a = ParseColor(S("accent"), accent);
        var t = ParseColor(S("tint"), tint);
        previewPill.Background = PreviewBrush(t);
        previewPill.BorderBrush = MakeBrush(Color.FromArgb(0x4C, a.R, a.G, a.B));
        var vertical = IsVerticalEdgeValue(S("edge"));
        previewInner.Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal;
        previewTiles.Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal;
        previewTiles.Children.Clear();
        previewClock.HorizontalAlignment = HorizontalAlignment.Center;
        previewClock.FontSize = vertical ? 9 : 13;
        previewClock.Margin = vertical ? new Thickness(0, 5, 0, 0) : new Thickness(7, 0, 2, 0);

        Action<int, double, double, Thickness> addCell = delegate(int idx, double tile, double icon, Thickness margin) {
          var cell = new Grid();
          cell.Width = tile; cell.Height = tile;
          cell.Margin = margin;
          if (previewIcons[idx] != null) {
            var img = new Image();
            img.Source = previewIcons[idx];
            img.Width = icon; img.Height = icon;
            img.HorizontalAlignment = HorizontalAlignment.Center;
            img.VerticalAlignment = VerticalAlignment.Center;
            cell.Children.Add(img);
          } else {
            var orb = new Ellipse();
            orb.Width = icon; orb.Height = icon;
            orb.Fill = MakeBrush(Color.FromArgb(0x99, a.R, a.G, a.B));
            orb.HorizontalAlignment = HorizontalAlignment.Center;
            orb.VerticalAlignment = VerticalAlignment.Center;
            cell.Children.Add(orb);
          }
          var bar = new Rectangle();
          bar.Width = Math.Max(6, tile * 0.32);
          bar.Height = idx == 0 ? 3 : 2;
          bar.RadiusX = 1; bar.RadiusY = 1;
          bar.Fill = MakeBrush(Color.FromArgb(idx == 0 ? (byte)0xE6 : (byte)0x80, a.R, a.G, a.B));
          bar.HorizontalAlignment = HorizontalAlignment.Center;
          bar.VerticalAlignment = VerticalAlignment.Bottom;
          bar.Margin = new Thickness(0, 0, 0, 2);
          cell.Children.Add(bar);
          previewTiles.Children.Add(cell);
        };

        if (!vertical) {
          previewPill.Width = double.NaN;
          previewPill.Padding = new Thickness(10, 4, 10, 4);
          previewPill.Height = Math.Max(36, Math.Min(74, 28 + I("height") * 0.20));
          var tile = Math.Max(22, Math.Min(52, I("tileSize") * 0.48));
          var icon = Math.Max(10, Math.Min(tile - 8, I("iconSize") * 0.48));
          for (int i = 0; i < 5; i++) addCell(i, tile, icon, new Thickness(2, 0, 2, 0));
        } else {
          previewPill.Height = double.NaN;
          previewPill.Padding = new Thickness(4, 8, 4, 8);
          previewPill.Width = Math.Max(46, Math.Min(72, 30 + (I("height") - 48) * 0.22));
          var tile = Math.Max(12, Math.Min(20, I("tileSize") * 0.30));
          var icon = Math.Max(8, Math.Min(tile - 6, I("iconSize") * 0.30));
          for (int i = 0; i < 4; i++) addCell(i, tile, icon, new Thickness(0, 2, 0, 2));
        }

        previewClock.Visibility = B("showClock") ? Visibility.Visible : Visibility.Collapsed;
        try { previewClock.Text = DateTime.Now.ToString(S("clockFormat")); }
        catch { previewClock.Text = "HH:mm"; }
      }

      void UpdatePreviewAndDirty() {
        UpdatePreview();
        MarkDirty();
      }

      void UpdatePositionAndDirty() {
        UpdatePreview();
        UpdatePositionPreview();
        MarkDirty();
      }

      Border BuildPositionPreviewCard() {
        var card = new Border();
        card.Background = MakeBrush(Color.FromArgb(0x55, 0x00, 0x00, 0x00));
        card.CornerRadius = new CornerRadius(13);
        card.BorderThickness = new Thickness(1);
        card.BorderBrush = MakeBrush(Color.FromArgb(0x22, 255, 255, 255));
        card.Padding = new Thickness(14, 12, 14, 10);
        card.Height = 170;
        card.Margin = new Thickness(0, 2, 0, 10);

        var g = new Grid();
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition());
        var head = new Grid();
        head.Children.Add(Text("位置预览", 11, A(0xE6), true));
        var note = Text("屏幕与边缘选择会即时预览；保存后应用到真实 Dock", 10, DimColor, false);
        note.HorizontalAlignment = HorizontalAlignment.Right;
        head.Children.Add(note);
        g.Children.Add(head);

        positionCanvas = new Canvas();
        positionCanvas.Width = 480;
        positionCanvas.Height = 120;
        positionCanvas.HorizontalAlignment = HorizontalAlignment.Center;
        positionCanvas.VerticalAlignment = VerticalAlignment.Bottom;

        var screen = new Border();
        screen.Width = 460; screen.Height = 106;
        screen.CornerRadius = new CornerRadius(10);
        screen.Background = MakeBrush(Color.FromArgb(0x55, 0x00, 0x00, 0x00));
        screen.BorderThickness = new Thickness(1);
        screen.BorderBrush = MakeBrush(Color.FromArgb(0x28, 255, 255, 255));
        positionScreenLabel = Text("", 11, DimColor, true);
        positionScreenLabel.HorizontalAlignment = HorizontalAlignment.Center;
        positionScreenLabel.VerticalAlignment = VerticalAlignment.Center;
        screen.Child = positionScreenLabel;
        Canvas.SetLeft(screen, 10);
        Canvas.SetTop(screen, 6);
        positionCanvas.Children.Add(screen);

        positionDockBar = new Border();
        positionDockBar.CornerRadius = new CornerRadius(4);
        positionDockBar.Height = 7;
        positionDockBar.Width = 260;
        positionCanvas.Children.Add(positionDockBar);

        Grid.SetRow(positionCanvas, 1);
        g.Children.Add(positionCanvas);
        card.Child = g;
        return card;
      }

      void UpdatePositionPreview() {
        if (positionCanvas == null || positionDockBar == null) return;
        var a = ParseColor(S("accent"), accent);
        var edge = S("edge");
        var vertical = IsVerticalEdgeValue(edge);
        var gap = Math.Min(14.0, Math.Max(0.0, I("edgeOffset") * 0.12));
        const double sx = 10, sy = 6, sw = 460, sh = 106, thick = 7;
        positionDockBar.Background = MakeBrush(Color.FromArgb(0xE6, a.R, a.G, a.B));
        if (vertical) {
          var bh = 62.0;
          positionDockBar.Width = thick;
          positionDockBar.Height = bh;
          Canvas.SetLeft(positionDockBar, edge == "left" ? sx + gap : sx + sw - gap - thick);
          Canvas.SetTop(positionDockBar, sy + (sh - bh) / 2.0);
        } else {
          var bw = 260.0;
          positionDockBar.Width = bw;
          positionDockBar.Height = thick;
          Canvas.SetLeft(positionDockBar, sx + (sw - bw) / 2.0);
          Canvas.SetTop(positionDockBar, edge == "top" ? sy + gap : sy + sh - gap - thick);
        }

        var monitors = DockApi.Monitors();
        var want = S("monitor");
        string label = "未检测到显示器";
        if (monitors != null && monitors.Count > 0) {
          int chosen = -1;
          if (!string.IsNullOrEmpty(want) && !string.Equals(want, "auto", StringComparison.OrdinalIgnoreCase)) {
            for (int i = 0; i < monitors.Count; i++) {
              if (!string.IsNullOrEmpty(monitors[i].Device) && string.Equals(monitors[i].Device, want, StringComparison.OrdinalIgnoreCase)) { chosen = i; break; }
            }
          }
          if (chosen < 0) {
            for (int i = 0; i < monitors.Count; i++) { if (!monitors[i].Primary) { chosen = i; break; } }
            if (chosen < 0) chosen = 0;
          }
          var m = monitors[chosen];
          label = "显示器 " + (chosen + 1) + " · " + m.Width + "×" + m.Height + (m.Primary ? " · 主屏" : " · 副屏");
        }
        positionScreenLabel.Text = label;
      }

      // ---- change tracking -------------------------------------------------
      void ShowDirtyStatus() {
        if (statusText == null) return;
        if (dirty) {
          statusText.Text = "● 有未保存的更改";
          statusText.Foreground = MakeBrush(A(0xE6));
        } else {
          statusText.Text = "尚无更改";
          statusText.Foreground = MakeBrush(DimColor);
        }
      }

      void MarkDirty() {
        if (loading) return;
        dirty = true;
        ShowDirtyStatus();
      }

      void Save() {
        try {
          // Commit/validate any pending text fields (colour hex boxes commit live, but an
          // invalid in-progress value must block Save instead of being silently ignored).
          foreach (var validate in pendingColorCommits) {
            if (!validate()) return;
          }
          draft.Derive();
          cfg.CopyValuesFrom(draft, false);
          cfg.Derive();
          if (!SaveConfig()) {
            SetError("保存失败，详情见 dock.log");
            return;
          }
          ApplyConfigChanges();
          Log.Write("settings saved");
          // Keep the window open so further tweaks can be made without reopening it.
          dirty = false;
          if (statusText != null) {
            statusText.Text = "已保存并应用";
            statusText.Foreground = MakeBrush(A(0xE6));
          }
        } catch (Exception ex) {
          Log.Write("settings save failed: " + ex.Message);
          SetError("保存失败: " + ex.Message);
        }
      }

      void SetError(string message) {
        if (statusText == null) return;
        statusText.Text = message;
        statusText.Foreground = MakeBrush(ErrorColor);
      }

      // ---- reusable UI pieces ---------------------------------------------
      static TextBlock Text(string text, double size, Color color, bool semibold) {
        var tb = new TextBlock();
        tb.Text = text ?? "";
        tb.FontSize = size;
        tb.Foreground = MakeBrush(color);
        if (semibold) tb.FontWeight = FontWeights.SemiBold;
        return tb;
      }

      Border Card(string title, string description, List<UIElement> rows) {
        var card = new Border();
        card.Background = MakeBrush(Color.FromArgb(0x66, 0x00, 0x00, 0x00));
        card.CornerRadius = new CornerRadius(13);
        card.BorderThickness = new Thickness(1);
        card.BorderBrush = MakeBrush(Color.FromArgb(0x18, 255, 255, 255));
        card.Padding = new Thickness(16, 14, 16, 12);
        card.Margin = new Thickness(0, 0, 0, 10);
        var sp = new StackPanel();
        sp.Children.Add(Text(title, 13, A(0xEE), true));
        if (!string.IsNullOrEmpty(description)) {
          var d = Text(description, 11, DimColor, false);
          d.TextWrapping = TextWrapping.Wrap;
          d.Margin = new Thickness(0, 3, 0, 4);
          sp.Children.Add(d);
        }
        for (int i = 0; i < rows.Count; i++) {
          if (i > 0) {
            var line = new Border();
            line.Height = 1;
            line.Background = MakeBrush(Color.FromArgb(0x14, 255, 255, 255));
            line.Margin = new Thickness(0, 3, 0, 3);
            sp.Children.Add(line);
          }
          sp.Children.Add(rows[i]);
        }
        card.Child = sp;
        return card;
      }

      Border MakeCard(string title, string description, List<UIElement> rows) { return Card(title, description, rows); }

      Grid Row(string title, string description, FrameworkElement control) {
        var g = new Grid();
        g.Margin = new Thickness(0, 4, 0, 4);
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel();
        left.Children.Add(Text(title, 12, TextColor, true));
        if (!string.IsNullOrEmpty(description)) {
          var d = Text(description, 11, DimColor, false);
          d.TextWrapping = TextWrapping.Wrap;
          d.Margin = new Thickness(0, 2, 16, 0);
          left.Children.Add(d);
        }
        g.Children.Add(left);
        if (control != null) {
          control.VerticalAlignment = VerticalAlignment.Center;
          Grid.SetColumn(control, 1);
          g.Children.Add(control);
        }
        return g;
      }

      UIElement ToggleField(string key, string title, string description, Action onChange) {
        var track = new Border();
        track.Width = 44; track.Height = 25;
        track.CornerRadius = new CornerRadius(13);
        track.BorderThickness = new Thickness(1);
        track.Cursor = Cursors.Hand;
        var knob = new Ellipse();
        knob.Width = 19; knob.Height = 19;
        knob.Fill = MakeBrush(Color.FromRgb(0xF4, 0xF1, 0xFA));
        var host = new Grid();
        host.Children.Add(knob);
        track.Child = host;

        Action refresh = delegate {
          bool on = B(key);
          track.Background = on ? MakeBrush(A(0xE6)) : MakeBrush(Color.FromArgb(0x30, 255, 255, 255));
          track.BorderBrush = on ? MakeBrush(A(0xAA)) : MakeBrush(Color.FromArgb(0x30, 255, 255, 255));
          knob.HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left;
          knob.VerticalAlignment = VerticalAlignment.Center;
          knob.Margin = on ? new Thickness(0, 0, 3, 0) : new Thickness(3, 0, 0, 0);
        };
        refresh();
        track.MouseLeftButtonUp += delegate {
          if (loading) return;
          draft.Values[key] = !B(key);
          refresh();
          if (onChange != null) onChange();
        };
        return Row(title, description, track);
      }

      UIElement SliderField(string key, string title, string description, double min, double max, double step, bool isInt, string format, string suffix, Action onChange) {
        double cur = isInt ? I(key) : D(key);
        var slider = new Slider();
        slider.Width = 232;
        slider.Minimum = min;
        slider.Maximum = max;
        slider.TickFrequency = step;
        slider.SmallChange = step;
        slider.LargeChange = Math.Max(step, step * 5);
        slider.IsSnapToTickEnabled = true;
        slider.Value = Math.Max(min, Math.Min(max, cur));
        slider.VerticalAlignment = VerticalAlignment.Center;

        var valueText = Text("", 11, TextColor, true);
        valueText.Width = 72;
        valueText.TextAlignment = TextAlignment.Right;
        valueText.VerticalAlignment = VerticalAlignment.Center;
        Action show = delegate {
          double v = isInt ? I(key) : D(key);
          valueText.Text = v.ToString(format, CultureInfo.InvariantCulture) + suffix;
        };
        show();
        slider.ValueChanged += delegate(object s, RoutedPropertyChangedEventArgs<double> e) {
          if (loading) return;
          if (isInt) draft.Values[key] = (int)Math.Round(e.NewValue);
          else draft.Values[key] = Math.Round(e.NewValue, 4);
          show();
          if (onChange != null) onChange();
        };
        var group = new StackPanel { Orientation = Orientation.Horizontal };
        group.Children.Add(slider);
        group.Children.Add(valueText);
        return Row(title, description, group);
      }

      UIElement SegmentedField(string key, string title, string description, string[] values, string[] labels, Action onChange) {
        var host = new Border();
        host.Background = MakeBrush(Color.FromArgb(0x55, 0x00, 0x00, 0x00));
        host.CornerRadius = new CornerRadius(9);
        host.Padding = new Thickness(3);
        host.BorderThickness = new Thickness(1);
        host.BorderBrush = MakeBrush(Color.FromArgb(0x18, 255, 255, 255));
        var buttons = new List<Border>();
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        Action refresh = delegate {
          var current = S(key);
          for (int i = 0; i < buttons.Count; i++) {
            bool on = string.Equals(current, values[i], StringComparison.OrdinalIgnoreCase);
            buttons[i].Background = on ? MakeBrush(A(0xE0)) : Brushes.Transparent;
            var tb = buttons[i].Child as TextBlock;
            if (tb != null) tb.Foreground = on ? MakeBrush(Color.FromRgb(0x15, 0x0C, 0x24)) : MakeBrush(DimColor);
          }
        };
        for (int i = 0; i < values.Length; i++) {
          int idx = i;
          var b = new Border();
          b.CornerRadius = new CornerRadius(7);
          b.Padding = new Thickness(9, 5, 9, 5);
          b.Cursor = Cursors.Hand;
          var tb = Text(labels[i], 11, DimColor, true);
          b.Child = tb;
          b.MouseLeftButtonUp += delegate {
            if (loading) return;
            draft.Values[key] = values[idx];
            refresh();
            if (onChange != null) onChange();
          };
          buttons.Add(b);
          sp.Children.Add(b);
        }
        host.Child = sp;
        refresh();
        return Row(title, description, host);
      }

      UIElement MonitorField(string key, string title, string description, Action onChange) {
        var monitors = DockApi.Monitors();
        var values = new List<string>();
        var labels = new List<string>();
        values.Add("auto");
        labels.Add("自动（优先副屏）");
        if (monitors != null) {
          for (int i = 0; i < monitors.Count; i++) {
            var m = monitors[i];
            if (string.IsNullOrEmpty(m.Device)) continue;
            values.Add(m.Device);
            labels.Add("显示器 " + (i + 1) + " · " + m.Width + "×" + m.Height + (m.Primary ? " · 主屏" : " · 副屏"));
          }
        }
        var current = S(key);
        bool found = false;
        for (int i = 0; i < values.Count; i++) if (string.Equals(values[i], current, StringComparison.OrdinalIgnoreCase)) { found = true; break; }
        if (!found && !string.IsNullOrEmpty(current)) {
          values.Add(current);
          labels.Add("未知显示器（当前配置）");
        }
        return ChoiceListField(key, title, description, values.ToArray(), labels.ToArray(), onChange);
      }

      UIElement ChoiceListField(string key, string title, string description, string[] values, string[] labels, Action onChange) {
        var host = new Border();
        host.Width = 300;
        host.Background = MakeBrush(Color.FromArgb(0x55, 0x00, 0x00, 0x00));
        host.CornerRadius = new CornerRadius(9);
        host.BorderThickness = new Thickness(1);
        host.BorderBrush = MakeBrush(Color.FromArgb(0x18, 255, 255, 255));
        host.Padding = new Thickness(3);
        var sp = new StackPanel();
        var rows = new List<Border>();
        var dots = new List<Ellipse>();
        var texts = new List<TextBlock>();
        Action refresh = delegate {
          var current = S(key);
          for (int i = 0; i < rows.Count; i++) {
            bool on = string.Equals(current, values[i], StringComparison.OrdinalIgnoreCase);
            rows[i].Background = on ? MakeBrush(A(0x28)) : Brushes.Transparent;
            dots[i].Fill = on ? MakeBrush(A(0xE6)) : Brushes.Transparent;
            dots[i].Stroke = on ? MakeBrush(A(0xE6)) : MakeBrush(DimColor);
            texts[i].Foreground = MakeBrush(on ? TextColor : DimColor);
            texts[i].FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
          }
        };
        for (int i = 0; i < values.Length; i++) {
          int idx = i;
          var row = new Border();
          row.CornerRadius = new CornerRadius(7);
          row.Padding = new Thickness(8, 5, 8, 5);
          row.Margin = new Thickness(0, 1, 0, 1);
          row.Cursor = Cursors.Hand;
          row.Background = Brushes.Transparent;
          var g = new Grid();
          g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
          g.ColumnDefinitions.Add(new ColumnDefinition());
          var dot = new Ellipse();
          dot.Width = 11; dot.Height = 11;
          dot.StrokeThickness = 1.5;
          dot.VerticalAlignment = VerticalAlignment.Center;
          g.Children.Add(dot);
          var label = Text(labels[i], 11, DimColor, false);
          label.Margin = new Thickness(8, 0, 0, 0);
          label.VerticalAlignment = VerticalAlignment.Center;
          Grid.SetColumn(label, 1);
          g.Children.Add(label);
          row.Child = g;
          row.MouseLeftButtonUp += delegate {
            if (loading) return;
            draft.Values[key] = values[idx];
            refresh();
            if (onChange != null) onChange();
          };
          dots.Add(dot);
          texts.Add(label);
          rows.Add(row);
          sp.Children.Add(row);
        }
        host.Child = sp;
        refresh();
        return Row(title, description, host);
      }

      UIElement TextField(string key, string title, string description, double width, Action onChange) {
        var box = new TextBox();
        box.Width = width;
        box.Height = 30;
        box.FontSize = 12;
        box.Foreground = MakeBrush(TextColor);
        box.CaretBrush = MakeBrush(TextColor);
        box.SelectionBrush = MakeBrush(A(0xAA));
        box.Background = MakeBrush(Color.FromArgb(0x55, 0x00, 0x00, 0x00));
        box.BorderBrush = MakeBrush(Color.FromArgb(0x28, 255, 255, 255));
        box.BorderThickness = new Thickness(1);
        box.Padding = new Thickness(7, 3, 7, 3);
        box.VerticalContentAlignment = VerticalAlignment.Center;
        box.Text = S(key);
        box.TextChanged += delegate {
          if (loading) return;
          draft.Values[key] = box.Text;
          if (onChange != null) onChange();
        };
        return Row(title, description, box);
      }

      UIElement ColorField(string key, string title, string description, bool withAlpha, string[] palette, Action onChange) {
        var swatches = new List<Border>();
        var wrap = new WrapPanel();
        wrap.VerticalAlignment = VerticalAlignment.Center;
        TextBox box = null;
        bool updating = false;
        var normalBorder = MakeBrush(Color.FromArgb(0x28, 255, 255, 255));

        Action refreshSwatches = delegate {
          var current = NormalizeColorText(S(key), withAlpha, out var normalized);
          for (int i = 0; i < swatches.Count; i++) {
            var sw = swatches[i];
            bool on = string.Equals(NormalizeColorText(sw.Tag as string, withAlpha, out var n), current, StringComparison.OrdinalIgnoreCase);
            sw.BorderBrush = on ? MakeBrush(Color.FromRgb(0xF4, 0xF1, 0xFA)) : Brushes.Transparent;
          }
        };

        foreach (var hex in palette) {
          string fixedHex = hex;
          var sw = new Border();
          sw.Width = 25; sw.Height = 25;
          sw.CornerRadius = new CornerRadius(13);
          sw.Margin = new Thickness(0, 0, 6, 0);
          sw.BorderThickness = new Thickness(2);
          sw.BorderBrush = Brushes.Transparent;
          sw.Background = MakeBrush(ParseColor(fixedHex, tint));
          sw.Cursor = Cursors.Hand;
          sw.Tag = fixedHex;
          sw.MouseLeftButtonUp += delegate {
            if (loading) return;
            string normalized;
            if (NormalizeColorText(fixedHex, withAlpha, out normalized) == null) return;
            draft.Values[key] = normalized;
            updating = true;
            box.Text = normalized;
            updating = false;
            box.BorderBrush = normalBorder;
            refreshSwatches();
            if (onChange != null) onChange();
          };
          swatches.Add(sw);
          wrap.Children.Add(sw);
        }

        box = new TextBox();
        box.Width = 104;
        box.Height = 28;
        box.FontSize = 11;
        box.Foreground = MakeBrush(TextColor);
        box.CaretBrush = MakeBrush(TextColor);
        box.Background = MakeBrush(Color.FromArgb(0x55, 0x00, 0x00, 0x00));
        box.BorderBrush = normalBorder;
        box.BorderThickness = new Thickness(1);
        box.Padding = new Thickness(6, 2, 6, 2);
        box.VerticalContentAlignment = VerticalAlignment.Center;
        box.Margin = new Thickness(4, 0, 0, 0);
        box.Text = S(key);

        // Valid hex values are committed while typing, so the preview follows the custom
        // colour immediately. Invalid in-progress text turns the border red; Save calls
        // this validator again and blocks with a visible message instead of silently
        // keeping the previous colour.
        Func<bool, bool> applyText = delegate(bool report) {
          if (updating) return true;
          string normalized;
          if (NormalizeColorText(box.Text, withAlpha, out normalized) == null) {
            box.BorderBrush = MakeBrush(ErrorColor);
            if (report && statusText != null) {
              statusText.Text = "颜色格式无效：请输入 #RRGGBB" + (withAlpha ? " 或 #AARRGGBB" : "") + "，当前值未改变";
              statusText.Foreground = MakeBrush(ErrorColor);
            }
            return false;
          }
          string before = S(key);
          bool changed = !string.Equals(NormalizeColorText(before, withAlpha, out var oldNorm), normalized, StringComparison.OrdinalIgnoreCase);
          if (changed) draft.Values[key] = normalized;
          if (report) {
            updating = true;
            box.Text = normalized;
            updating = false;
          }
          box.BorderBrush = normalBorder;
          refreshSwatches();
          if (changed) {
            if (onChange != null) onChange();
          } else {
            ShowDirtyStatus();
          }
          return true;
        };

        pendingColorCommits.Add(delegate { return applyText(true); });
        box.TextChanged += delegate {
          if (loading || updating) return;
          applyText(false);
        };
        box.LostFocus += delegate { applyText(true); };
        box.KeyDown += delegate(object s, KeyEventArgs e) {
          if (e.Key == Key.Enter) { applyText(true); e.Handled = true; }
        };

        var rowHost = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        rowHost.Children.Add(wrap);
        rowHost.Children.Add(box);
        refreshSwatches();
        return Row(title, description, rowHost);
      }

      Border MakeButton(string text, double width, bool primary, Action click) {
        var b = new Border();
        b.Width = width; b.Height = 32;
        b.CornerRadius = new CornerRadius(9);
        b.BorderThickness = new Thickness(1);
        b.BorderBrush = primary ? MakeBrush(A(0xCC)) : MakeBrush(Color.FromArgb(0x30, 255, 255, 255));
        b.Background = primary ? MakeBrush(A(0xE6)) : MakeBrush(Color.FromArgb(0x1A, 255, 255, 255));
        b.Cursor = Cursors.Hand;
        var tb = Text(text, 12, primary ? Color.FromRgb(0x15, 0x0C, 0x24) : TextColor, true);
        tb.HorizontalAlignment = HorizontalAlignment.Center;
        tb.VerticalAlignment = VerticalAlignment.Center;
        b.Child = tb;
        b.MouseEnter += delegate {
          b.Background = primary ? MakeBrush(A(0xFF)) : MakeBrush(Color.FromArgb(0x30, 255, 255, 255));
        };
        b.MouseLeave += delegate {
          b.Background = primary ? MakeBrush(A(0xE6)) : MakeBrush(Color.FromArgb(0x1A, 255, 255, 255));
        };
        b.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; try { click(); } catch (Exception ex) { Log.Write("settings action failed: " + ex.Message); } };
        return b;
      }
    }
  }
}
