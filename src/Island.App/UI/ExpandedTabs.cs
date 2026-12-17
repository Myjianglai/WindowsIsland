using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Island.App.Persistence;
using Island.App.Providers;
using Island.Core.Events;

namespace Island.App.UI;

internal sealed class ExpandedTabs : DockPanel
{
    private const string Muted = IslandTheme.Muted;
    private readonly Border _page = new();
    private readonly SystemDashboard _home = new();
    private readonly IslandHome _dashboard;
    internal void ShowHomeHours(JiraHomeHours hours) => _dashboard.ShowHours(hours);
    private readonly CalendarAgenda _calendar;
    private readonly ScrollViewer _music = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly ClipboardHistoryView _clipboard = new(limitVisibleRows: false);
    private readonly Grid _clipboardPage = new();
    private readonly Border _shelfColumn = new();
    private readonly Border _shelfPage = new();
    private readonly Grid _quotas = new();
    private readonly DeviceBatteryView _devices = new();
    private readonly FileShelf _shelf = new();
    private readonly TodoView _todo = new();
    private readonly JiraCreateView _jira = new();
    private readonly Border _jiraHost = new();
    private Window? _createWindow;
    private readonly DailyToolsPage _tools = new();
    private readonly ContentControl _jiraTasksPage = new()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
        VerticalContentAlignment = VerticalAlignment.Stretch
    };
    private JiraTasksView? _jiraTasks;
    private bool _jiraTasksFieldsChanged;
    public ActivityPanel Activity { get; } = new();
    public XiaohongshuPage Xiaohongshu { get; } = new();
    public bool IsWebPage => ReferenceEquals(_page.Child, Xiaohongshu);
    public event Action? ExpandedPresentationChanged;
    private readonly Dictionary<IslandPage, (Button Button, FrameworkElement Page)> _pages = new();
    private readonly WrapPanel _navigation = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _headerClock = Label("", 13, Muted);
    private readonly List<(TextBlock Label, DateTimeOffset? Reset)> _resets = [];
    private IslandPage[] _enabled = [];
    private readonly TextBlock _title = Label("请在设置中启用音乐", 22);
    private readonly TextBlock _artist = Label("", 14, Muted);
    private readonly Image _cover = new() { Stretch = Stretch.UniformToFill };
    private readonly Slider _progress = new() { Height = 20, Maximum = 1, Focusable = false, ToolTip = "播放进度" };
    private readonly Slider _volume = new() { Height = 20, Maximum = 1, IsMoveToPointEnabled = true, Focusable = false, ToolTip = "系统音量" };
    private readonly TextBlock _volumeValue = Label("系统音量", 11, Muted);
    private readonly TextBlock _previousLyric = Label("", 13, Muted);
    private readonly TextBlock _lyric = Label("暂无同步歌词", 19);
    private readonly TextBlock _nextLyric = Label("", 13, Muted);
    private readonly TextBlock _time = Label("", 11);
    private readonly TextBlock _remainingTime = Label("", 11, Muted);
    private readonly Button _minimize = IconButton("收起灵动岛", PanelIcons.Collapse());
    internal void SetCollapseEdge(DockEdge edge)
    {
        var icon = (FrameworkElement)_minimize.Content;
        icon.RenderTransformOrigin = new Point(.5, .5);
        icon.RenderTransform = new RotateTransform(edge switch
        {
            DockEdge.Left => -90, DockEdge.Right => 90, DockEdge.Bottom => 180, _ => 0
        });
    }

    private readonly Button _compactLyricButton = MakeFlatButton("歌词上岛");
    private readonly WrapPanel _controls = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private MediaSnapshot? _media;
    private IReadOnlyList<IslandAction> _mediaActions = [];
    private IslandPreferences _preferences = new();
    private QuotaSnapshot _quotaSnapshot = new([]);
    private IslandPage _selectedPage = IslandPage.Home;
    public bool IsHomePage => _selectedPage == IslandPage.Home;
    public bool IsCalendarPage => _selectedPage == IslandPage.Calendar;
    public Border DragGrip { get; }
    private MediaSnapshot? _seeking;
    private string? _seekTrack;
    private bool _volumeDragging;
    private long _lastVolumeRead;

    public bool IsEditing => IsMouseCaptureWithin || IsEditingTodo || _todo.IsDatePickerOpen;
    public bool IsEditingTodo => _todo.HoldsKeyboard || _dashboard.Countdown.IsEditing || _calendar.IsEditing ||
        _clipboard.IsEditing || _jira.HoldsKeyboard || _jiraTasks?.HoldsKeyboard == true || _tools.HoldsKeyboard;
    public void ReleaseTodoEditorFocus(bool outsideWindow = false)
    {
        _todo.ReleaseEditorFocus(outsideWindow);
        if (outsideWindow)
        {
            _dashboard.Countdown.Cancel();
            _calendar.CancelEdit();
            _clipboard.ReleaseKeyboard();
            _jira.ReleaseKeyboard();
            _jiraTasks?.ReleaseKeyboard();
            _tools.ReleaseKeyboard();
        }
    }
    private event Action<bool>? JiraTasksEditingChanged;
    public event Action<bool> TodoEditingChanged
    {
        add { _todo.EditingChanged += value; _dashboard.Countdown.EditingChanged += value; _calendar.EditingChanged += value; _clipboard.EditingChanged += value; _jira.EditingChanged += value; JiraTasksEditingChanged += value; _tools.EditingChanged += value; }
        remove { _todo.EditingChanged -= value; _dashboard.Countdown.EditingChanged -= value; _calendar.EditingChanged -= value; _clipboard.EditingChanged -= value; _jira.EditingChanged -= value; JiraTasksEditingChanged -= value; _tools.EditingChanged -= value; }
    }
    public event Action? CompactLyricsToggled;
    public event Action TodoItemsChanged
    {
        add => _todo.ItemsChanged += value;
        remove => _todo.ItemsChanged -= value;
    }
    public void CheckTodoReminders(DateTimeOffset now, Func<IslandEvent, bool> publish) => _todo.CheckReminders(now, publish);
    public void StopWorkTimers() => _todo.StopTimers();
    public TodoPreview? GetTodoPreview(DateTimeOffset now) => _todo.GetPreview(now);
    public void TickHome(DateTimeOffset now) => _dashboard.Tick(now.LocalDateTime, _preferences.Use24HourClock,
        IsHomePage ? GetTodoPreview(now) : null);
    public bool HasMusic => _media is not null;
    public bool Playing => _media is { IsPlaying: true };
    public string TrackTitle => _title.Text;
    public ImageSource? CoverArt => _cover.Source;
    public bool HasLyrics => _media?.Lyrics is { Count: > 0 };
    public string? CurrentLyric
    {
        get
        {
            if (_media is not { HasPlaybackPosition: true, Lyrics: { Count: > 0 } lines }) return null;
            int index = LocalLyrics.IndexAt(lines, PlaybackPosition(_media));
            return index >= 0 ? lines[index].Text : null;
        }
    }

    public ExpandedTabs(Action openSettings, Action? refreshQuota, Action? openCalendarSettings = null)
    {
        _dashboard = new IslandHome(() => OpenHomeTile(IslandPage.Todo), () => OpenHomeTile(IslandPage.Overview),
            () => OpenHomeTile(IslandPage.Devices));
        _calendar = new CalendarAgenda(day => ActivityPanel.Options.Todo ? _todo.ItemsOn(day) : [],
            day => ActivityPanel.Options.Todo && _todo.HasVisibleTodo(day),
            _todo.AddCalendarTodo, _todo.BuildCalendarTodoRow, openCalendarSettings ?? openSettings);
        _todo.ItemsChanged += _calendar.InvalidateAgenda;
        ActivityPanel.SettingsChanged += _calendar.InvalidateAgenda;
        _todo.DaySelected += _calendar.ShowTodoDay;
        _calendar.DaySelected += _todo.ShowDay;
        Margin = new Thickness(14, 9, 14, 10);
        var gripMark = new Border
        {
            Width = 30, Height = 3, CornerRadius = new CornerRadius(2),
            VerticalAlignment = VerticalAlignment.Center
        };
        gripMark.SetResourceReference(Border.BackgroundProperty, IslandTheme.Edge);
        var grip = DragGrip = new Border
        {
            Height = 14,
            Width = 64,
            HorizontalAlignment = HorizontalAlignment.Center,
            Background = Brushes.Transparent,
            Cursor = System.Windows.Input.Cursors.SizeAll,
            ToolTip = "拖到屏幕边缘",
            Child = gripMark
        };
        SetDock(grip, Dock.Top);
        Children.Add(grip);

        AddPage(IslandPage.Home, _dashboard);
        AddPage(IslandPage.Overview, _home);
        AddPage(IslandPage.Music, _music);
        _clipboardPage.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64, GridUnitType.Star) });
        _clipboardPage.ColumnDefinitions.Add(new ColumnDefinition());
        _clipboardPage.RowDefinitions.Add(new RowDefinition());
        _clipboardPage.RowDefinitions.Add(new RowDefinition { Height = new GridLength(0) });
        _clipboardPage.SizeChanged += (_, _) => FitClipboard();
        _clipboardPage.Children.Add(_clipboard);
        _shelfColumn.SetResourceReference(Border.BorderBrushProperty, IslandTheme.Edge);
        _clipboardPage.Children.Add(_shelfColumn);
        AddPage(IslandPage.Clipboard, _clipboardPage);
        AddPage(IslandPage.Quota, _quotas);
        AddPage(IslandPage.Agent, new StackPanel { Children = { Activity.QuotaSummary, Activity.Sessions } });
        AddPage(IslandPage.Devices, _devices);
        AddPage(IslandPage.Shelf, _shelfPage);
        AddPage(IslandPage.Todo, _todo);
        AddPage(IslandPage.Calendar, _calendar);
        _jiraHost.Child = _jira;
        _jira.PopOut.Click += (_, _) => OpenJiraCreateWindow();
        AddPage(IslandPage.Jira, _jiraHost);
        AddPage(IslandPage.JiraTasks, _jiraTasksPage);
        AddPage(IslandPage.Tools, _tools);
        JiraFieldPreferences.Changed += creation => { if (!creation) _jiraTasksFieldsChanged = true; };
        AddPage(IslandPage.Messages, Activity.Messages);
        ActivityPanel.SettingsChanged += () => ApplyPreferences(_preferences);
        ClipboardSettings.Changed += () =>
        {
            bool hadShelf = HasShelf;
            if (!ClipboardSettings.Enabled) _clipboardWindow?.Close();
            _clipboard.Render();
            _clipboardWindow?.RefreshOptions();
            ApplyPreferences(_preferences);
            if (hadShelf != HasShelf) ShelfAvailabilityChanged?.Invoke();
        };
        AddPage(IslandPage.Xiaohongshu, Xiaohongshu);
        var refresh = IconButton("刷新额度和 Jira 三段式工时", PanelIcons.Refresh());
        refresh.IsEnabled = refreshQuota is not null;
        refresh.Click += (_, _) => refreshQuota?.Invoke();
        var badge = new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(4),
            Background = new SolidColorBrush(Color.FromRgb(255,83,92)), HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0,-3,-3,0), IsHitTestVisible = false };
        var settingsButton = IconButton("设置", new Grid { Children = { PanelIcons.Settings(), badge } });
        void SyncBadge()
        {
            badge.Visibility = ReleaseSettings.HasUpdate ? Visibility.Visible : Visibility.Collapsed;
            settingsButton.ToolTip = ReleaseSettings.HasUpdate ? "设置 · 有可用更新" : "设置";
        }
        settingsButton.Loaded += (_,_) => { ReleaseSettings.BadgeChanged += SyncBadge; SyncBadge(); };
        settingsButton.Unloaded += (_,_) => ReleaseSettings.BadgeChanged -= SyncBadge;
        settingsButton.Click += (_, _) => openSettings();
        Button JiraShortcut(string title, Action open)
        {
            var shortcut = MakeFlatButton(title);
            shortcut.SetResourceReference(StyleProperty, "IslandPillButton");
            shortcut.SetResourceReference(Control.BackgroundProperty, IslandTheme.Tile);
            shortcut.SetResourceReference(Control.ForegroundProperty, IslandTheme.Accent);
            shortcut.Padding = new Thickness(10, 3, 10, 3);
            shortcut.Height = 25;
            shortcut.VerticalAlignment = VerticalAlignment.Center;
            shortcut.ToolTip = "在独立窗口打开 " + title;
            System.Windows.Automation.AutomationProperties.SetName(shortcut, title == "Jira 任务" ? "Jira 任务列表" : title);
            shortcut.Click += (_, _) => open();
            return shortcut;
        }
        var create = JiraShortcut("Jira 建单", OpenJiraCreateWindow);
        var jiraTasks = JiraShortcut("Jira 任务", OpenJiraTasksWindow);
        _minimize.Click += (_, _) => Minimize?.Invoke();
        var commands = new StackPanel { Orientation = Orientation.Horizontal, Children = { create, jiraTasks, refresh, settingsButton, _minimize } };
        var nav = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(2), Child = _navigation };
        nav.SetResourceReference(Border.BackgroundProperty, IslandTheme.Tile);
        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _headerClock.HorizontalAlignment = HorizontalAlignment.Center;
        _headerClock.VerticalAlignment = VerticalAlignment.Center;
        _headerClock.Margin = new Thickness(8, 0, 8, 0);
        _headerClock.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetColumn(_headerClock, 1);
        _headerClock.IsHitTestVisible = false;
        void FitHeader()
        {
            nav.MaxWidth = Math.Max(1, header.ActualWidth - commands.ActualWidth);
            _headerClock.Visibility = header.ActualWidth >= 600 ? Visibility.Visible : Visibility.Collapsed;
        }
        header.SizeChanged += (_, _) => FitHeader();
        commands.SizeChanged += (_, _) => FitHeader();
        Grid.SetColumn(commands, 2);
        header.Children.Add(nav);
        header.Children.Add(_headerClock);
        header.Children.Add(commands);
        SetDock(header, Dock.Top);
        Children.Add(header);
        _page.Margin = new Thickness(2, 9, 2, 0);
        Children.Add(_page);

        _title.FontWeight = FontWeights.SemiBold;
        _artist.Margin = new Thickness(0, 4, 0, 0);
        var artwork = new Border
        {
            Width = 88, Height = 88, Child = _cover, CornerRadius = new CornerRadius(12),
            ClipToBounds = true, Margin = new Thickness(0, 0, 12, 0)
        };
        artwork.SetResourceReference(Border.BackgroundProperty, IslandTheme.Tile);
        DockPanel.SetDock(artwork, Dock.Left);
        var trackInfo = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _title, _artist } };
        var transport = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        transport.Children.Add(new DockPanel { Children = { artwork, trackInfo } });
        _progress.SetResourceReference(StyleProperty, "IslandSlider");
        _progress.Margin = new Thickness(0, 12, 0, 0);
        _volume.SetResourceReference(StyleProperty, "IslandSlider");
        transport.Children.Add(_progress);
        DockPanel.SetDock(_remainingTime, Dock.Right);
        transport.Children.Add(new DockPanel { Children = { _remainingTime, _time } });

        _lyric.FontWeight = FontWeights.Bold;
        _lyric.TextWrapping = TextWrapping.Wrap;
        _lyric.Margin = new Thickness(0, 5, 0, 5);
        var verses = new StackPanel { Children = { _previousLyric, _lyric, _nextLyric }, VerticalAlignment = VerticalAlignment.Center };
        var lyrics = new Border { Padding = new Thickness(15, 0, 0, 0), BorderThickness = new Thickness(1, 0, 0, 0), Child = verses };
        lyrics.SetResourceReference(Border.BorderBrushProperty, IslandTheme.Edge);

        var musicLayout = new Grid { Margin = new Thickness(14, 12, 14, 12) };
        musicLayout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(53, GridUnitType.Star) });
        musicLayout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(47, GridUnitType.Star) });
        musicLayout.RowDefinitions.Add(new RowDefinition());
        musicLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        musicLayout.Children.Add(transport);
        musicLayout.Children.Add(lyrics);
        _music.Content = musicLayout;

        var lyricToggle = MakeFlatButton("歌词");
        lyricToggle.FontSize = 13;
        lyricToggle.ToolTip = "显示或隐藏歌词";
        void ShowLyrics(bool show)
        {
            bool stacked = _music.ViewportWidth < 590;
            lyrics.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            musicLayout.ColumnDefinitions[1].Width = show && !stacked ? new GridLength(47, GridUnitType.Star) : new GridLength(0);
            Grid.SetColumn(lyrics, stacked ? 0 : 1);
            Grid.SetRow(lyrics, stacked ? 1 : 0);
            lyrics.Padding = stacked ? new Thickness(0, 14, 0, 0) : new Thickness(24, 0, 0, 0);
            lyrics.BorderThickness = stacked ? new Thickness(0, 1, 0, 0) : new Thickness(1, 0, 0, 0);
            transport.Margin = !show ? default : stacked ? new Thickness(0, 0, 0, 14) : new Thickness(0, 0, 24, 0);
            lyricToggle.SetResourceReference(Control.ForegroundProperty, show ? IslandTheme.Ink : IslandTheme.Muted);
            System.Windows.Automation.AutomationProperties.SetName(lyricToggle, show ? "隐藏歌词" : "显示歌词");
        }
        lyricToggle.Click += (_, _) => ShowLyrics(lyrics.Visibility != Visibility.Visible);
        _music.ScrollChanged += (_, e) =>
        {
            if (e.ViewportWidthChange != 0) ShowLyrics(lyrics.Visibility == Visibility.Visible);
            if (e.ViewportHeightChange == 0) return;
            musicLayout.MinHeight = Math.Max(0, e.ViewportHeight - musicLayout.Margin.Top - musicLayout.Margin.Bottom);
        };
        ShowLyrics(true);
        _compactLyricButton.ToolTip = "在横向停靠的刘海或胶囊显示当前歌词";
        _compactLyricButton.Click += (_, _) => CompactLyricsToggled?.Invoke();
        var volumeButton = MakeFlatButton("");
        volumeButton.Content = new TextBlock { Text = "\uE767", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 17 };
        volumeButton.Width = 34;
        volumeButton.ToolTip = "系统音量";
        System.Windows.Automation.AutomationProperties.SetName(volumeButton, "系统音量");
        var volume = new DockPanel
        {
            Margin = new Thickness(0, 5, 10, 0), Width = 170, HorizontalAlignment = HorizontalAlignment.Right,
            Visibility = Visibility.Collapsed, Children = { _volumeValue, _volume }
        };
        DockPanel.SetDock(_volumeValue, Dock.Right);
        _volumeValue.Margin = new Thickness(8, 2, 0, 0);
        volumeButton.Click += (_, _) => volume.Visibility = volume.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        var actions = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 5, 0, 0),
            Children = { lyricToggle, _compactLyricButton, volumeButton } };
        _controls.HorizontalAlignment = HorizontalAlignment.Left;
        _controls.Margin = new Thickness(0, 8, 0, 0);
        transport.Children.Add(_controls);
        transport.Children.Add(actions);
        volume.HorizontalAlignment = HorizontalAlignment.Left;
        transport.Children.Add(volume);
        _progress.AddHandler(Mouse.PreviewMouseDownEvent, new MouseButtonEventHandler((_, e) =>
        {
            if (e.ChangedButton != MouseButton.Left) return;
            if (_media is not { Seek: not null, Duration.Ticks: > 0 }) return;
            if (!_progress.CaptureMouse()) return;
            _seeking = _media;
            _seekTrack = TrackLabel;
            MovePlayhead(e);
            e.Handled = true;
        }), true);
        _progress.PreviewMouseMove += (_, e) =>
        {
            if (_seeking is null || !_progress.IsMouseCaptured) return;
            MovePlayhead(e);
            e.Handled = true;
        };
        _progress.AddHandler(Mouse.PreviewMouseUpEvent, new MouseButtonEventHandler(async (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Left || _seeking is not { } playback) return;
            MovePlayhead(e);
            _seeking = null;
            _progress.ReleaseMouseCapture();
            e.Handled = true;
            if (_seekTrack != TrackLabel || _media is not { Seek: { } seek } current) return;
            var position = TimeSpan.FromSeconds(_progress.Value * playback.Duration.TotalSeconds);
            try
            {
                await seek(position, default);
                if (ReferenceEquals(_media, current))
                {
                    _media = current with { Position = position, SampledAt = DateTimeOffset.UtcNow };
                    UpdateProgress();
                }
            }
            catch (InvalidOperationException ex) { _artist.Text = ex.Message; }
            catch (Exception) { _artist.Text = "播放器暂时无法调整进度"; }
        }), true);
        _progress.LostMouseCapture += (_, _) =>
        {
            if (_seeking is null) return;
            _seeking = null;
            UpdateProgress();
        };
        void MovePlayhead(MouseEventArgs e)
        {
            if (_seeking is not { } playback || _progress.ActualWidth <= 0) return;
            _progress.Value = Math.Clamp(e.GetPosition(_progress).X / _progress.ActualWidth, 0, 1);
            ShowTimes(TimeSpan.FromSeconds(_progress.Value * playback.Duration.TotalSeconds), playback.Duration);
        }
        _volume.PreviewMouseLeftButtonDown += (_, _) => _volumeDragging = true;
        _volume.AddHandler(Mouse.PreviewMouseUpEvent, new MouseButtonEventHandler((_, e) =>
        {
            if (e.ChangedButton != MouseButton.Left || !_volumeDragging) return;
            if (!AudioVolume.Write(_volume.Value)) _volumeValue.Text = "音量不可用";
            _volumeDragging = false;
        }), true);
        _volume.LostMouseCapture += (_, _) => _volumeDragging = false;
        _volume.ValueChanged += (_, _) => _volumeValue.Text = $"系统音量 {_volume.Value * 100:0}%";
        _timer.Tick += (_, _) => RefreshVisiblePage();
        Loaded += (_, _) => UpdateTimer();
        Unloaded += (_, _) => _timer.Stop();
        _quotas.Children.Add(Label("请在设置中添加额度账号", 13, Muted));
        ApplyPreferences(_preferences);
    }

    private string TrackLabel => $"{_title.Text}\n{_artist.Text}";

    public void ApplyPreferences(IslandPreferences preferences)
    {
        bool redrawQuotas = preferences.ShowRemaining != _preferences.ShowRemaining ||
            preferences.Use24HourClock != _preferences.Use24HourClock ||
            preferences.ExpandedQuotaChart != _preferences.ExpandedQuotaChart;
        _preferences = preferences;
        string caption = preferences.Interaction?.Minimize == "贴边隐藏" ? "贴边隐藏灵动岛" : "收起灵动岛";
        _minimize.ToolTip = caption;
        ToolTipService.SetInitialShowDelay(_minimize, 250);
        System.Windows.Automation.AutomationProperties.SetName(_minimize, caption);
        _devices.ApplyPreferences(preferences);
        bool compactLyrics = preferences.CompactLyrics && preferences.CompactMusic == MusicPreview.Lyric && preferences.ShowCompactMusic;
        _compactLyricButton.SetResourceReference(Control.ForegroundProperty, compactLyrics ? IslandTheme.Accent : IslandTheme.Ink);
        System.Windows.Automation.AutomationProperties.SetName(_compactLyricButton, compactLyrics ? "关闭岛上歌词" : "开启岛上歌词");
        if (redrawQuotas) SetQuota(_quotaSnapshot);
        _navigation.Children.Clear();
        var enabled = preferences.Pages.Where(page => (page.Page == IslandPage.Shelf ? ClipboardSettings.Options.Shelf : page.Enabled) &&
            (page.Page != IslandPage.Todo || ActivityPanel.Options.Todo) &&
            (page.Page != IslandPage.Messages || ActivityPanel.Options.Messages) &&
            (page.Page != IslandPage.Agent || ActivityPanel.Options.Enabled) &&
            (page.Page != IslandPage.Clipboard || ClipboardSettings.Enabled)).ToArray();
        _enabled = enabled.Select(item => item.Page).ToArray();
        foreach (var item in enabled)
        {
            _navigation.Children.Add(_pages[item.Page].Button);
        }
        if (enabled.Length == 0)
        {
            _page.Child = Label("功能页面已关闭，可在托盘设置中重新启用。", 12, Muted);
            _timer.Stop();
            return;
        }
        SelectPage(enabled.Any(item => item.Page == _selectedPage) ? _selectedPage : enabled[0].Page);
    }

    public bool HasShelf => _enabled.Contains(IslandPage.Shelf);
    public bool CanShowMessages => _enabled.Contains(IslandPage.Messages);
    public bool CanShowAgent => _enabled.Contains(IslandPage.Agent);
    public bool IsAgentPage => _selectedPage == IslandPage.Agent;
    public void OpenAgentPage() => SelectPage(IslandPage.Agent);
    private void OpenJiraCreateWindow()
    {
        if (_createWindow is { } current)
        {
            if (current.WindowState == WindowState.Minimized) current.WindowState = WindowState.Normal;
            current.Activate();
            return;
        }
        var window = new Window
        {
            Title = "Jira 建单", WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Width = Math.Min(950, SystemParameters.WorkArea.Width), Height = Math.Min(790, SystemParameters.WorkArea.Height),
            MinWidth = 640, MinHeight = 420, FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"), UseLayoutRounding = true
        };
        IslandTheme.AttachWindow(window, _preferences);
        var bringBack = MakeFlatButton("建单表单已在独立窗口打开 · 查看 ↗");
        bringBack.Click += (_, _) => OpenJiraCreateWindow();
        _jira.ReleaseKeyboard();
        _jira.Detached = true;
        _jira.PopOut.Visibility = Visibility.Collapsed;
        _jiraHost.Child = bringBack;
        var frame = new Border { Padding = new Thickness(22,18,22,18), Child = _jira };
        window.Content = frame;
        _createWindow = window;
        window.Closed += (_, _) =>
        {
            frame.Child = null;
            _createWindow = null;
            _jira.Detached = false;
            _jira.PopOut.Visibility = Visibility.Visible;
            _jiraHost.Child = _jira;
        };
        window.Show();
        window.Activate();
    }

    public void OpenJiraTasksWindow() => JiraTasksWindow.Open(_preferences, _todo.AddJiraTodo);

    public void OpenAllMessages()
    {
        Activity.OpenAllMessages();
        SelectPage(IslandPage.Messages);
    }

    internal void EnterHome(Island.Core.IslandInteraction config)
    {
        if(_dashboard.Child is not Grid board) return;
        int i=0;
        foreach(FrameworkElement tile in board.Children)
        {
            IslandTransitions.Play(tile,config.Entrance,config,1,i++*20);
            if(config.DataMotion && tile is Border {Child:FrameworkElement content}) IslandTransitions.Play(content,"落位",config,1,i*20);
        }
    }
    internal string? ActiveTimer => _todo.ActiveTimer;
    internal string? Upcoming => _calendar.Upcoming;
    internal bool OverTabs => _navigation.IsMouseOver;
    internal string CurrentPage => GeneralSettings.PageLabel(_selectedPage);
    internal Action? Minimize;
    internal void SelectByName(string label)
    {
        foreach(var page in _enabled)
            if(GeneralSettings.PageLabel(page)==label) { OpenPage(page); return; }
        OpenPage(IslandPage.Home);
    }
    public void SelectOpeningPage()
    {
        if(_preferences.Interaction is { } config)
        {
            if(HasApprovalForStart()) { OpenPage(IslandPage.Agent); return; }
            if(config.Start=="上次停留的页面") return;
            if(config.Start=="指定页面") { SelectByName(config.Fixed);return; }
            if(config.Start=="当前活动")
            {
                if(Activity.Running.Length>0 && OpenPage(IslandPage.Agent))return;
                if(Playing && OpenPage(IslandPage.Music))return;
                if(Upcoming!=null && OpenPage(IslandPage.Calendar))return;
                if(Activity.UnreadCount>0 && OpenPage(IslandPage.Messages))return;
                if(ActiveTimer!=null && OpenPage(IslandPage.Todo))return;
            }
            OpenPage(IslandPage.Home);
            return;
        }
        OpenPage(_preferences.ExpandPage ?? IslandPage.Home);
        bool HasApprovalForStart() => Activity.HasApproval && CanShowAgent;
    }

    public bool OpenPage(IslandPage page)
    {
        if (!_enabled.Contains(page)) return false;
        SelectPage(page);
        return true;
    }

    public void PollCalendar(DateTime now, Func<IslandEvent, bool> publish) => _calendar.Poll(now, publish);
    public void JoinCurrentMeeting() => _calendar.JoinCurrent();

    internal bool OpenNumber(int index) => index >= 0 && index < _enabled.Length && OpenPage(_enabled[index]);

    public void HandleWheel(IslandWheelAction action, int direction)
    {
        if (action == IslandWheelAction.Pages && _enabled.Length > 1)
        {
            int index = Array.IndexOf(_enabled, _selectedPage);
            SelectPage(_enabled[(index - direction + _enabled.Length) % _enabled.Length]);
        }
        else if (action == IslandWheelAction.Volume && AudioVolume.Read() is { } volume)
        {
            AudioVolume.Write(volume + direction * .05);
        }
    }
    public int ShelfCount => _shelf.Count;
    public event Action? ShelfAvailabilityChanged;
    public event Action ShelfChanged
    {
        add => _shelf.CountChanged += value;
        remove => _shelf.CountChanged -= value;
    }

    public void AcceptFiles(string[] paths)
    {
        _shelf.AddFiles(paths);
        if (_selectedPage != IslandPage.Clipboard) SelectPage(IslandPage.Shelf);
    }

    private void AddPage(IslandPage key, FrameworkElement page)
    {
        var title = GeneralSettings.PageLabel(key);
        var icon = key == IslandPage.Jira ? PanelIcons.Jira() : PanelIcons.Page(key);
        Button button;
        if (key == IslandPage.Messages)
        {
            var dot = new System.Windows.Shapes.Ellipse { Width = 6, Height = 6,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 0, 0, 0), IsHitTestVisible = false };
            dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "IslandPulse");
            var overlay = new Grid { Children = { icon, dot } };
            button = IconButton(title, overlay);
            void UpdateUnread()
            {
                bool unread = Activity.Latest is not null;
                dot.Visibility = unread ? Visibility.Visible : Visibility.Collapsed;
                button.ToolTip = unread ? "消息 · 有未读" : "消息";
            }
            Activity.UnreadChanged += UpdateUnread;
            ActivityPanel.SettingsChanged += UpdateUnread;
            UpdateUnread();
        }
        else if (key == IslandPage.Home)
        {
            button = MakeFlatButton("主页");
            button.Padding = new Thickness(11, 4, 11, 4);
        }
        else button = IconButton(title, icon);
        if (key == IslandPage.Jira) button.Width = 42;
        System.Windows.Automation.AutomationProperties.SetName(button, title + "标签页");
        var switchTimer = new DispatcherTimer();
        switchTimer.Tick += (_,_) =>
        {
            switchTimer.Stop();
            if(button.IsMouseOver && !IsEditingTodo && _preferences.Interaction?.HoverSwitch==true && key!=_selectedPage)
                SelectPage(key);
        };
        button.MouseEnter += (_,_) =>
        {
            if (_preferences.Interaction is not {HoverSwitch:true} settings) return;
            switchTimer.Interval=TimeSpan.FromMilliseconds(Math.Max(1,settings.SwitchDelay));
            switchTimer.Start();
        };
        button.MouseLeave += (_,_)=>switchTimer.Stop();
        button.Click += (_, _) => { if (key == IslandPage.Clipboard) OpenClipboard(); else SelectPage(key); };
        _pages.Add(key, (button, page));
    }

    private void FitClipboard()
    {
        bool stacked = HasShelf && _clipboardPage.ActualWidth < 650;
        _clipboardPage.ColumnDefinitions[1].Width = HasShelf && !stacked
            ? new GridLength(36, GridUnitType.Star) : new GridLength(0);
        _clipboardPage.RowDefinitions[0].Height = new GridLength(stacked ? 2 : 1, GridUnitType.Star);
        _clipboardPage.RowDefinitions[1].Height = stacked ? new GridLength(1, GridUnitType.Star) : new GridLength(0);

        Grid.SetColumn(_shelfColumn, stacked ? 0 : 1);
        Grid.SetRow(_shelfColumn, stacked ? 1 : 0);
        _shelfColumn.Margin = stacked ? new Thickness(0, 8, 0, 0) : new Thickness(14, 0, 0, 0);
        _shelfColumn.Padding = stacked ? new Thickness(0, 8, 0, 0) : new Thickness(14, 0, 0, 0);
        _shelfColumn.BorderThickness = stacked ? new Thickness(0, 1, 0, 0) : new Thickness(1, 0, 0, 0);
    }

    private void SelectPage(IslandPage key)
    {
        bool wasWebPage = IsWebPage;
        bool wasCalendarPage = IsCalendarPage;
        if (key != IslandPage.Todo) _todo.CancelEditing();
        if (key != IslandPage.Home) _dashboard.Countdown.Cancel();
        if (key != IslandPage.Calendar) _calendar.CancelEdit();
        if (key != IslandPage.Jira) _jira.ReleaseKeyboard();
        if (key != IslandPage.Tools) _tools.ReleaseKeyboard();
        if (key != IslandPage.JiraTasks) _jiraTasks?.ReleaseKeyboard();
        else if (_jiraTasks is null || _jiraTasksFieldsChanged)
        {
            _jiraTasks?.Close();
            _jiraTasks = new JiraTasksView(_todo.AddJiraTodo, OpenJiraTasksWindow);
            _jiraTasks.EditingChanged += editing => JiraTasksEditingChanged?.Invoke(editing);
            _jiraTasksPage.Content = _jiraTasks;
            _jiraTasksFieldsChanged = false;
        }
        var lastPage=_selectedPage;
        _selectedPage = key;
        _shelfColumn.Child = null;
        _shelfPage.Child = null;
        if (key == IslandPage.Clipboard && HasShelf)
            _shelfColumn.Child = _shelf;
        else if (key == IslandPage.Shelf)
            _shelfPage.Child = _shelf;
        FitClipboard();
        var selected = _pages[key];
        _page.Child = selected.Page;
        if(_preferences.Interaction is {} transition && lastPage!=key && IsVisible)
        {
            int direction=Array.IndexOf(_enabled,key)-Array.IndexOf(_enabled,lastPage);
            IslandTransitions.Play(_page,transition.PageEffect,transition,direction);
            IslandTransitions.Play(selected.Button,transition.Indicator,transition,direction);
        }
        if (wasWebPage != IsWebPage || wasCalendarPage != IsCalendarPage)
            ExpandedPresentationChanged?.Invoke();
        foreach (Button button in _navigation.Children)
        {
            button.SetResourceReference(Button.ForegroundProperty, ReferenceEquals(button, selected.Button) ? IslandTheme.Accent : Muted);
            button.SetResourceReference(BackgroundProperty, ReferenceEquals(button, selected.Button) ? IslandTheme.Surface : IslandTheme.Tile);
            var icon = button.Content as System.Windows.Shapes.Path ??
                (button.Content as Grid)?.Children.OfType<System.Windows.Shapes.Path>().FirstOrDefault();
            if (icon is not null)
                icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty,
                    ReferenceEquals(button, selected.Button) ? IslandTheme.Accent : Muted);
        }
        UpdateTimer();
    }

    private void OpenHomeTile(IslandPage page)
    {
        if (_enabled.Contains(page)) SelectPage(page);
    }

    public void SetSystemMetrics(SystemMetrics? metrics)
    {
        _home.Update(metrics);
        _dashboard.Update(metrics);
    }

    public static string MetricsText(SystemMetrics metrics) =>
        $"CPU {Percent(metrics.Cpu)} · 内存 {Percent(metrics.Memory)} · ↓{Rate(metrics.Download)} ↑{Rate(metrics.Upload)}";

    private static string Percent(double? value) => value is { } known ? $"{known:0}%" : "—";
    private static string Rate(double? value) => value switch
    {
        >= 1048576 => $"{value / 1048576:0.#}M/s", >= 1024 => $"{value / 1024:0.#}K/s",
        { } known => $"{known:0}B/s", _ => "—"
    };

    public void SetDevices(IslandEvent message) => _devices.Update(message);

    private ClipboardPopup? _clipboardWindow;
    private IslandEvent? _lastClipboard;

    public void SetClipboard(IslandEvent message)
    {
        _lastClipboard = message;
        _clipboard.Update(message);
        _clipboardWindow?.History.Update(message);
    }

    public void OpenClipboard()
    {
        if (!_enabled.Contains(IslandPage.Clipboard)) return;
        if (!ClipboardSettings.Options.Separate) { SelectPage(IslandPage.Clipboard); return; }
        OpenClipboardPopup(ClipboardPaste.GetForegroundWindow());
    }

    public void OpenClipboardPopup(IntPtr pasteTarget)
    {
        if (!ClipboardSettings.Enabled) return;
        if (_clipboardWindow is { } open)
        {
            open.Reopen(pasteTarget);
            return;
        }
        var popup = new ClipboardPopup(pasteTarget, _preferences);
        if (_lastClipboard is { } message) popup.History.Update(message);
        _clipboardWindow = popup;
        popup.Closed += (_, _) => _clipboardWindow = null;
        popup.Show();
    }

    public void ExpireShelf() => _shelf.Expire();

    public void SetQuota(QuotaSnapshot snapshot)
    {
        Activity.SetQuotaSummary(snapshot, _preferences);
        _quotaSnapshot = snapshot;
        _quotas.Children.Clear();
        _resets.Clear();
        if (snapshot.Accounts.Count == 0)
        {
            _quotas.Children.Add(Label("请在设置中添加额度账号", 13, Muted));
            return;
        }
        var rows = new StackPanel();
        foreach (var account in snapshot.Accounts)
        {
            var heading = Label(account.Name, 19);
            heading.FontWeight = FontWeights.SemiBold;
            var accountHeader = new StackPanel { Orientation = Orientation.Horizontal, Children = { heading } };
            string? plan = account.Details.FirstOrDefault(detail => detail.StartsWith("套餐 ", StringComparison.Ordinal));
            if (plan is not null)
            {
                var pill = new Border { CornerRadius = new CornerRadius(5), Margin = new Thickness(8, 0, 0, 0),
                    Padding = new Thickness(6, 2, 6, 2), VerticalAlignment = VerticalAlignment.Center, Child = Label(plan[3..], 11, Muted) };
                pill.SetResourceReference(Border.BackgroundProperty, IslandTheme.Tile);
                accountHeader.Children.Add(pill);
            }
            rows.Children.Add(accountHeader);
            var columns = new System.Windows.Controls.Primitives.UniformGrid { Columns = 1, Margin = new Thickness(0, 7, 0, 4) };
            columns.SizeChanged += (_, e) =>
                columns.Columns = Math.Clamp((int)(e.NewSize.Width / 255), 1, Math.Clamp(columns.Children.Count, 1, 3));
            foreach (var quota in account.Metrics ?? [])
            {
                var value = QuotaDisplay.Value(quota.Used, _preferences.ShowRemaining);
                var column = new StackPanel { Margin = new Thickness(0, 0, 22, 12) };
                column.Children.Add(Label(quota.Label, 13, Muted));
                var metric = new DockPanel { Margin = new Thickness(0, 4, 0, 5) };
                var reset = Label(QuotaDisplay.ResetCountdown(quota.Reset, DateTimeOffset.UtcNow), 11, Muted);
                reset.VerticalAlignment = VerticalAlignment.Bottom;
                _resets.Add((reset, quota.Reset));
                if (account.Service != "Codex")
                {
                    reset.Margin = new Thickness(4, 0, 0, 3);
                    DockPanel.SetDock(reset, Dock.Right);
                    metric.Children.Add(reset);
                }
                var amount = Label(value is { } number ? $"{number:0.#}%" : "—", 29);
                amount.FontWeight = FontWeights.SemiBold;
                var unit = Label(value is null ? "未知" : _preferences.ShowRemaining ? "剩余" : "已用", 11, Muted);
                unit.Margin = new Thickness(4, 0, 0, 4);
                unit.VerticalAlignment = VerticalAlignment.Bottom;
                metric.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { amount, unit } });
                column.Children.Add(metric);
                if (value is { } known)
                    AddQuotaChart(column, metric, known, account.Color, QuotaDisplay.Describe(value, _preferences.ShowRemaining));
                if (account.Service == "Codex")
                {
                    var timing = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
                    if (quota.Reset is { } at)
                    {
                        var date = Label(QuotaDisplay.ResetDate(at, _preferences.Use24HourClock), 12);
                        date.Margin = new Thickness(0, 0, 8, 0);
                        timing.Children.Add(date);
                    }
                    timing.Children.Add(reset);
                    column.Children.Add(timing);
                }
                columns.Children.Add(column);
            }
            foreach (var balance in account.Balances ?? [])
            {
                var column = new StackPanel { Margin = new Thickness(0, 0, 22, 12) };
                column.Children.Add(Label($"{balance.Currency} API 余额", 13, Muted));
                var amount = Label($"{balance.Amount:0.00####}", 25);
                amount.FontWeight = FontWeights.SemiBold;
                var metric = new DockPanel { Margin = new Thickness(0, 4, 0, 5), Children = { amount } };
                column.Children.Add(metric);
                AddQuotaChart(column, metric, balance.RemainingPercent, account.Color,
                    $"{balance.Currency} {balance.Amount:0.00####} / {balance.Reference:0.00####}");
                column.Children.Add(Label($"本机最高记录 {balance.Reference:0.00####} {balance.Currency}", 11, Muted));
                columns.Children.Add(column);
            }
            if (columns.Children.Count > 0) rows.Children.Add(columns);
            foreach (var detail in account.Details.Where(detail => detail != plan))
                rows.Children.Add(Label(detail, 12, Muted));
            var divider = new Border { Height = 1, Margin = new Thickness(0, 7, 6, 12) };
            divider.SetResourceReference(Border.BackgroundProperty, IslandTheme.Edge);
            rows.Children.Add(divider);
        }
        _quotas.Children.Add(new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
    }

    private void AddQuotaChart(StackPanel column, DockPanel metric, double value, string color, string description)
    {
        if (_preferences.ExpandedQuotaChart == QuotaChartStyle.Ring)
        {
            var ring = QuotaDisplay.MetricRing(value, color, description);
            ring.Margin = new Thickness(0, 1, 8, 0);
            DockPanel.SetDock(ring, Dock.Left);
            metric.Children.Insert(0, ring);
            return;
        }
        var bar = new ProgressBar { Height = 5, Maximum = 100, Value = Math.Clamp(value, 0, 100),
            BorderThickness = new Thickness(0), ToolTip = description };
        bar.SetResourceReference(StyleProperty, "QuotaProgress");
        bar.SetResourceReference(ProgressBar.ForegroundProperty, IslandTheme.Account(color));
        bar.SetResourceReference(ProgressBar.BackgroundProperty, IslandTheme.Edge);
        column.Children.Add(bar);
    }

    public void SetMedia(IslandEvent message)
    {
        _title.Text = message.Title;
        _title.ToolTip = message.Title;
        _artist.Text = string.Join(" · ", new[] { message.Subtitle, message.Media?.Player }.Where(value => !string.IsNullOrWhiteSpace(value)));
        var artwork = message.Media?.Artwork ?? default;
        if (_media is null || !_media.Artwork.Equals(artwork))
        {
            _cover.Source = DecodeArtwork(artwork);
        }
        _media = message.Media;
        bool rebuildControls = !_mediaActions.Select(action => action.Label).SequenceEqual(message.Actions.Select(action => action.Label));
        _mediaActions = message.Actions;
        if (rebuildControls) BuildMediaControls();
        UpdateTimer();
    }

    private void BuildMediaControls()
    {
        _controls.Children.Clear();
        for (int index = 0; index < _mediaActions.Count; index++)
        {
            int slot = index;
            var action = _mediaActions[slot];
            var button = MakeFlatButton(action.Label);
            if (PanelIcons.Playback(action.Label) is { } icon)
            {
                icon.Width = icon.Height = 19;
                button.Content = icon;
            }
            button.MinWidth = 40;
            button.Height = 36;
            button.Margin = new Thickness(2, 0, 2, 0);
            button.Padding = new Thickness(8, 4, 8, 4);
            button.ToolTip = action.Label;
            System.Windows.Automation.AutomationProperties.SetName(button, action.Label);
            button.Click += async (_, _) =>
            {
                button.IsEnabled = false;
                try
                {
                    await _mediaActions[slot].ExecuteAsync(default);
                }
                catch (Exception)
                {
                    _artist.Text = "播放器暂时无法执行这个操作";
                }
                finally
                {
                    button.IsEnabled = true;
                }
            };
            _controls.Children.Add(button);
        }
    }

    private void UpdateTimer()
    {
        RefreshVisiblePage();
        _timer.IsEnabled = IsLoaded;
    }

    private void RefreshVisiblePage()
    {
        var currentTime = DateTime.Now;
        _dashboard.Tick(currentTime, _preferences.Use24HourClock,
            IsHomePage ? GetTodoPreview(DateTimeOffset.Now) : null);
        var clockFormat = _preferences.Use24HourClock ? "HH:mm" : "h:mm tt";
        if (_selectedPage is IslandPage.Todo or IslandPage.Music)
            clockFormat = _preferences.Use24HourClock ? "M月d日 ddd  HH:mm:ss" : "M月d日 ddd  h:mm:ss tt";
        _headerClock.Text = currentTime.ToString(clockFormat, CultureInfo.GetCultureInfo("zh-CN"));
        if (_selectedPage == IslandPage.Quota)
        {
            var now = DateTimeOffset.UtcNow;
            foreach (var (label, reset) in _resets) label.Text = QuotaDisplay.ResetCountdown(reset, now);
        }
        if (!ReferenceEquals(_page.Child, _music))
        {
            return;
        }
        UpdateProgress();
        if (!_volumeDragging && System.Diagnostics.Stopwatch.GetElapsedTime(_lastVolumeRead) >= TimeSpan.FromSeconds(2))
        {
            _lastVolumeRead = System.Diagnostics.Stopwatch.GetTimestamp();
            var current = AudioVolume.Read();
            _volume.IsEnabled = current.HasValue;
            if (current.HasValue)
            {
                _volume.Value = current.Value;
                _volumeValue.Text = $"系统音量 {current * 100:0}%";
            }
            else _volumeValue.Text = "音量不可用";
        }
    }

    private void UpdateProgress()
    {
        if (_media is not { Duration.Ticks: > 0, HasPlaybackPosition: true } media)
        {
            _progress.Visibility = Visibility.Collapsed;
            _time.Text = _remainingTime.Text = "";
        }
        else
        {
            var position = PlaybackPosition(media);
            _progress.Visibility = Visibility.Visible;
            _progress.IsEnabled = media.Seek is not null;
            _progress.ToolTip = _progress.IsEnabled ? "点击或拖动调整播放进度" : "当前播放器未提供进度控制";
            ToolTipService.SetShowOnDisabled(_progress, true);
            if (_seeking is null)
            {
                _progress.Value = position.TotalSeconds / media.Duration.TotalSeconds;
                ShowTimes(position, media.Duration);
            }
        }
        var lines = _media?.Lyrics;
        if (_media is { HasPlaybackPosition: true } && lines is { Count: > 0 })
        {
            int index = LocalLyrics.IndexAt(lines, PlaybackPosition(_media));
            _previousLyric.Text = index > 0 ? lines[index - 1].Text : "";
            _lyric.Text = index >= 0 ? lines[index].Text : "";
            _nextLyric.Text = index + 1 < lines.Count ? lines[index + 1].Text : "";
        }
        else if (lines is { Count: > 0 })
        {
            _previousLyric.Text = "等待播放器提供播放进度";
            _lyric.Text = lines[0].Text;
            _nextLyric.Text = lines.Count > 1 ? lines[1].Text : "";
        }
        else
        {
            _previousLyric.Text = _nextLyric.Text = "";
            _lyric.Text = _media is not null && !_preferences.GeneralOnlineLyrics &&
                !(_media.Player == "网易云音乐" && _preferences.NeteaseOnlineLyrics)
                ? "在设置 → 显示器与时钟中开启跨播放器自动获取歌词" : "暂无同步歌词";
        }
    }

    private void ShowTimes(TimeSpan position, TimeSpan duration)
    {
        _time.Text = FormatTime(position);
        _remainingTime.Text = "-" + FormatTime(duration > position ? duration - position : TimeSpan.Zero);
    }

    private static TimeSpan PlaybackPosition(MediaSnapshot media)
    {
        var seconds = media.Position.TotalSeconds;
        if (media.IsPlaying)
        {
            seconds += Math.Max(0, (DateTimeOffset.UtcNow - media.SampledAt).TotalSeconds) * media.PlaybackRate;
        }
        return TimeSpan.FromSeconds(Math.Clamp(seconds, 0, media.Duration.Ticks > 0 ? media.Duration.TotalSeconds : TimeSpan.FromDays(7).TotalSeconds));
    }

    internal static BitmapImage? DecodeArtwork(ReadOnlyMemory<byte> artwork)
    {
        if (artwork.IsEmpty)
        {
            return null;
        }
        try
        {
            using var stream = new MemoryStream(artwork.ToArray(), writable: false);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 100;
            image.StreamSource = stream;
            image.EndInit();
            return image;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or FormatException or ArgumentException)
        {
            return null;
        }
    }

    private static string FormatTime(TimeSpan value) => $"{(int)value.TotalMinutes:00}:{value.Seconds:00}";

    internal static TextBlock Label(string text, double size, string color = IslandTheme.Ink)
    {
        var label = new TextBlock { Text = text, FontSize = size, TextTrimming = TextTrimming.CharacterEllipsis };
        label.SetResourceReference(TextBlock.ForegroundProperty, color);
        return label;
    }

    internal static Button MakeButton(string text)
    {
        var button = new Button { Content = text, Focusable = false, Margin = new Thickness(0, 0, 6, 0) };
        button.SetResourceReference(StyleProperty, "IslandButton");
        return button;
    }

    internal static Button MakeFlatButton(string text)
    {
        var button = MakeButton(text);
        button.SetResourceReference(StyleProperty, "IslandFlatButton");
        return button;
    }

    private static Button IconButton(string title, FrameworkElement icon)
    {
        var button = MakeButton("");
        button.Content = icon;
        button.Width = 29;
        button.Height = 29;
        button.Padding = new Thickness(5);
        button.Margin = new Thickness(1, 0, 1, 0);
        button.ToolTip = title;
        System.Windows.Automation.AutomationProperties.SetName(button, title);
        return button;
    }
}
