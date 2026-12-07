using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Island.App.Persistence;
using Island.Core.Events;

namespace Island.App.UI;

internal enum AgentNoticeStyle { Status, Compact, Wings }
internal enum AgentNoticeStack { Preview, Count, Wings }
internal enum AgentStartedNotice { Off, Compact, Card }

internal sealed record AgentReminderRule(bool Island = true, bool Sound = true);
internal sealed record AgentNoticeAppearance(AgentNoticeStyle Style = AgentNoticeStyle.Status,
    bool BelowNotch = false, int MessageLines = 6, int CommandLines = 3, bool Markdown = true,
    bool InlineMetadata = true, bool AlwaysScrollbar = false, bool HoverHold = true, bool OpenSession = true,
    AgentNoticeStack Stack = AgentNoticeStack.Preview, bool AllowOnLeft = false, bool ShowShortcuts = true,
    int DoneSeconds = 5, int ErrorSeconds = 10, int YourTurnSeconds = 15, int RepeatSeconds = 0);
internal sealed record AgentReminderSound(bool Enabled = false, int Volume = 70, string Pack = "",
    bool QuietInForeground = false, bool QuietHours = false, string QuietStart = "22:00", string QuietEnd = "08:00");
internal sealed record AgentReminderOptions(Dictionary<AgentNoticeKind, AgentReminderRule> Rules,
    AgentNoticeAppearance Appearance, AgentReminderSound Audio,
    AgentStartedNotice Started = AgentStartedNotice.Compact, int QuotaPercent = 80);

internal static class AgentReminders
{
    public static AgentReminderOptions Options { get; private set; } = Load();
    public static event Action? Changed;

    private static AgentReminderOptions Load()
    {
        try
        {
            if (LocalDataStore.ReadProtected<AgentReminderOptions>("agent-reminders.bin") is { Rules: not null,
                Appearance: not null, Audio: not null } saved) return saved;
            var old = LocalDataStore.ReadProtected<ActivityOptions>("activity.bin") ?? new();
            return new(new()
            {
                [AgentNoticeKind.Done] = new(Island: old.Completed),
                [AgentNoticeKind.Error] = new(Island: old.Attention),
                [AgentNoticeKind.Approval] = new(Island: old.Approval || old.Attention),
                [AgentNoticeKind.Question] = new(Island: old.Attention),
                [AgentNoticeKind.YourTurn] = new(Island: old.Attention)
            }, new(DoneSeconds: old.Seconds), new(Enabled: old.Sound),
                QuotaPercent: IslandPreferences.Load().QuotaWarnings ? 80 : 0);
        }
        catch (Exception) { return new(new(), new(), new()); }
    }

    public static void Save(AgentReminderOptions options)
    {
        LocalDataStore.WriteProtected("agent-reminders.bin", options);
        Options = options;
        Changed?.Invoke();
    }

    public static AgentReminderRule Rule(AgentNoticeKind kind) =>
        Options.Rules.GetValueOrDefault(kind) ?? new();


    public static bool ShowOnIsland(AgentNoticeKind kind) => kind switch
    {
        AgentNoticeKind.Started => Options.Started == AgentStartedNotice.Card,
        AgentNoticeKind.Ack or AgentNoticeKind.Compact or AgentNoticeKind.Idle => false,
        AgentNoticeKind.QuotaReset => Options.QuotaPercent > 0 && Rule(AgentNoticeKind.QuotaLow).Island,
        AgentNoticeKind.QuotaLow => Options.QuotaPercent > 0 && Rule(kind).Island,
        _ => Rule(kind).Island
    };

    public static string Title(AgentNoticeKind kind) => kind switch
    {
        AgentNoticeKind.Approval => "等你确认",
        AgentNoticeKind.Question => "提问",
        AgentNoticeKind.YourTurn => "等你回复",
        AgentNoticeKind.Done => "完成",
        AgentNoticeKind.Error => "出错",
        AgentNoticeKind.Started => "开始新一轮",
        AgentNoticeKind.Ack => "发出消息",
        AgentNoticeKind.Compact => "上下文快满",
        AgentNoticeKind.Idle => "闲置等你",
        AgentNoticeKind.QuotaLow => "额度快用完",
        AgentNoticeKind.QuotaReset => "额度已刷新",
        _ => "多个会话"
    };

    public static IslandEvent Create(AgentNoticeKind kind, string source, string subtitle, string? detail = null,
        IslandAction? open = null, bool preview = false)
    {
        var appearance = Options.Appearance;
        int seconds = kind switch
        {
            AgentNoticeKind.Done => appearance.DoneSeconds,
            AgentNoticeKind.Error => appearance.ErrorSeconds,
            AgentNoticeKind.Question or AgentNoticeKind.YourTurn => appearance.YourTurnSeconds,
            _ => 5
        };
        return new(source, IslandEventType.Notification, Title(kind), subtitle,
            timeout: TimeSpan.FromSeconds(preview ? 5 : seconds > 0 ? Math.Clamp(seconds, 1, 300) : 5),
            agentNotice: new(kind, detail, !preview && seconds == 0, open, preview));
    }

    public static void PublishBatch(IEnumerable<IslandEvent> batch, Func<IslandEvent, bool> publish)
    {
        var items = batch.ToArray();
        foreach (var item in items.Where(item => item.AgentNotice?.Kind == AgentNoticeKind.Approval)) publish(item);
        var other = items.Where(item => item.AgentNotice?.Kind != AgentNoticeKind.Approval)
            .GroupBy(item => (item.Source, item.Subtitle)).Select(group => group.Last()).ToArray();
        if (other.Length == 1) publish(other[0]);
        else if (other.Length > 1)
            publish(Create(AgentNoticeKind.Multiple, "AI Agent", $"{other.Length} 个会话有更新",
                string.Join("\n", other.Take(8).Select(item => $"{item.Source} · {item.Title} · {item.Subtitle}"))));
    }

    public static bool InQuietHours(AgentReminderSound audio, DateTimeOffset now)
    {
        if (!audio.QuietHours ||
            !TimeOnly.TryParseExact(audio.QuietStart, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var from) ||
            !TimeOnly.TryParseExact(audio.QuietEnd, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var to) ||
            from == to) return false;
        var time = TimeOnly.FromDateTime(now.LocalDateTime);
        return from < to ? time >= from && time < to : time >= from || time < to;
    }
}
