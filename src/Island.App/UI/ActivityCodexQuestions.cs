using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Island.Core.Events;

namespace Island.App.UI;

internal sealed partial class ActivityPanel
{
    private static readonly TimeSpan CodexQuestionAge = TimeSpan.FromMinutes(3);
    private readonly Dictionary<(string Thread, string Call), DateTimeOffset> _notifiedCodexQuestions = new();
    private readonly Dictionary<string, long> _codexTranscriptLengths = new(StringComparer.OrdinalIgnoreCase);
    private Task<CodexQuestion[]>? _codexQuestionPoll;
    private DateTimeOffset _lastCodexQuestionPoll;
    private sealed record CodexQuestion(string Thread, string Call, DateTimeOffset Time, string Detail);

    private void RefreshCodexQuestions(Func<IslandEvent, bool> publish)
    {
        if (_codexQuestionPoll is { IsCompleted: false }) return;
        var finished = _codexQuestionPoll;
        _codexQuestionPoll = null;
        if (!Options.Enabled || !Options.Codex) return;

        var now = DateTimeOffset.UtcNow;
        var cutoff = now - CodexQuestionAge;
        foreach (var key in _notifiedCodexQuestions.Keys.Where(key => _notifiedCodexQuestions[key] < cutoff).ToArray())
            _notifiedCodexQuestions.Remove(key);
        if (finished is { IsCompletedSuccessfully: true })
        {
            foreach (var question in finished.Result)
            {
                if (question.Time < cutoff || !_notifiedCodexQuestions.TryAdd((question.Thread, question.Call), question.Time))
                    continue;
                var item = new AgentActivity(question.Thread, "Codex", "Codex", "等待回答", question.Detail, "", question.Time);
                ReportReminder(publish, AgentNoticeKind.Question, item with { Title = SessionTitle(item) });
            }
        }
        if (now - _lastCodexQuestionPoll < TimeSpan.FromSeconds(2)) return;
        _lastCodexQuestionPoll = now;
        var activeTranscripts = _sessions.Values.Where(item => item.Source == "Codex")
            .Select(item => item.TranscriptPath).OfType<string>().Where(Path.IsPathFullyQualified).ToArray();
        _codexQuestionPoll = Task.Run(() => ReadCodexQuestions(CodexHome, activeTranscripts, _codexTranscriptLengths, cutoff, now));
    }

    private static CodexQuestion[] ReadCodexQuestions(string home, string[] activeTranscripts,
        Dictionary<string, long> lengths, DateTimeOffset cutoff, DateTimeOffset now)
    {
        var questions = new Dictionary<(string Thread, string Call), CodexQuestion>();
        var paths = new HashSet<string>(activeTranscripts, StringComparer.OrdinalIgnoreCase);
        for (var date = cutoff.LocalDateTime.Date; date <= now.LocalDateTime.Date; date = date.AddDays(1))
        {
            var folder = Path.Combine(home, "sessions", date.ToString("yyyy", CultureInfo.InvariantCulture),
                date.ToString("MM", CultureInfo.InvariantCulture), date.ToString("dd", CultureInfo.InvariantCulture));
            try
            {
                paths.UnionWith(Directory.EnumerateFiles(folder, "rollout-*.jsonl"));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        foreach (var stale in lengths.Keys.Where(path => !paths.Contains(path)).ToArray())
            lengths.Remove(stale);
        foreach (var path in paths)
            ReadCodexQuestionFile(path, lengths, cutoff, questions);
        return questions.Values.OrderBy(question => question.Time).ToArray();
    }

    private static void ReadCodexQuestionFile(string path, Dictionary<string, long> lengths, DateTimeOffset cutoff,
        Dictionary<(string Thread, string Call), CodexQuestion> questions)
    {
        try
        {
            // Codex can keep the transcript open for the entire session, leaving the write time stale.
            if (!File.Exists(path) || (lengths.TryGetValue(path, out var readLength) && new FileInfo(path).Length == readLength))
                return;
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            const int tailBytes = 1024 * 1024;
            long length = stream.Length;
            stream.Position = Math.Max(0, length - tailBytes);
            using var reader = new StreamReader(stream);
            while (reader.ReadLine() is { } line)
            {
                if (!line.Contains("\"questions\"", StringComparison.Ordinal) &&
                    !line.Contains("send_user_message_question_reply", StringComparison.Ordinal)) continue;
                try
                {
                    using var record = JsonDocument.Parse(line);
                    var row = record.RootElement;
                    if (CodexText(row, "type") != "event_msg" ||
                        !DateTimeOffset.TryParse(CodexText(row, "timestamp"), out var time) || time < cutoff || time > DateTimeOffset.UtcNow ||
                        !row.TryGetProperty("payload", out var payload) || CodexText(payload, "type") != "item_completed" ||
                        !Guid.TryParse(CodexText(payload, "thread_id"), out var id) || !payload.TryGetProperty("item", out var item))
                        continue;

                    string thread = id.ToString();
                    if (CodexText(item, "type") == "AgentMessage" && CodexText(item, "id") is { Length: > 0 } call &&
                        item.TryGetProperty("questions", out var list) && list.ValueKind == JsonValueKind.Array)
                    {
                        var titles = list.EnumerateArray().Select(question => CodexText(question, "title"))
                            .Where(title => !string.IsNullOrWhiteSpace(title)).Take(8);
                        var detail = string.Join("\n", titles);
                        if (detail.Length > 0)
                            questions[(thread, call)] = new(thread, call, time, detail[..Math.Min(detail.Length, 4096)]);
                    }
                    else if (CodexText(item, "type") == "UserMessage" &&
                        item.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var part in content.EnumerateArray())
                            RemoveAnsweredCodexQuestions(thread, CodexText(part, "text"), questions);
                    }
                }
                catch (JsonException) { }
            }
            lengths[path] = length;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static void RemoveAnsweredCodexQuestions(string thread, string? text,
        Dictionary<(string Thread, string Call), CodexQuestion> questions)
    {
        const string start = "<send_user_message_question_reply>";
        const string end = "</send_user_message_question_reply>";
        text = text?.Trim();
        if (text is null || !text.StartsWith(start, StringComparison.Ordinal) || !text.EndsWith(end, StringComparison.Ordinal))
            return;
        using var answers = JsonDocument.Parse(text[start.Length..^end.Length]);
        if (answers.RootElement.ValueKind != JsonValueKind.Array) return;
        foreach (var answer in answers.RootElement.EnumerateArray())
        {
            if (CodexText(answer, "questionItemId") is not { } itemId) continue;
            using var id = JsonDocument.Parse(itemId);
            var parts = id.RootElement;
            if (parts.ValueKind == JsonValueKind.Array && parts.GetArrayLength() == 3 &&
                parts[0].ValueKind == JsonValueKind.String && parts[0].GetString() == "request_user_input_async" &&
                parts[1].ValueKind == JsonValueKind.String && parts[1].GetString() is { } call)
                questions.Remove((thread, call));
        }
    }

    private static string? CodexText(JsonElement element, string key) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
