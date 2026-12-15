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
    private readonly Dictionary<string, (long Length, End? End)> _cache = new(StringComparer.OrdinalIgnoreCase);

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
                var transcript = Directory.EnumerateFiles(folder, $"rollout-*-{id:D}.jsonl").FirstOrDefault();
                if (transcript is not null) return transcript;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return null;
    }

    internal End? Read(string path)
    {
        try
        {
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long length = stream.Length;
            if (_cache.TryGetValue(path, out var cached) && cached.Length == length) return cached.End;

            stream.Position = Math.Max(0, length - 2 * 1024 * 1024);
            using var reader = new StreamReader(stream);
            if (stream.Position > 0) reader.ReadLine(); // Discard the partial first record.
            string? turn = null;
            End? end = null;
            while (reader.ReadLine() is { } line)
            {
                if (!line.Contains("task_started", StringComparison.Ordinal) &&
                    !line.Contains("task_complete", StringComparison.Ordinal) &&
                    !line.Contains("turn_aborted", StringComparison.Ordinal)) continue;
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
                    if (type == "task_started")
                    {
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
            _cache[path] = (length, end);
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
