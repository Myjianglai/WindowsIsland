using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Ical.Net;
using Ical.Net.CalendarComponents;
using Ical.Net.DataTypes;

namespace Island.App.Persistence;

internal sealed record CalendarSource(Guid Id, string Name, string Location, bool Hidden = false);
internal sealed record CalendarOptions(bool WeekView = false, int FirstDay = 0, bool WeekNumbers = false,
    bool International = true, bool FoldAllDay = false, bool HideDeclined = true, bool IgnoreFree = true,
    bool IncludeTodos = true, bool Reminders = true, int LeadMinutes = 5, CalendarSource[]? Sources = null,
    bool JoinShortcut = false, bool ChinaDays = true, bool MergeDuplicates = true, bool CalendarWeek = false,
    int MeetingKey = 74, int MeetingModifiers = 5)
{
    public int DefaultView => CalendarWeek ? 2 : WeekView ? 1 : 0;
    public int WeekStart => FirstDay switch
    {
        1 => 1, 2 => 0, _ => (int)CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek
    };
}
internal sealed record AgendaEvent(string Key, string Title, DateTime Start, DateTime End,
    bool AllDay, bool Free, bool Declined, string? Link = null);

internal static class CalendarStore
{
    private const int MaxBytes = 4 * 1024 * 1024;
    private static readonly HttpClient Http = new(new HttpClientHandler
    {
        AutomaticDecompression = System.Net.DecompressionMethods.All
    }) { Timeout = TimeSpan.FromSeconds(12) };
    private static readonly Dictionary<Guid, string> Cache = new();
    private static readonly HashSet<string> Reminded = new();
    private static readonly HashSet<Guid> Failed = new();
    public static string SyncStatus(CalendarSource source)
    {
        var path = Path.Combine(LocalDataStore.DirectoryPath, CacheName(source));
        var stamp = File.Exists(path) ? $"上次同步 {File.GetLastWriteTime(path):MM-dd HH:mm}" : "待同步";
        return Failed.Contains(source.Id) ? "刷新失败 · " + stamp : stamp;
    }

    private static Task? _refresh;
    public static DateTime? Updated { get; private set; }
    public static CalendarOptions Options { get; private set; } = Load();
    public static CalendarSource[] Sources => Options.Sources ?? [];
    public static event Action? Changed;

    private static CalendarOptions Load()
    {
        try { return LocalDataStore.ReadProtected<CalendarOptions>("calendar-options.bin") ?? new(); }
        catch (Exception) { return new(); }
    }

    public static void Save(CalendarOptions value)
    {
        LocalDataStore.WriteProtected("calendar-options.bin", value);
        Options = value;
        Changed?.Invoke();
    }

    public static bool TryLocation(string text, out Uri? url)
    {
        if (text.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) text = "https://" + text[9..];
        return Uri.TryCreate(text, UriKind.Absolute, out url) && url.Scheme == Uri.UriSchemeHttps && url.UserInfo.Length == 0;
    }

    public static async Task AddAsync(string name, string location, bool local = false)
    {
        if (!local && !TryLocation(location, out var url)) throw new ArgumentException("请输入 HTTPS 或 webcal 日历链接");
        if (!local) { TryLocation(location, out var normalized); location = normalized!.AbsoluteUri; }
        if (Sources.Any(item => item.Location.Equals(location, StringComparison.OrdinalIgnoreCase))) return;
        var source = new CalendarSource(Guid.NewGuid(), name, location);
        var content = await ReadAsync(source);
        if (Sources.Any(item => item.Location.Equals(location, StringComparison.OrdinalIgnoreCase))) return;
        Store(source, content);
        Save(Options with { Sources = [.. Sources, source] });
    }

    private static string CacheName(CalendarSource source) => $"calendar/{source.Id:N}.bin";

    private static async Task<string> ReadAsync(CalendarSource source)
    {
        using var timeout = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(12));
        Stream stream;
        if (TryLocation(source.Location, out var url))
            stream = await Http.GetStreamAsync(url, timeout.Token);
        else
            stream = File.OpenRead(source.Location);
        await using (stream)
        using (var memory = new MemoryStream())
        {
            var buffer = new byte[8192];
            int count;
            while ((count = await stream.ReadAsync(buffer.AsMemory(), timeout.Token)) > 0)
            {
                if (memory.Length + count > MaxBytes) throw new IOException("日历文件超过 4 MB");
                memory.Write(buffer, 0, count);
            }
            return System.Text.Encoding.UTF8.GetString(memory.ToArray()).TrimStart('\uFEFF');
        }
    }

    private static void Store(CalendarSource source, string content)
    {
        if (!content.Contains("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase)) throw new FormatException("不是有效的 ICS 日历");
        LocalDataStore.WriteProtected(CacheName(source), content);
        Failed.Remove(source.Id);
        Cache[source.Id] = content;
    }

    public static Task RefreshAsync() => _refresh is { IsCompleted: false } current ? current : _refresh = RefreshCore();

    private static async Task RefreshCore()
    {
        int failures = 0;
        foreach (var source in Sources)
        {
            try
            {
                var content = await ReadAsync(source);
                if (Sources.Any(item => item.Id == source.Id)) Store(source, content);
            }
            catch (Exception) { Failed.Add(source.Id); failures++; }
        }
        if (failures < Sources.Length || Sources.Length == 0) Updated = DateTime.Now;
        Changed?.Invoke();
        if (failures > 0) throw new IOException($"{failures} 个日历刷新失败，已保留本地缓存");
    }

    public static AgendaEvent[] Events(DateTime from, DateTime until)
    {
        var events = new List<AgendaEvent>();
        foreach (var source in Sources)
        {
            try
            {
                if (source.Hidden) continue;
                if (!Cache.TryGetValue(source.Id, out var text))
                {
                    text = LocalDataStore.ReadProtected<string>(CacheName(source));
                    if (text is null) continue;
                    Cache[source.Id] = text;
                }
                events.AddRange(Parse(text, from, until));
            }
            catch (Exception) { }
        }
        var visible = events.Where(eventItem => !Options.HideDeclined || !eventItem.Declined);
        if (Options.MergeDuplicates) visible = visible
            .DistinctBy(item => (item.Title, item.Start, item.End, item.AllDay, item.Link));
        return visible.OrderBy(item => item.Start).ToArray();
    }

    internal static AgendaEvent[] Parse(string text, DateTime from, DateTime until)
    {
        var calendar = Ical.Net.Calendar.Load(text);
        if (calendar is null) return [];
        DateTime Local(CalDateTime date) => date.HasTime && date.TzId is not null
            ? DateTime.SpecifyKind(date.AsUtc, DateTimeKind.Utc).ToLocalTime() : date.Value;
        return calendar.GetOccurrences(new CalDateTime(from.AddDays(-31)))
            .TakeWhileBefore(new CalDateTime(until)).Take(3000)
            .Where(occurrence => occurrence.Source is CalendarEvent)
            .Select(occurrence =>
            {
                var item = (CalendarEvent)occurrence.Source;
                var start = Local(occurrence.Period.StartTime);
                var end = occurrence.Period.EffectiveEndTime is { } finish ? Local(finish) : start;
                string? link = item.Url?.AbsoluteUri;
                if (link is null)
                {
                    var match = System.Text.RegularExpressions.Regex.Match((item.Location ?? "") + " " + (item.Description ?? ""), @"https://[^\s<>]+");
                    if (match.Success) link = match.Value;
                }
                return new AgendaEvent(item.Uid ?? $"{item.Summary}:{item.DtStart?.Value.Ticks}", item.Summary ?? "未命名日程", start, end,
                    !occurrence.Period.StartTime.HasTime, item.Transparency == "TRANSPARENT",
                    string.Equals(item.Status, "CANCELLED", StringComparison.OrdinalIgnoreCase), link);
            }).Where(item => item.Start < until && (item.Start >= from || item.End > from)).ToArray();
    }

    public static bool ShouldRemind(AgendaEvent item, DateTime now, TimeSpan? lead = null)
    {
        if (!Options.Reminders || item.AllDay || (Options.IgnoreFree && item.Free) || item.Start < now.AddSeconds(-4) ||
            item.Start > now + (lead ?? TimeSpan.FromMinutes(Options.LeadMinutes))) return false;
        if (Reminded.Count >= 2000) Reminded.Clear();
        return Reminded.Add($"{item.Key}:{item.Start.Ticks}");
    }

    // Mainland holiday arrangements, State Council notices 6986383, 7047091 and 7085102.
    private static readonly Dictionary<DateTime, Holiday> Mainland = BuildHolidays();
    internal sealed record Holiday(string Name, bool Off, DateTime Start, int Days)
    {
        public string Description => Name + (Off ? " · 放假" : " · 调休上班");
    }

    private static Dictionary<DateTime, Holiday> BuildHolidays()
    {
        var result = new Dictionary<DateTime, Holiday>();
        void Add(int start, int days, string name, params int[] shifts)
        {
            static DateTime Date(int value) => new(value / 10000, value / 100 % 100, value % 100);
            var holiday = new Holiday(name, true, Date(start), days);
            for (int i = 0; i < days; i++) result[holiday.Start.AddDays(i)] = holiday;
            foreach (int shift in shifts) result[Date(shift)] = new Holiday(name, false, Date(shift), 1);
        }
        Add(20250101, 1, "元旦");
        Add(20250128, 8, "春节", 20250126, 20250208);
        Add(20250404, 3, "清明节");
        Add(20250501, 5, "劳动节", 20250427);
        Add(20250531, 3, "端午节");
        Add(20251001, 8, "国庆中秋", 20250928, 20251011);
        Add(20260101, 3, "元旦", 20260104);
        Add(20260215, 9, "春节", 20260214, 20260228);
        Add(20260404, 3, "清明节");
        Add(20260501, 5, "劳动节", 20260509);
        Add(20260619, 3, "端午节");
        Add(20260925, 3, "中秋节");
        Add(20261001, 7, "国庆节", 20260920, 20261010);
        Add(20270101, 3, "元旦");
        Add(20270205, 9, "春节", 20270131, 20270214);
        Add(20270403, 3, "清明节");
        Add(20270501, 5, "劳动节", 20270508);
        Add(20270609, 1, "端午节");
        Add(20270915, 1, "中秋节");
        Add(20271001, 7, "国庆节", 20270926, 20271009);
        return result;
    }

    internal static Holiday? HolidayOn(DateTime day, AgendaEvent[] events)
    {
        if (!Options.ChinaDays) return null;
        day = day.Date;
        foreach (var item in events)
        {
            if (!item.AllDay || item.Start.Date > day || (item.Start.Date != day && item.End <= day)) continue;
            var title = item.Title.Trim().Replace('(', '（').Replace(')', '）');
            bool off = title.EndsWith("（休）", StringComparison.Ordinal);
            if (off || title.EndsWith("（班）", StringComparison.Ordinal))
                return new Holiday(title[..^3], off, item.Start.Date, Math.Max(1, (item.End.Date - item.Start.Date).Days));
        }
        return Mainland.GetValueOrDefault(day);
    }

    public static string DayLabel(DateTime date, bool lunarOnly = false)
    {
        var lunar = new ChineseLunisolarCalendar();
        if (date < lunar.MinSupportedDateTime || date > lunar.MaxSupportedDateTime) return "";
        int day = lunar.GetDayOfMonth(date);
        string[] labels = ["", "初一", "初二", "初三", "初四", "初五", "初六", "初七", "初八", "初九", "初十",
            "十一", "十二", "十三", "十四", "十五", "十六", "十七", "十八", "十九", "二十",
            "廿一", "廿二", "廿三", "廿四", "廿五", "廿六", "廿七", "廿八", "廿九", "三十"];
        int month = lunar.GetMonth(date);
        int leap = lunar.GetLeapMonth(lunar.GetYear(date));
        int regular = leap > 0 && month >= leap ? month - 1 : month;
        if (lunarOnly) return labels[day];
        if (month != leap && regular == 1 && day == 1) return "春节";
        if (month != leap && regular == 8 && day == 15) return "中秋";
        if (month != leap && regular == 5 && day == 5) return "端午";
        return (date.Month, date.Day) switch
        {
            (1, 1) => "元旦", (5, 1) => "劳动节", (10, 1) => "国庆节",
            (12, 24) when Options.International => "平安夜", (12, 25) when Options.International => "圣诞节",
            (12, 1) when Options.International => "世界艾滋病日", (12, 3) when Options.International => "国际残疾人日",
            (12, 4) => "国家宪法日", (12, 13) => "国家公祭日", (12, 20) => "澳门回归纪念日",
            (10, 31) when Options.International => "万圣夜", _ => labels[day]
        };
    }

    public static string LunarDateText(DateTime date)
    {
        var lunar = new ChineseLunisolarCalendar();
        if (date < lunar.MinSupportedDateTime || date > lunar.MaxSupportedDateTime) return "";
        string[] months = ["正", "二", "三", "四", "五", "六", "七", "八", "九", "十", "冬", "腊"];
        int month = lunar.GetMonth(date);
        int leap = lunar.GetLeapMonth(lunar.GetYear(date));
        int regular = leap > 0 && month >= leap ? month - 1 : month;
        return $"{(month == leap ? "闰" : "")}{months[regular - 1]}月{DayLabel(date, lunarOnly: true)}";
    }
}
