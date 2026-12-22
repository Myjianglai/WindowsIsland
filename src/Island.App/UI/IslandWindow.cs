using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Island.App.Presentation;
using Island.App.Persistence;
using Island.App.Providers;
using Island.Core.Events;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace Island.App.UI;

internal sealed partial class IslandWindow : Window
{
    private const int ExtendedStyle = -20;
    private const int NoActivateStyle = 0x08000000;
    private const uint MoveOnlyWithoutActivation = 0x0015;
    private const double StripLength = 100;
    private const double StripThickness = 5;
    private const double BaseWidth = 454;
    private const double BaseHeight = 424;
    private static readonly Size PreferredExpandedSize = new(IslandHome.BoardWidth + 30, 445);
    private readonly Border _surface;
    private readonly Grid _host;
    private readonly Path _wings = new() { IsHitTestVisible = false };
    private System.Windows.Rect _lastWingBounds;
    private DockEdge _lastWingEdge;
    private readonly ExpandedTabs _tabs;
    private PluginItem? _openingWeather;
    private IntPtr _handle;
    private IntPtr _beforeTodoEditing;
    private bool _webKeyboard;
    private System.Drawing.Point _dragStart;
    private System.Drawing.Point _windowStart;
    private bool _dragged;
    private bool _dragAllowed;
    private int _revision;
    private bool _selectingOpeningPage;
    private DockEdge _edge;
    private IslandPreferences _preferences = new();
    private int _shift;
    private int _shiftIndex;
    private long _lastShift = Stopwatch.GetTimestamp();
    private long _checkedAvoidance;
    private IntPtr _foreground;
    private string? _foregroundName;
    private bool _avoided;
    private bool _fullscreen;
    private bool _maximizedStrip;
    private Dictionary<(Guid, string), (double Used, DateTimeOffset? Reset)> _lastUsed = new();
    private IslandEvent? _banner;
    private TextBlock? _compactLyrics;
    private TextBlock? _compactMetrics;
    private TextBlock? _compactClock;
    private long _clockSecond = -1;
    private Image? _compactCover;
    private Rectangle[] _rhythm = [];
    private double _peak;
    private long _peakAt;
    private bool _samplingAudio;
    private bool _inTaskbar;
    private double _taskbarThickness;
    private SystemMetrics? _metrics;
    private DeviceBattery[] _deviceLevels = [];
    private TodoPreview? _todoPreview;
    private IslandState _state;
    private QuotaAccountStatus[] _pinned = [];

    public event Action? IslandClicked;
    public event Action<IReadOnlyList<DeviceBattery>>? DevicesChanged;
    public IReadOnlyList<DeviceBattery> Devices => _deviceLevels;
    public event Action<IslandPreferences>? DockChanged;
    public bool IsDragging => _surface.IsMouseCaptured || _tabs.IsEditing;
    public bool IsEditingTodo => _tabs.IsEditingTodo;
    public void OpenClipboard() => _tabs.OpenClipboard();
    public void OpenClipboardPopup(IntPtr pasteTarget) => _tabs.OpenClipboardPopup(pasteTarget);
    public bool OpenPage(IslandPage page) => _tabs.OpenPage(page);
    public void OpenJiraTasksWindow() => _tabs.OpenJiraTasksWindow();
    public void JoinCurrentMeeting() => _tabs.JoinCurrentMeeting();
    private (string Title, string Source, string State, int Count)? _activeAgent;
    private IslandEvent? _compactMessage;
    private readonly System.Windows.Controls.Primitives.Popup _messageBanner = new() { AllowsTransparency = true };
    private IslandEvent? _messageDemo;
    public bool HasMessagePreview => _messageDemo is not null || _tabs.CanShowMessages && _tabs.Activity.PreviewMessageCount > 0;
    public bool IsMessageBannerHovered => _messageBanner.Child?.IsMouseOver == true;
    public bool IsAgentNoticeHovered => _surface.IsMouseOver || IsMessageBannerHovered;
    public event Action<bool>? AgentNoticeDismissRequested;
    public event Action<IslandEvent>? MessageDemoRequested;
    public void RequestMessageDemo(IslandEvent sample) => MessageDemoRequested?.Invoke(sample);
    public void SetMessageDemo(IslandEvent? sample) => _messageDemo = sample;
    public bool HasAgentApproval => _tabs.CanShowAgent && _tabs.Activity.HasApproval;
    public int RunningAgentCount => _tabs.Activity.Running.Length;
    public bool IsApprovalVisible => IsVisible && !IsAvoided && _state == IslandState.Expanded &&
        _tabs.IsAgentPage && HasAgentApproval;
    public bool CanUseApprovalShortcut => IsApprovalVisible && _tabs.Activity.HasSingleApproval;
    public void OpenAgentPage() => _tabs.OpenAgentPage();
    public void DecideApproval(string decision)
    {
        if (CanUseApprovalShortcut) _tabs.Activity.DecideSingleApproval(decision);
    }
    public event Action? MessagePreviewChanged;
    public event Action? AllMessagesRequested;

    public void OpenAllMessages() => _tabs.OpenAllMessages();

    public bool RecordMessage(IslandEvent message) => _tabs.Activity.Record(message);
    public void SyncChatRead(string source, long boundary) => _tabs.Activity.SyncChatRead(source, boundary);

    public void CheckAgentActivity(Func<IslandEvent, bool> publish, bool restoring = false)
    {
        if (_state == IslandState.Expanded && _tabs.IsAgentPage) _tabs.Activity.MarkAgentRemindersSeen();
        _tabs.Activity.Poll(publish, restoring, _state == IslandState.Compact && _activeAgent is not null,
            canShowApprovals: !WorkMode.Active && IsVisible && !IsAvoided && _tabs.CanShowAgent);
        var running = _tabs.Activity.CompactRunning;
        (string Title, string Source, string State, int Count)? next = ActivityPanel.Options.Compact && running.Length > 0
            ? (running[0].Title, running[0].Source, running[0].State, running.Length) : null;
        var message = _tabs.Activity.CompactMessage;
        if (next == _activeAgent && ReferenceEquals(message, _compactMessage)) return;
        _activeAgent = next;
        _compactMessage = message;
        RefreshCompact();
    }
    public void CheckTodoReminders(Func<IslandEvent, bool> publish)
    {
        _ = RefreshSettlementAsync();
        RefreshCustomRotation();
        _tabs.ExpireShelf();
        var now = DateTimeOffset.Now;
        _tabs.TickHome(now);
        Reimbursement.Tick();
        _tabs.PollCalendar(now.LocalDateTime, publish);
        if (ActivityPanel.Options.Todo) _tabs.CheckTodoReminders(now, publish);
        UpdateTodoPreview(now);
    }
    public bool IsAvoided => _avoided || _fullscreen;

    public IslandWindow(Action openSettings, Action? refreshQuota = null, Action? openMessageSettings = null, Action? openCalendarSettings = null,
        Action<PluginItem>? openPluginSettings = null)
    {
        Title = "Windows 灵动岛";
        Width = BaseWidth;
        Height = BaseHeight;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        UseLayoutRounding = true;
        FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI");
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/Island;component/UI/IslandChrome.xaml", UriKind.Relative)
        });
        IslandTheme.Apply(Resources, _preferences);

        _tabs = new ExpandedTabs(openSettings, () =>
        {
            refreshQuota?.Invoke();
            _ = RefreshSettlementAsync(manual: true);
        }, openCalendarSettings, openPluginSettings);
        _tabs.Activity.OpenMessageSettings = openMessageSettings ?? openSettings;
        PluginCatalog.Current.Changed += RefreshCompact;
        _tabs.Activity.MessageDetailsChanged += () =>
        {
            _compactMessage = _tabs.Activity.CompactMessage;
            if (_state == IslandState.MessagePreview) Display(_state, null);
            else RefreshCompact();
        };
        _tabs.Activity.UnreadChanged += () =>
        {
            _compactMessage = _tabs.Activity.CompactMessage;
            RefreshCompact();
        };
        _tabs.CompactLyricsToggled += () =>
        {
            bool enabled = _preferences.ShowCompactMusic && _preferences.CompactLyrics && _preferences.CompactMusic == MusicPreview.Lyric;
            DockChanged?.Invoke(_preferences with
            {
                ShowCompactMusic = true, CompactLyrics = true, CompactMusic = enabled ? MusicPreview.Track : MusicPreview.Lyric
            });
        };
        _tabs.Minimize = ()=>CollapseRequested?.Invoke();
        PreviewKeyDown += (_,e)=>
        {
            if(_state!=IslandState.Expanded || _tabs.IsEditing || e.OriginalSource is System.Windows.Controls.Primitives.TextBoxBase)return;
            if(e.Key==Key.Escape){CollapseRequested?.Invoke();return;}
            var modifier=Behavior.PageKeys switch {"Alt"=>ModifierKeys.Alt,"Ctrl"=>ModifierKeys.Control,"Shift"=>ModifierKeys.Shift,_=>ModifierKeys.None};
            if(modifier==ModifierKeys.None || Keyboard.Modifiers!=modifier)return;
            var key=e.Key==Key.System?e.SystemKey:e.Key;
            if(key is Key.Left or Key.Right){
                _tabs.HandleWheel(IslandWheelAction.Pages,key==Key.Left?1:-1);
                e.Handled=true;
            }
            else if(key is >=Key.D1 and <=Key.D9)e.Handled=_tabs.OpenNumber(key-Key.D1);
        };
        _tabs.TodoEditingChanged += SetTodoKeyboardFocus;
        AddHandler(Mouse.PreviewMouseDownEvent, new MouseButtonEventHandler(ActivateTextEditor), handledEventsToo: true);
        AddHandler(Mouse.PreviewMouseUpEvent, new MouseButtonEventHandler((_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left) _tabs.ReleaseTodoEditorFocus();
        }), handledEventsToo: true);
        Deactivated += (_, _) =>
        {
            _tabs.ReleaseTodoEditorFocus(outsideWindow: true);
            SetTodoKeyboardFocus(false);
        };
        _tabs.Xiaohongshu.KeyboardRequested += () =>
        {
            if (_webKeyboard) return;
            _webKeyboard = true;
            SetTodoKeyboardFocus(true);
        };
        _tabs.Xiaohongshu.Hidden += () =>
        {
            if (!_webKeyboard) return;
            _webKeyboard = false;
            SetTodoKeyboardFocus(false);
        };
        _tabs.ExpandedPresentationChanged += () =>
        {
            if (_selectingOpeningPage) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_state == IslandState.Expanded) Display(IslandState.Expanded, null);
            }));
        };
        _todoPreview = _tabs.GetTodoPreview(DateTimeOffset.Now);
        _tabs.TodoItemsChanged += () => UpdateTodoPreview(DateTimeOffset.Now);
        _tabs.ShelfChanged += () =>
        {
            if (_tabs.HasShelf) RefreshCompact();
        };
        _tabs.ShelfAvailabilityChanged += RefreshCompact;
        _surface = new Border
        {
            Width = StripLength,
            Height = StripThickness,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(19),
            ClipToBounds = true,
        };
        _surface.SetResourceReference(Border.BackgroundProperty, IslandTheme.Surface);
        _surface.SetResourceReference(Border.BorderBrushProperty, IslandTheme.Edge);
        _surface.AllowDrop = true;
        _surface.PreviewDragOver += (_, e) =>
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            bool plugin = e.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } files &&
                files[0].EndsWith(".island", StringComparison.OrdinalIgnoreCase);
            e.Effects = (plugin || _tabs.HasShelf) && !_avoided && _state is not (IslandState.Banner or IslandState.MessagePreview)
                ? e.AllowedEffects & DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        _surface.PreviewDrop += (_, e) =>
        {
            if (!_avoided && _state is not (IslandState.Banner or IslandState.MessagePreview) &&
                e.Data.GetData(DataFormats.FileDrop) is string[] paths)
            {
                if (paths.Length == 1 && paths[0].EndsWith(".island", StringComparison.OrdinalIgnoreCase))
                    Dispatcher.InvokeAsync(() => PluginCards.Import(paths[0]));
                else if (_tabs.HasShelf)
                {
                    _tabs.AcceptFiles(paths);
                    IslandClicked?.Invoke();
                }
                else return;
                e.Effects = e.AllowedEffects & DragDropEffects.Copy;
                e.Handled = true;
            }
        };
        _wings.SetResourceReference(Shape.FillProperty, IslandTheme.Surface);
        _host = new Grid { Children = { _wings, _surface } };
        Content = _host;
        _surface.LayoutUpdated += (_, _) => UpdateNotchWings();
        _surface.PreviewMouseLeftButtonDown += BeginDrag;
        _surface.PreviewMouseMove += MoveDrag;
        _surface.PreviewMouseLeftButtonUp += EndDrag;
        _surface.MouseRightButtonUp += (_, e) =>
        {
            if (_state != IslandState.Expanded || !_preferences.RightClickSettings) return;
            openSettings();
            e.Handled = true;
        };
        _surface.PreviewMouseWheel += (_,e) =>
        {
            if (_state!=IslandState.Expanded || _preferences.Interaction is not { } cfg || e.Delta==0) return;
            if (Keyboard.Modifiers == ModifierKeys.None && e.OriginalSource is DependencyObject target &&
                WeatherPanel.OverForecastList(target)) return;
            bool match=cfg.Modifier switch
            {
                "Alt"=>Keyboard.Modifiers==ModifierKeys.Alt,"Shift"=>Keyboard.Modifiers==ModifierKeys.Shift,
                "Ctrl"=>Keyboard.Modifiers==ModifierKeys.Control,"直接滚动"=>true,_=>false
            };
            if (!(_tabs.OverTabs && cfg.Wheel) && !match) return;
            _tabs.HandleWheel(IslandWheelAction.Pages,Math.Sign(e.Delta));
            e.Handled=true;
        };
        _surface.MouseWheel += (_, e) =>
        {
            if (_state != IslandState.Expanded || e.Delta == 0 || _preferences.WheelAction == IslandWheelAction.None) return;
            _tabs.HandleWheel(_preferences.WheelAction, Math.Sign(e.Delta));
            e.Handled = true;
        };
        SystemEvents.DisplaySettingsChanged += OnDisplaysChanged;
        SystemEvents.UserPreferenceChanged += OnSystemThemeChanged;
        JiraSettlementSettings.Changed += InvalidateSettlement;
        Closed += (_, _) =>
        {
            JiraSettlementSettings.Changed -= InvalidateSettlement;
            PluginCatalog.Current.Changed -= RefreshCompact;
            _settlementLifetime.Cancel();
            _tabs.StopWorkTimers();
            _messageBanner.IsOpen = false;
            SystemEvents.DisplaySettingsChanged -= OnDisplaysChanged;
            SystemEvents.UserPreferenceChanged -= OnSystemThemeChanged;
            _tabs.Xiaohongshu.Dispose();
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _handle = new WindowInteropHelper(this).Handle;
        SetWindowLong(_handle, ExtendedStyle, GetWindowLong(_handle, ExtendedStyle) | NoActivateStyle);
    }

    private void SetTodoKeyboardFocus(bool editing)
    {
        if (_handle == IntPtr.Zero) return;
        int style = GetWindowLong(_handle, ExtendedStyle);
        if (editing)
        {
            SetWindowLong(_handle, ExtendedStyle, style & ~NoActivateStyle);
            var foreground = GetForegroundWindow();
            if (foreground == _handle) return;
            _beforeTodoEditing = foreground;
            if (!Activate()) SetForegroundWindow(_handle);
        }
        else
        {
            SetWindowLong(_handle, ExtendedStyle, style | NoActivateStyle);
            if (GetForegroundWindow() == _handle && _beforeTodoEditing != IntPtr.Zero && _beforeTodoEditing != _handle)
                SetForegroundWindow(_beforeTodoEditing);
            _beforeTodoEditing = IntPtr.Zero;
        }
    }

    private void ActivateTextEditor(object sender, MouseButtonEventArgs e)
    {
        for (var target = e.OriginalSource as DependencyObject; target is not null;
             target = target is Visual ? VisualTreeHelper.GetParent(target) : LogicalTreeHelper.GetParent(target))
        {
            if (target is TextBoxBase { IsReadOnly: false, IsEnabled: true } or PasswordBox { IsEnabled: true })
            {
                SetTodoKeyboardFocus(true);
                return;
            }
        }
    }

    public void ResetPosition()
    {
        DockChanged?.Invoke(_preferences with { Edge = DockEdge.Top, Position = 50, Monitor = null });
    }

    private void OnSystemThemeChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
            Dispatcher.InvokeAsync(() =>
            {
                if (_preferences.Skin == IslandSkin.System || _preferences.Design!=null)
                {
                    RefreshSkin();
                    IslandTheme.RefreshWindows(_preferences);
                }
            });
    }

    public void ApplyPreferences(IslandPreferences preferences)
    {
        if (_preferences.Skin != preferences.Skin || _preferences.Material != preferences.Material ||
            _preferences.IslandBackground != preferences.IslandBackground ||
            _preferences.IslandText != preferences.IslandText || _preferences.IslandAccent != preferences.IslandAccent ||
            _preferences.IslandOpacity != preferences.IslandOpacity)
        {
            IslandTheme.Apply(Resources, preferences);
        }
        bool settlementChanged = (_preferences.CompactJiraSettlement == true) != (preferences.CompactJiraSettlement == true);
        _preferences = preferences.Normalize();
        _tucked=_retractPending=_peek=_exposed=false;
        _surface.Opacity=WholeOpacity;
        _idleAt=Environment.TickCount64;
        RefreshSkin();
        _todoPreview = _preferences.CompactTodo ? _tabs.GetTodoPreview(DateTimeOffset.Now) : null;
        var scale = _preferences.Scale / 100d;
        Width = BaseWidth * scale;
        Height = BaseHeight * scale;
        _surface.LayoutTransform = new ScaleTransform(scale, scale);
        IslandTheme.RefreshWindows(_preferences);
        _tabs.ApplyPreferences(_preferences);
        _shiftIndex = _shift = 0;
        _lastShift = Stopwatch.GetTimestamp();
        _checkedAvoidance = 0;
        _foreground = IntPtr.Zero;
        PlaceDock(_state == IslandState.Compact && !_awaitingCollapse);
        if (!_awaitingCollapse)
        {
            Display(_state, _banner);
        }
        if (settlementChanged) InvalidateSettlement();
    }

    public bool IsPointerNear(double margin)
    {
        if (!IsVisible || !_surface.IsLoaded || _surface.ActualWidth <= 0 || _surface.ActualHeight <= 0)
        {
            return false;
        }
        var cursor = Forms.Cursor.Position;
        if (_state == IslandState.Compact && !_preferences.AlwaysOnTop && !_inTaskbar && WindowFromPoint(cursor) != _handle)
            return false;
        Point point = _surface.PointFromScreen(new Point(cursor.X, cursor.Y));
        double bridge = _state == IslandState.Expanded && _preferences.InTaskbar ? _taskbarThickness : 0;
        return point.X >= -margin - (_edge == DockEdge.Left ? bridge : 0)
            && point.X <= _surface.ActualWidth + margin + (_edge == DockEdge.Right ? bridge : 0)
            && point.Y >= -margin - (_edge == DockEdge.Top ? bridge : 0)
            && point.Y <= _surface.ActualHeight + margin + (_edge == DockEdge.Bottom ? bridge : 0);
    }

    public void SetMedia(IslandEvent message)
    {
        bool hadPreview = ShowsMusic;
        bool hadLyrics = UsesCompactLyrics;
        var previousTitle = _tabs.TrackTitle;
        bool hadCover = _tabs.CoverArt is not null;
        _tabs.SetMedia(message);
        if (hadPreview != ShowsMusic || hadLyrics != UsesCompactLyrics
            || (ShowsMusic && (hadCover != (_tabs.CoverArt is not null)
                || (ShowsMusicText && !UsesCompactLyrics && previousTitle != _tabs.TrackTitle))))
        {
            RefreshCompact();
        }
        if (_compactCover is not null) _compactCover.Source = _tabs.CoverArt;
        if (_preferences.Design?.Tint=="封面") RefreshSkin();
    }
    public void SetClipboard(IslandEvent message) => _tabs.SetClipboard(message);
    public void SetDevices(IslandEvent message)
    {
        _tabs.SetDevices(message);
        var devices = message.Devices?.ToArray() ?? [];
        if (_deviceLevels.SequenceEqual(devices)) return;
        _deviceLevels = devices;
        DevicesChanged?.Invoke(devices);
        if (_preferences.CompactDevices) RefreshCompact();
    }

    private void UpdateTodoPreview(DateTimeOffset now)
    {
        if (!_preferences.CompactTodo) return;
        var next = _tabs.GetTodoPreview(now);
        if (next == _todoPreview) return;
        _todoPreview = next;
        RefreshCompact();
    }
    public void SetSystemMetrics(SystemMetrics? metrics)
    {
        bool changed = (_metrics is null) != (metrics is null);
        _metrics = metrics;
        _tabs.SetSystemMetrics(metrics);
        if (changed)
        {
            RefreshCompact();
        }
        else if (metrics is not null && _compactMetrics is not null)
        {
            _compactMetrics.Text = ExpandedTabs.MetricsText(metrics);
        }
    }

    public IReadOnlyList<IslandEvent> SetQuota(QuotaSnapshot snapshot)
    {
        _tabs.SetQuota(snapshot);
        _pinned = snapshot.Accounts.Where(account => account.Pinned).Take(3).ToArray();
        RefreshCompact();
        var used = new Dictionary<(Guid, string), (double Used, DateTimeOffset? Reset)>();
        var alerts = new List<IslandEvent>();
        int threshold = AgentReminders.Options.QuotaPercent;
        foreach (var account in snapshot.Accounts.Where(account => account.Id != Guid.Empty &&
            account.Service is "Codex" or "Claude" or "Claude Code"))
        {
            foreach (var metric in account.Metrics ?? [])
            {
                var key = (account.Id, metric.Key);
                if (metric.Used is not { } current)
                {
                    if (_lastUsed.TryGetValue(key, out var last)) used[key] = last;
                    continue;
                }
                used[key] = (current, metric.Reset);
                if (threshold <= 0 || !_lastUsed.TryGetValue(key, out var previous)) continue;
                bool reset = previous.Used >= threshold && current < threshold &&
                    previous.Reset is { } before && metric.Reset is { } after && after > before;
                var kind = reset ? AgentNoticeKind.QuotaReset
                    : previous.Used < threshold && current >= threshold ? AgentNoticeKind.QuotaLow : (AgentNoticeKind?)null;
                if (kind is null) continue;
                AgentReminderAudio.Play(kind.Value);
                if (AgentReminders.ShowOnIsland(kind.Value))
                    alerts.Add(AgentReminders.Create(kind.Value, account.Service, $"{account.Name} · {metric.Label}", $"已使用 {current:0.#}%"));
            }
        }
        _lastUsed = used;
        return alerts;
    }

    private Border MessageCardHost(bool single) => new()
    {
        Padding = new Thickness(12, 6, 12, 8),
        Child = _tabs.Activity.NewMessagesView(() => AllMessagesRequested?.Invoke(),
            () => MessagePreviewChanged?.Invoke(), single, _messageDemo)
    };

    private void RefreshCompact()
    {
        if (_state != IslandState.Compact) return;
        if (_awaitingCollapse) { _compactRefreshPending = true; return; }
        Display(IslandState.Compact, null);
    }

    private bool _awaitingCollapse;
    private bool _compactRefreshPending;
    private Action? _displayCompletion;

    public void Display(IslandState state, IslandEvent? message, Action? completed = null)
    {
        var previousState = _state;
        _state = state;
        if (state!=IslandState.Compact) { _tucked=false; _peek=false; _surface.Opacity=WholeOpacity; _surface.RenderTransform=Transform.Identity; _over=false; _entered=0; _exposed=false; }
        if (previousState!=state)
        {
            _idleAt=Environment.TickCount64;
            RefreshSkin();
        }
        _displayCompletion = completed ?? _displayCompletion;
        _banner = message;
        bool showMessageBanner = !_avoided && !_fullscreen && state == IslandState.MessagePreview &&
            ActivityPanel.Options.Reminder == MessageReminder.Banner;
        bool showAgentBelow = !_avoided && !_fullscreen && state == IslandState.Banner && message?.AgentNotice is not null &&
            _edge == DockEdge.Top && AgentReminders.Options.Appearance.BelowNotch;
        var visualState = _avoided || showMessageBanner || showAgentBelow ? IslandState.Compact : state;
        bool closing = visualState == IslandState.Compact && previousState == IslandState.Expanded;
        bool opening = visualState == IslandState.Expanded && previousState != IslandState.Expanded;
        _awaitingCollapse = visualState == IslandState.Compact && (closing || _displayCompletion is not null);
        var motion = opening || closing
            ? IslandMotionTiming.For(_preferences.Motion, opening, SystemParameters.ClientAreaAnimation)
            : new IslandMotionTiming(150, 150, 120, 0, 0, 0);
        if (_preferences.Interaction is { } config && (opening||closing))
            motion = Saving?default:MotionFor(config,opening);
        if (!showMessageBanner && !showAgentBelow) _messageBanner.IsOpen = false;
        if (visualState != IslandState.Expanded || previousState != IslandState.Expanded || !_tabs.IsWebPage)
            _tabs.Xiaohongshu.SetPanelReady(false);
        if (visualState == IslandState.Expanded && previousState == IslandState.Compact)
        {
            _selectingOpeningPage = true;
            try
            {
                if (_openingWeather != null) _tabs.OpenWeather(_openingWeather);
                else _tabs.SelectOpeningPage();
            }
            finally { _selectingOpeningPage = false; }
        }
        bool returnToTaskbar = visualState == IslandState.Compact && (previousState != IslandState.Compact || completed is not null);
        var panelSize = ExpandedSize();
        double panelWidth = panelSize.Width;
        double panelHeight = panelSize.Height;
        FrameworkElement? agentCard = null;
        double noticeWidth = 0, noticeHeight = 0;
        if ((visualState == IslandState.Banner || showAgentBelow) && message?.AgentNotice is not null)
        {
            agentCard = BuildAgentNotice(message);
            agentCard.Resources.MergedDictionaries.Add(Resources);
            System.Windows.Documents.TextElement.SetFontFamily(agentCard, FontFamily);
            var style = AgentReminders.Options.Appearance.Style;
            noticeWidth = Math.Min(panelWidth, AgentNoticeCard.PreferredWidth(style));
            agentCard.Measure(new Size(noticeWidth, Math.Min(panelHeight, AgentNoticeCard.MaximumHeight + 14)));
            noticeHeight = Math.Ceiling(agentCard.DesiredSize.Height);
        }
        if (visualState == IslandState.Expanded)
        {
            double scale = _preferences.Scale / 100d;
            Height = (panelHeight + 24) * scale;
            Width = (panelWidth + 24) * scale;
        }
        PlaceDock(visualState == IslandState.Compact && !returnToTaskbar);
        if (visualState != IslandState.Compact || _inTaskbar || _preferences.AlwaysOnTop)
            Topmost = true;
        var compact = visualState == IslandState.Compact ? CompactContent() : null;
        compact?.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        bool vertical = _edge is DockEdge.Left or DockEdge.Right;
        double limit = BaseWidth - 24;
        bool fixedSize = visualState == IslandState.Compact && !_preferences.AutoCompactWidth &&
            !_preferences.Minimal && !_avoided && !_maximizedStrip && _preferences.Shape != IslandShape.Indicator;
        double desiredLength = fixedSize ? _preferences.CompactWidth : (compact?.DesiredSize.Width ?? 0) + 18;
        if ((fixedSize || compact is not null) && DockScreen() is { } screen)
        {
            var work = screen.WorkingArea;
            var dpi = GetTargetDpi(new System.Drawing.Point(work.Left + work.Width / 2, work.Top + work.Height / 2));
            var scale = _preferences.Scale / 100d;
            limit = Math.Max(StripLength, (vertical ? work.Height : work.Width) * 96 / (dpi * scale) - 26);
            double needed = (Math.Min(desiredLength, limit) + 24) * scale;
            if (vertical && needed > Height)
            {
                Height = needed;
                PlaceDock(!returnToTaskbar);
            }
            else if (!vertical && needed > Width)
            {
                Width = needed;
                PlaceDock(!returnToTaskbar);
            }
        }
        double length = compact is null && !fixedSize ? StripLength : Math.Clamp(desiredLength, StripLength, limit);
        double thickness = compact is null && !fixedSize ? StripThickness : _preferences.CompactHeight;
        if (_tucked)
        {
            length=Behavior.LipWidth==0 ? _beforeTuck : Behavior.LipWidth;
            thickness=Behavior.Lip=="贴边隐身"?6:Behavior.LipHeight;
        }
        if (_peek && compact!=null) { length=compact.DesiredSize.Width+20; thickness=68; }
        if (_inTaskbar) thickness = Math.Min(thickness, _taskbarThickness);
        var (width, height) = visualState switch
        {
            IslandState.Expanded => (panelWidth, panelHeight),
            IslandState.Banner when agentCard is not null => (noticeWidth, noticeHeight),
            IslandState.Banner => (390d, 144d),
            IslandState.MessagePreview => (Math.Min(ActivityPanel.Options.Reminder == MessageReminder.Banner ? 395 : 495, panelWidth),
                ActivityPanel.Options.Reminder == MessageReminder.Panel && _tabs.Activity.PreviewMessageCount > 1 ? 210d : 138d),
            _ when vertical => (thickness, Math.Min(length, Height / (_preferences.Scale / 100d))),
            _ => (length, thickness)
        };
        _surface.SetResourceReference(Border.BackgroundProperty, visualState == IslandState.Expanded && _tabs.IsCalendarPage &&
            _preferences.Material == IslandMaterial.Solid ? IslandTheme.CalendarSurface :
            visualState == IslandState.Compact && compact is null && (_preferences.Shape == IslandShape.Indicator || _maximizedStrip)
                ? IslandTheme.Edge : IslandTheme.Surface);
        if (_tucked) _surface.Background=Brushes.Transparent;
        double radius = visualState == IslandState.Compact ? Math.Min(thickness / 2,_preferences.Design?.CompactRadius??40) :
            _preferences.Design?.Radius??_preferences.ExpandedRadius;
        if (_tucked) _surface.BorderThickness=new Thickness(0);
        else if (_preferences.Design is { } d) _surface.BorderThickness=new Thickness(d.Material=="纯色"?1:d.Rim?d.RimWidth:0);
        else _surface.BorderThickness=new Thickness(1);
        var previousRadius = _surface.CornerRadius;
        var targetRadius = _preferences.Shape != IslandShape.Notch ? new CornerRadius(radius) : _edge switch
        {
            DockEdge.Left => new CornerRadius(0, radius, radius, 0),
            DockEdge.Right => new CornerRadius(radius, 0, 0, radius),
            DockEdge.Bottom => new CornerRadius(radius, radius, 0, 0),
            _ => new CornerRadius(0, 0, radius, radius)
        };
        _surface.CornerRadius = targetRadius;
        _surface.BeginAnimation(Border.CornerRadiusProperty, motion.Radius > 0 && previousRadius != targetRadius
            ? new IslandCornerAnimation { From = previousRadius, Duration = TimeSpan.FromMilliseconds(motion.Radius), FillBehavior = FillBehavior.Stop }
            : null);
        int revision = ++_revision;
        bool compactApplied = false;
        void ApplyCompactContent()
        {
            compactApplied = true;
            if (compact is not null && vertical)
                compact.LayoutTransform = new RotateTransform(_edge == DockEdge.Left ? -90 : 90);
            _surface.Child = _tucked ? TuckVisual() : compact is null
                ? (_preferences.Shape == IslandShape.Indicator || _maximizedStrip ? IndicatorFill() : null)
                : new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = compact };
        }
        bool updateCompactNow = visualState == IslandState.Compact && previousState == IslandState.Compact && !returnToTaskbar;
        if (updateCompactNow) ApplyCompactContent();
        if (closing && motion.Fade > 0 && _surface.Child is FrameworkElement outgoing)
        {
            FadeContent(outgoing, false, motion.Fade, 0, () =>
            {
                if (_revision != revision) return;
                ApplyCompactContent();
                if (_surface.Child is FrameworkElement incoming) FadeContent(incoming, true, motion.Fade, 30);
            });
        }
        if (visualState != IslandState.Compact)
        {
            _compactLyrics = null;
            _compactMetrics = null;
            _compactClock = null;
            _compactCover = null;
            _rhythm = [];
            _surface.Child = visualState switch
            {
                IslandState.Expanded => _tabs,
                IslandState.MessagePreview => MessageCardHost(false),
                _ when agentCard is not null => agentCard,
                _ => BannerContent(message!)
            };
            if (visualState == IslandState.Expanded)
            {
                var margin = _tabs.Margin;
                var border = _surface.BorderThickness;
                _tabs.Width = Math.Max(0, panelWidth - border.Left - border.Right - margin.Left - margin.Right);
                _tabs.Height = Math.Max(0, panelHeight - border.Top - border.Bottom - margin.Top - margin.Bottom);
                _tabs.HorizontalAlignment = HorizontalAlignment.Center;
                _tabs.VerticalAlignment = VerticalAlignment.Center;
                if (opening && _tabs.IsHomePage && !Saving && _preferences.Interaction!=null) _tabs.EnterHome(Behavior);
                if (opening && motion.Fade > 0) FadeContent(_tabs, true, motion.Fade, motion.Reveal);
                else { _tabs.BeginAnimation(OpacityProperty, null); _tabs.Opacity = 1; }
            }
        }
        if (showAgentBelow && agentCard is not null)
        {
            _messageBanner.PlacementTarget = _surface;
            _messageBanner.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            var host = new Border { Width = noticeWidth, Height = noticeHeight, Child = agentCard };
            _messageBanner.Child = host;
            _messageBanner.IsOpen = true;
        }
        if (showMessageBanner)
        {
            var card = MessageCardHost(true);
            card.Width = Math.Min(panelWidth, 395);
            card.CornerRadius = new CornerRadius(12);
            card.SetResourceReference(Border.BackgroundProperty, IslandTheme.Surface);
            card.SetResourceReference(Border.BorderBrushProperty, IslandTheme.Edge);
            card.BorderThickness = new Thickness(1);
            card.Resources.MergedDictionaries.Add(Resources);
            _messageBanner.PlacementTarget = _surface;
            _messageBanner.Placement = _edge switch
            {
                DockEdge.Bottom => System.Windows.Controls.Primitives.PlacementMode.Top,
                DockEdge.Left => System.Windows.Controls.Primitives.PlacementMode.Right,
                DockEdge.Right => System.Windows.Controls.Primitives.PlacementMode.Left,
                _ => System.Windows.Controls.Primitives.PlacementMode.Bottom
            };
            _messageBanner.Child = card;
            _messageBanner.IsOpen = true;
        }

        void Finish()
        {
            if (_revision != revision) return;
            var notify = _displayCompletion;
            _displayCompletion = null;
            if (visualState == IslandState.Expanded && _tabs.IsWebPage)
                _tabs.Xiaohongshu.SetPanelReady(true);
            if (visualState == IslandState.Compact)
            {
                if (!compactApplied) ApplyCompactContent();
                _awaitingCollapse = false;
                Topmost = _preferences.AlwaysOnTop || _inTaskbar;
                bool refresh = _compactRefreshPending;
                _compactRefreshPending = false;
                if (refresh || returnToTaskbar && !IsAvoided && _taskbarThickness > 0)
                    Display(IslandState.Compact, null);
            }
            notify?.Invoke();
        }
        Animate(FrameworkElement.WidthProperty, width, motion.Width, motion.Rebound,
            motion.Width >= motion.Height && motion.Width > 0 ? Finish : null);
        Animate(FrameworkElement.HeightProperty, height, motion.Height, 0, motion.Height > motion.Width ? Finish : null);
        if (motion.Width == 0 && motion.Height == 0) Finish();
    }

    private StackPanel? CompactContent()
    {
        _compactLyrics = null;
        _displayedSession = null;
        _compactMetrics = null;
        _compactClock = null;
        _compactCover = null;
        _rhythm = [];
        if (_tucked) return null;
        if (!WorkMode.Active && _peek && PreviewContent() is { } preview) return preview;
        if (_preferences.Minimal || IsAvoided || _maximizedStrip || _preferences.Shape == IslandShape.Indicator)
        {
            return null;
        }
        var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (WorkMode.Active)
        {
            var label = ExpandedTabs.Label(WorkMode.Label, 12, IslandTheme.Accent);
            label.VerticalAlignment = VerticalAlignment.Center;
            label.Margin = new Thickness(6, 0, 6, 0);
            content.Children.Add(label);
            return content;
        }
        Reimbursement.Compact(content);
        var settlement = _preferences.CompactJiraSettlement == true ? BuildSettlementPreview() : BuildCustomHoursPreview();
        if (ActivityPanel.Options.Reminder == MessageReminder.Compact && (_messageDemo ?? _tabs.Activity.CompactMessage) is { } message)
        {
            AddCompactSummary(content, message.IconKey ?? message.Source, string.IsNullOrWhiteSpace(message.Subtitle)
                ? message.Title : $"{message.Title} · {message.Subtitle}", 0, "AccountGreen");
            if (settlement is not null) content.Children.Add(settlement);
            return content;
        }
        if (_activeAgent is { } agent)
        {
            _displayedSession = _tabs.Activity.CompactRunning.FirstOrDefault();
            AddCompactSummary(content, agent.Source, agent.Title, agent.Count, IslandTheme.Accent,
                agent.State == "待确认");
            if (settlement is not null) content.Children.Add(settlement);
            return content;
        }
        bool notch = _preferences.Shape == IslandShape.Notch;
        var groups = new Dictionary<NotchItem, StackPanel>();
        Panel Target(NotchItem item)
        {
            if (!notch) return content;
            if (!groups.TryGetValue(item, out var panel))
            {
                panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                groups.Add(item, panel);
            }
            return panel;
        }
        if (_preferences.CompactQuotas && _pinned.Length > 0)
            Target(NotchItem.Quotas).Children.Add(QuotaDisplay.CompactAccounts(_pinned, _preferences));
        if (ShowsMusic)
        {
            if (_preferences.ShowMusicCover || _preferences.CompactMusic == MusicPreview.Cover)
            {
                FrameworkElement artwork;
                if (_tabs.CoverArt is { } source)
                    artwork = _compactCover = new Image { Source = source, Width = 27, Height = 27, Stretch = Stretch.UniformToFill };
                else
                    artwork = new TextBlock { Text = "♫", FontSize = 14, TextAlignment = TextAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)Resources[IslandTheme.Ink] };
                var cover = new Border { Child = artwork, Width = 27, Height = 27, CornerRadius = new CornerRadius(5), Margin = new Thickness(5, 0, 5, 0),
                    VerticalAlignment = VerticalAlignment.Center, ToolTip = _tabs.TrackTitle };
                cover.SetResourceReference(Border.BackgroundProperty, IslandTheme.Tile);
                Target(NotchItem.Music).Children.Insert(0, cover);
            }
            if (_preferences.ShowMusicRhythm || _preferences.CompactMusic == MusicPreview.Rhythm)
            {
                var bars = new StackPanel { Orientation = Orientation.Horizontal, Height = 24, VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(5, 0, 5, 0), ToolTip = _tabs.TrackTitle };
                _rhythm = Enumerable.Range(0, 5).Select(index =>
                {
                    var bar = new Rectangle { Width = 2.5, Height = 4, RadiusX = 1.25, RadiusY = 1.25,
                        Margin = new Thickness(1, 0, 1, 0), VerticalAlignment = VerticalAlignment.Center };
                    bar.SetResourceReference(Shape.FillProperty, IslandTheme.Accent);
                    bars.Children.Add(bar);
                    return bar;
                }).ToArray();
                Target(NotchItem.Music).Children.Add(bars);
            }
            if (ShowsMusicText)
            {
                _compactLyrics = Text(MusicPreviewText(), 11);
                if (notch && !UsesCompactLyrics)
                    _compactLyrics.MaxWidth = 260;
                else
                    _compactLyrics.Width = notch ? 220 : 108;
                _compactLyrics.Margin = new Thickness(6, 0, 6, 0);
                _compactLyrics.VerticalAlignment = VerticalAlignment.Center;
                Target(NotchItem.Music).Children.Add(_compactLyrics);
            }
        }
        if (_preferences.CompactSystem && _metrics is not null)
        {
            var metricsPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(7, 0, 5, 0) };
            // 保留 BrimDeck PowerIcons.cs 的闪电图形（Apache-2.0）。
            var icon = new Path { Data = Geometry.Parse("M9.2,1.5 L3.8,9 H7.6 L7,14.5 L12.2,7 H8.4 Z"),
                Width = 9, Height = 12, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
            icon.SetResourceReference(Shape.FillProperty, IslandTheme.Accent);
            metricsPanel.Children.Add(icon);
            _compactMetrics = Text(ExpandedTabs.MetricsText(_metrics), 10, true);
            if (notch)
                _compactMetrics.MinWidth = 190;
            else
            {
                _compactMetrics.Width = 121;
                _compactMetrics.TextWrapping = TextWrapping.Wrap;
            }
            metricsPanel.Children.Add(_compactMetrics);
            Target(NotchItem.System).Children.Add(metricsPanel);
        }
        if (_preferences.CompactClock)
        {
            _compactClock = Text(ClockText(DateTime.Now), 11);
            if (notch)
                _compactClock.FontFamily = new FontFamily("Consolas, Microsoft YaHei UI");
            _compactClock.Margin = new Thickness(6, 0, 4, 0);
            _compactClock.VerticalAlignment = VerticalAlignment.Center;
            Target(NotchItem.Clock).Children.Add(_compactClock);
        }
        if (_preferences.CompactDevices)
        {
            var devices = BatteryDeviceChoice.Select(_deviceLevels, _preferences.CompactBatteryDevices);
            foreach (var battery in devices)
            {
                var color = DeviceBatteryView.Tone(battery, _preferences.BatteryWarning, _preferences.BatteryCritical, IslandTheme.Muted);
                var name = ExpandedTabs.Label(battery.Name, 10, color);
                name.MaxWidth = 110;
                var level = ExpandedTabs.Label(battery.Level, 10, color);
                level.Margin = new Thickness(4, 0, 0, 0);
                var label = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(7, 0, 4, 0), ToolTip = $"{battery.Name} · {battery.Level}",
                    Children = { DeviceBatteryView.Gauge(battery, color, 17), name } };
                name.Margin = new Thickness(4, 0, 0, 0);
                if (_preferences.CompactBatteryNumbers) label.Children.Add(level);
                Target(NotchItem.Devices).Children.Add(label);
            }
            if (_preferences.CompactBatteryDevices is null)
            {
                var known = _deviceLevels.Where(device => device.Level != "未知").DistinctBy(BatteryDeviceChoice.From).ToArray();
                if (known.Length > devices.Length)
                {
                    var more = ExpandedTabs.Label($"+{known.Length - devices.Length}", 10, IslandTheme.Muted);
                    more.VerticalAlignment = VerticalAlignment.Center;
                    more.ToolTip = string.Join(Environment.NewLine, known.Select(device => $"{device.Name} · {device.Level}"));
                    Target(NotchItem.Devices).Children.Add(more);
                }
            }
        }
        if (_tabs.HasShelf && _tabs.ShelfCount > 0)
        {
            var label = ExpandedTabs.Label($"{_tabs.ShelfCount} 个文件", 10, IslandTheme.Muted);
            label.VerticalAlignment = VerticalAlignment.Center;
            label.Margin = new Thickness(6, 0, 3, 0);
            Target(NotchItem.Shelf).Children.Add(label);
        }
        if (ActivityPanel.Options.Todo && _preferences.CompactTodo && _todoPreview is { } todo)
        {
            var label = ExpandedTabs.Label(todo.Text, 11, todo.Overdue ? IslandTheme.Alert : IslandTheme.Ink);
            label.MaxWidth = 200;
            label.Margin = new Thickness(7, 0, 5, 0);
            label.VerticalAlignment = VerticalAlignment.Center;
            label.ToolTip = todo.Description;
            Target(NotchItem.Todo).Children.Add(label);
        }
        if (settlement is not null) Target(NotchItem.JiraSettlement).Children.Add(settlement);
        if (notch)
        {
            foreach (var item in _preferences.NotchOrder)
            {
                if (groups.TryGetValue(item, out var group))
                    content.Children.Add(group);
            }
        }
        if (PluginCatalog.Current.CompactItem is { } weather && WeatherCard.From(weather) is { } card)
        {
            content.Children.Insert(0, WeatherPanel.Compact(weather, card, () =>
            {
                _openingWeather = weather;
                try { IslandClicked?.Invoke(); }
                finally { _openingWeather = null; }
            }));
        }
        else if (PluginCatalog.Current.CompactItem is { } plugin)
        {
            var view = plugin.State.View!;
            var label = ExpandedTabs.Label(view.Compact + (plugin.Error == null ? "" : " *"), 12, IslandTheme.Accent);
            label.VerticalAlignment = VerticalAlignment.Center;
            label.Margin = new Thickness(6, 0, 6, 0);
            label.ToolTip = $"{view.Title} · {plugin.State.Updated:MM-dd HH:mm} {plugin.Error}";
            content.Children.Insert(0, label);
        }
        if (_tabs.Activity.UnreadCount is > 0 and int unread)
        {
            var badge = CompactCountBadge(unread);
            badge.Margin = new Thickness(content.Children.Count > 0 ? 7 : 0, 0, 0, 0);
            badge.ToolTip = $"{unread} 条未读消息";
            System.Windows.Automation.AutomationProperties.SetName(badge, $"{unread} 条未读消息");
            content.Children.Add(badge);
        }
        return content.Children.Count > 0 ? content : null;
    }

    private static void AddCompactSummary(StackPanel content, string source, string title, int count, string accent,
        bool waiting = false)
    {
        var dot = ExpandedTabs.Label("●", 11, accent);
        if (waiting) dot.Foreground = SettingsRows.Brush("#F2A742");
        var text = ExpandedTabs.Label(title, 13);
        text.MaxWidth = 205;
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        text.FontWeight = FontWeights.SemiBold;
        var sourceIcon = ActivityPanel.SourceIcon(source);
        foreach (var label in new FrameworkElement[] { dot, sourceIcon, text })
        {
            label.VerticalAlignment = VerticalAlignment.Center;
            label.Margin = new Thickness(0, 0, 7, 0);
            content.Children.Add(label);
        }
        var divider = ExpandedTabs.Label("╌╌", 12, IslandTheme.Muted);
        divider.Margin = new Thickness(7, 0, 7, 0);
        divider.VerticalAlignment = VerticalAlignment.Center;
        content.Children.Add(divider);
        if (count > 0) content.Children.Add(CompactCountBadge(count));
    }

    private static Border CompactCountBadge(int count)
    {
        var number = ExpandedTabs.Label(count.ToString(), 11);
        number.Foreground = Brushes.White;
        number.FontWeight = FontWeights.SemiBold;
        number.HorizontalAlignment = HorizontalAlignment.Center;
        number.VerticalAlignment = VerticalAlignment.Center;
        return new Border { Child = number, MinWidth = 22, Height = 22, CornerRadius = new CornerRadius(11),
            Padding = new Thickness(4, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center,
            Background = SettingsRows.Brush("#224777") };
    }

    private FrameworkElement IndicatorFill()
    {
        var fill = new Border { CornerRadius = new CornerRadius(2) };
        fill.SetResourceReference(Border.BackgroundProperty, IslandTheme.Accent);
        if (_edge is DockEdge.Top or DockEdge.Bottom)
        {
            fill.Width = 37;
            fill.HorizontalAlignment = HorizontalAlignment.Left;
        }
        else
        {
            fill.Height = 37;
            fill.VerticalAlignment = VerticalAlignment.Top;
        }
        return fill;
    }

    private void UpdateNotchWings()
    {
        var dimensions = _surface.RenderSize;
        if (_preferences.Shape != IslandShape.Notch || _inTaskbar
            || Math.Min(dimensions.Width, dimensions.Height) < 18 || !_surface.IsLoaded)
        {
            if (_wings.Data is not null) _wings.Data = null;
            return;
        }
        var bounds = _surface.TransformToAncestor(_host).TransformBounds(new System.Windows.Rect(dimensions));
        if (_wings.Data is not null && _lastWingBounds == bounds && _lastWingEdge == _edge)
            return;
        _lastWingBounds = bounds;
        _lastWingEdge = _edge;
        double length = _edge is DockEdge.Top or DockEdge.Bottom ? bounds.Width : bounds.Height;
        double span = 12 * _preferences.Scale / 100d;
        Point PointAt(double along, double inside) => _edge switch
        {
            DockEdge.Left => new Point(bounds.Left + inside, bounds.Top + along),
            DockEdge.Right => new Point(bounds.Right - inside, bounds.Top + along),
            DockEdge.Bottom => new Point(bounds.Left + along, bounds.Bottom - inside),
            _ => new Point(bounds.Left + along, bounds.Top + inside)
        };
        var shape = new StreamGeometry();
        using (var drawing = shape.Open())
        {
            drawing.BeginFigure(PointAt(-span, 0), true, true);
            drawing.LineTo(PointAt(1, 0), true, false);
            drawing.LineTo(PointAt(1, span), true, false);
            drawing.BezierTo(PointAt(0, span * .45), PointAt(-span * .12, 0), PointAt(-span, 0), true, false);
            drawing.BeginFigure(PointAt(length + span, 0), true, true);
            drawing.LineTo(PointAt(length - 1, 0), true, false);
            drawing.LineTo(PointAt(length - 1, span), true, false);
            drawing.BezierTo(PointAt(length, span * .45), PointAt(length + span * .12, 0), PointAt(length + span, 0), true, false);
        }
        shape.Freeze();
        _wings.Data = shape;
    }

    private bool ShowsMusic => _preferences.ShowCompactMusic && _tabs.HasMusic
        && (_preferences.ShowMusicCover || _preferences.ShowMusicRhythm || ShowsMusicText
            || _preferences.CompactMusic is MusicPreview.Cover or MusicPreview.Rhythm);

    private bool ShowsMusicText => _preferences.ShowCompactMusic && _preferences.CompactMusic is (MusicPreview.Track or MusicPreview.Lyric);

    private bool UsesCompactLyrics => _preferences.ShowCompactMusic && _preferences.CompactMusic == MusicPreview.Lyric
        && _preferences.CompactLyrics && _edge is (DockEdge.Top or DockEdge.Bottom) && _tabs.HasLyrics;

    private string MusicPreviewText() => UsesCompactLyrics
        ? _tabs.CurrentLyric ?? _tabs.TrackTitle : _tabs.TrackTitle;

    private string ClockText(DateTime now)
    {
        bool notch = _preferences.Shape == IslandShape.Notch;
        string format = (notch, _preferences.Use24HourClock) switch
        {
            (true, true) => "yyyy-MM-dd HH:mm:ss",
            (true, false) => "yyyy-MM-dd tt h:mm:ss",
            (false, true) => "HH:mm",
            _ => "h:mm tt"
        };
        return now.ToString(format, System.Globalization.CultureInfo.GetCultureInfo("zh-CN"));
    }

    public void TickDisplay(bool idle)
    {
        if (_compactLyrics is not null)
        {
            var line = MusicPreviewText();
            if (_compactLyrics.Text != line)
            {
                _compactLyrics.Text = line;
            }
        }
        if (_compactClock is not null)
        {
            var now = DateTime.Now;
            long second = now.Ticks / TimeSpan.TicksPerSecond;
            if (_clockSecond != second)
            {
                _clockSecond = second;
                _compactClock.Text = ClockText(now);
            }
        }
        if (_rhythm.Length > 0 && Stopwatch.GetElapsedTime(_peakAt) >= TimeSpan.FromMilliseconds(Saving?700:125))
        {
            _peakAt = Stopwatch.GetTimestamp();
            if (_tabs.Playing && !_samplingAudio)
                SampleAudio();
            else if (!_tabs.Playing)
                _peak = 0;
            for (int index = 0; index < _rhythm.Length; index++)
            {
                double phase = .55 + .45 * Math.Abs(Math.Sin(_peakAt / (double)Stopwatch.Frequency * 7 + index * 1.15));
                _rhythm[index].Height = 3 + 17 * _peak * phase;
            }
        }
        if (Stopwatch.GetElapsedTime(_checkedAvoidance) >= TimeSpan.FromMilliseconds(300))
        {
            _checkedAvoidance = Stopwatch.GetTimestamp();
            _game=false;
            var previouslyForced=_forceTuck;
            _forceTuck=false;
            var (avoid, hide, strip) = ForegroundBehavior();
            if(previouslyForced && !_forceTuck && _tucked)SetTucked(false);
            if (avoid != _avoided || hide != _fullscreen || strip != _maximizedStrip)
            {
                _avoided = avoid;
                _fullscreen = hide;
                _maximizedStrip = strip;
                Opacity = hide ? 0 : 1;
                _surface.IsHitTestVisible = !hide;
                if (!_awaitingCollapse)
                {
                    Display(_state, _banner);
                }
            }
        }
        if (!idle || !_preferences.PixelShift)
        {
            _lastShift = Stopwatch.GetTimestamp();
        }
        else if (Stopwatch.GetElapsedTime(_lastShift) >= TimeSpan.FromMinutes(1))
        {
            int[] offsets = [0, 1, 2, 3, 2, 1, 0, -1, -2, -3, -2, -1];
            _shiftIndex = (_shiftIndex + 1) % offsets.Length;
            _shift = offsets[_shiftIndex];
            _lastShift = Stopwatch.GetTimestamp();
            PlaceDock(_state == IslandState.Compact);
        }
    }

    private async void SampleAudio()
    {
        _samplingAudio = true;
        try
        {
            var peak = await System.Threading.Tasks.Task.Run(AudioVolume.Peak);
            _peak = peak is { } level ? Math.Clamp(level, 0, 1) : 0;
        }
        catch (Exception) { _peak = 0; }
        finally { _samplingAudio = false; }
    }

    private (bool Avoid, bool Hide, bool Indicator) ForegroundBehavior()
    {
        if (IsDragging || !GetWindowRect(_handle, out var island))
        {
            return default;
        }
        var foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero || foreground == _handle || foreground == GetShellWindow())
        {
            return default;
        }
        if (foreground != _foreground)
        {
            GetWindowThreadProcessId(foreground, out uint id);
            if (id == Environment.ProcessId)
                return default;
            _foreground = foreground;
            _foregroundName = null;
            try
            {
                using var process = Process.GetProcessById((int)id);
                _foregroundName = process.ProcessName;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
        bool matches = _preferences.AvoidApps.Any(name => string.Equals(
            name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name,
            _foregroundName, StringComparison.OrdinalIgnoreCase));
        if (DwmGetWindowAttribute(foreground, 9, out var app, Marshal.SizeOf<Rect>()) != 0 && !GetWindowRect(foreground, out app))
        {
            return default;
        }
        var screen = Forms.Screen.FromHandle(_handle).Bounds;
        bool overlaps = island.Left < app.Right && app.Left < island.Right && island.Top < app.Bottom && app.Top < island.Bottom;
        bool fullscreen = app.Left <= screen.Left + 2 && app.Top <= screen.Top + 2
            && app.Right >= screen.Right - 2 && app.Bottom >= screen.Bottom - 2;
        _game=fullscreen || Behavior.Game(_foregroundName);
        _forceTuck=(_game&&Behavior.GameTuck) || (overlaps && IsZoomed(foreground) && Behavior.MaxTuck) ||
            (overlaps && Behavior.BrowserTuck && Island.Core.IslandInteraction.Browser(_foregroundName));
        return (matches && overlaps, _preferences.HideForFullscreen && fullscreen && !_forceTuck,
            _preferences.IndicatorWhenMaximized && overlaps && IsZoomed(foreground));
    }

    private void Animate(DependencyProperty property, double target, int duration, double rebound, Action? completed = null)
    {
        double current = (double)_surface.GetValue(property);
        _surface.SetValue(property, target);
        var animation = duration == 0 ? null : IslandMotionTiming.Dimension(current, target, duration, rebound);
        if (animation is not null && completed is not null)
        {
            animation.Completed += (_, _) => completed();
        }
        _surface.BeginAnimation(property, animation);
    }

    private static void FadeContent(FrameworkElement content, bool reveal, int duration, int delay, Action? completed = null)
    {
        double current = reveal ? 0 : content.Opacity;
        content.BeginAnimation(OpacityProperty, null);
        content.Opacity = reveal ? 1 : 0;
        var fade = new DoubleAnimation(current, content.Opacity, TimeSpan.FromMilliseconds(duration))
        {
            FillBehavior = FillBehavior.Stop, EasingFunction = IslandMotionTiming.Ease()
        };
        if (delay > 0)
        {
            var sequence = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
            sequence.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(delay))));
            sequence.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(delay + duration)), IslandMotionTiming.Ease()));
            content.BeginAnimation(OpacityProperty, sequence);
            return;
        }
        if (completed is not null) fade.Completed += (_, _) => completed();
        content.BeginAnimation(OpacityProperty, fade);
    }

    private FrameworkElement BuildAgentNotice(IslandEvent message) => AgentNoticeCard.Build(message,
        async () =>
        {
            var action = message.AgentNotice?.Open;
            bool openPage = !AgentReminders.Options.Appearance.OpenSession || action is null;
            AgentNoticeDismissRequested?.Invoke(openPage);
            if (!openPage && action is not null) await action.ExecuteAsync(default);
        }, () => AgentNoticeDismissRequested?.Invoke(false));

    private static FrameworkElement BannerContent(IslandEvent message)
    {
        var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        foreach (var action in message.Actions)
        {
            var button = ExpandedTabs.MakeButton(action.Label);
            button.Click += async (_, _) =>
            {
                button.IsEnabled = false;
                try
                {
                    await action.ExecuteAsync(default);
                }
                catch (Exception ex)
                {
                    // 只记录异常类型，避免把事件内容写到诊断输出。
                    Trace.TraceWarning("Island action failed ({0}).", ex.GetType().Name);
                    button.Content = "操作失败";
                }
                finally
                {
                    button.IsEnabled = true;
                }
            };
            actions.Children.Add(button);
        }
        var title = Text(message.Title, 15);
        title.ToolTip = message.Title;
        var subtitle = Text(message.Subtitle ?? string.Empty, 12, true);
        subtitle.ToolTip = message.Subtitle;
        return new StackPanel
        {
            Margin = new Thickness(19, 14, 19, 10),
            Children = { Text(message.Source == "demo" ? "演示通知" : message.Source, 11, true), title, subtitle, actions }
        };
    }

    private static TextBlock Text(string value, double size, bool secondary = false)
    {
        var text = ExpandedTabs.Label(value, size, secondary ? IslandTheme.Muted : IslandTheme.Ink);
        text.Margin = secondary ? new Thickness(0, 3, 0, 0) : default;
        return text;
    }

    private AgentActivity? _displayedSession;
    private AgentActivity? _pressedSession;

    private void BeginDrag(object sender, MouseButtonEventArgs e)
    {
        bool onGrip = false;
        for (var target = e.OriginalSource as DependencyObject; target is not null;
             target = target is Visual ? VisualTreeHelper.GetParent(target) : LogicalTreeHelper.GetParent(target))
        {
            if (ReferenceEquals(target, _tabs.DragGrip)) onGrip = true;
            if (target is System.Windows.Controls.Primitives.ButtonBase or TextBox or ComboBox or ScrollViewer or Slider or XiaohongshuPage)
            {
                return;
            }
        }
        if (!onGrip && _state != IslandState.Compact) return;
        if (GetWindowRect(_handle, out var rect) && _surface.CaptureMouse())
        {
            _pressedSession = _state == IslandState.Compact ? _displayedSession : null;
            _dragAllowed = onGrip;
            _dragStart = Forms.Cursor.Position;
            _windowStart = new System.Drawing.Point(rect.Left, rect.Top);
            _dragged = false;
            e.Handled = true;
        }
    }

    private void MoveDrag(object sender, MouseEventArgs e)
    {
        if (!_dragAllowed || !_surface.IsMouseCaptured || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }
        var point = Forms.Cursor.Position;
        int dx = point.X - _dragStart.X;
        int dy = point.Y - _dragStart.Y;
        _dragged |= Math.Abs(dx) >= 5 || Math.Abs(dy) >= 5;
        if (_dragged)
        {
            MoveTo(_windowStart.X + dx, _windowStart.Y + dy);
        }
    }

    private async void EndDrag(object sender, MouseButtonEventArgs e)
    {
        if (_surface.IsMouseCaptured)
        {
            _surface.ReleaseMouseCapture();
            e.Handled = true;
            if (_dragged)
            {
                var cursor = Forms.Cursor.Position;
                var screen = Forms.Screen.FromPoint(cursor);
                var work = screen.WorkingArea;
                var edge = new[] { (DockEdge.Top, Math.Abs(cursor.Y - work.Top)),
                    (DockEdge.Left, Math.Abs(cursor.X - work.Left)), (DockEdge.Right, Math.Abs(cursor.X - work.Right)),
                    (DockEdge.Bottom, Math.Abs(cursor.Y - work.Bottom)) }
                    .MinBy(pair => pair.Item2).Item1;
                if (_preferences.InTaskbar && TaskbarDock.Find(screen) is { } taskbar)
                    edge = taskbar.Edge;
                var (width, height) = PixelSize(work);
                int position = edge is DockEdge.Top or DockEdge.Bottom
                    ? Percent(cursor.X - work.Left - width / 2, work.Width - width)
                    : Percent(cursor.Y - work.Top - height / 2, work.Height - height);
                DockChanged?.Invoke(_preferences with { Edge = edge, Position = position,
                    Monitor = screen.Primary && _preferences.Monitor is null ? null : screen.DeviceName });
            }
            else
            {
                if (_pressedSession is { State: "运行中" } session && _state == IslandState.Compact &&
                    await ActivityPanel.OpenSession(session)) return;
                IslandClicked?.Invoke();
            }
        }
    }

    private static int Percent(int distance, int span) => span <= 0 ? 50 : Math.Clamp((int)Math.Round(100d * distance / span), 0, 100);

    private Forms.Screen? DockScreen() => Forms.Screen.AllScreens.FirstOrDefault(candidate => candidate.DeviceName == _preferences.Monitor)
        ?? Forms.Screen.PrimaryScreen;

    private Size ExpandedSize()
    {
        if (DockScreen() is not { } screen) return PreferredExpandedSize;
        var work = screen.WorkingArea;
        double dpi = GetTargetDpi(new System.Drawing.Point(work.Left + work.Width / 2, work.Top + work.Height / 2));
        double pixelToLayout = 9600d / (dpi * _preferences.Scale);
        return new Size(
            Math.Max(1, Math.Min(PreferredExpandedSize.Width, work.Width * pixelToLayout - 28)),
            Math.Max(1, Math.Min(PreferredExpandedSize.Height, work.Height * pixelToLayout - 30)));
    }

    private void PlaceDock(bool compact)
    {
        var screen = DockScreen();
        if (_handle == IntPtr.Zero || screen is null)
        {
            return;
        }
        var work = screen.WorkingArea;
        var taskbar = _preferences.InTaskbar ? TaskbarDock.Find(screen) : null;
        _edge = taskbar?.Edge ?? _preferences.Edge;
        _tabs.SetCollapseEdge(_edge);
        _inTaskbar = compact && taskbar.HasValue;
        _taskbarThickness = 0;
        if (taskbar is { } bar)
        {
            var dpi = GetTargetDpi(new System.Drawing.Point(work.Left + work.Width / 2, work.Top + work.Height / 2));
            int thickness = _edge is DockEdge.Top or DockEdge.Bottom ? bar.Bounds.Height : bar.Bounds.Width;
            _taskbarThickness = thickness * 9600d / (dpi * _preferences.Scale);
        }
        _surface.HorizontalAlignment = _edge switch
        {
            DockEdge.Left => HorizontalAlignment.Left,
            DockEdge.Right => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Center
        };
        _surface.VerticalAlignment = _edge switch
        {
            DockEdge.Top => VerticalAlignment.Top, DockEdge.Bottom => VerticalAlignment.Bottom, _ => VerticalAlignment.Center
        };
        double inset = !_inTaskbar && _preferences.Shape == IslandShape.Capsule ? 6 * _preferences.Scale / 100d : 0;
        _surface.Margin = _edge switch
        {
            DockEdge.Left => new Thickness(inset, 0, 0, 0), DockEdge.Right => new Thickness(0, 0, inset, 0),
            DockEdge.Bottom => new Thickness(0, 0, 0, inset), _ => new Thickness(0, inset, 0, 0)
        };
        var (width, height) = PixelSize(work);
        var box = _inTaskbar ? taskbar!.Value.Bounds : work;
        int roomX = Math.Max(0, box.Width - width);
        int roomY = Math.Max(0, box.Height - height);
        int x = box.Left + Math.Clamp((int)Math.Round(roomX * _preferences.Position / 100d) + _shift, 0, roomX);
        int y = box.Top + Math.Clamp((int)Math.Round(roomY * _preferences.Position / 100d) + _shift, 0, roomY);
        MoveTo(_edge switch { DockEdge.Left => box.Left, DockEdge.Right => box.Right - width, _ => x },
            _edge switch { DockEdge.Top => box.Top, DockEdge.Bottom => box.Bottom - height, _ => y });
    }

    private (int Width, int Height) PixelSize(System.Drawing.Rectangle work)
    {
        var dpi = GetTargetDpi(new System.Drawing.Point(work.Left + work.Width / 2, work.Top + work.Height / 2));
        return ((int)Math.Round(Width * dpi / 96), (int)Math.Round(Height * dpi / 96));
    }

    private double GetTargetDpi(System.Drawing.Point anchor)
    {
        var monitor = MonitorFromPoint(anchor, 2);
        return GetDpiForMonitor(monitor, 0, out uint x, out _) == 0
            ? x : VisualTreeHelper.GetDpi(this).PixelsPerInchX;
    }

    private void OnDisplaysChanged(object? sender, EventArgs e)
    {
        _ = Dispatcher.InvokeAsync(() =>
        {
            if (IsVisible)
            {
                if (_state == IslandState.Expanded) Display(_state, null);
                else PlaceDock(_state == IslandState.Compact && !_awaitingCollapse);
            }
        });
    }

    private void MoveTo(int x, int y) => SetWindowPos(_handle, IntPtr.Zero, x, y, 0, 0, MoveOnlyWithoutActivation);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(System.Drawing.Point point, uint flags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(System.Drawing.Point point);

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsZoomed(IntPtr window);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr window, uint attribute, out Rect value, int size);
}
