using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Input;
using Island.App.Persistence;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private readonly HashSet<(Guid, DateTimeOffset)> _pomodoroAlerts = [];
    private readonly HashSet<string> _clipboardPinned = (Load<string[]>("clipboard-pins.json") ?? []).ToHashSet();
    private DateTime _calendarMonth = new(DateTime.Today.Year, DateTime.Today.Month, 1);

    internal sealed record Countdown(string Title, DateTime Date);
    private static HomeCountdownEntry[] Countdowns()
    {
        if (Load<HomeCountdownEntry[]>("home-countdowns.bin") is { } entries) return entries;
        return Load<Countdown>("home-countdown.json") is { } old
            ? [new HomeCountdownEntry(old.Title, old.Date.ToString("yyyy-MM-dd"), false)] : [];
    }

    private static Countdown? NextCountdown() => Countdowns()
        .Select(item => CountdownDates.Target(item, DateTime.Today) is { } date ? new Countdown(item.Name, date) : null)
        .OfType<Countdown>().OrderBy(item => item.Date < DateTime.Today).ThenBy(item => Math.Abs((item.Date - DateTime.Today).Days)).FirstOrDefault();

    private void ShowCountdown()
    {
        _body.Children.Clear();
        var entries = Countdowns().ToList();
        void Save()
        {
            LocalDataStore.WriteProtected("home-countdowns.bin", entries.ToArray());
            SelectPage("首页");
        }
        void Edit(HomeCountdownEntry? current)
        {
            _body.Children.Clear();
            var title = new TextBox { Watermark = "倒计时名称", Text = current?.Name };
            var date = new TextBox { Watermark = "YYYY-MM-DD 或 MM-DD（每年重复）", Text = current?.Date };
            var lunar = new CheckBox { Content = "农历", IsChecked = current?.Lunar ?? false };
            _body.Children.Add(title);
            _body.Children.Add(date);
            _body.Children.Add(lunar);
            _body.Children.Add(Row(Primary("保存", () =>
            {
                var entry = new HomeCountdownEntry(title.Text?.Trim() ?? "", CountdownDates.Normalize(date.Text ?? "", lunar.IsChecked == true), lunar.IsChecked == true);
                if (entry.Name.Length == 0 || CountdownDates.Target(entry, DateTime.Today) == null) { _status.Text = "请填写名称和有效日期"; return; }
                if (current == null) entries.Add(entry); else entries[entries.IndexOf(current)] = entry;
                Save();
            }), Flat("取消", ShowCountdown)));
        }
        _body.Children.Add(Row(Flat("‹ 首页", () => SelectPage("首页")), Primary("＋ 添加倒计时", () => Edit(null))));
        foreach (var item in entries)
            _body.Children.Add(Card(SettingRow($"{item.Name} · {(item.Lunar ? "农历" : "")}{item.Date}",
                Row(Flat("编辑", () => Edit(item)), Flat("删除", () => { entries.Remove(item); Save(); })))));
    }

    private TodoItem[] TodosOn(DateTime day)
    {
        var selected = DateOnly.FromDateTime(day);
        var today = DateOnly.FromDateTime(DateTime.Today);
        return !_prefs.TodoEnabled ? [] : _todo.Items.Where(item => item.AppearsOn(selected, today, _prefs.CarryTodo)).ToArray();
    }

    private void ShowTodo()
    {
        _todoEditing = false; _body.Children.Clear(); _workLabels.Clear();
        if (!_prefs.TodoEnabled)
        {
            _body.Children.Add(Empty("待办已关闭", "可在设置 → 功能 → 待办中重新启用。"));
            _body.Children.Add(Flat("打开待办设置",()=>OpenSettings("待办"))); return;
        }
        var items = FilterTasks(TodosOn(_date));
        var now = new DateTimeOffset(_date);
        var done = items.Count(item => item.IsDone(now));
        var header = new DockPanel();
        var progress = new ProgressBar { Value = done, Maximum = Math.Max(1, items.Length), Height = 4, Width = 86,
            Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        var completion = Row(progress, Muted($"{done}/{items.Length}"), ActionButton("导出 Excel", () => Excel(false)), ActionButton("导入", () => Excel(true)));
        DockPanel.SetDock(completion, Dock.Right); header.Children.Add(completion);
        header.Children.Add(Row(Flat("今天", () => { _date = DateTime.Today; ShowTodo(); }), Flat("笔记", ShowNote), Flat("已安排", () => TaskCollection(false)), Flat("归档", () => TaskCollection(true)), Flat("日历", () => SelectPage("日历"))));
        _body.Children.Add(header);
        TaskFilters();
        var quick = new TextBox { Watermark = $"＋ 添加 {_date:yyyy-MM-dd} 的待办", MaxLength = 200 };
        var day = new CalendarDatePicker { SelectedDate = _date, Width = 140 };
        var quickHoliday = CalendarStore.HolidayOn(_date, CalendarStore.Events(_date, _date.AddDays(1)));
        if (quickHoliday != null) _body.Children.Add(Muted(quickHoliday.Description));
        day.SelectedDateChanged += (_, _) => { if (day.SelectedDate is { } date && date.Date != _date) { _date = date.Date; ShowTodo(); } };
        void Add()
        {
            if (quick.Text?.Trim() is not { Length: > 0 } title) return;
            SaveTodos(_todo.Items.Append(new TodoItem(Guid.NewGuid(), title, null, 0, PlannedDay: DateOnly.FromDateTime(_date), Project: _taskProject is "全部" or "临时" ? null : _taskProject)).ToArray());
        }
        quick.KeyDown += (_, e) => { if (e.Key == Key.Enter) Add(); };
        var add = new Grid { ColumnDefinitions = new ColumnDefinitions("*,8,140,8,Auto,8,Auto") };
        add.Children.Add(quick); Grid.SetColumn(day,2); add.Children.Add(day);
        var addButton = Primary("添加", Add); Grid.SetColumn(addButton,4); add.Children.Add(addButton);
        var today = Flat("今天", () => { _date = DateTime.Today; ShowTodo(); });
        Grid.SetColumn(today, 6); add.Children.Add(today);
        _body.Children.Add(add);
        _body.Children.Add(_workSummary); RefreshWorkTime(DateTimeOffset.Now);
        if (items.Length == 0) _body.Children.Add(Empty("这一天还没有待办", "添加任务后可开始计时，也可从 Jira 加入待办。"));
        foreach (var item in items) _body.Children.Add(TodoRow(item, _date));
        RefreshWorkTime(DateTimeOffset.Now);
    }

    private Control TodoRow(TodoItem item, DateTime day)
    {
        bool done = item.IsDone(new DateTimeOffset(day));
        var dock = new DockPanel();
        var check = Flat(done ? "✓" : "○", () =>
        {
            var current = _todo.Items.First(row => row.Id == item.Id);
            ReplaceTodo(current with { CompletedAt = done ? null : DateTimeOffset.Now });
        });
        DockPanel.SetDock(check, Dock.Left); dock.Children.Add(check);
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        var timer = Flat(item.IsTiming ? "暂停" : item.Sessions.Length > 0 ? "继续" : "开始", () =>
        {
            if (!_todo.ToggleTimer(item.Id, DateTimeOffset.Now)) { _status.Text = "无法保存工时"; return; }
            if (_page == "日历") ShowCalendar(); else ShowTodo();
        });
        actions.Children.Add(Flat("⚑", () => EditTodo(item)));
        timer.IsEnabled = !done; actions.Children.Add(timer);
        var menu = new ContextMenu();
        void Action(string title, Action action) { var entry = new MenuItem { Header = title }; entry.Click += (_,_) => action(); menu.Items.Add(entry); }
        Action("编辑 / 提醒 / 标记", () => EditTodo(item));
        Action("上移", () => MoveTodo(item,-1)); Action("下移", () => MoveTodo(item,1));
        if (Uri.TryCreate(item.Url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
            Action("打开链接", () => _ = MacServices.Open(uri.AbsoluteUri));
        actions.Children.Add(Flat("☷", () => TaskDetails(item.Id)));
        var remove = new ContextMenu();
        var confirm = new MenuItem { Header = "确认删除待办及工时" };
        confirm.Click += (_, _) => SaveTodos(_todo.Items.Where(row => row.Id != item.Id).ToArray());
        remove.Items.Add(confirm);
        var trash = Flat("删除", () => remove.Open());
        trash.ContextMenu = remove;
        actions.Children.Add(trash);
        var more = Flat("···", () => menu.Open()); more.ContextMenu = menu; actions.Children.Add(more);
        DockPanel.SetDock(actions, Dock.Right); dock.Children.Add(actions);
        var label = Flat(item.Title, () => EditTodo(item)); label.HorizontalContentAlignment = HorizontalAlignment.Left;
        label.HorizontalAlignment = HorizontalAlignment.Stretch;
        _workLabels.Add((item, label));
        var title = new TextBlock { Text = item.Title, TextTrimming = TextTrimming.CharacterEllipsis };
        if (done) { title.TextDecorations = TextDecorations.Strikethrough; label.Opacity = .55; }
        label.Content = title;
        ToolTip.SetTip(label, $"{item.Title}\n{item.Priority ?? "无优先级"} · {item.Color ?? "无颜色"}\n{(item.Reminder is { } reminder ? reminder.ToLocalTime().ToString("MM-dd HH:mm") : "未设置提醒")}");
        dock.Children.Add(label);
        var info = new[] { item.Project, item.Priority,
            item.Deadline is { } due ? (item.DeadlinePassed(DateOnly.FromDateTime(DateTime.Today)) ? "已逾期 " : "截止 ") + due.ToString("MM-dd") : null,
            item.Subtasks is { Length: > 0 } children ? $"子任务 {children.Count(child => child.Done)}/{children.Length}" : null };
        var content = new StackPanel { Children = { dock } };
        if (info.Any(field => field != null)) content.Children.Add(Muted(string.Join(" · ", info.OfType<string>())));
        var border = Card(content, outline: true); border.ContextMenu = menu;
        border.Padding = new Thickness(8, 3);
        if (item.Color is { } color && TodoColors.TryGetValue(color, out var hex)) border.BorderBrush = new SolidColorBrush(Color.Parse(hex));
        return border;
    }

    private static readonly Dictionary<string,string> TodoColors = new()
    { ["红色"]="#F36575", ["橙色"]="#FFA75F", ["黄色"]="#E9C858", ["绿色"]="#60C989", ["蓝色"]="#65AFF1", ["紫色"]="#BBA0F5" };

    private void PollPomodoro(DateTimeOffset now)
    {
        if (!_prefs.TodoEnabled || !_prefs.Pomodoro) return;
        foreach (var item in _todo.Items.Where(item => item.IsTiming))
            if (item.Sessions.Last().Start is var start && now - start >= TimeSpan.FromMinutes(_prefs.PomodoroMinutes) && _pomodoroAlerts.Add((item.Id,start)))
            { _compactAlert = $"番茄钟 · {item.Title} · 该休息了"; _alertEnd = now.AddSeconds(8); if(!Quiet)_status.Text = _compactAlert; }
    }

    private void ShowClipboard(string query = "")
    {
        _body.Children.Clear(); PageHeading("剪贴板", _prefs.Clipboard ? "点击复制回剪贴板，⌘V 粘贴到目标应用。" : "剪贴板记录已关闭，可在设置中启用。");
        string filter = "全部";
        var filters = new[] { "全部", "收藏", "图片", "文件", "文字" };
        var choices = new ComboBox { ItemsSource = filters, SelectedIndex = 0 };

        var search = new TextBox { Watermark = "搜索剪贴板", Text = query };
        _body.Children.Add(search);
        var list = new StackPanel { Spacing = 4 }; _body.Children.Add(list);
        void Render()
        {
            list.Children.Clear();
            RenderRichClipboard(list, filter, search.Text ?? "", Render);
            foreach (var value in ClipboardValues().Where(value => filter is not ("图片" or "文件") &&
                (filter != "收藏" || _clipboardPinned.Contains(value)) && value.Contains(search.Text ?? "", StringComparison.OrdinalIgnoreCase)))
            {
                var dock = new DockPanel();
                var actions = Row(Flat(_clipboardPinned.Contains(value) ? "已固定" : "固定", () =>
                {
                    if (!_clipboardPinned.Add(value)) _clipboardPinned.Remove(value);
                    LocalDataStore.WriteProtected("clipboard-pins.json", _clipboardPinned.ToArray()); Render();
                }), Flat("移除", () => { _clipboard.Remove(value); _clipboardPinned.Remove(value); SaveClipboard(); Render(); }));
                DockPanel.SetDock(actions,Dock.Right); dock.Children.Add(actions);
                var copy = ActionButton(value.Length > 100 ? value[..100]+"…" : value, async () =>
                { if (Clipboard is { } target) { _lastClipboard = value; await target.SetTextAsync(value); _status.Text = "已复制"; } });
                copy.Classes.Add("flat"); copy.HorizontalContentAlignment = HorizontalAlignment.Left; dock.Children.Add(copy);
                list.Children.Add(Card(dock, outline:true));
            }
            if (list.Children.Count == 0) list.Children.Add(Empty("暂无剪贴板记录", "启用记录后，复制的文字会出现在这里。"));
        }
        search.TextChanged += (_,_) => Render();
        choices.SelectionChanged += (_, _) => { filter = choices.SelectedItem as string ?? "全部"; Render(); };
        _body.Children.Insert(1, Row(choices, Flat("清空未固定记录", () =>
        {
            _clipboard.Clear();
            _richHistory.Clear();
            SaveRich();
            SaveClipboard();
            Render();
        })));
        Render();
    }

    private void SaveClipboard()
    {
        foreach (var key in _copiedAt.Keys.Except(_clipboard).ToArray()) _copiedAt.Remove(key);
        LocalDataStore.WriteProtected("clipboard-times.json", _copiedAt);
        LocalDataStore.WriteProtected("clipboard.json", _clipboard);
        LocalDataStore.WriteProtected("clipboard-pins.json", _clipboardPinned.ToArray());
    }

    private void RefreshCalendarPage()
    {
        if (_page == "日历" && _expanded) ShowCalendar();
    }

    private void ShowCalendar()
    {
        _body.Children.Clear();
        _workLabels.Clear();
        var views = new[] { "近两日", "未来 7 天", "周视图" };
        var viewBar = Row(views.Select((view, index) => Flat(view, () =>
        {
            _calendarView = index;
            _date = DateTime.Today;
            _calendarMonth = new(_date.Year, _date.Month, 1);
            ShowCalendar();
        })).Append(Flat("日历设置", () => OpenSettings("日历"))).ToArray());
        if (_calendarView >= 0) viewBar.Children[_calendarView].Classes.Add("selected");
        _body.Children.Add(viewBar);
        if (_calendarView == 2) { CalendarWeek(); return; }
        var header = new DockPanel(); var actions = Row(Flat("‹", () => { _calendarMonth = _calendarMonth.AddMonths(-1); ShowCalendar(); }),
            Flat("今天", () => { _date = DateTime.Today; _calendarMonth = new(_date.Year,_date.Month,1); ShowCalendar(); }),
            Flat("›", () => { _calendarMonth = _calendarMonth.AddMonths(1); ShowCalendar(); }),
            ActionButton("刷新日历", async () => { await CalendarStore.RefreshAsync(); if (_page == "日历") ShowCalendar(); }));
        DockPanel.SetDock(actions,Dock.Right); header.Children.Add(actions); header.Children.Add(Text(_calendarMonth.ToString("yyyy年M月"),16));
        var options = CalendarStore.Options;
        int firstDay = options.WeekStart;
        int weekColumn = options.WeekNumbers ? 1 : 0;
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions(options.WeekNumbers ? "Auto,*,*,*,*,*,*,*" : "*,*,*,*,*,*,*"),
            Margin = new Thickness(0, 8)
        };
        for (int row = 0; row < 7; row++) grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (int column = 0; column < 7; column++)
        {
            var label = Muted("日一二三四五六"[(column + firstDay) % 7].ToString());
            label.HorizontalAlignment = HorizontalAlignment.Center;
            Grid.SetColumn(label, column + weekColumn);
            grid.Children.Add(label);
        }
        int offset = ((int)_calendarMonth.DayOfWeek - firstDay + 7) % 7;
        var firstDate = _calendarMonth.AddDays(-offset);
        var events = CalendarStore.Events(firstDate, firstDate.AddDays(42));
        if (options.WeekNumbers)
        {
            grid.Children.Add(Muted("周", 9));
            for (int week = 0; week < 6; week++)
            {
                // Anchor each displayed week to its Thursday, as ISO 8601 does.
                var thursday = firstDate.AddDays(week * 7 + (4 - firstDay + 7) % 7);
                var label = Muted(System.Globalization.ISOWeek.GetWeekOfYear(thursday).ToString(), 9);
                label.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetRow(label, week + 1);
                grid.Children.Add(label);
            }
        }
        for (int index=0;index<42;index++)
        {
            var day = _calendarMonth.AddDays(index-offset);
            var button = Flat("", () => { _date=day; _calendarView = -1; ShowCalendar(); });
            var holiday = CalendarStore.HolidayOn(day, events);
            var number = Text(day.Day + (holiday == null ? "" : holiday.Off ? " 休" : " 班"), 13);
            if (holiday != null) number.Foreground = new SolidColorBrush(Color.Parse(holiday.Off ? "#39BC89" : "#E59143"));
            button.Margin=new Thickness(2); button.Padding=new Thickness(3,6); button.HorizontalAlignment=HorizontalAlignment.Stretch;
            button.Content=new StackPanel { HorizontalAlignment=HorizontalAlignment.Center, Spacing=2,
                Children={number,Muted(holiday?.Name ?? CalendarStore.DayLabel(day),9),Muted(TodosOn(day).Length>0 || events.Any(item=>item.Start.Date==day) ? "•" : " ",9)} };
            if(day.Month!=_calendarMonth.Month) button.Opacity=holiday == null ? .45 : .85;
            button.Classes.Set("selected",day.Date==_date.Date);
            Grid.SetColumn(button,index%7+weekColumn); Grid.SetRow(button,index/7+1);grid.Children.Add(button);
        }
        var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("*,14,*") };
        var month = new StackPanel { Children = { header, Card(grid) } };
        Grid.SetColumn(month, 2);
        columns.Children.Add(month);
        var list = new StackPanel { Spacing = 8 };
        columns.Children.Add(new ScrollViewer { Content = list, MaxHeight = 435 });
        _body.Children.Add(columns);
        int days = _calendarView switch { 0 => 2, 1 => 7, _ => 1 };
        var entries = Schedule(_date, days);
        for (int i = 0; i < days; i++) list.Children.Add(CalendarDay(_date.AddDays(i), entries, false));
    }
}
