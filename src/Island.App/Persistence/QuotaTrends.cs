using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using Island.Core.Events;

namespace Island.App.Persistence;

internal sealed class QuotaTrends
{
    readonly string fileName;
    readonly Dictionary<Guid,Dictionary<string,List<QuotaPoint>>> history;
    readonly HashSet<Guid> seeded = [];
    bool writable = true;
    public QuotaTrends(string fileName = "quota-trends.bin")
    {
        this.fileName = fileName;
        try { history = LocalDataStore.ReadProtected<Dictionary<Guid,Dictionary<string,List<QuotaPoint>>>>(fileName) ?? []; }
        catch (Exception) { history = []; writable = false; }
    }

    public QuotaSnapshot Capture(QuotaSnapshot snapshot, List<QuotaAccount> accounts, DateTimeOffset now, CancellationToken token, IReadOnlyDictionary<Guid,DateTimeOffset> samples)
    {
        bool changed = false;
        var cutoff = now.AddDays(-30).ToUnixTimeSeconds();
        var result = new List<QuotaAccountStatus>();
        foreach (var id in history.Keys.Except(accounts.Select(a => a.Id)).ToArray())
            changed |= history.Remove(id);
        foreach (var a in snapshot.Accounts)
        {
            if (a.Service == "WorkBuddy") { result.Add(a); continue; }
            if (!history.TryGetValue(a.Id, out var series)) history[a.Id] = series = [];
            if (a.Service == "Codex" && a.Metrics?.Count > 0 && seeded.Add(a.Id))
            {
                var account = accounts.First(x => x.Id == a.Id);
                try
                {
                    var imported = new Dictionary<string,List<QuotaPoint>>();
                    SeedCodex(account, a, imported, cutoff, now.ToUnixTimeSeconds(), token);
                    foreach (var (key, points) in imported)
                    {
                        series[key] = points.Concat(series.GetValueOrDefault(key) ?? []).OrderBy(x => x.Time)
                            .GroupBy(x => x.Time/300).Select(g => g.Last()).ToList();
                        changed = true;
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
            }
            foreach (var key in series.Keys.ToArray())
            {
                changed |= series[key].RemoveAll(x => x.Time < cutoff) > 0;
                if (series[key].Count == 0) series.Remove(key);
            }
            void Add(string key, double value)
            {
                if (!double.IsFinite(value)) return;
                if (!series.TryGetValue(key, out var points)) series[key] = points = [];
                var t = samples[a.Id].ToUnixTimeSeconds();
                if (points.Count != 0 && points[^1].Time > t) return;
                if (points.Count != 0 && points[^1].Time / 300 == t / 300)
                {
                    if (points[^1].Value == value) return;
                    // Preserve intra-bucket top-ups and charges even when they cancel out.
                    if (a.Service != "DeepSeek" || points[^1].Time == t) points.RemoveAt(points.Count - 1);
                }
                points.Add(new(t, value));
                changed = true;
            }
            foreach (var m in a.Metrics ?? []) if (m.Used is { } used) Add(m.Key,used);
            foreach (var b in a.Balances ?? []) Add(b.Currency,(double)b.Amount);
            result.Add(a with { History = series.ToDictionary(x => x.Key,x => x.Value.ToArray()) });
        }
        if (writable && changed)
        {
            try { LocalDataStore.WriteProtected(fileName, history); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException) { }
        }
        return new(result);
    }

    // Backfill only matching Codex profile, limit ID and reset window. Never store prompt text.
    static void SeedCodex(QuotaAccount account, QuotaAccountStatus status, Dictionary<string,List<QuotaPoint>> series,
        long cutoff, long now, CancellationToken token)
    {
        var home = account.ProfilePath.Length > 0 ? account.ProfilePath : Environment.GetEnvironmentVariable("CODEX_HOME");
        var root = Path.Combine(string.IsNullOrEmpty(home) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex") : home,"sessions");
        if (!Directory.Exists(root)) return;
        var files = new DirectoryInfo(root).EnumerateFiles("*.jsonl", new EnumerationOptions
        {
            RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint
        }).Where(f => f.LastWriteTimeUtc >= DateTimeOffset.FromUnixTimeSeconds(cutoff).UtcDateTime)
            .OrderByDescending(f => f.LastWriteTimeUtc).Take(48);
        var buffer = new byte[512 * 1024];
        foreach (var file in files)
        {
            token.ThrowIfCancellationRequested();
            using var stream = new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite | FileShare.Delete);
            stream.Position = Math.Max(0,stream.Length-buffer.Length);
            int length = stream.ReadAtLeast(buffer,buffer.Length,false);
            foreach (var line in Encoding.UTF8.GetString(buffer,0,length).Split('\n'))
            {
                if (!line.Contains("\"token_count\"") || !line.Contains("\"rate_limits\"")) continue;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var row = doc.RootElement;
                    if (!row.TryGetProperty("payload",out var p) || p.GetProperty("type").GetString() != "token_count"
                        || !p.TryGetProperty("rate_limits",out var limits) || limits.ValueKind != JsonValueKind.Object
                        || !row.GetProperty("timestamp").TryGetDateTimeOffset(out var at)) continue;
                    long time = at.ToUnixTimeSeconds();
                    if (time < cutoff || time > now) continue;
                    var id = limits.GetProperty("limit_id").GetString();
                    foreach (var key in new[] {"primary","secondary"})
                    {
                        var metric = status.Metrics!.FirstOrDefault(m => m.Key == id + "/" + key);
                        if (metric?.Reset == null || !limits.TryGetProperty(key,out var bucket) || bucket.ValueKind != JsonValueKind.Object ||
                            bucket.GetProperty("resets_at").GetInt64() != metric.Reset.Value.ToUnixTimeSeconds() ||
                            !bucket.GetProperty("used_percent").TryGetDouble(out var value) || !double.IsFinite(value) || value < 0) continue;
                        if (!series.TryGetValue(metric.Key,out var samples)) series[metric.Key] = samples = [];
                        samples.Add(new(time,value));
                    }
                }
                catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException) { }
            }
        }

    }
}
