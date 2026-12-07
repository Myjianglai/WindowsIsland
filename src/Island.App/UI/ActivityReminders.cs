using System;
using System.Collections.Generic;
using System.Linq;
using Island.Core.Events;

namespace Island.App.UI;

internal sealed partial class ActivityPanel
{
    private readonly Dictionary<(string, string), DateTimeOffset> _viewedSessions = new();
    private readonly Dictionary<string, DateTimeOffset> _approvalRepeat = new();

    public void MarkAgentRemindersSeen()
    {
        foreach (var (key, item) in _sessions)
            if (item.State == "已完成") _viewedSessions[key] = item.Time;
    }

    private void NotifyAgentEvent(Func<IslandEvent, bool> publish, AgentActivity item, AgentActivity? previous, bool restoringCompact)
    {
        var kind = item.HookEvent == "UserPromptSubmit" ? AgentNoticeKind.Started : item.State switch
        {
            "等待回答" => AgentNoticeKind.Question,
            "待确认" or "请查看终端" when item.HookEvent == "PermissionRequest" || item.Request.Length > 0 => AgentNoticeKind.Approval,
            "等你回复" => AgentNoticeKind.YourTurn,
            "已完成" => AgentNoticeKind.Done,
            "出错" => AgentNoticeKind.Error,
            _ => (AgentNoticeKind?)null
        };
        if (kind is null || item.State == "请查看终端" && !Options.ApprovalInForeground && IsAgentInForeground(item)) return;
        if (kind == AgentNoticeKind.Started)
        {
            if (previous is not null) ReportReminder(publish, AgentNoticeKind.Ack, item);
            ReportReminder(publish, kind.Value, item, sound: previous is null || !AgentReminders.Rule(AgentNoticeKind.Ack).Sound);
        }
        else if (previous?.State != item.State || item.Request.Length > 0 && previous?.Request != item.Request)
            ReportReminder(publish, kind.Value, item, island: !restoringCompact);
    }

    private void CheckReminderTimers(Func<IslandEvent, bool> publish)
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var key in _viewedSessions.Keys.Where(key => !_sessions.ContainsKey(key)).ToArray())
            _viewedSessions.Remove(key);
        foreach (var (key, item) in _sessions)
        {
            if (!Visible(item) || item.Archived || item.State != "已完成" || now - item.Time < TimeSpan.FromMinutes(5) ||
                now - item.Time > TimeSpan.FromMinutes(6) || _viewedSessions.GetValueOrDefault(key) == item.Time) continue;
            _viewedSessions[key] = item.Time;
            ReportReminder(publish, AgentNoticeKind.Idle, item);
        }
        foreach (var request in _approvalRepeat.Keys.Where(key => !_approvals.ContainsKey(key)).ToArray())
            _approvalRepeat.Remove(request);
        int repeat = AgentReminders.Options.Appearance.RepeatSeconds;
        if (repeat <= 0) return;
        foreach (var item in _approvals.Values)
        {
            if (!CanReply(item) || now - _approvalRepeat.GetValueOrDefault(item.Request, item.Time) < TimeSpan.FromSeconds(repeat))
                continue;
            _approvalRepeat[item.Request] = now;
            AgentReminderAudio.Play(AgentNoticeKind.Approval, foreground: IsAgentInForeground(item));
        }
    }

    private static bool IsAgentInForeground(AgentActivity item) => item.HostPid > 0 &&
        GetWindowThreadProcessId(GetForegroundWindow(), out var foreground) != 0 && foreground == item.HostPid;

    private void ReportReminder(Func<IslandEvent, bool> publish, AgentNoticeKind kind, AgentActivity item,
        bool island = true, bool sound = true)
    {
        if (sound) AgentReminderAudio.Play(kind, foreground: IsAgentInForeground(item));
        if ((!island || !AgentReminders.ShowOnIsland(kind)) && !(kind == AgentNoticeKind.Approval && CanReply(item))) return;
        var open = new IslandAction("打开会话", _ =>
        {
            MarkAgentRemindersSeen();
            OpenSessionAndNotify(item);
            return default;
        });
        string? detail = kind switch
        {
            AgentNoticeKind.Approval or AgentNoticeKind.Question => item.Detail,
            AgentNoticeKind.Done or AgentNoticeKind.YourTurn or AgentNoticeKind.Error => item.Answer,
            _ => null
        };
        publish(AgentReminders.Create(kind, item.Source, item.Title, detail, open));
    }
}
