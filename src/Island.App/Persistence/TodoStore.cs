using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using Island.Core.Work;

namespace Island.App.Persistence;

internal sealed record TodoSubtask(Guid Id, string Title, bool Done = false);

internal sealed record TodoItem(Guid Id, string Title, DateTimeOffset? Reminder, int Weekly,
    DateTimeOffset? CompletedAt = null, DateTimeOffset? RemindedAt = null, string? Url = null,
    DateTimeOffset? StartedAt = null, DateTimeOffset? EndedAt = null, DateOnly? PlannedDay = null,
    string? Priority = null, string? Color = null,
    WorkSession[]? WorkSessions = null, DateTimeOffset? LastObservedAt = null, DateOnly? CarriedFrom = null,
    string? Project = null, bool Archived = false, DateOnly? Deadline = null,
    string? Note = null, TodoSubtask[]? Subtasks = null)
{
    public WorkSession[] Sessions => WorkSessions ?? (StartedAt is { } start
        ? [new WorkSession(start, EndedAt)] : []);
    public bool IsTiming => Sessions.Any(session => session.End is null);
    public TimeSpan Elapsed(DateTimeOffset now) => WorkTime.Total(Sessions, now);
    public TimeSpan WorkedOn(DateOnly day, DateTimeOffset now) => WorkTime.OnDay(Sessions, day, now, TimeZoneInfo.Local);
    public int? DurationMinutes => Sessions.Length == 0 ? null
        : (int)Math.Round(Elapsed(DateTimeOffset.Now).TotalMinutes, MidpointRounding.AwayFromZero);

    public TodoItem Pause(DateTimeOffset now) => !IsTiming ? this : this with
    {
        WorkSessions = Sessions.Select(session => session.End is null
            ? session with { End = now < session.Start ? session.Start : now } : session).ToArray(),
        EndedAt = now, LastObservedAt = now
    };

    public TodoItem Begin(DateTimeOffset now) => IsTiming ? this : this with
    {
        WorkSessions = Sessions.Append(new WorkSession(now)).ToArray(),
        StartedAt = now, EndedAt = null, LastObservedAt = now
    };

    public bool IsDone(DateTimeOffset now) => CompletedAt is { } completed
        && (Weekly == 0 || completed.LocalDateTime.Date == now.LocalDateTime.Date);

    public bool VisibleToday(DateTimeOffset now) => Weekly == 0 || (Weekly & (1 << (int)now.LocalDateTime.DayOfWeek)) != 0;

    public bool DeadlinePassed(DateOnly day) => Deadline is { } date && date < day;

    public DateOnly ScheduledDay(DateOnly today) =>
        PlannedDay ?? (Reminder is { } reminder ? DateOnly.FromDateTime(reminder.LocalDateTime) : today);

    public TodoItem CarryTo(DateOnly today) =>
        Weekly == 0 && CompletedAt is null && ScheduledDay(today) < today
            ? this with { PlannedDay = today, CarriedFrom = CarriedFrom ?? ScheduledDay(today) } : this;

    public DateOnly? NextPlannedDay(DateOnly today)
    {
        if (Weekly == 0)
        {
            var scheduled = ScheduledDay(today);
            return !Archived && CompletedAt is null && scheduled > today ? scheduled : null;
        }
        if (Reminder is not { } reminder || today == DateOnly.MaxValue) return null;
        var first = DateOnly.FromDateTime(reminder.LocalDateTime);
        var day = first > today ? first : today.AddDays(1);
        for (int offset = 0; offset < 7 && day.DayNumber + offset <= DateOnly.MaxValue.DayNumber; offset++)
        {
            var candidate = day.AddDays(offset);
            if ((Weekly & (1 << (int)candidate.DayOfWeek)) != 0) return candidate;
        }
        return null;
    }

    public bool AppearsOn(DateOnly day, DateOnly today, bool carry)
    {
        if (Archived) return false;
        if (Weekly == 0)
            return (carry ? CarryTo(today) : this).ScheduledDay(today) == day;

        if (Reminder is not { } reminder) return false;
        var first = DateOnly.FromDateTime(reminder.LocalDateTime);
        if (day < first) return false;
        bool scheduled = (Weekly & (1 << (int)day.DayOfWeek)) != 0;
        if (!carry || day > today || today <= first || (Weekly & (1 << (int)today.DayOfWeek)) != 0) return scheduled;

        var completed = CompletedAt is { } stamp ? DateOnly.FromDateTime(stamp.LocalDateTime) : (DateOnly?)null;
        // A recurring task represents its latest scheduled occurrence.
        for (var previous = today.AddDays(-1); previous >= first && today.DayNumber - previous.DayNumber < 7; previous = previous.AddDays(-1))
        {
            if ((Weekly & (1 << (int)previous.DayOfWeek)) != 0)
                return completed is null || completed < previous || completed == today
                    ? day == today || (scheduled && day != previous)
                    : scheduled;
            if (previous == first) break;
        }
        return scheduled;
    }

    public bool IsDue(DateTimeOffset now)
    {
        return ReminderToday(now) is { } due && due <= now &&
            (Weekly == 0 ? RemindedAt is null : RemindedAt?.LocalDateTime.Date != now.LocalDateTime.Date);
    }

    public DateTimeOffset? ReminderToday(DateTimeOffset now)
    {
        if (Reminder is not { } reminder || IsDone(now) || !VisibleToday(now)) return null;
        var local = reminder.LocalDateTime;
        if (Weekly == 0) return reminder;
        var today = now.LocalDateTime.Date;
        return local.Date <= today ? new DateTimeOffset(today + local.TimeOfDay) : null;
    }
}

internal sealed record TodoPreview(string Text, string Description, bool Overdue);

internal sealed class TodoStore
{
    private readonly string _file;
    public IReadOnlyList<TodoItem> Items { get; private set; } = [];
    public string? ReadError { get; }

    public TodoStore(string file = "todo.bin")
    {
        _file = file;
        try
        {
            Items = LocalDataStore.ReadProtected<List<TodoItem>>(_file) ?? [];
            // Never charge time while the application was closed. Old active timers need explicit resumption.
            if (Items.Any(item => item.IsTiming))
            {
                var recovered = Items.Select(item => item.IsTiming
                    ? item.Pause(item.LastObservedAt ?? item.StartedAt ?? DateTimeOffset.Now) : item).ToArray();
                // Keep the recovered state paused even if the disk is temporarily unwritable.
                if (!Save(recovered)) Items = recovered;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException)
        {
            ReadError = "无法读取待办，请检查本机记录";
        }
    }

    public bool Save(IReadOnlyList<TodoItem> items)
    {
        if (ReadError is not null) return false;
        try
        {
            var now = DateTimeOffset.Now;
            var normalized = items.Select(item =>
            {
                var previous = Items.FirstOrDefault(row => row.Id == item.Id);
                if (item.IsTiming && previous?.IsTiming == true && item.StartedAt == previous.StartedAt &&
                    previous.LastObservedAt > item.LastObservedAt)
                    item = item with { LastObservedAt = previous.LastObservedAt };
                return item.IsDone(now) ? item.Pause(now) : item;
            }).ToArray();
            LocalDataStore.WriteProtected(_file, normalized);
            Items = normalized;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            return false;
        }
    }

    public bool ToggleTimer(Guid id, DateTimeOffset now)
    {
        var target = Items.FirstOrDefault(item => item.Id == id);
        if (target is null || target.IsDone(now)) return false;
        return Save(Items.Select(item => item.Id == id
            ? item.IsTiming ? item.Pause(now) : item.Begin(now)
            : target.IsTiming ? item : item.Pause(now)).ToArray());
    }

    public bool StopTimers(DateTimeOffset now)
    {
        if (!Items.Any(item => item.IsTiming)) return true;
        return Save(Items.Select(item => item.Pause(item.LastObservedAt is { } seen &&
            (now - seen > TimeSpan.FromSeconds(60) || now < seen) ? seen : now)).ToArray());
    }

    public bool Tick(DateTimeOffset now)
    {
        var active = Items.Where(item => item.IsTiming).ToArray();
        if (active.Length == 0 || active.All(item => item.LastObservedAt is { } seen && now >= seen && now - seen < TimeSpan.FromSeconds(15))) return true;
        return Save(Items.Select(item => !item.IsTiming ? item
            : item.LastObservedAt is { } seen && (now - seen > TimeSpan.FromSeconds(60) || now < seen)
                ? item.Pause(seen) : item with { LastObservedAt = now }).ToArray());
    }

    public TimeSpan WorkedOn(DateOnly day, DateTimeOffset now) =>
        TimeSpan.FromTicks(Items.Sum(item => item.WorkedOn(day, now).Ticks));

    public TodoPreview? GetPreview(DateTimeOffset now, bool carry)
    {
        if (Items.FirstOrDefault(item => item.IsTiming) is { } active)
            return new TodoPreview($"计时 {WorkTime.Format(active.Elapsed(now))} · {active.Title}", "当前任务 · 暂停后保留累计工时", false);
        var today = DateOnly.FromDateTime(now.LocalDateTime);
        var pending = Items.Where(item => item.AppearsOn(today, today, carry) && !item.IsDone(now)).ToArray();
        if (pending.Length == 0) return null;
        var next = pending.Select(item => (Item: item, Due: item.ReminderToday(now)))
            .Where(item => item.Due.HasValue).OrderBy(item => item.Due).FirstOrDefault();
        if (next.Due is not { } due)
            return new TodoPreview($"待办 {pending.Length} 项", string.Join(Environment.NewLine, pending.Select(item => item.Title)), false);
        bool overdue = due <= now;
        var localDue = due.LocalDateTime;
        var time = localDue.ToString(localDue.Date == now.LocalDateTime.Date ? "HH:mm" : "MM-dd HH:mm", CultureInfo.InvariantCulture);
        var prefix = overdue ? "待办到期" : $"待办 {time}";
        var extra = pending.Length > 1 ? $" +{pending.Length - 1}" : "";
        return new TodoPreview($"{prefix} · {next.Item.Title}{extra}",
            $"{time} · {next.Item.Title}{Environment.NewLine}共 {pending.Length} 项未完成", overdue);
    }
}
