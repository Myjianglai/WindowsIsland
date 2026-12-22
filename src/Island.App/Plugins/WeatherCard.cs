using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace Island.App;

internal record WeatherHour(DateTime Time, double Celsius)
{
    internal static WeatherHour[] Read(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("current", out var current)
            || !data.TryGetProperty("hourly", out var hourly)) return [];
        // Both series use the forecast city's local clock, including across midnight.
        static bool TimeOf(JsonElement element, out DateTime time)
        {
            time = default;
            return element.ValueKind == JsonValueKind.String && DateTime.TryParseExact(element.GetString(),
                "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out time);
        }
        static bool Temperature(JsonElement value, out double number)
        {
            number = 0;
            return value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out number) && double.IsFinite(number);
        }
        if (current.ValueKind != JsonValueKind.Object || hourly.ValueKind != JsonValueKind.Object ||
            !current.TryGetProperty("time", out var stamp) || !TimeOf(stamp, out var now) ||
            !current.TryGetProperty("temperature_2m", out var temp) || !Temperature(temp, out var degrees) ||
            !hourly.TryGetProperty("time", out var times) || times.ValueKind != JsonValueKind.Array ||
            !hourly.TryGetProperty("temperature_2m", out var values) || values.ValueKind != JsonValueKind.Array) return [];
        var result = new List<WeatherHour> { new(now, degrees) };
        foreach (var (time, value) in times.EnumerateArray().Zip(values.EnumerateArray()))
        {
            if (!TimeOf(time, out var when) || when <= result[^1].Time) continue;
            if (!Temperature(value, out var c) || when - result[^1].Time > TimeSpan.FromHours(1)) break;
            result.Add(new(when, c));
            if (result.Count == 6) break;
        }
        return result.Count > 1 ? result.ToArray() : [];
    }
}

internal enum WeatherScene { Clear, PartlyCloudy, Overcast, Fog, Wind, Rain, Snow, Storm }

// Keep rendering the installed plugin's own units, condition labels and visibility preferences.
internal record WeatherCard(string Temperature, string Sky, string[] Metrics, string[][] Days, string Credit)
{
    // Use the raw current wind, independent of the display unit and the wind visibility switch.
    internal static double? ReadWind(JsonElement data, string field = "wind_speed_10m")
    {
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("current", out var current) ||
            current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(field, out var value) ||
            value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out var speed) ||
            !double.IsFinite(speed) || speed < 0) return null;
        return speed;
    }

    internal static string WindLabel(double speed, double? direction)
    {
        string[] compass = ["北", "东北", "东", "东南", "南", "西南", "西", "西北"];
        double[] thresholds = [1, 6, 12, 20, 29, 39, 50, 62, 75, 89, 103, 118];
        int level = thresholds.Count(limit => speed >= limit);
        string from = direction is >= 0 and <= 360 && level > 0
            ? compass[(int)((direction.Value + 22.5) / 45) % 8] : "";
        return $"{from}风 {level}级";
    }

    internal static WeatherScene Scene(string sky, double? windKmh) => sky switch
    {
        "雷暴" or "雷阵雨" => WeatherScene.Storm,
        _ when sky.Contains('雪') => WeatherScene.Snow,
        _ when sky.Contains('雨') => WeatherScene.Rain,
        _ when sky.Contains('雾') => WeatherScene.Fog,
        _ when windKmh >= 29 || sky.Contains('风') => WeatherScene.Wind,
        "晴" => WeatherScene.Clear,
        "晴间多云" or "多云" => WeatherScene.PartlyCloudy,
        _ => WeatherScene.Overcast
    };

    internal static WeatherCard? From(PluginItem item)
    {
        if (!WeatherCity.Supports(item.Info) || item.State.View is not { } view) return null;
        var metric = view.Metric.Split(' ', 2, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (metric.Length != 2 || view.Lines.Length is not (4 or 5)) return null;
        static string[] Fields(string line) => line.Split("    ", StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var days = view.Lines[^4..^1].Select(Fields).ToArray();
        if (days.Any(row => row.Length is not (4 or 5))) return null;
        // Version 1.1 renders the first three days. Keep extra rows outside the sandbox's eight-line card limit.
        if (item.State.ForecastDays > 3 && item.State.ExtraDays is { } more)
            days = days.Concat(more.Take(item.State.ForecastDays - 3)
                .Select(day => day.Fields(metric[0].EndsWith('F'), days[0].Length == 5))).ToArray();
        return new(metric[0], metric[1], view.Lines.Length == 5 ? Fields(view.Lines[0]) : [], days, view.Lines[^1]);
    }
}
