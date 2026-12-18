using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Island.App.Providers;

internal sealed class CodexTurnLog
{
    internal sealed record End(DateTimeOffset Time, string State, string? Answer, string? ReplyMarker);
    internal sealed record Start(string Id, string Path, DateTimeOffset Time, DateTimeOffset LastActivity);
    private sealed record Snapshot(long Length, DateTime Write, string? Turn, DateTimeOffset? Started, DateTimeOffset LastActivity, End? End);
    private readonly Dictionary<string, Snapshot> _cache = new(StringComparer.OrdinalIgnoreCase);

    internal static string? FindTranscript(string home, string session, string? path, DateTimeOffset time)
    {
        if (path is not null && Path.IsPathFullyQualified(path) && File.Exists(path)) return path;
        if (!Guid.TryParse(session, out var id)) return null;
        DateTimeOffset created = time;
        if (id.Version == 7 && long.TryParse(id.ToString("N").AsSpan(0, 12), NumberStyles.HexNumber,
            CultureInfo.InvariantCulture, out var milliseconds) && milliseconds <= 253402300799999)
            created = DateTimeOffset.FromUnixTimeMilliseconds(milliseconds);

        // Rollout directories use the local date at creation. The adjacent dates cover timezone changes.
        var date = created.LocalDateTime.Date;
        for (int offset = 0; offset < 3; offset++)
        {
            var day = date.AddDays(offset == 2 ? -1 : offset);
            var folder = Path.Combine(home, "sessions", day.ToString("yyyy", CultureInfo.InvariantCulture),
                day.ToString("MM", CultureInfo.InvariantCulture), day.ToString("dd", CultureInfo.InvariantCulture));
            try
            {
                var transcript = Directory.EnumerateFiles(folder, $"rollout-*-{id:D}*.jsonl")
                    .FirstOrDefault(file => ThreadId(file) == id.ToString());
                if (transcript is not null) return transcript;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return null;
    }

    // Desktop can append a rollout ID after the thread ID when resuming a conversation.
    internal static string? ThreadId(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        var split = name.LastIndexOf('_');
        if (split >= 36 && Guid.TryParseExact(name.AsSpan(split - 36,36),"D",out var thread))
            return thread.ToString();
        return name.Length >= 36 && Guid.TryParseExact(name.AsSpan(name.Length - 36),"D",out var id) ? id.ToString() : null;
    }

    private readonly Dictionary<string,long> _lengths = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _recent = new(StringComparer.OrdinalIgnoreCase);
    private DateTimeOffset _nextScan;

    internal IEnumerable<Start> Discover(string home, DateTimeOffset now, HashSet<string> paths)
    {
        // Check sizes as well as timestamps: open Windows logs may not update LastWriteTime until closed.
        if (now >= _nextScan)
        {
            _nextScan = now.AddSeconds(5);
            _recent.Clear();
            var root = new DirectoryInfo(Path.Combine(home,"sessions"));
            var files = new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var file in root.EnumerateFiles("rollout-*.jsonl", new EnumerationOptions
                    { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true,
                      AttributesToSkip = FileAttributes.ReparsePoint }))
                {
                    files[file.FullName] = file.Length;
                    if (file.LastWriteTimeUtc >= now.UtcDateTime.AddHours(-2) ||
                        (_lengths.TryGetValue(file.FullName, out var previous) && previous != file.Length))
                        _recent.Add(file.FullName);
                }
                _lengths.Clear();
                foreach (var pair in files) _lengths.Add(pair.Key,pair.Value);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        paths.UnionWith(_recent);
        var latest = new Dictionary<string, Snapshot>();
        var candidates = new List<Start>();
        foreach (var path in paths)
        {
            Read(path);
            if (!_cache.TryGetValue(path,out var state) || ThreadId(path) is not { } id) continue;
            if (!latest.TryGetValue(id, out var last) || (state.End?.Time ?? state.Started) > (last.End?.Time ?? last.Started))
                latest[id] = state;
            if (state is { Started: { } start, End: null } &&
                start <= now && state.LastActivity >= now.AddMinutes(-10))
                candidates.Add(new Start(id,path,start,state.LastActivity));
        }
        return candidates.Where(s => latest[s.Id] == _cache[s.Path]);
    }

    internal End? Read(string path)
    {
        try
        {
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long length = stream.Length;
            var write = File.GetLastWriteTimeUtc(path);
            if (_cache.TryGetValue(path, out var cached) && cached.Length == length && cached.Write == write) return cached.End;

            const int tail = 2 * 1024 * 1024;
            long offset = Math.Max(0, length - tail);
            // On restart a large tool result can push the start outside the tail.
            // Scan backwards in bounded blocks without deserializing the entire transcript.
            if (cached == null && offset > 0)
            {
                var block = new byte[tail];
                for (long endOffset = length; endOffset > 0 && length - endOffset < 64L * 1024 * 1024;)
                {
                    stream.Position = Math.Max(0, endOffset - tail);
                    int count = (int)(endOffset - stream.Position);
                    long begin = stream.Position;
                    stream.ReadExactly(block.AsSpan(0, count));
                    var bytes = block.AsSpan(0, count);
                    int index = bytes.LastIndexOf("\"task_started\""u8);
                    if (index >= 0)
                    {
                        offset = Math.Min(offset, Math.Max(0, begin + index - 4096));
                        break;
                    }
                    if (begin == 0 || bytes.IndexOf("\"task_complete\""u8) >= 0 || bytes.IndexOf("\"turn_aborted\""u8) >= 0) break;
                    endOffset = begin + 32;
                }
            }
            stream.Position = offset;
            using var reader = new StreamReader(stream);
            if (stream.Position > 0) reader.ReadLine(); // Discard the partial first record.
            var prior = cached != null && length > cached.Length ? cached : null;
            string? turn = prior?.Turn;
            DateTimeOffset? started = prior?.Started;
            DateTimeOffset lastActivity = prior?.LastActivity ?? default;
            End? end = prior?.End;
            while (reader.ReadLine() is { } line)
            {
                if (!line.Contains("task_started", StringComparison.Ordinal) &&
                    !line.Contains("task_complete", StringComparison.Ordinal) &&
                    !line.Contains("turn_aborted", StringComparison.Ordinal) &&
                    !line.Contains("item_completed", StringComparison.Ordinal) &&
                    !line.Contains("token_count", StringComparison.Ordinal)) continue;
                try
                {
                    using var record = JsonDocument.Parse(line);
                    var row = record.RootElement;
                    if (Text(row, "type") != "event_msg" || !row.TryGetProperty("payload", out var payload) ||
                        !DateTimeOffset.TryParse(Text(row, "timestamp"), CultureInfo.InvariantCulture,
                            DateTimeStyles.None, out var time)) continue;
                    string? type = Text(payload, "type");
                    string? turnId = Text(payload, "turn_id");
                    string? rootTurn = Text(payload, "root_turn_id");
                    if (rootTurn is not null && rootTurn != turnId) continue;
                    if (type is "item_completed" or "token_count")
                    {
                        if (time > lastActivity && (turnId == null || turnId == turn)) lastActivity = time;
                        continue;
                    }
                    if (type == "task_started")
                    {
                        started = lastActivity = time;
                        turn = turnId;
                        end = null;
                        continue;
                    }
                    if (turn is not null && turn != turnId) continue;
                    if (type == "turn_aborted") end = new(time, "已中断", null, null);
                    if (type == "task_complete")
                    {
                        var answer = Text(payload, "last_agent_message")?.TrimEnd() ?? "";
                        var marker = Regex.Match(answer, @"(?:^|\r?\n)\s*([↩…✓])$");
                        answer = answer.TrimStart();
                        const int replyLimit = 16384;
                        if (answer.Length > replyLimit)
                        {
                            int limit = char.IsHighSurrogate(answer[replyLimit - 1]) ? replyLimit - 1 : replyLimit;
                            answer = answer[..limit] + "\n…";
                        }
                        bool failed = payload.TryGetProperty("error", out var error) && error.ValueKind != JsonValueKind.Null;
                        end = new(time, failed ? "出错" : "已完成", answer,
                            marker.Success ? marker.Groups[1].Value : null);
                    }
                }
                catch (JsonException) { }
            }
            _cache[path] = new Snapshot(length,write,turn,started,lastActivity,end);
            return end;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    internal void Retain(HashSet<string> paths)
    {
        foreach (var path in _cache.Keys.Where(path => !paths.Contains(path)).ToArray()) _cache.Remove(path);
    }

    private static string? Text(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var property) &&
        property.ValueKind == JsonValueKind.String ? property.GetString() : null;
}
