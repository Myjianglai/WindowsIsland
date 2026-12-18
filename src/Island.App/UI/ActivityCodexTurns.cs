using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Island.App.Providers;
using Island.Core.Events;

namespace Island.App.UI;

internal sealed partial class ActivityPanel
{
    private readonly CodexTurnLog _codexTurnLog = new();
    private HashSet<string> _verifiedCodexSessions = new(StringComparer.OrdinalIgnoreCase);
    private sealed record TurnPoll(HashSet<string> Sessions, List<(AgentActivity Session, CodexTurnLog.End End)> Ends,
        CodexTurnLog.Start[] Starts);
    private Task<TurnPoll>? _codexTurnPoll;
    private readonly Dictionary<string,DateTimeOffset> _codexActivity = new(StringComparer.OrdinalIgnoreCase);
    private DateTimeOffset _nextCodexTurnPoll;

    private static AgentActivity ApplyReplyMarker(AgentActivity activity) => !Options.ReplyMarkers ? activity
        : activity with { State = activity.ReplyMarker switch
        {
            "↩" => "等你回复",
            "…" => "运行中",
            _ => activity.State
        } };

    private void RefreshCodexTurnEnds(Func<IslandEvent, bool> publish, bool restoring, bool showingCompactAgent)
    {
        if (_codexTurnPoll is { IsCompleted: false }) return;
        var finished = _codexTurnPoll;
        _codexTurnPoll = null;
        if (!Options.Enabled || !Options.Codex)
        {
            _verifiedCodexSessions.Clear();
            _codexActivity.Clear();
            return;
        }

        var now = DateTimeOffset.UtcNow;
        bool changed = false;
        if (finished is { IsCompletedSuccessfully: true })
        {
            var (verifiedSessions, ends, starts) = finished.Result;
            _verifiedCodexSessions = verifiedSessions;
            foreach (var start in starts)
            {
                _codexActivity[start.Id] = start.LastActivity;
                var previous = _sessions.Values.FirstOrDefault(x => x.Source == "Codex" && x.Id == start.Id);
                if (previous != null && previous.Time >= start.Time) continue;
                var activity = new AgentActivity(start.Id, "Codex", "Codex", "运行中", "", "", start.Time,
                    Workspace: previous?.Workspace, WindowKey: previous?.WindowKey, HostPath: previous?.HostPath,
                    HostPid: previous?.HostPid ?? 0, TranscriptPath: start.Path, HookEvent: "UserPromptSubmit");
                activity = activity with { Title = SessionTitle(activity) };
                if (previous != null) _sessions.Remove(SessionKey(previous));
                _sessions[SessionKey(activity)] = activity;
                changed = true;
                if (!restoring && now - start.Time < TimeSpan.FromSeconds(15) && previous?.State != "运行中")
                    NotifyAgentEvent(publish, activity, previous, false);
            }
            foreach (var id in _codexActivity.Keys.Where(id => !verifiedSessions.Contains(id)).ToArray())
                _codexActivity.Remove(id);
            foreach (var (session, end) in ends)
            {
                var key = SessionKey(session);
                if (!_sessions.TryGetValue(key, out var current) || current.Id != session.Id ||
                    current.Time != session.Time || !NeedsCodexTurnEnd(current) ||
                    end.Time < current.Time || end.Time > now) continue;

                var activity = current with { State = end.State, Time = end.Time, HookEvent = null,
                    Detail = "", Request = "", Answer = end.Answer, ReplyMarker = end.ReplyMarker };
                if (activity.State == "已完成") activity = ApplyReplyMarker(activity);
                _sessions[key] = activity;
                foreach (var request in _approvals.Values.Where(item => item.Id == current.Id &&
                    item.Source == "Codex" && item.Time <= end.Time).Select(item => item.Request).ToArray())
                    _approvals.Remove(request);
                changed = true;
                if (!restoring && now - end.Time <= TimeSpan.FromMinutes(3))
                    NotifyAgentEvent(publish, activity, current, showingCompactAgent && IsActiveInCompact(current));
            }
        }
        if (changed)
        {
            try { SaveSessions(); }
            catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException) { }
            Render();
        }

        if (now < _nextCodexTurnPoll) return;
        _nextCodexTurnPoll = now.AddSeconds(2);
        var active = _sessions.Values.Where(NeedsCodexTurnEnd).ToArray();
        _codexTurnPoll = Task.Run(() =>
        {
            var results = new List<(AgentActivity, CodexTurnLog.End)>();
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var sessions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var session in active)
            {
                var path = CodexTurnLog.FindTranscript(CodexHome, session.Id, session.TranscriptPath, session.Time);
                if (path is null) continue;
                paths.Add(path);
                sessions.Add(session.Id);
                if (_codexTurnLog.Read(path) is { } end) results.Add((session, end));
            }
            var starts = _codexTurnLog.Discover(CodexHome, now, paths)
                .GroupBy(start => start.Id).Select(group => group.MaxBy(start => start.Time)!).ToArray();
            foreach (var start in starts) sessions.Add(start.Id);
            _codexTurnLog.Retain(paths);
            return new TurnPoll(sessions, results, starts);
        });
    }

    private static bool NeedsCodexTurnEnd(AgentActivity item) => item.Source == "Codex" && !item.Archived &&
        item.ReplyMarker != "…" && item.State is "运行中" or "待确认" or "等待回答" or "请查看终端";
}
