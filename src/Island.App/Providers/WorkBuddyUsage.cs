using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Island.App.Persistence;
using Island.Core.Events;

namespace Island.App.Providers;

internal static class WorkBuddyUsage
{
#if WINDOWS
    public static readonly QuotaAccount LocalAccount =
        new(new Guid("53cdd614-95c5-4ae7-be2f-a9f45f0c7a1a"), QuotaService.WorkBuddy, "WorkBuddy", "Blue", false);

#endif
    private const int MaxFileBytes = 4 * 1024 * 1024;
    private static readonly EnumerationOptions ProjectFiles = new()
    {
        RecurseSubdirectories = true, MaxRecursionDepth = 1, IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint
    };

#if WINDOWS
    internal static QuotaAccountStatus Read(QuotaAccount account, DateTimeOffset now, CancellationToken token)
    {
        var buckets = new Dictionary<long,QuotaPoint>();
        var (today, week, hasUsage) = ReadCredits(WorkBuddySessions.Roots, now, token, buckets);
        var details = new List<string>();
        if (hasUsage)
        {
            details.Add($"今日已用 {today:0.##} 积分");
            details.Add($"近 7 天已用 {week:0.##} 积分");
        }
        if (account.ManualCredits is { } balance) details.Add($"剩余 {balance:0.##} 积分（手动录入）");
        if (details.Count == 0) details.Add("等待 WorkBuddy 写入本机会话用量");
        return QuotaProvider.Status(account, hasUsage ? $"{week:0} 积分 · 7 天"
            : account.ManualCredits is { } manual ? $"剩余 {manual:0.##} 积分" : "未知", details.ToArray()) with
        {
            History = new Dictionary<string,QuotaPoint[]> { ["credits"] = buckets.Values.OrderBy(x => x.Time).ToArray() },
            Remaining = account.ManualCredits is { } left ? $"{left:0.##} 积分" : null
        };
    }

#endif
    internal static (decimal Today, decimal Week, bool HasUsage) ReadCredits(
        IEnumerable<string> roots, DateTimeOffset now, CancellationToken token, Dictionary<long,QuotaPoint>? buckets = null)
    {
        var start = now.AddDays(buckets == null ? -7 : -30);
        var midnight = new DateTimeOffset(now.LocalDateTime.Date);
        var paths = roots.SelectMany(root => RecentProjectFiles(root, start))
            .OrderByDescending(file => file.LastWriteTimeUtc).Take(256).ToArray();
        if (paths.Length == 0) return default;

        var buffer = new byte[MaxFileBytes];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        decimal today = 0, week = 0;
        bool hasUsage = false;
        foreach (var file in paths)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                using var stream = File.Open(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                int bytes = stream.ReadAtLeast(buffer, buffer.Length, false);
                for (int offset = 0; offset < bytes;)
                {
                    int lineEnd = Array.IndexOf(buffer, (byte)'\n', offset, bytes - offset);
                    if (lineEnd < 0) lineEnd = bytes;
                    int lineLength = lineEnd - offset;
                    var line = buffer.AsMemory(offset, lineLength);
                    offset = lineEnd + 1;
                    if (line.Span.StartsWith("\uFEFF"u8)) line = line[3..];
                    if (line.Span.IndexOf("\"rawUsage\""u8) < 0) continue;
                    if (!TryReadCredit(line, file.LastWriteTimeUtc, out var time, out var id, out var credit, out var input, out var output)
                        || time < start || time > now || (id is not null && !seen.Add(id))) continue;
                    if (buckets != null)
                    {
                        var hour = time.ToUnixTimeSeconds() / 3600;
                        var prev = buckets.GetValueOrDefault(hour) ?? new QuotaPoint(0,0,0,0,0);
                        buckets[hour] = new(Math.Max(time.ToUnixTimeSeconds(),prev.Time),prev.Value+(double)credit,prev.Count+1,prev.Input+input,prev.Output+output);
                    }
                    if (time < now.AddDays(-7)) continue;
                    hasUsage = true;
                    week += credit;
                    if (time >= midnight) today += credit;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return (today, week, hasUsage);
    }

    internal static FileInfo[] RecentProjectFiles(string root, DateTimeOffset cutoff)
    {
        var projects = new DirectoryInfo(Path.Combine(root, "projects"));
        if (!projects.Exists) return [];
        try
        {
            return projects.EnumerateFiles("*.jsonl", ProjectFiles)
                .Where(file => file.LastWriteTimeUtc >= cutoff.UtcDateTime).ToArray();
        }
        catch (IOException) { return []; }
        catch (UnauthorizedAccessException) { return []; }
    }

    private static bool TryReadCredit(ReadOnlyMemory<byte> line, DateTime fallback, out DateTimeOffset time,
        out string? id, out decimal credit, out long? input, out long? output)
    {
        input = output = null;
        time = fallback;
        id = null;
        credit = 0;
        try
        {
            using var json = JsonDocument.Parse(line);
            var row = json.RootElement;
            if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("providerData", out var provider)
                || provider.ValueKind != JsonValueKind.Object || !provider.TryGetProperty("rawUsage", out var usage)
                || usage.ValueKind != JsonValueKind.Object || !usage.TryGetProperty("credit", out var value)) return false;
            static long? Tokens(JsonElement obj, string key) => obj.TryGetProperty(key,out var field) && field.ValueKind == JsonValueKind.Number &&
                field.TryGetInt64(out var n) && n is >= 0 and <= 1000000000 ? n : null;
            input = Tokens(usage, "prompt_tokens");
            output = Tokens(usage, "completion_tokens");
            bool valid = value.ValueKind switch
            {
                JsonValueKind.Number => value.TryGetDecimal(out credit),
                JsonValueKind.String => decimal.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out credit),
                _ => false
            };
            if (!valid || credit < 0 || credit > 1_000_000_000) return false;
            if (row.TryGetProperty("timestamp", out var stamp) && stamp.ValueKind == JsonValueKind.Number
                && stamp.TryGetInt64(out long millis) && millis is >= 0 and <= 253402300799999L)
                time = DateTimeOffset.FromUnixTimeMilliseconds(millis);
            if (row.TryGetProperty("id", out var key) && key.ValueKind == JsonValueKind.String)
                id = key.GetString() is { Length: > 0 } recordId ? recordId : null;
            return true;
        }
        catch (JsonException) { return false; }
    }
}
