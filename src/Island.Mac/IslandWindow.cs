using Island.Core.Work;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Island.App.Persistence;
using Island.App.Providers;

namespace Island.Mac;

internal sealed record MacPreferences(string Edge = "顶部", bool Light = false, bool Clock = true, string Lyrics = "",
    bool Clipboard = false, int ClipboardLimit = 30, int Scale = 100, string Shape = "刘海",
    bool CarryTodo = true, bool Pomodoro = false, int PomodoroMinutes = 25,
    string[]? Pages = null, bool Pinned = false, string Skin = "经典黑", bool Use24Hour = true, bool TodoEnabled = true, bool CompactTopmost = true,
    int CollapseDelay = 210, bool? CompactJiraSettlement = null,
    MacAgentHotKeys.Shortcut? JoinKey = null, MacAgentHotKeys.Shortcut? PasteKey = null,
    bool ClipboardShortcut = true, bool PinFirst = true, int ClearMinutes = 0, bool Shelf = true,
    bool SeparateClipboard = false, bool AutoPaste = false, bool NearCursor = true, int VisibleClips = 8,
    int ScreenIndex = -1, int Transparency = 100, string? Accent = null, int HoverSeconds = 2,
    bool CollapseOnBlur = true, bool PixelShift = false, int LowBattery = 20, bool BatteryAlerts = false,
    string? StartPage = null, bool RightClickSettings = false, bool WheelPages = false, bool ExpandedTopmost = true,
    string[]? CompactWidgets = null, bool MultipleRings = false, bool RingInitial = true,
    string MusicPreview = "当前歌词", bool Cover = false, bool Rhythm = false,
    bool RemainingQuota = false, bool UseQuotaRing = true, bool WatchExtraQuota = false,
    string[]? ChatAlerts = null, bool Logitech = false, bool HideFullscreen = false, bool MinimizeMaximized = false, string AvoidApps = "",
    bool Minimal = false, int CompactWidth = 0, int CompactHeight = 38, string Material = "纯色",
    bool ShowBluetooth = true, bool ShowControllers = true, bool RecordImages = true, bool SessionOnly = true,
    string[]? CompactOrder = null, int EdgePosition = 50, int FixedWidth = 230,
    Island.Core.IslandDesign? Design = null, Island.Core.IslandDesign[]? Presets = null, Island.Core.IslandInteraction? Interaction = null);

internal sealed partial class IslandWindow : Window
{
    private readonly TodoStore _todo = new();
    private bool _todoEditing;
    private readonly TextBlock _workSummary = Text("");
    private readonly List<(TodoItem Item, Button Label)> _workLabels = [];
    private readonly Dictionary<(string, string), AgentSession> _sessions = new();
    private readonly List<string> _shelf = [];
    private readonly List<string> _clipboard = [];
    private readonly TextBlock _summary = Text("Windows Island · Mac", 13);
    private readonly TextBlock _status = Text("", 11);
    private readonly StackPanel _body = new();
    private readonly DockPanel _panel = new();
    private readonly Border _root = new();
    private readonly DispatcherTimer _tick;
    private readonly DispatcherTimer _memoryTick = new() { Interval = TimeSpan.FromSeconds(1) };
    private MacPreferences _prefs = Load<MacPreferences>("preferences.json") ?? new();
    private DateTime _date = DateTime.Today;
    private string _page = "首页";
    private bool _expanded;
    private bool _polling;
    private bool _mailBusy;
    private string? _lastClipboard;
    private MailMessage[] _messages = [];
    private (string Host, string Address, string Password)? _mail;
    private MusicTrack? _track;
    private string? _compactAlert;
    private DateTimeOffset _alertEnd;
    private DateTimeOffset _lastMail;

    public IslandWindow(bool preview = false)
    {
        _previewMode = preview;
        Title = "灵动岛";
        CanResize = false;
        Topmost = true;
        ShowInTaskbar = false;
        SystemDecorations = SystemDecorations.None;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        _root.Background = new SolidColorBrush(Color.Parse("#151B23"));
        _root.CornerRadius = new CornerRadius(12);
        _root.ClipToBounds = true;
        _root.Child = _summary;
        Content = _root;
        _summary.HorizontalAlignment = HorizontalAlignment.Center;
        _summary.VerticalAlignment = VerticalAlignment.Center;
        _summary.Margin = new Thickness(12, 0);
        _summary.TextTrimming = TextTrimming.None;
        BuildChrome();
        DragDrop.SetAllowDrop(_root, true);
        _root.AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            if (!_prefs.Shelf) return;
            var files = e.DataTransfer.TryGetFiles();
            if (files is null) return;
            AddFiles(files);
            Expand();
            SelectPage("文件");
            e.Handled = true;
        });
        foreach (var entry in Load<AgentSession[]>("agent-sessions.json") ?? [])
            _sessions[(entry.Source, entry.Id)] = entry;
        if (_richClipboard && !_prefs.SessionOnly)
            foreach (var entry in Load<RichEntry[]>("rich-history.json") ?? []) _richHistory.Add((entry.Label,entry.Png,entry.Paths,entry.Rich));
        _clipboard.AddRange(Load<string[]>("clipboard.json") ?? []);
        ConfigureWindowInteraction();
        Opened += (_, _) => { if(!_previewMode)ConfigureAgentShortcuts(); ApplyTheme(); ShowCompact(); if (!_previewMode) { _ = Poll(); _ = RestoreJiraLogin(); } };
        _tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _tick.Tick += (_, _) => { _ = Poll(); if (!_previewMode) { _ = RefreshJiraCompact(); _ = RetryJiraRestore(); } };
        _memoryTick.Tick += (_, _) => { if (_expanded && (_page is "系统" or "首页")) RefreshMemory(); };
        if (!_previewMode) { _tick.Start(); _memoryTick.Start(); }
        Closed += (_, _) => { _agentHotKeys?.Dispose();CloseAgentNotices();_lifetime.Cancel(); _todo.StopTimers(DateTimeOffset.Now); _tick.Stop(); _memoryTick.Stop(); _focusCollapse.Stop(); _hoverExpand.Stop(); };
    }

    private static T? Load<T>(string name)
    {
        try { return LocalDataStore.ReadProtected<T>(name); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { return default; }
    }

    private static TextBlock Text(string value, double size = 13) =>
        new() { Text = value, FontSize = size, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

    private static Button Button(string caption, Action action)
    {
        var button = new Button { Content = caption, Margin = new Thickness(0, 0, 5, 4) };
        button.Click += (_, _) => action();
        return button;
    }

    private Button ActionButton(string caption, Func<Task> action)
    {
        var button = new Button { Content = caption, Margin = new Thickness(0, 0, 5, 4) };
        bool running = false;
        button.Click += async (_, _) =>
        {
            if (running) return;
            running = true;
            button.IsEnabled = false;
            _pendingActions++;
            try { await action(); }
            catch (Exception ex) { ReportError(ex); }
            finally
            {
                _pendingActions--;
                running = false;
                button.IsEnabled = true;
            }
        };
        return button;
    }

    private static WrapPanel Row(params Control[] items)
    {
        var row = new WrapPanel { Margin = new Thickness(0, 3, 0, 3) };
        foreach (var item in items) row.Children.Add(item);
        return row;
    }

    private void ApplyTheme()
    {
        if (Application.Current is { } app) app.RequestedThemeVariant = _prefs.Light ? ThemeVariant.Light : ThemeVariant.Dark;
        ApplyIslandPalette();
    }

    private bool SideDock => _prefs.Edge is "左侧" or "右侧";
    private readonly LayoutTransformControl _sideContent = new();

    private void ResizeIsland(double width, double height)
    {
        if (_dragging) return;
        if (!_expanded && SideDock) (width, height) = (height, width);
        var screen = _placement is {} placed ? Screens.ScreenFromPoint(new PixelPoint(placed.CenterX,placed.Top)) ?? Screens.Primary : Screens.ScreenFromWindow(this) ?? Screens.Primary;
        if (_prefs.ScreenIndex >= 0 && _prefs.ScreenIndex < Screens.All.Count) screen = Screens.All[_prefs.ScreenIndex];
        if (screen is null) { Width = width * _prefs.Scale / 100d; Height = height * _prefs.Scale / 100d; return; }
        var area = screen.WorkingArea;
        var factor = _prefs.Scale / 100d;
        // Match the native desktop pixel grid before saving/reusing the center anchor.
        // Fractional logical sizes can otherwise round differently after a native resize callback.
        Width = Math.Min(Math.Round(width * factor * DesktopScaling,MidpointRounding.AwayFromZero)/DesktopScaling, area.Width / DesktopScaling);
        Height = Math.Min(Math.Round(height * factor * DesktopScaling,MidpointRounding.AwayFromZero)/DesktopScaling, area.Height / DesktopScaling);
        int w = (int)Math.Round(Width * DesktopScaling), h = (int)Math.Round(Height * DesktopScaling);
        if (_placement is {} saved)
        {
            var target=new PixelPoint(Math.Clamp(saved.CenterX-w/2,area.X,Math.Max(area.X,area.Right-w)),Math.Clamp(saved.Top,area.Y,Math.Max(area.Y,area.Bottom-h)));
            if(Position!=target)Position=target;
            return;
        }
        int shift = _prefs.PixelShift && !_expanded ? DateTime.Now.Minute % 5 - 2 : 0;
        int Along(int space) => Math.Clamp((int)Math.Round(space * _prefs.EdgePosition / 100d) + shift, 0, Math.Max(0, space));
        var docked = SideDock
            ? new PixelPoint(_prefs.Edge == "左侧" ? area.X : area.Right - w, area.Y + Along(area.Height - h))
            : new PixelPoint(area.X + Along(area.Width - w), _prefs.Edge == "底部" ? area.Bottom - h : area.Y);
        if(Position!=docked)Position=docked;
    }

    private void ShowCompact()
    {
        _hoverExpand.Stop();
        _expanded = false;
        _hoverOpened=false;_peekCard=false;_lastInteraction=Environment.TickCount64;
        if(_prefs.Design!=null)ApplyIslandPalette();
        Topmost = _prefs.CompactTopmost;
        _root.Padding = new Thickness(0);
        _root.CornerRadius = new CornerRadius(_prefs.Shape == "胶囊" ? 18 : 7);
        _summary.IsVisible = true;
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        if(Quiet){_alertEnd=default;_compactAlert=null;}
        var reminder=Quiet?"":Island.App.UI.Reimbursement.Reminder();
        if(reminder==""&&!_expanded && DesignCompact())return;
        var now = DateTime.Now;
        var state = CompactPresentation(now);
        var agentCaption=AgentCompactCaption();
        bool composed = (_prefs.CompactWidgets is { Length: > 0 } || _prefs.CompactOrder != null)
            && _alertEnd <= DateTimeOffset.Now && agentCaption == null;
        var musicLyric = _prefs.CompactWidgets == null && !composed ? CurrentNeteaseLyric() : null;
        bool settlement = ShowJiraSettlement && state.Chips.Length > 0;
        string? context = settlement && !composed ? agentCaption ?? musicLyric ?? (_prefs.Clock ? CompactClock(now) : null) : null;
        if (!settlement && (agentCaption ?? musicLyric) is { } caption) state = (caption, [], false);
        if (_compactAlert != null && _alertEnd > DateTimeOffset.Now && !(_macGame&&Interaction.GameQuiet))
        {
            settlement = false;
            state = (_compactAlert, [], false);
        }
        if(reminder!=""&&_alertEnd<=DateTimeOffset.Now)
        {
            settlement=false;composed=false;state=("AI 报销 · "+reminder,[],false);
        }
        _summary.Text = state.Caption;
        ToolTip.SetTip(_summary, _jiraCredentials is null ? "未登录 Jira · 当前时间" :
            $"Jira · {_jiraCredentials.Username} · {now:yyyy-MM}\n" +
            (_jiraCompact?.Matches(_jiraCredentials.Username,now,_jiraHoursQuery.Key)==true
                ? (_jiraCompact.Metrics is null?$"{_jiraCompact.CompletedTasks}/{_jiraCompact.Tasks} 项已完成":_jiraCompact.MetricsCaption())+$" · 更新 {_jiraCompact.UpdatedAt:MM-dd HH:mm:ss}\n" : "") +
            (_jiraHoursQuery.Items is null?(_completedBasis==CompletedHoursBasis.PlannedDevelopment?"已完成任务的计划开发工时 / 当月计划开发工时":"已完成任务的实际开发工时 / 当月计划开发工时"):"自定义 Jira 统计")+
            (_jiraSyncError is null?"":"\n同步异常："+_jiraSyncError));
        if (agentCaption is null && musicLyric is not null) ToolTip.SetTip(_summary, musicLyric);
        if (settlement)
        {
            var tip = SettlementTooltip(now);
            ToolTip.SetTip(_summary, tip);
            ToolTip.SetTip(_metricStrip, tip);
        }
        if (!_expanded)
        {
            string? note = settlement && _jiraCredentials is { } account && _settlement.Role is not null && _jiraSyncError is not null &&
                _settlementSnapshot?.Matches(account.Username, _settlement, JiraSettlementPeriod.At(now)) != true
                ? "同步失败" : null;
            SetMetricChips(state.Chips, state.Stale, note, context);
            bool useIcons = state.Chips.Length > 0;
            Control content = useIcons ? _metricStrip : _summary;
            _root.CornerRadius = new CornerRadius(_prefs.Design?.CompactRadius??(_prefs.Shape == "胶囊" ? 100 : 7));
            var target = composed ? (Control)_widgets : content;
            if (_sideContent.Child != target || !SideDock) _sideContent.Child = null;
            if (!composed) _widgets.Children.Clear();
            if (SideDock)
            {
                _root.Child = _sideContent;
                _sideContent.LayoutTransform = new RotateTransform(_prefs.Edge == "左侧" ? -90 : 90);
                _sideContent.Child = target;
            }
            else _root.Child = target;
            if (composed) ComposeWidgets(content, useIcons);
            content = target;
            var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
            double factor = _prefs.Scale / 100d;
            double available = screen is null ? 1000 * factor : (SideDock ? screen.WorkingArea.Height : screen.WorkingArea.Width) / DesktopScaling - 12;
            double limit = Math.Max(3, Math.Min(1000 * factor, available));
            content.IsVisible = true;
            content.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double width = Math.Min(limit, Math.Max(useIcons ? 52 : 210 * factor, Math.Ceiling(content.DesiredSize.Width) + 4));
            content.Measure(new Size(width - 2, double.PositiveInfinity));
            if (_prefs.Minimal || _prefs.Shape == "指示条" || _maximizedStrip)
            {
                content.IsVisible = false;
                ResizeIsland(72, 7);
            }
            else
            {
                content.IsVisible = true;
                ResizeIsland(_prefs.CompactWidth == 0 ? width / factor : _prefs.CompactWidth,
                    _prefs.CompactHeight);
            }
        }
    }

    private void Expand()
    {
        _hoverExpand.Stop();
        if (_expanded) return;
        _expanded = true;
        _peekCard=false;_macTucked=false;_revealed=false;
        if(_prefs.Design!=null)ApplyIslandPalette();
        Opacity = 1;
        IsHitTestVisible = true;
        Topmost = _prefs.ExpandedTopmost;
        _root.Padding = new Thickness(14, 5, 14, 10);
        _root.CornerRadius = new CornerRadius(_prefs.Design?.Radius??23);
        _widgets.Children.Clear();
        _sideContent.Child = null;
        _root.Child = _panel;
        ResizeExpanded();
        string? start=Interaction.Start switch
        {
            "首页"=>"首页","指定页面"=>Interaction.Fixed,"当前活动"=>AgentCompactCaption()!=null?"AI 会话":
                _track?.Playing==true?"音乐":UpcomingTitle()!=null?"日历":_messages.Length>0?"消息":"首页",_=>null
        };
        if (!_todoEditing && start!=null && _navButtons.ContainsKey(start)) SelectPage(start);
        else if (_body.Children.Count == 0) SelectPage(_page);
        if(_prefs.Interaction!=null)AnimateMac(_root,Interaction.Animation);
    }

    public void Reveal(string? page = null)
    {
        Show();
        Expand();
        Activate();
        if (page is not null) SelectPage(page);
    }

    private async Task Poll()
    {
        if (_polling) return;
        _polling = true;
        try
        {
            if(!_previewMode)PollQuietAndClaims();
            bool changed = await PollAgents();
            if (changed && _expanded && _page == "AI 会话") ShowAgents();
            var now = DateTimeOffset.Now;
            var activeBefore = _todo.Items.FirstOrDefault(item => item.IsTiming)?.Id;
            if (!_todo.Tick(now)) _status.Text = "工时保存失败，请检查本机存储";
            if (!_todoEditing && _expanded && _page == "待办" && activeBefore != _todo.Items.FirstOrDefault(item => item.IsTiming)?.Id) ShowTodo();
            RefreshWorkTime(now);
            var due = _todo.Items.Where(item => _prefs.TodoEnabled && item.IsDue(now)).ToArray();
            if (due.Length > 0 && _todo.Save(_todo.Items.Select(item => due.Contains(item) ? item with { RemindedAt = now } : item).ToArray()))
            {
                _compactAlert = $"待办提醒 · {due[0].Title}";
                _alertEnd = now.AddSeconds(5);
                if (_expanded&&!Quiet) _status.Text = _compactAlert;
            }
            ExpireClipboard(now);
            if (_prefs.Clipboard && Clipboard is { } clipboard && await clipboard.TryGetTextAsync() is { Length: > 0 } value &&
                value != _lastClipboard && value.Length <= 16000)
            {
                _lastClipboard = value;
                _clipboard.Remove(value);
                _clipboard.Insert(0, value);
                _copiedAt[value] = now;
                if (_clipboard.Count > _prefs.ClipboardLimit) _clipboard.RemoveRange(_prefs.ClipboardLimit, _clipboard.Count - _prefs.ClipboardLimit);
                SaveClipboard();
                if (_expanded && _page == "剪贴板") ShowClipboard();
            }
            if (!_previewMode) await PollRichClipboard();
            if (_mail.HasValue && now - _lastMail > TimeSpan.FromMinutes(1)) await CheckMail();
            UpdateLivePages(now);
            UpdateSummary();
        }
        catch (Exception ex) { if (_expanded) _status.Text = FriendlyError(ex); }
        finally { _polling = false; }
    }

    private void SelectPage(string page)
    {
        if(_page!=page && _prefs.Interaction!=null)AnimateMac(_body,Interaction.PageEffect);
        _page = page;
        _status.Text = "";
        _todoEditing = false;
        _workLabels.Clear();
        _body.Children.Clear();
        UpdateNavigation();
        switch (page)
        {
            case "工具": ShowTools(); break;
            case "首页": ShowHome(); break;
            case "日历":
                _calendarView = CalendarStore.Options.DefaultView;
                _date = DateTime.Today;
                _calendarMonth = new(_date.Year, _date.Month, 1);
                ShowCalendar();
                _ = SyncCalendars();
                break;
            case "Jira": ShowJiraCreate(); break;
            case "Jira 任务": ShowJiraTasks(); break;
            case "AI 会话": ShowAgents(); break;
            case "AI 额度": ShowQuota(); break;
            case "待办": ShowTodo(); break;
            case "音乐": ShowMusic(); break;
            case "剪贴板": ShowClipboard(); break;
            case "文件": ShowFiles(); break;
            case "系统": ShowSystem(false); break;
            case "设备": ShowSystem(true); break;
            case "消息": ShowMessages(); break;
            case "小红书":
                if (OperatingSystem.IsMacOS()) _body.Children.Add(new MacWebPage { Height = 470 });
                _body.Children.Add(ActionButton("在浏览器打开小红书", async () => await MacServices.Open("https://www.xiaohongshu.com/explore")));
                break;
            case "设置": ShowSettings(); break;
        }
    }

    private void SaveTodos(IReadOnlyList<TodoItem> list)
    {
        if (!_todo.Save(list)) { _status.Text = _todo.ReadError ?? "无法保存待办。"; return; }
        _todoEditing = false;
        if (_page == "日历") ShowCalendar(); else ShowTodo();
    }

    private void ReplaceTodo(TodoItem item) => SaveTodos(_todo.Items.Select(row => row.Id == item.Id ? item : row).ToArray());

    private void RefreshWorkTime(DateTimeOffset now)
    {
        _workSummary.Text = $"{_date:MM-dd} 实际工时 {WorkTime.Format(_todo.WorkedOn(DateOnly.FromDateTime(_date), now))} · 暂停不计时";
        foreach (var (original, label) in _workLabels)
        {
            var item = _todo.Items.FirstOrDefault(row => row.Id == original.Id) ?? original;
            var caption = item.Sessions.Length == 0 ? item.Title
                : $"{item.Title} · {(item.IsTiming ? "计时中 " : "累计 ")}{WorkTime.Format(item.Elapsed(now))}";
            if (label.Content is TextBlock text) text.Text = caption;
            else label.Content = caption;
        }
    }

    private void MoveTodo(TodoItem item, int step)
    {
        var items = _todo.Items.ToList();
        int index = items.FindIndex(row => row.Id == item.Id);
        int next = index + step;
        if (index < 0 || next < 0 || next >= items.Count) return;
        (items[next], items[index]) = (items[index], items[next]);
        SaveTodos(items);
    }


    private void EditTodo(TodoItem item)
    {
        _todoEditing = true;
        _body.Children.Clear();
        var title = new TextBox { Text = item.Title };
        var reminder = new TextBox { Text = item.Reminder?.ToString("yyyy-MM-dd HH:mm"), Watermark = "提醒时间 yyyy-MM-dd HH:mm" };
        var link = new TextBox { Text = item.Url, Watermark = "https://…" };
        var days = new CheckBox[7];
        for (int i = 0; i < days.Length; i++) days[i] = new CheckBox
        { Content = "日一二三四五六"[i].ToString(), IsChecked = (item.Weekly & (1 << i)) != 0 };
        PageHeading("编辑待办", "标题、日期、提醒与标记");
        var planned = new CalendarDatePicker { SelectedDate = item.PlannedDay?.ToDateTime(TimeOnly.MinValue) ?? _date };
        var priority = new ComboBox { ItemsSource = new[] { "无优先级", "高优先级", "中优先级", "低优先级" }, SelectedItem = item.Priority ?? "无优先级" };
        var color = new ComboBox { ItemsSource = new[] { "无颜色" }.Concat(TodoColors.Keys).ToArray(), SelectedItem = item.Color ?? "无颜色" };
        var deadline = new CalendarDatePicker { SelectedDate = item.Deadline?.ToDateTime(TimeOnly.MinValue) };
        var project = new TextBox { Text = item.Project, Watermark = "临时", Width = 180, MaxLength = 60 };
        _body.Children.Add(SettingRow("项目", project));
        _body.Children.Add(SettingRow("截止日", Row(deadline, Flat("清除", () => deadline.SelectedDate = null))));
        _body.Children.Add(SettingRow("计划日期", planned));
        _body.Children.Add(SettingRow("优先级", priority));
        _body.Children.Add(SettingRow("颜色", color));
        _body.Children.Add(title);
        _body.Children.Add(reminder);
        _body.Children.Add(link);
        _body.Children.Add(Row(days));
        _body.Children.Add(Row(Button("保存", () =>
        {
            if (title.Text?.Trim() is not { Length: > 0 } text) { _status.Text = "请输入标题"; return; }
            DateTimeOffset? time = null;
            if (!string.IsNullOrWhiteSpace(reminder.Text))
            {
                if (!DateTimeOffset.TryParse(reminder.Text, out var parsed)) { _status.Text = "请输入有效日期"; return; }
                time = parsed;
            }
            var url = link.Text?.Trim();
            if (!string.IsNullOrEmpty(url) && (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")))
            { _status.Text = "请输入有效的 HTTP 或 HTTPS 链接"; return; }
            int weekly = time.HasValue ? days.Select((box, i) => box.IsChecked == true ? 1 << i : 0).Sum() : 0;
            var current = _todo.Items.FirstOrDefault(row => row.Id == item.Id) ?? item;
            ReplaceTodo(current with { Title = text,
                Deadline = deadline.SelectedDate is { } due ? DateOnly.FromDateTime(due) : null,
                Project = string.IsNullOrWhiteSpace(project.Text) ? null : project.Text.Trim(), Reminder = time, Weekly = weekly, Url = url,
                PlannedDay = planned.SelectedDate is { } day ? DateOnly.FromDateTime(day) : null,
                Priority = priority.SelectedItem as string is "无优先级" ? null : priority.SelectedItem as string,
                Color = color.SelectedItem as string is "无颜色" ? null : color.SelectedItem as string,
                RemindedAt = time == item.Reminder && weekly == item.Weekly ? item.RemindedAt : null });
        }), Button("取消", ShowTodo)));
        if (Uri.TryCreate(item.Url, UriKind.Absolute, out var existing) && existing.Scheme is "http" or "https")
            _body.Children.Add(ActionButton("打开链接", async () => await MacServices.Open(existing.AbsoluteUri)));
    }

    private async Task Excel(bool import)
    {
        _dialogOpen = true;
        try { await TransferExcel(import); }
        finally { _dialogOpen = false; }
    }

    private async Task TransferExcel(bool import)
    {
        var format = new FilePickerFileType("Excel") { Patterns = ["*.xlsx"], AppleUniformTypeIdentifiers = ["org.openxmlformats.spreadsheetml.sheet"] };
        if (import)
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { FileTypeFilter = [format] });
            if (files.FirstOrDefault()?.TryGetLocalPath() is { } path)
                SaveTodos(TodoSpreadsheet.Merge(_todo.Items, await Task.Run(() => TodoSpreadsheet.Import(path))));
        }
        else
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            { SuggestedFileName = "灵动岛待办.xlsx", DefaultExtension = "xlsx", FileTypeChoices = [format] });
            if (file?.TryGetLocalPath() is { } path)
            {
                var snapshot = _todo.Items;
                await Task.Run(() => TodoSpreadsheet.Export(path, snapshot));
                _status.Text = $"已导出 {snapshot.Count} 条待办";
            }
        }
    }

    private void AddFiles(IEnumerable<IStorageItem> files)
    {
        foreach (var file in files)
            if (file.TryGetLocalPath() is { } path && !_shelf.Contains(path)) _shelf.Add(path);
    }

    private void ShowFiles()
    {
        _body.Children.Clear();
        PageHeading("文件置物架", "拖入文件临时中转，移除条目不会删除原文件。");
        _body.Children.Add(ActionButton("添加文件", async () =>
        {
            AddFiles(await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = true }));
            ShowFiles();
        }));
        foreach (var path in _shelf)
        {
            var drag = Button("拖出副本", () => { });
            drag.AddHandler(InputElement.PointerPressedEvent, async (_, e) =>
            {
                if (!e.GetCurrentPoint(drag).Properties.IsLeftButtonPressed) return;
                e.Handled = true;
                try
                {
                    using IStorageItem? item = Directory.Exists(path)
                        ? await StorageProvider.TryGetFolderFromPathAsync(path)
                        : await StorageProvider.TryGetFileFromPathAsync(path);
                    if (item is null)
                    {
                        _status.Text = "原文件已移动或不可访问";
                        return;
                    }

                    var transfer = new DataTransfer();
                    transfer.Add(DataTransferItem.CreateFile(item));
                    await DragDrop.DoDragDropAsync(e, transfer, DragDropEffects.Copy);
                }
                catch (Exception error)
                {
                    _status.Text = FriendlyError(error);
                }
            }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            _body.Children.Add(Row(ActionButton(Path.GetFileName(path), async () => await MacServices.Open(path)),
                ActionButton("在 Finder 中显示", async () => await MacServices.Run("/usr/bin/open", "-R", "--", path)),
                drag, Button("移除", () => { _shelf.Remove(path); ShowFiles(); })));
        }
    }

    private async Task CheckMail()
    {
        if (_mailBusy || _mail is not { } account) return;
        _mailBusy = true;
        _lastMail = DateTimeOffset.Now;
        try
        {
            var next = await MacServices.ReadMail(account.Host, 993, account.Address, account.Password);
            if (next.Except(_messages).Any())
            {
                _compactAlert = "邮箱收到新消息";
                _alertEnd = DateTimeOffset.Now.AddSeconds(5);
            }
            _messages = next;
            if (_expanded && _page == "消息") ShowMessages();
        }
        finally { _mailBusy = false; }
    }

}
