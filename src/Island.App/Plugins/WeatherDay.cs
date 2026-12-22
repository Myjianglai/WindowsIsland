using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace Island.App;

internal record WeatherDay(DateOnly Date, int? Code, double? Low, double? High, int? Rain)
{
    internal static string RequestUrl(string url, int count)
    {
        var uri = new UriBuilder(url);
        var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
        query["forecast_days"] = count switch { 14 => "14", 7 => "7", _ => "3" };
        query["hourly"] = "temperature_2m";
        if (query["current"] is { } current && !current.Contains("wind_direction_10m"))
            query["current"] = current + ",wind_direction_10m";
        uri.Query = query.ToString();
        return uri.Uri.AbsoluteUri;
    }

    internal static WeatherDay[] ReadExtra(JsonElement data, int count)
    {
        if (count <= 3 || !data.TryGetProperty("daily", out var daily) || daily.ValueKind != JsonValueKind.Object ||
            !daily.TryGetProperty("time", out var dates) || dates.ValueKind != JsonValueKind.Array) return [];
        double? Number(string key, int i) =>
            daily.TryGetProperty(key, out var values) && values.ValueKind == JsonValueKind.Array &&
            values.GetArrayLength() > i && values[i].ValueKind == JsonValueKind.Number &&
            values[i].TryGetDouble(out double n) && double.IsFinite(n) ? n : null;
        var days = new List<WeatherDay>();
        for (int i = 3; i < Math.Min(count, dates.GetArrayLength()); i++)
        {
            if (dates[i].ValueKind != JsonValueKind.String || !DateOnly.TryParseExact(dates[i].GetString(),
                "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) break;
            days.Add(new(date, (int?)Number("weather_code", i), Number("temperature_2m_min", i),
                Number("temperature_2m_max", i), (int?)Number("precipitation_probability_max", i)));
        }
        return days.ToArray();
    }

    internal string[] Fields(bool fahrenheit, bool rain)
    {
        string Degrees(double? value) => value is double c
            ? $"{Math.Floor((fahrenheit ? c * 1.8 + 32 : c) + .5)}°" : "—";
        string sky = Code switch
        {
            0 => "晴", 1 => "晴间多云", 2 => "多云", 3 => "阴", 45 or 48 => "雾",
            56 or 57 or 66 or 67 => "冻雨", >= 51 and <= 55 => "毛毛雨",
            >= 61 and <= 65 => "雨", >= 71 and <= 77 => "雪", >= 80 and <= 82 => "阵雨",
            85 or 86 => "阵雪", >= 95 and <= 99 => "雷暴", _ => "未知"
        };
        string[] row = ["周" + "日一二三四五六"[(int)Date.DayOfWeek], Date.ToString("MM-dd"), sky,
            $"{Degrees(Low)} – {Degrees(High)}"];
        return rain ? [.. row, Rain.HasValue ? $"降水 {Rain}%" : "降水 —"] : row;
    }
}
