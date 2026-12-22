namespace Island.Core;

public static class JiraRefreshSchedule
{
    public static DateTimeOffset NextHour(DateTimeOffset now, TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        // Advance by real minutes so local clock changes and non-hour offsets work too.
        var candidate = new DateTimeOffset(now.UtcTicks - now.UtcTicks % TimeSpan.TicksPerMinute, TimeSpan.Zero)
            .AddMinutes(1);
        while (TimeZoneInfo.ConvertTime(candidate, zone).Minute != 0)
            candidate = candidate.AddMinutes(1);
        return candidate;
    }

    public static DateTimeOffset NextRefresh(DateTimeOffset now, int minutes = 0, TimeZoneInfo? zone = null) =>
        minutes switch
        {
            -1 => DateTimeOffset.MaxValue,
            5 or 15 or 30 => now.AddMinutes(minutes),
            _ => NextHour(now, zone)
        };

    public static bool IsOverdue(DateTimeOffset updatedAt, DateTimeOffset now, int minutes = 0) =>
        minutes != -1 && now > NextRefresh(updatedAt, minutes).AddMinutes(3);
}
