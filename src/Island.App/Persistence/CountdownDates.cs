using System;
using System.Globalization;

namespace Island.App.Persistence;

internal sealed record HomeCountdownEntry(string Name, string Date, bool Lunar);

internal static class CountdownDates
{
    internal static string Normalize(string input, bool lunar)
    {
        string text = input.Trim().Replace('／', '/').Replace('－', '-').Replace('閏', '闰');
        if (lunar && text.StartsWith("农历", StringComparison.Ordinal)) text = text[2..].Trim();
        string[] parts = text.TrimEnd('日', '号').Replace('年', '-').Replace('月', '-')
            .Split(['-', '/', '.', ' '], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is not (2 or 3)) return text;
        bool leap = lunar && parts[^2].StartsWith('闰');
        string month = leap ? parts[^2][1..] : parts[^2];
        if (lunar && !int.TryParse(month, out _))
        {
            string[] names = ["正", "二", "三", "四", "五", "六", "七", "八", "九", "十", "冬", "腊"];
            int index = Array.IndexOf(names, month);
            month = index >= 0 ? (index + 1).ToString(CultureInfo.InvariantCulture)
                : month switch { "一" => "1", "十一" => "11", "十二" => "12", _ => month };
        }
        string day = parts[^1];
        if (lunar && !int.TryParse(day, out _))
        {
            string[] labels = ["初一", "初二", "初三", "初四", "初五", "初六", "初七", "初八", "初九", "初十",
                "十一", "十二", "十三", "十四", "十五", "十六", "十七", "十八", "十九", "二十",
                "廿一", "廿二", "廿三", "廿四", "廿五", "廿六", "廿七", "廿八", "廿九", "三十"];
            int index = Array.IndexOf(labels, day);
            if (index >= 0) day = (index + 1).ToString(CultureInfo.InvariantCulture);
        }
        if (!int.TryParse(month, NumberStyles.None, CultureInfo.InvariantCulture, out int m) ||
            !int.TryParse(day, NumberStyles.None, CultureInfo.InvariantCulture, out int d)) return text;
        string suffix = FormattableString.Invariant($"{(leap ? "闰" : "")}{m:00}-{d:00}");
        return parts.Length == 2 ? suffix : $"{parts[0]}-{suffix}";
    }

    internal static DateTime? Target(HomeCountdownEntry entry, DateTime today)
    {
        var fields = entry.Date.Split('-');
        if (fields.Length is not (2 or 3)) return null;
        bool yearly = fields.Length == 2;
        int year = today.Year;
        if (!yearly && (!int.TryParse(fields[0], out year) || year is < 1 or > 9999)) return null;
        string monthText = fields[^2];
        bool leap = entry.Lunar && monthText.StartsWith('闰');
        if (!int.TryParse(leap ? monthText[1..] : monthText, out int month) || month is < 1 or > 12 ||
            !int.TryParse(fields[^1], out int day) || day is < 1 or > 31) return null;
        var lunar = new ChineseLunisolarCalendar();
        for (int candidate = yearly && entry.Lunar ? Math.Max(year - 1, 1) : year;
             candidate <= Math.Min(year + (yearly ? (entry.Lunar && leap ? 20 : 8) : 0), 9999); candidate++)
        {
            DateTime date;
            if (!entry.Lunar)
            {
                if (day > DateTime.DaysInMonth(candidate, month)) continue;
                date = new DateTime(candidate, month, day);
            }
            else
            {
                if (candidate < 1901 || candidate > 2100) continue;
                int inserted = lunar.GetLeapMonth(candidate);
                if (leap && inserted != month + 1) continue;
                int actual = leap || inserted > 0 && month >= inserted ? month + 1 : month;
                if (day > lunar.GetDaysInMonth(candidate, actual)) continue;
                date = lunar.ToDateTime(candidate, actual, day, 0, 0, 0, 0);
            }
            if (!yearly || date >= today.Date) return date;
        }
        return null;
    }
}
