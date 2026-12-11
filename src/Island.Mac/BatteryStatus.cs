using System.Globalization;
using System.Text.RegularExpressions;

namespace Island.Mac;

internal sealed record BatteryStatus(int? Percent, string State)
{
    public string Level => Percent is { } value ? value.ToString(CultureInfo.InvariantCulture) + "%" : "—";
    public string Summary => Percent is null ? State : $"{Level} · {State}";

    public static BatteryStatus Parse(string output)
    {
        var match = Regex.Match(output, @"(?<!\d)(100|[1-9]?\d)%");
        if (!match.Success) return new(null, "未报告电池");
        int percent = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        string state = output.Contains("not charging", StringComparison.OrdinalIgnoreCase)
            ? "已接电源"
            : output.Contains("discharging", StringComparison.OrdinalIgnoreCase) ? "使用电池"
            : output.Contains("charged", StringComparison.OrdinalIgnoreCase) ? "已充满"
            : output.Contains("charging", StringComparison.OrdinalIgnoreCase) ? "充电中"
            : (output.Contains("AC Power", StringComparison.OrdinalIgnoreCase) || output.Contains("AC attached", StringComparison.OrdinalIgnoreCase)) ? "已接电源" : "使用电池";
        return new(percent, state);
    }
}
