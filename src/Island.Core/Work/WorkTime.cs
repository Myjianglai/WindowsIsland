namespace Island.Core.Work;

/// <summary>A work interval. A null end denotes the one active task.</summary>
public sealed record WorkSession(DateTimeOffset Start, DateTimeOffset? End = null);

/// <summary>Platform-independent calculations; callers supply the clock and reporting timezone.</summary>
public static class WorkTime
{
    public static TimeSpan Total(IEnumerable<WorkSession> sessions, DateTimeOffset now) =>
        TimeSpan.FromTicks(sessions.Sum(session => Math.Max(0, ((session.End ?? now) - session.Start).Ticks)));

    public static TimeSpan OnDay(IEnumerable<WorkSession> sessions, DateOnly day,
        DateTimeOffset now, TimeZoneInfo zone)
    {
        var start = Boundary(day.ToDateTime(TimeOnly.MinValue), zone);
        var end = Boundary(day.AddDays(1).ToDateTime(TimeOnly.MinValue), zone);
        return TimeSpan.FromTicks(sessions.Sum(session =>
        {
            var left = session.Start > start ? session.Start : start;
            var right = (session.End ?? now) < end ? session.End ?? now : end;
            return Math.Max(0, (right - left).Ticks);
        }));
    }

    private static DateTimeOffset Boundary(DateTime local, TimeZoneInfo zone)
    {
        // Some timezones advance at midnight. Find the first valid instant of that day.
        while (zone.IsInvalidTime(local)) local = local.AddMinutes(1);
        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset);
    }

    public static string Format(TimeSpan duration) => $"{(long)duration.TotalHours:00}:{duration.Minutes:00}:{duration.Seconds:00}";
}
