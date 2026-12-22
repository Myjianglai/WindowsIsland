using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Controls.Shapes;
using Island.App.Persistence;

namespace Island.Mac;

internal sealed record MacModule(string Name, string Icon, string Description);

internal sealed partial class IslandWindow
{
    private static readonly MacModule[] Modules =
    [
        new("首页", "M2,9 L9,3 L16,9 M4,8 V16 H14 V8 M8,16 V11 H10 V16", "时钟、今日待办与工时"),
        new("系统", "M1,9 H5 L7,4 L10,14 L12,9 H17", "CPU、内存、网络与进程"),
        new("音乐", "M7,13 V4 L15,2 V11 M7,13 A2,2 0 1 1 3,13 A2,2 0 1 1 7,13 M15,11 A2,2 0 1 1 11,11 A2,2 0 1 1 15,11", "播放控制与歌词"),
        new("剪贴板", "M6,4 H3 V16 H15 V4 H12 M6,2 H12 V6 H6 Z M6,9 H12 M6,12 H12", "历史、固定与搜索"),
        new("AI 额度", "M3,16 H16 M5,13 V10 M9,13 V7 M13,13 V4 M3,7 L7,4 L10,5 L14,2", "Codex / Claude 用量"),
        new("AI 会话", "M4,6 H14 V14 H4 Z M9,6 V3 M2,9 V12 M16,9 V12 M7,9 V11 M11,9 V11", "Agent 实时状态"),
        new("设备", "M3,5 H14 V13 H3 Z M16,7 V11 M6,7 V11 M9,7 V11", "电脑及蓝牙设备电量"),
        new("文件", "M2,6 H16 V15 H2 Z M4,6 L6,3 H12 L14,6 M7,9 H11", "文件置物架"),
        new("待办", "M3,4 L4.5,5.5 L7,2.5 M9,4 H16 M3,9 L4.5,10.5 L7,7.5 M9,9 H16 M3,14 L4.5,15.5 L7,12.5 M9,14 H16", "待办、笔记与计时"),
        new("日历", "M2,4 H16 V16 H2 Z M2,8 H16 M6,2 V6 M12,2 V6 M6,11 H7 M11,11 H12 M6,14 H7 M11,14 H12", "月历与订阅日程"),
        new("Jira", "M3,8 L9,2 L15,8 L9,14 Z M5,13 L9,17 L13,13", "创建任务"),
        new("Jira 任务", "M4,3 H15 V16 H4 Z M7,7 H12 M7,10 H12 M7,13 H12", "查询、待办与月工时"),
        new("消息", "M3,13 L5,10 V7 A4,4 0 0 1 13,7 V10 L15,13 Z M7,15 Q9,18 11,15", "消息来源与未读邮件"),
        new("工具", "M3,14 L10,7 A4,4 0 0 1 15,2 L12,5 L14,7 L17,4 A4,4 0 0 1 11,10 L5,16 Z", "Basic 认证与 JSON 格式化"),
        new("小红书", "M3,3 H15 V16 H3 Z M6,6 H12 M6,9 H12 M6,12 H10", "打开官方网页")
    ];
    private readonly Dictionary<string, Button> _navButtons = [];
    private readonly WrapPanel _navigation = new();
    private readonly TextBlock _headerClock = Text("", 11);
    private TextBlock _homeClock = Text("", 42);
    private TextBlock _homeWork = Text("", 22);
    private TextBlock _homeDate = Text("", 12);
    private TextBlock _homeTasks = Text("", 13);
    private readonly ScrollViewer _scroll = new();
    private bool _dialogOpen;
    private int _pendingActions;
    private Window? _settingsWindow;
    private bool _previewMode;

    private static void Resource(AvaloniaObject target, AvaloniaProperty property, string key) =>
        target.Bind(property, new DynamicResourceExtension(key));

    private static Control DrawIcon(string geometry)
    {
        var path = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(geometry), Width = 16, Height = 16,
            Stretch = Stretch.Uniform, StrokeThickness = 1.35,
            StrokeLineCap = PenLineCap.Round, IsHitTestVisible = false };
        Resource(path, Shape.StrokeProperty, "IslandMuted");
        return path;
    }

    private static Button Flat(string label, Action action)
    {
        var button = Button(label, action); button.Classes.Add("flat"); return button;
    }

    private static Button Primary(string label, Action action)
    {
        var button = Button(label, action); button.Classes.Add("primary"); return button;
    }

    private static Border Card(Control content, bool outline = false)
    {
        var card = new Border { Child = content }; card.Classes.Add(outline ? "outline" : "card"); return card;
    }

    private static TextBlock Muted(string text, double size = 12)
    {
        var label = Text(text, size); label.Classes.Add("muted"); return label;
    }

    private void PageHeading(string title, string subtitle = "")
    {
        _body.Children.Add(new StackPanel { Spacing = 3, Margin = new Thickness(2, 3, 0, 14),
            Children = { new TextBlock { Text = title, FontSize = 19, FontWeight = FontWeight.SemiBold }, Muted(subtitle) } });
    }

    private static Control Empty(string title, string detail)
    {
        return new StackPanel { Margin = new Thickness(12, 34), Spacing = 9, HorizontalAlignment = HorizontalAlignment.Center,
            Children = { Text(title, 16), Muted(detail) } };
    }

    private Button? _collapseButton;

    private void UpdateCollapseButton()
    {
        if (_collapseButton?.Content is not Control icon) return;
        var caption = Interaction.Minimize == "贴边隐藏" ? "贴边隐藏灵动岛" : "收起灵动岛";
        ToolTip.SetTip(_collapseButton, caption);
        Avalonia.Automation.AutomationProperties.SetName(_collapseButton, caption);
        icon.RenderTransform = new RotateTransform(_prefs.Edge switch
        {
            "左侧" => -90, "右侧" => 90, "底部" => 180, _ => 0
        });
    }

    private void BuildChrome()
    {
        _body.Spacing = 4;
        var grip = new Border { Width = 64, Height = 14, Background = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Center, Cursor = new Cursor(StandardCursorType.SizeAll),
            Child = new Border { Width = 30, Height = 3, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center } };
        Resource((Border)grip.Child!, Border.BackgroundProperty, "IslandEdge");
        DockPanel.SetDock(grip, Dock.Top); _panel.Children.Add(grip);
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var commands = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        var jira = Flat("Jira 任务", () => SelectPage("Jira 任务"));
        Resource(jira, Avalonia.Controls.Button.ForegroundProperty, "IslandAccent");
        var refresh = Flat("", () =>
        {
            _nextQuotaRead = DateTimeOffset.MinValue;
            PollAgentQuota(DateTimeOffset.Now);
            _ = RefreshJiraCompact(force: true);
            SelectPage(_page);
        });
        refresh.Content=LibraryIcon("sync");
        ToolTip.SetTip(refresh, "刷新当前页面、额度和 Jira 三段式工时");
        var settings = Flat("", OpenSettings);
        settings.Content=LibraryIcon("setting");
        ToolTip.SetTip(settings, "设置");
        var create = Flat("Jira 建单", OpenJiraCreateWindow);
        Resource(create, Avalonia.Controls.Button.ForegroundProperty, "IslandAccent");
        commands.Children.Add(create);
        commands.Children.Add(jira); commands.Children.Add(refresh); commands.Children.Add(settings);
        _collapseButton = Flat("", MinimizeIsland);
        _collapseButton.Content = DrawIcon("M2,3 H16 M4,12 L9,7 L14,12 M9,7 V16");
        UpdateCollapseButton();
        commands.Children.Add(_collapseButton);
        DockPanel.SetDock(commands, Dock.Right); header.Children.Add(commands);
        var nav = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(2), Child = _navigation,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        Resource(nav, Border.BackgroundProperty, "IslandTile");
        header.Children.Add(nav);
        _homeClockTop.HorizontalAlignment=HorizontalAlignment.Center;header.Children.Add(_homeClockTop);
        DockPanel.SetDock(header, Dock.Top); _panel.Children.Add(header);
        var footer = new DockPanel { Margin = new Thickness(1, 7, 1, 0) };
        _headerClock.Classes.Add("muted"); DockPanel.SetDock(_headerClock, Dock.Right); footer.Children.Add(_headerClock);
        _status.Classes.Add("muted"); _status.FontSize = 11; _status.TextTrimming = TextTrimming.CharacterEllipsis;
        footer.Children.Add(_status); DockPanel.SetDock(footer, Dock.Bottom); _panel.Children.Add(footer);
        _scroll.Content = _body; _panel.Children.Add(new Grid { Children = { _scroll, _jiraMask } });
        BuildNavigation();
    }

    private void BuildNavigation()
    {
        _navigation.Children.Clear(); _navButtons.Clear();
        foreach (var name in _prefs.Pages ?? Modules.Where(module => module.Name != "小红书").Select(module => module.Name).ToArray())
        {
            if (name == "文件" && !_prefs.Shelf) continue;
            var module = Modules.FirstOrDefault(module => module.Name == name); if (module is null || module.Name == "待办" && !_prefs.TodoEnabled) continue;
            var button = Button("", () => { if (module.Name == "剪贴板") OpenClipboardHistory(); else if (_page != module.Name) SelectPage(module.Name); }); button.Classes.Add("nav");
            if(module.Name=="首页")button.Width=44;
            button.Content = module.Name=="首页"?(Control)Text("首页",11):LibraryIcon(ModuleIcon(module.Name)); ToolTip.SetTip(button, module.Name);
            Avalonia.Automation.AutomationProperties.SetName(button, module.Name);
            button.PointerEntered+=async(_,_)=>{
                if(!Interaction.HoverSwitch)return;
                await Task.Delay(Interaction.SwitchDelay);
                if(_expanded&&button.IsPointerOver&&!_todoEditing&&_page!=module.Name) SelectPage(module.Name);
            };
            _navButtons[module.Name] = button; _navigation.Children.Add(button);
        }
        UpdateNavigation();
    }

    private void UpdateNavigation()
    {
        foreach (var (name, button) in _navButtons) button.Classes.Set("selected", name == _page);
        _scroll.Offset = default;
        if (_expanded) ResizeExpanded();
    }

    private const double ExpandedPageWidth = 1000;

    private void ResizeExpanded() => ResizeIsland(ExpandedPageWidth,
        _page is "Jira" or "Jira 任务" or "日历" or "AI 会话" ? 620 : _page == "音乐" ? 520 : 460);

    private void ApplyIslandPalette()
    {
        UpdateCollapseButton();
        bool light = _prefs.Light || _prefs.Skin is "浅色" or "奶油";
        string[] colors = _prefs.Skin == "奶油" ? ["#30241B", "#68594C", "#FFFAEF", "#DED0BB", "#F3E9D7", "#825329", "#A33D32"]
            : light ? ["#192732", "#465966", "#F1F5FA", "#C5D3DF", "#DDE8F1", "#245B89", "#A33D32"]
            : ["#F3F4F6", "#A5A8B1", "#111217", "#31323C", "#22242E", "#B5BEFF", "#FF9C91"];
        TransparencyLevelHint = _prefs.Material == "磨砂"
            ? [WindowTransparencyLevel.Blur, WindowTransparencyLevel.Transparent] : [WindowTransparencyLevel.Transparent];
        if (_prefs.Material != "纯色") colors[2] = (_prefs.Material == "磨砂" ? "#CC" : "#88") + colors[2][1..];
        _root.Opacity = Math.Clamp(_prefs.Transparency, 40, 100) / 100d;
        if (_prefs.Accent is { } accent && Color.TryParse(accent, out _)) colors[5] = accent;
        if (_prefs.Design is { } design)
        {
            light=design.IsLight(SystemLight,"window");
            var p=design.Palette(light);
            colors[0]=p.Ink;colors[2]=p.Background;
            colors[5]=DesignAccent(p,light);
        }
        string[] keys = ["IslandInk", "IslandMuted", "IslandSurface", "IslandEdge", "IslandTile", "IslandAccent", "IslandAlert"];
        for (int i = 0; i < keys.Length; i++) Application.Current!.Resources[keys[i]] = new SolidColorBrush(Color.Parse(colors[i]));
        Application.Current!.RequestedThemeVariant = light ? Avalonia.Styling.ThemeVariant.Light : Avalonia.Styling.ThemeVariant.Dark;
        Resource(_root, Border.BackgroundProperty, "IslandSurface");
        Resource(_root, Border.BorderBrushProperty, "IslandEdge"); _root.BorderThickness = new Thickness(1);
        if(_prefs.Design is {} look)ApplyDesign(look);
    }

    private void ReportError(Exception error) { _status.Text = FriendlyError(error); SettingsFeedback(_status.Text); }

    private static string FriendlyError(Exception error) => error switch
    {
        OperationCanceledException => "操作已取消或超时，请重试。",
        UnauthorizedAccessException => "无法访问，请检查文件或系统权限。",
        _ => error.Message.Length > 160 ? error.Message[..160] + "…" : error.Message
    };

    private void UpdateLivePages(DateTimeOffset now)
    {
        _headerClock.Text = now.ToString(_prefs.Use24Hour ? "M月d日 ddd  HH:mm:ss" : "M月d日 ddd  h:mm:ss tt");
        _homeClockTop.Text=now.ToString(_prefs.Use24Hour?"HH:mm":"h:mm tt");
        _homeClock.Text = now.ToString(_prefs.Use24Hour ? "HH:mm" : "h:mm tt");
        _homeDate.Text = now.ToString("M月d日dddd");
        ToolTip.SetTip(_homeDate,$"{now:yyyy年M月d日 dddd}  {CalendarStore.LunarDateText(now.LocalDateTime)}");
        _homeWork.Text = "今日实际工时 "+WorkTime.Format(_todo.WorkedOn(DateOnly.FromDateTime(now.LocalDateTime), now));
        _homeTasks.Text = !_prefs.TodoEnabled ? "待办已关闭" : _todo.GetPreview(now,_prefs.CarryTodo)?.Text ?? "今天的待办已完成";
        if (now >= _nextCalendarSync) _ = SyncCalendars();
        foreach (var item in Schedule(now.LocalDateTime.Date, 2).Where(item => !item.Declined))
            if (CalendarStore.ShouldRemind(item, now.LocalDateTime)) { _compactAlert = "日程 · " + item.Title; _alertEnd = now.AddSeconds(5); }
        if (!_previewMode && _expanded && _page == "音乐" && now - _lastMusic > TimeSpan.FromSeconds(2) && _refreshMusic is not null) _ = _refreshMusic();
        if (!_previewMode && !_expanded && _prefs.CompactWidgets is { } widgets)
        {
            if (widgets.Contains("音乐") && now - _lastMusic > TimeSpan.FromSeconds(3)) _ = RefreshWidgetTrack();
            if (widgets.Contains("设备电量") && now >= _nextDeviceRead) _ = RefreshDevices(false);
            if (widgets.Contains("系统监控") && now - _lastSystem > TimeSpan.FromSeconds(5)) _ = RefreshSystem();
        }
        if (!_previewMode) PollDesktop(now);
        PollPomodoro(now);
        UpdateHomeHabits(now);
        if (!_previewMode && _expanded && (_page is "系统" or "首页") && now - _lastSystem > TimeSpan.FromSeconds(3)) _ = RefreshSystem();
    }
}
