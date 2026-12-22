namespace Island.Core.Events;

public static class DeepSeekUsage
{
    public static bool IsDeepSeek(ModelTokens row) =>
        row.Model.Contains("deepseek", StringComparison.OrdinalIgnoreCase);

    // Local logs identify the model, but have no reliable account identifier.
    public static QuotaAccountStatus[] Attach(QuotaAccountStatus[] accounts, ModelTokens[] rows)
    {
        if (rows.Length == 0) return accounts;
        // Claude Code is the client view. DeepSeek shows a subset of the same calls,
        // independent of provider balances and official Claude quota metrics.
        var client = Array.FindIndex(accounts, a => a.Service == "Claude");
        if (client >= 0)
        {
            var account = accounts[client];
            accounts[client] = account with { Tokens = rows,
                Summary = account.Summary == "未知" ? rows[0].Model : account.Summary };
        }

        var calls = rows.Where(IsDeepSeek).ToArray();
        if (calls.Length == 0) return accounts;
        if (accounts.Count(a => a.Service == "DeepSeek") != 1)
            return [.. accounts, new QuotaAccountStatus("DeepSeek", "DeepSeek · 本机", "Blue", false,
                "Claude Code", ["本机调用未关联具体账户。"], Id: new Guid("43c22c60-6301-4b78-958c-da573be850a8")) { Tokens = calls }];
        var index = Array.FindIndex(accounts, a => a.Service == "DeepSeek");
        accounts[index] = accounts[index] with { Tokens = calls };
        return accounts;
    }

    // Only differences between observations inside the selected period are attributable.
    public static decimal? Spending(IEnumerable<QuotaPoint> history, DateTimeOffset since, DateTimeOffset now)
    {
        decimal? previous = null, total = null;
        foreach (var point in history.Where(p => p.Time >= since.ToUnixTimeSeconds() && p.Time <= now.ToUnixTimeSeconds())
                     .OrderBy(p => p.Time).DistinctBy(p => p.Time))
        {
            var current = (decimal)point.Value;
            if (previous is decimal last) total = (total ?? 0) + Math.Max(0, last - current);
            previous = current;
        }
        return total;
    }

    public static string Money(decimal? value, string currency = "CNY")
    {
        if (value == null) return "—";
        var number = value is > 0 and < .000001m ? "<0.000001" : $"{value:0.00####}";
        return currency == "CNY" ? $"¥{number}" : $"{number} {currency}";
    }

    // CNY per million tokens, https://api-docs.deepseek.com/zh-cn/quick_start/pricing/
    public static decimal? Estimate(IEnumerable<ModelTokens> calls)
    {
        decimal? total = null;
        foreach (var call in calls)
        {
            var model = call.Model.Split('/')[^1].ToLowerInvariant();
            bool flash = model is "deepseek-flash" or "deepseek-v4-flash" or "deepseek-v4-flash-vision-exp"
                or "deepseek-v4.1-flash" or "deepseek-v4.1-flash-1214";
            if (!flash && model is not ("deepseek-v4-pro" or "deepseek-v4-pro-0813")) return null;
            var time = call.At.ToOffset(TimeSpan.FromHours(8));
            bool peak = time.DayOfWeek is >= DayOfWeek.Monday and <= DayOfWeek.Friday
                && time.Hour is >= 9 and < 12 or >= 14 and < 18;
            var (input, cached, output) = flash ? (1m, .02m, 4m) : (4.5m, .15m, 13.5m);
            var cost = (call.Input + call.CacheWrite) * input + call.CacheRead * cached + call.Output * output;
            total = (total ?? 0) + cost * (peak ? 2 : 1) / 1_000_000m;
        }
        return total;
    }
}
