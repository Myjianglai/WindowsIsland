using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Island.App.Persistence;
using Island.Core.Events;

namespace Island.App.Providers;

internal sealed class ClaudeModelUsage
{
    const string Option = "claude-model-usage.bin";
    internal static bool Enabled
    {
        get { try { return LocalDataStore.ReadProtected<bool?>(Option) ?? true; } catch { return false; } }
        set => LocalDataStore.WriteProtected(Option,value);
    }
#if WINDOWS
    internal static readonly QuotaAccount Local = new(new Guid("a43e9762-8ba5-4b34-b5af-30d43773d24d"),
        QuotaService.Claude, "Claude Code", "Orange", false);
#endif
    internal static string Root => Path.Combine(Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") is { Length: > 0 } path
        ? path : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude"), "projects");

    // Cache only usage counters and IDs. No prompts or completions are retained.
    sealed record FileUsage(long Length, DateTime Modified, Dictionary<(string Model,string Id),ModelTokens> Rows);
    readonly Dictionary<string,FileUsage> cache = new(StringComparer.OrdinalIgnoreCase);

    internal ModelTokens[] Read(string root, DateTimeOffset now, CancellationToken token)
    {
        var since = now.AddDays(-30);
        var current = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unique = new Dictionary<(string Model,string Id),ModelTokens>();
        if (!Directory.Exists(root)) { cache.Clear(); return []; }
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint, MaxRecursionDepth = 10 };
        foreach (var file in new DirectoryInfo(root).EnumerateFiles("*.jsonl", options))
        {
            token.ThrowIfCancellationRequested();
            if (file.LastWriteTimeUtc < since.UtcDateTime) continue;
            current.Add(file.FullName);
            try
            {
                if (!cache.TryGetValue(file.FullName, out var saved) || saved.Modified != file.LastWriteTimeUtc || saved.Length != file.Length)
                {
                    var rows = new Dictionary<(string Model,string Id),ModelTokens>();
                    using var stream = new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite | FileShare.Delete);
                    using var reader = new StreamReader(stream);
                    while (reader.ReadLine() is { } line)
                    {
                        token.ThrowIfCancellationRequested();
                        if (!line.Contains("\"usage\"",StringComparison.Ordinal)) continue;
                        try
                        {
                            using var doc = JsonDocument.Parse(line);
                            var row = doc.RootElement;
                            if (row.GetProperty("type").GetString() != "assistant" ||
                                !row.GetProperty("timestamp").TryGetDateTimeOffset(out var at) || at < since) continue;
                            var message = row.GetProperty("message");
                            var model = message.GetProperty("model").GetString()?.Trim().ToLowerInvariant();
                            var id = message.GetProperty("id").GetString();
                            if (string.IsNullOrEmpty(model) || model.StartsWith('<') || model.Length > 150 || string.IsNullOrEmpty(id)) continue;
                            var u = message.GetProperty("usage");
                            static long? Count(JsonElement u, string name) => u.TryGetProperty(name,out var v) && v.ValueKind == JsonValueKind.Number &&
                                v.TryGetInt64(out var n) && n is >= 0 and <= 10000000000 ? n : null;
                            if (Count(u,"input_tokens") is not long input || Count(u,"output_tokens") is not long output) continue;
                            var key = (model,id);
                            if (rows.TryGetValue(key,out var previous) && previous.At > at) continue;
                            rows[key] = new(model,at,input,output,Count(u,"cache_read_input_tokens") ?? 0,Count(u,"cache_creation_input_tokens") ?? 0);
                        }
                        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { }
                    }
                    cache[file.FullName] = saved = new(file.Length,file.LastWriteTimeUtc,rows);
                }
                foreach (var (key, point) in saved.Rows)
                    if (point.At >= since && point.At <= now && (!unique.TryGetValue(key,out var prev) || point.At >= prev.At)) unique[key] = point;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        foreach (var old in cache.Keys.Where(k => !current.Contains(k)).ToArray()) cache.Remove(old);
        return unique.Values.OrderByDescending(p=>p.At).ToArray();
    }

#if WINDOWS
    internal static QuotaAccountStatus[] Attach(QuotaAccountStatus[] statuses, ModelTokens[] points)
    {
        if (points.Length == 0) return statuses;
        var deepSeek = points.Where(p => p.Model.Contains("deepseek",StringComparison.OrdinalIgnoreCase)).ToArray();
        foreach (var service in new[] { "Claude", "DeepSeek" })
        {
            var rows = service == "Claude" ? points : deepSeek;
            if (rows.Length == 0) continue;
            int index = Array.FindIndex(statuses,a=>a.Service==service);
            if (index < 0) continue;
            var a = statuses[index];
            statuses[index] = a with { Tokens = rows, Summary = a.Service == "Claude" && a.Summary == "未知" ? rows[0].Model : a.Summary };
        }
        return statuses;
    }
#endif
}
