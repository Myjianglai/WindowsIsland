using Avalonia.Controls;
using Island.App.Persistence;
using System.Text.RegularExpressions;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private int _calendarView;
    private DateTimeOffset _nextCalendarSync;

    private async Task SyncCalendars()
    {
        _nextCalendarSync = DateTimeOffset.Now.AddMinutes(15);
        if (_previewMode || CalendarStore.Sources.Length == 0) return;
        try { await CalendarStore.RefreshAsync(); }
        catch (IOException error) { if (_page == "日历") _status.Text = error.Message; }
        RefreshCalendarPage();
    }

    private AgendaEvent[] Schedule(DateTime start, int days)
    {
        var items = CalendarStore.Events(start, start.AddDays(days)).ToList();
        if (CalendarStore.Options.IncludeTodos)
        {
            for (int i = 0; i < days; i++)
            {
                var day = start.AddDays(i);
                foreach (var task in TodosOn(day).Where(task => !task.IsDone(new DateTimeOffset(day))))
                {
                    var match = Regex.Match(task.Title, @"^([0-2]?\d:[0-5]\d)(?:[-–]([0-2]?\d:[0-5]\d))?\s+(.+)$");
                    if (!match.Success || !TimeOnly.TryParse(match.Groups[1].Value, out var time)) continue;
                    var end = TimeOnly.TryParse(match.Groups[2].Value, out var finish) ? finish : time;
                    items.Add(new AgendaEvent(task.Id.ToString(), match.Groups[3].Value, day.Add(time.ToTimeSpan()),
                        day.Add(end.ToTimeSpan()), false, false, false, task.Url));
                }
            }
        }
        return items.OrderBy(item => item.Start).ToArray();
    }

    private async void JoinMeeting()
    {
        var now = DateTime.Now;
        var meeting = Schedule(now.Date, 2).FirstOrDefault(item => !item.AllDay && !item.Declined &&
            (!CalendarStore.Options.IgnoreFree || !item.Free) && item.Start <= now.AddMinutes(15) &&
            (item.End > now || item.Start >= now) && Uri.TryCreate(item.Link, UriKind.Absolute, out var url) && url.Scheme == "https");
        if (meeting?.Link is not null)
            try { await MacServices.Open(meeting.Link); } catch (Exception error) { ReportError(error); }
    }

    private void CalendarWeek()
    {
        var start = _date.AddDays(-((7 + (int)_date.DayOfWeek - CalendarStore.Options.WeekStart) % 7));
        void Move(DateTime day) { _date = day; ShowCalendar(); }
        _body.Children.Add(Row(Flat("‹ 上周", () => Move(start.AddDays(-7))), Flat($"{start:M月d日} — {start.AddDays(6):M月d日}", () => Move(DateTime.Today)),
            Flat("下周 ›", () => Move(start.AddDays(7)))));
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*,*,*,*") };
        var events = Schedule(start, 7);
        for (int i = 0; i < 7; i++)
        {
            var day = CalendarDay(start.AddDays(i), events, true);
            Grid.SetColumn(day, i);
            grid.Children.Add(day);
        }
        _body.Children.Add(grid);
    }

    private Control CalendarDay(DateTime day, AgendaEvent[] events, bool compact)
    {
        var panel = new StackPanel { Spacing = 4 };
        var holiday = CalendarStore.HolidayOn(day, events);
        var title = Flat(day.ToString("M/d ddd"), () =>
        {
            _calendarView = -1;
            _date = day;
            _calendarMonth = new(day.Year, day.Month, 1);
            ShowCalendar();
        });
        title.Classes.Set("selected", day == DateTime.Today);
        panel.Children.Add(title);
        if (holiday != null) panel.Children.Add(Muted(holiday.Description));
        if (!compact)
        {
            panel.Children.Add(Muted(CalendarStore.LunarDateText(day)));
            if (day == DateTime.Today)
            {
                var days = CalendarStore.Events(day, day.AddDays(61));
                var next = Enumerable.Range(1, 60).Select(offset => CalendarStore.HolidayOn(day.AddDays(offset), days))
                    .FirstOrDefault(item => item is { Off: true } && item.Start > day);
                if (next != null) panel.Children.Add(Muted($"{(next.Start - day).Days} 天后{next.Name} · 共 {next.Days} 天"));
            }
        }
        var extra = new StackPanel();
        var ids = new HashSet<Guid>();
        int allDay = 0;
        foreach (var entry in events.Where(item => item.Start < day.AddDays(1) && (item.Start >= day || item.End > day)))
        {
            if (!compact && Guid.TryParse(entry.Key, out var id) && TodosOn(day).FirstOrDefault(task => task.Id == id) is { } todo)
            {
                ids.Add(id);
                panel.Children.Add(TodoRow(todo, day));
                continue;
            }
            var details = new StackPanel { Children = { Muted(entry.AllDay ? "全天" : entry.Start.ToString("HH:mm")), Text(entry.Title) } };
            if (Uri.TryCreate(entry.Link, UriKind.Absolute, out var link) && link.Scheme == "https")
                details.Children.Add(ActionButton("加入", () => MacServices.Open(link.AbsoluteUri)));
            var target = entry.AllDay && ++allDay > 1 && CalendarStore.Options.FoldAllDay ? extra : panel;
            target.Children.Add(Card(details, outline: true));
        }
        if (extra.Children.Count > 0) panel.Children.Add(new Expander { Header = $"+{extra.Children.Count} 全天", Content = extra });
        if (!compact && _prefs.TodoEnabled)
        {
            foreach (var task in TodosOn(day).Where(item => !ids.Contains(item.Id))) panel.Children.Add(TodoRow(task, day));
            panel.Children.Add(Flat("＋ 添加当天待办", () => { _date = day; SelectPage("待办"); }));
        }
        return panel;
    }
}
