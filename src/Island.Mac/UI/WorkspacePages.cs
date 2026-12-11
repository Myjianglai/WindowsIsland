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
    private void ShowCountdown()
    {
        var saved = Load<Countdown>("home-countdown.json");
        if (saved is not null) _body.Children.Add(Card(Row(Text(saved.Title, 14), Text($"{(saved.Date.Date - DateTime.Today).Days} 天", 20))));
        _body.Children.Add(Flat(saved is null ? "＋ 添加倒计时" : "编辑倒计时", () =>
        {
            _body.Children.Clear(); PageHeading("倒计时");
            var title = new TextBox { Watermark = "名称", Text = saved?.Title };
            var date = new CalendarDatePicker { SelectedDate = saved?.Date ?? DateTime.Today.AddDays(1) };
            _body.Children.Add(title); _body.Children.Add(date);
            _body.Children.Add(Row(Primary("保存", () =>
            {
                if (string.IsNullOrWhiteSpace(title.Text) || date.SelectedDate is null) return;
                LocalDataStore.WriteProtected("home-countdown.json", new Countdown(title.Text.Trim(), date.SelectedDate.Value));
                SelectPage("首页");
            }), Flat("返回", () => SelectPage("首页"))));
        }));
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
        var items = TodosOn(_date);
        var now = new DateTimeOffset(_date);
        var done = items.Count(item => item.IsDone(now));
        var header = new DockPanel();
        var completion = Row(Muted($"{done}/{items.Length}"), ActionButton("Excel ↗", () => Excel(false)), ActionButton("导入", () => Excel(true)));
        DockPanel.SetDock(completion, Dock.Right); header.Children.Add(completion);
        header.Children.Add(Row(Flat("待办", ShowTodo), Flat("笔记", ShowNote), Flat("日历", () => SelectPage("日历"))));
        _body.Children.Add(header);
        _body.Children.Add(new ProgressBar { Value = done, Maximum = Math.Max(1, items.Length), Height = 4, Margin = new Thickness(0, 4, 0, 9) });
        var quick = new TextBox { Watermark = $"＋ 添加 {_date:yyyy-MM-dd} 的待办", MaxLength = 200 };
        var day = new CalendarDatePicker { SelectedDate = _date, Width = 140 };
        day.SelectedDateChanged += (_, _) => { if (day.SelectedDate is { } date && date.Date != _date) { _date = date.Date; ShowTodo(); } };
        void Add()
        {
            if (quick.Text?.Trim() is not { Length: > 0 } title) return;
            SaveTodos(_todo.Items.Append(new TodoItem(Guid.NewGuid(), title, null, 0, PlannedDay: DateOnly.FromDateTime(_date))).ToArray());
        }
        quick.KeyDown += (_, e) => { if (e.Key == Key.Enter) Add(); };
        var add = new Grid { ColumnDefinitions = new ColumnDefinitions("*,8,140,8,60") };
        add.Children.Add(quick); Grid.SetColumn(day,2); add.Children.Add(day);
        var addButton = Primary("添加", Add); Grid.SetColumn(addButton,4); add.Children.Add(addButton); _body.Children.Add(add);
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
            ShowTodo();
        });
        timer.IsEnabled = !done; actions.Children.Add(timer);
        var menu = new ContextMenu();
        void Action(string title, Action action) { var entry = new MenuItem { Header = title }; entry.Click += (_,_) => action(); menu.Items.Add(entry); }
        Action("编辑 / 提醒 / 标记", () => EditTodo(item));
        Action("上移", () => MoveTodo(item,-1)); Action("下移", () => MoveTodo(item,1));
        if (Uri.TryCreate(item.Url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
            Action("打开链接", () => _ = MacServices.Open(uri.AbsoluteUri));
        Action("删除待办及工时", () => SaveTodos(_todo.Items.Where(row => row.Id != item.Id).ToArray()));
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
        var border = Card(dock, outline: true); border.ContextMenu = menu;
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
            { _compactAlert = $"番茄钟 · {item.Title} · 该休息了"; _alertEnd = now.AddSeconds(8); _status.Text = _compactAlert; }
    }

    private void ShowClipboard(string query = "")
    {
        _body.Children.Clear(); PageHeading("剪贴板", _prefs.Clipboard ? "点击复制回剪贴板，⌘V 粘贴到目标应用。" : "剪贴板记录已关闭，可在设置中启用。");
        RenderRichClipboard();
        var search = new TextBox { Watermark = "搜索剪贴板", Text = query };
        _body.Children.Add(search);
        var list = new StackPanel { Spacing = 4 }; _body.Children.Add(list);
        void Render()
        {
            list.Children.Clear();
            foreach (var value in _clipboardPinned.Concat(_clipboard).Distinct().Where(value => value.Contains(search.Text ?? "", StringComparison.OrdinalIgnoreCase)))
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
        _body.Children.Insert(1, Row(Flat("清空未固定记录", () => { _clipboard.Clear(); SaveClipboard(); Render(); })));
        Render();
    }

    private void SaveClipboard()
    {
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
        var header = new DockPanel(); var actions = Row(Flat("‹", () => { _calendarMonth = _calendarMonth.AddMonths(-1); ShowCalendar(); }),
            Flat("今天", () => { _date = DateTime.Today; _calendarMonth = new(_date.Year,_date.Month,1); ShowCalendar(); }),
            Flat("›", () => { _calendarMonth = _calendarMonth.AddMonths(1); ShowCalendar(); }),
            ActionButton("刷新日历", async () => { await CalendarStore.RefreshAsync(); if (_page == "日历") ShowCalendar(); }), Flat("日历设置", () => OpenSettings("日历")));
        DockPanel.SetDock(actions,Dock.Right); header.Children.Add(actions); header.Children.Add(Text(_calendarMonth.ToString("yyyy年M月"),18)); _body.Children.Add(header);
        var options = CalendarStore.Options;
        int firstDay = options.FirstDay == 2 ? 0 : 1;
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
            var button = Flat("", () => { _date=day; ShowCalendar(); });
            button.Margin=new Thickness(2); button.Padding=new Thickness(3,6); button.HorizontalAlignment=HorizontalAlignment.Stretch;
            button.Content=new StackPanel { HorizontalAlignment=HorizontalAlignment.Center, Spacing=2,
                Children={Text(day.Day.ToString(),13),Muted(CalendarStore.DayLabel(day),9),Muted(TodosOn(day).Length>0 || events.Any(item=>item.Start.Date==day) ? "•" : " ",9)} };
            if(day.Month!=_calendarMonth.Month) button.Opacity=.35;
            button.Classes.Set("selected",day.Date==_date.Date);
            Grid.SetColumn(button,index%7+weekColumn); Grid.SetRow(button,index/7+1);grid.Children.Add(button);
        }
        _body.Children.Add(Card(grid)); _body.Children.Add(Text($"{_date:M月d日 dddd} · {CalendarStore.LunarDateText(_date)}",14));
        var agenda=CalendarStore.Events(_date.Date,_date.Date.AddDays(1));
        var allDay = new StackPanel { Spacing = 4 };
        foreach(var item in agenda)
        {
            var details=new StackPanel { Spacing=4, Children={Text(item.Title),Muted(item.AllDay ? "全天" : $"{item.Start:HH:mm} – {item.End:HH:mm}")} };
            if(Uri.TryCreate(item.Link,UriKind.Absolute,out var link) && link.Scheme=="https") details.Children.Add(ActionButton("打开日程链接",async()=>await MacServices.Open(link.AbsoluteUri)));
            var target = options.FoldAllDay && item.AllDay ? allDay : _body;
            target.Children.Add(Card(details, outline: true));
        }
        if (allDay.Children.Count > 0)
            _body.Children.Add(new Expander { Header = $"全天日程（{allDay.Children.Count}）", Content = allDay });
        foreach(var item in TodosOn(_date)) _body.Children.Add(TodoRow(item,_date));
        _body.Children.Add(Flat("＋ 添加当天待办",()=>{_page="待办";UpdateNavigation();ShowTodo();}));
        if(agenda.Length==0 && TodosOn(_date).Length==0) _body.Children.Add(Muted("这一天暂无安排"));
    }
}
