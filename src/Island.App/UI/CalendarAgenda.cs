using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using Island.App.Persistence;

namespace Island.App.UI;

internal sealed class CalendarAgenda : Grid
{
    private readonly Func<DateTime, string, bool> _newTodo;
    private TextBox? _input;
    public bool IsEditing => _input is not null;
    public event Action<bool>? EditingChanged;
    public event Action<DateTime>? DaySelected;
    private readonly Action _settings;
    private readonly Func<DateTime, TodoItem[]> _todos;
    private readonly Func<DateTime, bool> _hasTodo;
    private readonly Func<TodoItem, DateTime, FrameworkElement> _todoRow;
    private DateTime _month = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private DateTime? _selected;
    private DateTime _today = DateTime.Today;
    private int? _range;
    private int _weekOffset;
    private int _defaultView = CalendarStore.Options.DefaultView;

    private void RestoreView()
    {
        _defaultView = CalendarStore.Options.DefaultView;
        _range = null;
        _selected = null;
        _weekOffset = 0;
        _month = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
    }
    private DateTime _nextRefresh;
    private AgendaEvent[] _reminders = [];
    private DateTime _nextEvaluation;
    internal string? Upcoming => _reminders.FirstOrDefault(e=>!e.AllDay && !e.Declined && e.End>DateTime.Now &&
        e.Start<=DateTime.Now.AddHours(1))?.Title;

    public CalendarAgenda(Func<DateTime, TodoItem[]> todos, Func<DateTime, bool> hasTodo,
        Func<DateTime, string, bool> newTodo, Func<TodoItem, DateTime, FrameworkElement> todoRow, Action settings)
    {
        _todos = todos;
        _hasTodo = hasTodo;
        _newTodo = newTodo;
        _todoRow = todoRow;
        _settings = settings;
        CalendarStore.Changed += () =>
        {
            if (_defaultView != CalendarStore.Options.DefaultView) RestoreView();
            InvalidateAgenda();
        };
        IsVisibleChanged += async (_, _) =>
        {
            if (!IsVisible) return;
            if (!IsEditing) RestoreView();
            Render();
            if (CalendarStore.Sources.Length == 0) return;
            try { await CalendarStore.RefreshAsync(); }
            catch (System.IO.IOException) { /* Cached calendars remain available. */ }
        };
        Render();
    }

    public void InvalidateAgenda()
    {
        _nextEvaluation = DateTime.MinValue;
        if (IsLoaded && !IsEditing) Render();
    }

    internal void ShowTodoDay(DateTime day)
    {
        _selected = day.Date;
        _month = new(day.Year, day.Month, 1);
        Render();
    }

    public void CancelEdit()
    {
        if (!IsEditing) return;
        _input = null;
        EditingChanged?.Invoke(false);
        Render();
    }

    public async void Poll(DateTime now, Func<Island.Core.Events.IslandEvent, bool> publish)
    {
        if (now.Date != _today && !IsEditing)
        {
            var previousDay = _today;
            _today = now.Date;
            if (_month.Year == previousDay.Year && _month.Month == previousDay.Month)
                _month = new DateTime(_today.Year, _today.Month, 1);
            if (_selected == previousDay) _selected = _today;
            InvalidateAgenda();
        }
        if (_nextRefresh <= now && CalendarStore.Sources.Length > 0)
        {
            _nextRefresh = now.AddMinutes(15);
            try { await CalendarStore.RefreshAsync(); }
            catch (Exception) { }
        }
        if (_nextEvaluation <= now)
        {
            _nextEvaluation = now.AddMinutes(1);
            _reminders = GetEvents(now.Date, now.Date.AddDays(2));
        }
        foreach (var item in _reminders.Where(item => !item.Declined))
        {
            if (!CalendarStore.ShouldRemind(item, now)) continue;
            var actions = SafeLink(item.Link) is { } link
                ? new[] { new Island.Core.Events.IslandAction("加入会议", _ => { Open(link); return System.Threading.Tasks.ValueTask.CompletedTask; }) } : null;
            publish(new Island.Core.Events.IslandEvent("日历", Island.Core.Events.IslandEventType.Notification,
                item.Title, $"日程将在 {item.Start:HH:mm} 开始", actions: actions));
        }
    }

    private AgendaEvent[] GetEvents(DateTime from, DateTime until)
    {
        var sources = CalendarStore.Events(from, until);
        if (!CalendarStore.Options.IncludeTodos) return sources;
        var entries = Enumerable.Range(0, (until - from).Days).SelectMany(offset =>
        {
            var date = from.AddDays(offset);
            return _todos(date).Where(item => !item.IsDone(new DateTimeOffset(date))).Select(item =>
            {
                var match = System.Text.RegularExpressions.Regex.Match(item.Title, @"^([0-2]?\d:[0-5]\d)(?:[-–]([0-2]?\d:[0-5]\d))?\s+(.+)$");
                if (!match.Success || !TimeOnly.TryParse(match.Groups[1].Value, CultureInfo.InvariantCulture, out var start)) return null;
                var end = TimeOnly.TryParse(match.Groups[2].Value, CultureInfo.InvariantCulture, out var finish) ? finish : start;
                return new AgendaEvent(item.Id.ToString(), match.Groups[3].Value, date.Add(start.ToTimeSpan()),
                    date.Add(end.ToTimeSpan()), false, false, false, item.Url);
            }).OfType<AgendaEvent>();
        });
        return sources.Concat(entries).OrderBy(item => item.Start).ToArray();
    }

    public void JoinCurrent()
    {
        var now = DateTime.Now;
        var meeting = GetEvents(now.Date, now.Date.AddDays(2))
            .Where(item => !item.AllDay && !item.Declined && (!CalendarStore.Options.IgnoreFree || !item.Free) &&
                item.Start <= now.AddMinutes(15) && (item.End > now || item.Start >= now))
            .Select(item => SafeLink(item.Link)).FirstOrDefault(link => link is not null);
        if (meeting is not null) Open(meeting);
    }

    private void Render()
    {
        if (IsEditing) return;
        Children.Clear();
        ColumnDefinitions.Clear();
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(54, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46, GridUnitType.Star) });
        var agenda = new DockPanel { Margin = new Thickness(0, 0, 19, 0) };
        var month = new DockPanel();
        SetColumn(month, 1);
        Children.Add(agenda);
        Children.Add(month);
        var from = _selected ?? DateTime.Today;
        int view = _range ?? _defaultView;
        int firstDay = CalendarStore.Options.WeekStart;
        if (!_selected.HasValue && view == 2) from = from.AddDays(7 * _weekOffset - ((7 + (int)from.DayOfWeek - firstDay) % 7));
        int count = _selected.HasValue ? 1 : view == 0 ? 2 : 7;
        var events = GetEvents(from, from.AddDays(count));
        var holidayEvents = CalendarStore.Events(from, from.AddDays(67));
        var agendaHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var settings = Button("⚙", "日历设置", _settings, flat: true);
        var refresh = ExpandedTabs.MakeFlatButton("↻");
        refresh.ToolTip = "立即刷新";
        refresh.Click += async (_, _) =>
        {
            refresh.IsEnabled = false;
            try { await CalendarStore.RefreshAsync(); }
            catch (Exception ex) { refresh.ToolTip = ex.Message; }
            finally { refresh.IsEnabled = true; }
        };
        var range = Button(_selected.HasValue ? "返回近期" : view == 2 ? "周视图" : count == 7 ? "未来 7 天" : "近两日", "切换日程视图",
            () =>
            {
                if (_selected.HasValue) _selected = null;
                else _range = (view + 1) % 3;
                Render();
            }, flat: true);
        foreach (var control in new[] { settings, refresh, range })
        {
            DockPanel.SetDock(control, Dock.Right);
            agendaHeader.Children.Add(control);
        }
        var updatedLabel = ExpandedTabs.Label(CalendarStore.Updated is { } updated ? $"{updated:HH:mm} 更新" : "日程", 12, IslandTheme.CalendarMuted);
        updatedLabel.VerticalAlignment = VerticalAlignment.Center;
        agendaHeader.Children.Add(updatedLabel);
        DockPanel.SetDock(agendaHeader, Dock.Top);
        agenda.Children.Add(agendaHeader);
        if (view == 2 && !_selected.HasValue)
        {
            Children.Remove(month);
            SetColumnSpan(agenda, 2);
            agenda.Margin = new Thickness(0);
            RenderWeek(agenda, from, events);
            return;
        }
        var list = new StackPanel();
        for (int i = 0; i < count; i++)
        {
            var day = from.AddDays(i);
            string relative = day == DateTime.Today ? "今天 · " : day == DateTime.Today.AddDays(1) ? "明天 · " : "";
            var heading = ExpandedTabs.Label(relative + day.ToString("M月d日 ddd", CultureInfo.GetCultureInfo("zh-CN")), 14,
                IslandTheme.CalendarMuted);
            heading.FontWeight = FontWeights.SemiBold;
            heading.Margin = new Thickness(0, 7, 0, 3);
            list.Children.Add(heading);
            string lunar = CalendarStore.LunarDateText(day);
            string label = CalendarStore.DayLabel(day);
            var summary = lunar == "" ? label : label == CalendarStore.DayLabel(day, lunarOnly: true) ? lunar : $"{lunar} · {label}";
            var arrangement = CalendarStore.HolidayOn(day, holidayEvents);
            if (arrangement is not null) summary = lunar + " · " + arrangement.Description;
            if (day == DateTime.Today && Enumerable.Range(1, 60).Select(offset => CalendarStore.HolidayOn(day.AddDays(offset), holidayEvents))
                .FirstOrDefault(entry => entry is { Off: true } && entry.Start > day) is { } holiday)
                summary += $" · {(holiday.Start - day).Days} 天后{holiday.Name} · 共 {holiday.Days} 天";
            list.Children.Add(ExpandedTabs.Label(summary, 12, IslandTheme.CalendarMuted));
            var visible = events.Where(item => item.Start < day.AddDays(1) && (item.Start >= day || item.End > day)).ToArray();
            var todos = _todos(day);
            var displayedTodos = new System.Collections.Generic.HashSet<Guid>();
            if (visible.Length == 0 && todos.Length == 0 && arrangement is null)
            {
                var empty = ExpandedTabs.Label("没有日程", 13, IslandTheme.CalendarMuted);
                empty.Margin = new Thickness(0, 7, 0, 4);
                list.Children.Add(empty);
            }
            var folded = new StackPanel();
            int allDay = 0;
            foreach (var item in visible)
            {
                if (Guid.TryParse(item.Key, out var id) && todos.FirstOrDefault(todo => todo.Id == id) is { } todo)
                {
                    list.Children.Add(_todoRow(todo, day));
                    displayedTodos.Add(id);
                    continue;
                }
                var title = ExpandedTabs.Label((item.AllDay ? "全天" : item.Start.ToString("HH:mm")) + "  " + item.Title, 13);
                title.TextWrapping = TextWrapping.Wrap;
                title.Margin = new Thickness(0, 4, 0, 2);
                FrameworkElement row = title;
                if (SafeLink(item.Link) is { } link)
                {
                    var join = Button("↗ 加入", "在浏览器打开会议", () => Open(link));
                    DockPanel.SetDock(join, Dock.Right);
                    row = new DockPanel { Children = { join, title } };
                }
                if (item.AllDay && ++allDay > 1 && CalendarStore.Options.FoldAllDay) folded.Children.Add(row);
                else list.Children.Add(row);
            }
            if (folded.Children.Count > 0)
            {
                var more = new Expander { Header = $"另有 {folded.Children.Count} 个全天日程", Content = folded };
                more.SetResourceReference(Control.ForegroundProperty, IslandTheme.Muted);
                list.Children.Add(more);
            }
            foreach (var todo in todos.Where(todo => !displayedTodos.Contains(todo.Id)))
                list.Children.Add(_todoRow(todo, day));
            if (ActivityPanel.Options.Todo)
            {
                var slot = new ContentControl { Margin = new Thickness(3, 3, 0, 9), HorizontalContentAlignment = HorizontalAlignment.Stretch };
                var add = Button("＋ 添加待办", "在当天添加待办", () => BeginAdd(slot, day), flat: true);
                add.HorizontalAlignment = HorizontalAlignment.Left;
                add.SetResourceReference(Control.ForegroundProperty, IslandTheme.CalendarMuted);
                slot.Content = add;
                list.Children.Add(slot);
            }
        }
        agenda.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        var monthHead = new DockPanel();
        foreach (int move in new[] { 1, -1 })
        {
            var nav = Button(move == 1 ? "›" : "‹", move == 1 ? "下个月" : "上个月",
                () => { _month = _month.AddMonths(move); Render(); }, flat: true);
            DockPanel.SetDock(nav, Dock.Right);
            monthHead.Children.Add(nav);
        }
        var monthLabel = Button(_month.ToString("yyyy年M月"), "返回今天",
            () => { _month = new(DateTime.Today.Year, DateTime.Today.Month, 1); _selected = null; Render(); DaySelected?.Invoke(DateTime.Today); }, flat: true);
        monthLabel.HorizontalAlignment = HorizontalAlignment.Left;
        monthLabel.FontWeight = FontWeights.SemiBold;
        monthHead.Children.Add(monthLabel);
        DockPanel.SetDock(monthHead, Dock.Top);
        month.Children.Add(monthHead);
        var cells = new UniformCalendarGrid(CalendarStore.Options.WeekNumbers ? 8 : 7);
        string[] days = ["日", "一", "二", "三", "四", "五", "六"];
        if (CalendarStore.Options.WeekNumbers) cells.Children.Add(ExpandedTabs.Label("周", 11, IslandTheme.Muted));
        for (int i = 0; i < 7; i++) cells.Children.Add(Centered(days[(firstDay + i) % 7], 12, IslandTheme.Muted));
        var first = _month.AddDays(-((7 + (int)_month.DayOfWeek - firstDay) % 7));
        var monthEvents = CalendarStore.Events(first, first.AddDays(42));
        for (int i = 0; i < 42; i++)
        {
            var day = first.AddDays(i);
            if (i % 7 == 0 && CalendarStore.Options.WeekNumbers)
                cells.Children.Add(Centered(ISOWeek.GetWeekOfYear(firstDay == 0 ? day.AddDays(1) : day).ToString(), 11, IslandTheme.Muted));
            bool chosen = day == (_selected ?? DateTime.Today);
            var dayNumber = Centered(day.Day.ToString(), 15, day.Month == _month.Month ? IslandTheme.Ink : IslandTheme.Muted);
            dayNumber.FontWeight = FontWeights.SemiBold;
            var holidayDay = CalendarStore.HolidayOn(day, monthEvents);
            var festival = holidayDay?.Name ?? monthEvents.FirstOrDefault(item => item.AllDay && item.Start.Date == day)?.Title ?? CalendarStore.DayLabel(day);
            var subtitle = Centered(festival, 12, festival == CalendarStore.DayLabel(day, lunarOnly: true) ? IslandTheme.CalendarMuted : IslandTheme.CalendarAccent);
            subtitle.TextTrimming = TextTrimming.CharacterEllipsis;
            bool hasTodo = _hasTodo(day);
            string dateLabel = hasTodo ? $"{day:yyyy-MM-dd} · 有待办" : day.ToString("yyyy-MM-dd");
            if (holidayDay is not null) dateLabel += " · " + holidayDay.Description;
            var cell = Button("", dateLabel, () =>
            {
                ShowTodoDay(day);
                DaySelected?.Invoke(day);
            });
            var dayHeader = new Grid { Children = { dayNumber } };
            if (holidayDay is not null) dayHeader.Children.Add(HolidayBadge(holidayDay, chosen));
            if (hasTodo) dayHeader.Children.Add(TodoView.TodoDateMarker(chosen));
            System.Windows.Automation.AutomationProperties.SetName(cell, dateLabel);
            cell.Content = new StackPanel { Children = { dayHeader, subtitle } };
            cell.Padding = new Thickness(2);
            cell.Margin = new Thickness(2);
            cell.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            cell.Background = Brushes.Transparent;
            if (day.Month != _month.Month) cell.Opacity = .56;
            if (chosen)
            {
                cell.SetResourceReference(Control.BackgroundProperty, IslandTheme.CalendarAccent);
                dayNumber.Foreground = subtitle.Foreground = SettingsRows.Brush("#18232C");
            }
            cells.Children.Add(cell);
        }
        month.Children.Add(cells);
    }

    private void RenderWeek(DockPanel agenda, DateTime start, AgendaEvent[] events)
    {
        var nav = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        void Move(int offset) { _weekOffset = offset; Render(); }
        nav.Children.Add(Button("‹", "上一周", () => Move(_weekOffset - 1), flat: true));
        nav.Children.Add(Button($"{start:M月d日} — {start.AddDays(6):M月d日}", "回到本周", () => Move(0), flat: true));
        nav.Children.Add(Button("›", "下一周", () => Move(_weekOffset + 1), flat: true));
        DockPanel.SetDock(nav, Dock.Top);
        agenda.Children.Add(nav);
        var week = new UniformCalendarGrid(7) { Rows = 1, MinWidth = 525 };
        for (int i = 0; i < 7; i++)
        {
            var day = start.AddDays(i);
            var column = new StackPanel { Margin = new Thickness(3) };
            var header = Button(day.ToString("ddd d", CultureInfo.GetCultureInfo("zh-CN")), day.ToShortDateString(),
                () => { ShowTodoDay(day); DaySelected?.Invoke(day); }, flat: true);
            if (day == DateTime.Today) header.SetResourceReference(Control.ForegroundProperty, IslandTheme.CalendarAccent);
            column.Children.Add(header);
            if (CalendarStore.HolidayOn(day, events) is { } holiday)
            {
                var badge = HolidayBadge(holiday, false);
                badge.Text += " " + holiday.Name;
                badge.HorizontalAlignment = HorizontalAlignment.Center;
                column.Children.Add(badge);
            }
            var entries = events.Where(item => item.Start < day.AddDays(1) && (item.Start >= day || item.End > day))
                .OrderByDescending(item => item.AllDay).ToArray();
            var extra = new StackPanel();
            int allDay = 0;
            foreach (var item in entries)
            {
                var label = ExpandedTabs.Label((item.AllDay ? "全天" : item.Start.ToString("HH:mm")) + "\n" + item.Title, 12);
                label.TextWrapping = TextWrapping.Wrap;
                var link = SafeLink(item.Link);
                var card = Button("", item.Title, () =>
                {
                    if (link is not null) Open(link);
                    else { ShowTodoDay(day); DaySelected?.Invoke(day); }
                });
                card.Content = label;
                card.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                card.Padding = new Thickness(5);
                card.Margin = new Thickness(0, 3, 0, 0);
                card.SetResourceReference(Control.BackgroundProperty, IslandTheme.Tile);
                if (item.AllDay && ++allDay > 1 && CalendarStore.Options.FoldAllDay) extra.Children.Add(card);
                else column.Children.Add(card);
            }
            if (extra.Children.Count > 0)
            {
                var more = new Expander { Header = $"+{extra.Children.Count}", Content = extra };
                more.SetResourceReference(Control.ForegroundProperty, IslandTheme.Muted);
                column.Children.Insert(column.Children.Count - entries.Count(item => !item.AllDay), more);
            }
            week.Children.Add(column);
        }
        agenda.Children.Add(new ScrollViewer { Content = week, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto });
    }

    internal static TextBlock HolidayBadge(CalendarStore.Holiday holiday, bool selected)
    {
        var badge = new TextBlock { Text = holiday.Off ? "休" : "班", FontSize = 10, FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Foreground = SettingsRows.Brush(selected ? "#16333B" : holiday.Off ? "#39BC89" : "#E59143") };
        return badge;
    }

    private void BeginAdd(ContentControl slot, DateTime day)
    {
        if (IsEditing) return;
        var input = new TextBox { MaxLength = 200, Padding = new Thickness(6), ToolTip = "输入后按 Enter 保存，按 Esc 取消" };
        input.SetResourceReference(Control.BackgroundProperty, IslandTheme.Tile);
        input.SetResourceReference(Control.ForegroundProperty, IslandTheme.Ink);
        _input = input;
        slot.Content = input;
        input.LostKeyboardFocus += (_, _) =>
        {
            if (ReferenceEquals(_input, input)) CancelEdit();
        };
        input.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; CancelEdit(); }
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            if (input.Text.Trim() is not { Length: > 0 } title) return;
            if (_newTodo(day, title)) CancelEdit();
            else input.ToolTip = "无法保存待办";
        };
        EditingChanged?.Invoke(true);
        input.Focus();
    }

    private sealed class UniformCalendarGrid : System.Windows.Controls.Primitives.UniformGrid
    {
        public UniformCalendarGrid(int columns) => Columns = columns;
    }

    private static TextBlock Centered(string text, double size, string color)
    {
        var label = ExpandedTabs.Label(text, size, color);
        label.TextAlignment = TextAlignment.Center;
        label.VerticalAlignment = VerticalAlignment.Center;
        return label;
    }

    private static Button Button(string text, string hint, Action action, bool flat = false)
    {
        var button = flat ? ExpandedTabs.MakeFlatButton(text) : ExpandedTabs.MakeButton(text);
        button.ToolTip = hint;
        button.Click += (_, _) => action();
        return button;
    }

    private static Uri? SafeLink(string? value) => Uri.TryCreate(value, UriKind.Absolute, out var link) &&
        link.Scheme == Uri.UriSchemeHttps ? link : null;

    private static void Open(Uri link)
    {
        try { Process.Start(new ProcessStartInfo(link.AbsoluteUri) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { }
    }
}
