using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using Ellipse = System.Windows.Shapes.Ellipse;
using Island.App.Persistence;
using Island.App.Providers;
using Island.Core.Events;

namespace Island.App.UI;

internal enum MessageReminder { Panel, Compact, Banner }

internal sealed record ActivityOptions(bool Enabled = true, bool Codex = true, bool Claude = true,
    bool Compact = true, bool Completed = true, bool Attention = true, bool Sound = false,
    bool Approval = false, bool Todo = true, bool Messages = true, int Seconds = 5,
    bool CarryTodo = true, bool Pomodoro = false, int PomodoroMinutes = 25,
    bool Qq = true, bool WeChat = true, bool WeChatPreview = false, bool Mail = true, bool WeCom = true,
    bool Qwen = true, bool ApprovalInForeground = true, bool ReplyMarkers = false,
    string[]? ExtraChats = null, MessageReminder Reminder = MessageReminder.Panel, bool CopyVerificationCode = true,
    bool ClearOpenedMessage = true, Dictionary<string, bool>? MessageDetails = null, bool WorkBuddy = true,
    string[]? ApprovalAgents = null, string[]? HiddenAgents = null);

internal sealed record AgentActivity(string Id, string Source, string Title, string State, string Detail,
    string Request, DateTimeOffset Time, string? Model = null, string? Tool = null, string? Prompt = null,
    bool Archived = false, string? Workspace = null, string? WindowKey = null, string? HostPath = null,
    int HostPid = 0, string? Answer = null, string? Effort = null, string? Permission = null,
    string? TranscriptPath = null, string? ReplyMarker = null, bool WorkBuddyGlobal = false,
    int ApprovalVersion = 0, bool ApprovalDetailOmitted = false, string? HookEvent = null);

internal sealed partial class ActivityPanel
{
    private static readonly string Folder = Path.Combine(IslandStorage.DefaultPath, "agent");
    private readonly Dictionary<(string, string), AgentActivity> _sessions = new();
    private static readonly TimeSpan SessionRetention = TimeSpan.FromHours(2);
    private (string Source, string Id)? _failedSession;
    private readonly Dictionary<string, ImageSource> _hostIcons = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Guid, string> _codexTitles = new();
    private static readonly string CodexHome = Environment.GetEnvironmentVariable("CODEX_HOME") ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
    private DateTime _codexIndexWriteTime;
    private static (string, string) SessionKey(AgentActivity item) => (item.Source,
        string.IsNullOrWhiteSpace(item.WindowKey) ? item.Id : item.WindowKey);
    private sealed record MessageEntry(IslandEvent Event, DateTimeOffset ReceivedAt, long ReceivedTick, bool Unread);
    private readonly List<MessageEntry> _history = new();
    private static readonly string[] MessageChannels = ["微信", "QQ", "邮箱", .. ChatSources.All.Select(source => source.Name)
        .Where(name => name is not ("微信" or "QQ"))];
    private string _messageChannel = "全部";
    public Action? OpenMessageSettings { get; set; }
    public IslandEvent? Latest => Options.Messages ? _history.FirstOrDefault(x => x.Unread)?.Event : null;
    private static bool CanPreview(MessageEntry entry) =>
        entry.Unread && !WorkMode.Active && entry.ReceivedTick > QuietBoundary;
    public int PreviewMessageCount => Options.Messages ? _history.Count(CanPreview) : 0;
    public int UnreadCount => Options.Messages ? _history.Count(x => x.Unread) : 0;
    internal static long QuietBoundary;
    public IslandEvent? CompactMessage => Options.Messages && !WorkMode.Active &&
        _history.FirstOrDefault(x => x.Unread) is { } latest &&
        latest.ReceivedTick > QuietBoundary && System.Diagnostics.Stopwatch.GetElapsedTime(latest.ReceivedTick) < TimeSpan.FromSeconds(Options.Seconds)
            ? latest.Event : null;
    public event Action? UnreadChanged;
    public event Action? MessageDetailsChanged;
    public void OpenLatestChannel()
    {
        _messageChannel = "全部";

        RenderMessages();
    }

    public void OpenAllMessages()
    {

        _messageChannel = "全部";
        RenderMessages();
    }
    private DateTimeOffset _lastHeartbeat;
    private DateTimeOffset _lastModelRefresh;
    private DateTimeOffset _lastWorkBuddyPoll;
    private Task<(bool Running, AgentActivity[] Sessions)>? _workBuddyPoll;
    private bool _workBuddyRunning;
    private bool _showArchived;
    public static ActivityOptions Options { get; private set; } = Load();
    public static event Action? SettingsChanged;
    public StackPanel Sessions { get; } = new();
    public StackPanel QuotaSummary { get; } = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 5) };
    public void SetQuotaSummary(QuotaSnapshot snapshot, IslandPreferences preferences)
    {
        QuotaSummary.Children.Clear();
        var accounts = snapshot.Accounts.Where(x => x.Service is "Codex" or "Claude" or "Claude Code")
            .OrderByDescending(x => x.Pinned).Take(3);
        var workBuddy = snapshot.Accounts.FirstOrDefault(x => x.Service == "WorkBuddy" && x.Summary != "未知");
        foreach (var account in workBuddy is null ? accounts : accounts.Append(workBuddy))
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 12, 0) };
            row.Children.Add(QuotaBrand.Icon(account.Service, 21));
            if (account.Service == "WorkBuddy")
            {
                var label = ExpandedTabs.Label(account.Summary, 12);
                label.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(label);
                row.ToolTip = string.Join(Environment.NewLine, account.Details);
            }
            else row.Children.Add(QuotaDisplay.Badge(account, preferences));
            if (account.Metrics is { Count: > 0 } metrics)
            {
                bool first = true;
                foreach (var metric in metrics.Where(x => x.Used.HasValue).Take(2))
                {
                    var percent = QuotaDisplay.Value(metric.Used, preferences.ShowRemaining);
                    var label = ExpandedTabs.Label($"{percent:0.#}%", 12,
                        first ? IslandTheme.Account(account.Color) : IslandTheme.Muted);
                    first = false;
                    label.ToolTip = $"{metric.Label} · {QuotaDisplay.Describe(percent, preferences.ShowRemaining)}";
                    if (account.Service == "Codex")
                        label.ToolTip += $" · {QuotaDisplay.ResetDate(metric.Reset, preferences.Use24HourClock)}";
                    label.Margin = new Thickness(3, 0, 2, 0);
                    label.VerticalAlignment = VerticalAlignment.Center;
                    row.Children.Add(label);
                }
            }
            QuotaSummary.Children.Add(row);
        }
    }
    public Grid Messages { get; } = new();
    public AgentActivity[] Running => _sessions.Values.Where(x => Visible(x) && IsRunningAgent(x))
        .OrderByDescending(x => x.Time).ToArray();
    public AgentActivity[] CompactRunning => _sessions.Values.Where(Visible)
        .GroupBy(item => (item.Source, item.Id))
        .Select(group => group.OrderByDescending(item => item.Time).ThenBy(IsActiveInCompact).First())
        .Where(IsActiveInCompact)
        .OrderByDescending(item => item.Time).ToArray();

    private bool IsRunningAgent(AgentActivity item) =>
        !item.Archived && (item.State == "待确认" || item.State == "运行中" &&
            (item.Source != "Codex" || item.ReplyMarker == "…" || _verifiedCodexSessions.Contains(item.Id)));

    private bool IsActiveInCompact(AgentActivity item) =>
        IsRunningAgent(item) && (item.State == "待确认" || item.ReplyMarker != "…" &&
            (item.HookEvent != "UserPromptSubmit" || AgentReminders.Options.Started != AgentStartedNotice.Off));

    public ActivityPanel()
    {
        _ = UpgradeInstalledHookAsync();
        try
        {
            var saved = LocalDataStore.ReadProtected<AgentActivity[]>("agent-sessions.bin") ?? [];
            foreach (var entry in saved)
                _sessions[SessionKey(entry)] = entry with { Title = SessionTitle(entry), Prompt = null, Answer = null };
            if (!RemoveExpiredSessions() && saved.Any(entry => entry.Prompt is not null || entry.Answer is not null))
                SaveSessions();
        }
        catch (Exception) { }
        RefreshCodexTitles();
        Render();
        RenderMessages();
        SettingsChanged += () =>
        {
            PruneApprovals();
            bool detailsChanged = false;
            for (int index = 0; index < _history.Count; index++)
            {
                var entry = _history[index];
                var filtered = FilterMessageDetails(entry.Event);
                if (!ReferenceEquals(filtered, entry.Event))
                {
                    _history[index] = entry with { Event = filtered };
                    detailsChanged = true;
                }
            }
            Render();
            RenderMessages();
            if (detailsChanged) MessageDetailsChanged?.Invoke();
        };
        bool approvalAlerts = AgentReminders.Rule(AgentNoticeKind.Approval).Island;
        AgentReminders.Changed += () =>
        {
            bool changed = AgentReminders.Rule(AgentNoticeKind.Approval).Island;
            if (changed != approvalAlerts)
            {
                approvalAlerts = changed;
                try { LocalDataStore.WriteAtomic(Path.Combine(Folder, "approval"), ApprovalSources(Options)); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                { Trace.TraceWarning("Could not refresh Agent approval routing."); }
                PruneApprovals();
            }
            Render();
        };
    }

    private static ActivityOptions Load()
    {
        try { return LocalDataStore.ReadProtected<ActivityOptions>("activity.bin") ?? new(); }
        catch (Exception) { return new(); }
    }

    private static bool SourceEnabled(string source) => source switch
    {
        "Codex" => Options.Codex, "Claude" => Options.Claude, "Qwen" => Options.Qwen,
        "WorkBuddy" => Options.WorkBuddy,
        _ => AgentInventory.Tools.Any(t => t.Id == source && t.HookFile != null) && Options.HiddenAgents?.Contains(source) != true
    };
    private static bool Visible(AgentActivity x) => Options.Enabled && SourceEnabled(x.Source);

    private void SaveSessions()
    {
        var history = _sessions.Values.Where(entry => entry.Source != "WorkBuddy").Select(entry => entry with { Detail = "", Request = "", Prompt = null, Answer = null,
            State = entry.State == "待确认" ? "请查看终端" : entry.State }).ToArray();
        LocalDataStore.WriteProtected("agent-sessions.bin", history);
    }

    private bool RemoveExpiredSessions()
    {
        var cutoff = DateTimeOffset.UtcNow - SessionRetention;
        var expired = _sessions.Where(pair => pair.Value.Time < cutoff &&
            !(pair.Value.Source == "Codex" && NeedsCodexTurnEnd(pair.Value) &&
              _codexActivity.GetValueOrDefault(pair.Value.Id) >= cutoff)).Select(pair => pair.Key).ToArray();
        if (expired.Length == 0) return false;
        foreach (var key in expired) _sessions.Remove(key);
        try { SaveSessions(); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (System.Security.Cryptography.CryptographicException) { }
        return true;
    }

    private bool RefreshCodexTitles()
    {
        string path = Path.Combine(CodexHome, "session_index.jsonl");
        try
        {
            DateTime changed = File.GetLastWriteTimeUtc(path);
            if (changed == _codexIndexWriteTime) return false;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, System.Text.Encoding.UTF8);
            _codexTitles.Clear();
            while (reader.ReadLine() is { } line)
            {
                try
                {
                    using var record = JsonDocument.Parse(line);
                    var root = record.RootElement;
                    if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("id", out var id) ||
                        id.ValueKind != JsonValueKind.String || !Guid.TryParse(id.GetString(), out var thread) ||
                        !root.TryGetProperty("thread_name", out var name) || name.ValueKind != JsonValueKind.String ||
                        string.IsNullOrWhiteSpace(name.GetString())) continue;
                    _codexTitles[thread] = name.GetString()!.Trim();
                }
                catch (JsonException) { }
            }
            _codexIndexWriteTime = changed;
            bool updated = false;
            foreach (var key in _sessions.Keys.ToArray())
            {
                var item = _sessions[key];
                var title = SessionTitle(item);
                if (title == item.Title) continue;
                _sessions[key] = item with { Title = title };
                updated = true;
            }
            return updated;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private string SessionTitle(AgentActivity item)
    {
        if (item.Source == "Codex" && Guid.TryParse(item.Id, out var thread) && _codexTitles.TryGetValue(thread, out var title))
            return title;
        if (item.Title.Contains("# Files mentioned by the user:", StringComparison.OrdinalIgnoreCase))
            return string.IsNullOrWhiteSpace(item.Workspace) ? item.Source : Path.GetFileName(item.Workspace.TrimEnd('\\', '/'));
        return item.Title;
    }

    public void Poll(Func<IslandEvent, bool> publish, bool restoring = false, bool showingCompactAgent = false,
        bool canShowApprovals = true)
    {
        var reminders = new List<IslandEvent>();
        bool QueueReminder(IslandEvent reminder) { reminders.Add(reminder); return true; }
        try
        {
            bool expired = RemoveExpiredSessions();
            expired |= PruneApprovals();
            bool workBuddyChanged = RefreshWorkBuddy(QueueReminder);
            if (RefreshCodexTitles() || expired || workBuddyChanged) Render();
            Directory.CreateDirectory(Folder);
            if ((!canShowApprovals || Options is not { Enabled: true, Approval: true }) && _lastHeartbeat != default)
            {
                File.Delete(Path.Combine(Folder, "heartbeat"));
                _lastHeartbeat = default;
            }
            if (canShowApprovals && Options is { Enabled: true, Approval: true } &&
                DateTimeOffset.UtcNow - _lastHeartbeat >= TimeSpan.FromSeconds(2))
            {
                LocalDataStore.WriteAtomic(Path.Combine(Folder, "heartbeat"), []);
                _lastHeartbeat = DateTimeOffset.UtcNow;
            }
            foreach (string path in Directory.EnumerateFiles(Folder, "*.event").OrderBy(File.GetLastWriteTimeUtc).Take(restoring ? 1000 : 100))
            {
                AgentActivity? activity;
                try { activity = JsonSerializer.Deserialize<AgentActivity>(File.ReadAllText(path)); }
                catch (JsonException) { activity = null; }
                File.Delete(path);
                if (activity is null || string.IsNullOrEmpty(activity.Id) ||
                    activity.Title is null || !Visible(activity) || DateTimeOffset.UtcNow - activity.Time > SessionRetention) continue;
                var age = DateTimeOffset.UtcNow - activity.Time;
                bool announce = !restoring && age >= TimeSpan.Zero && age <= TimeSpan.FromMinutes(3);
                if (activity.Source == "Codex" && activity.TranscriptPath is { Length: > 0 } transcript &&
                    CodexTurnLog.ThreadId(transcript) is { } thread)
                    activity = activity with { Id = thread };
                if (activity.HookEvent == "PreCompact")
                {
                    if (announce) ReportReminder(QueueReminder, AgentNoticeKind.Compact, activity);
                    continue;
                }
                bool turnCompleted = activity.State == "已完成";
                if (turnCompleted) activity = ApplyReplyMarker(activity);
                var key = SessionKey(activity);
                var existingKey = key;
                bool isOlder = false;
                if (!_sessions.ContainsKey(key))
                {
                    var existing = _sessions.FirstOrDefault(pair => pair.Value.Source == activity.Source && pair.Value.Id == activity.Id);
                    if (existing.Value is not null) existingKey = existing.Key;
                }
                if (_sessions.TryGetValue(existingKey, out var previous))
                {
                    isOlder = previous.Time > activity.Time;
                    if (isOlder && activity.State != "待确认") continue;
                    if (previous.Id == activity.Id && previous.Title != previous.Source || activity.Title.Length == 0)
                        activity = activity with { Title = previous.Title };
                    activity = activity with { Model = Prefer(activity.Model, previous.Model), Prompt = Prefer(activity.Prompt, previous.Prompt),
                        Workspace = Prefer(activity.Workspace, previous.Workspace),
                        HostPath = Prefer(activity.HostPath, previous.HostPath),
                        TranscriptPath = activity.Id == previous.Id ? Prefer(activity.TranscriptPath, previous.TranscriptPath) : activity.TranscriptPath,
                        Effort = Prefer(activity.Effort, previous.Effort), Permission = Prefer(activity.Permission, previous.Permission),
                        HostPid = activity.HostPid != 0 ? activity.HostPid : previous.HostPid,
                        Answer = !string.IsNullOrWhiteSpace(activity.Answer) || activity.State == "运行中" ? activity.Answer : previous.Answer,
                        Archived = previous.Archived && activity.State is not ("运行中" or "待确认") };
                    if (existingKey != key)
                    {
                        if (string.IsNullOrWhiteSpace(activity.WindowKey))
                        {
                            key = existingKey;
                            activity = activity with { WindowKey = previous.WindowKey };
                        }
                        else if (!isOlder) _sessions.Remove(existingKey);
                    }
                }
                if (activity.Title.Length == 0) activity = activity with { Title = activity.Source };
                activity = activity with { Title = SessionTitle(activity) };
                if (activity.State == "待确认")
                {
                    if (!canShowApprovals) Reply(activity, "terminal");
                    if (canShowApprovals && CanReply(activity) && !RelinquishToForeground(activity))
                        _approvals.TryAdd(activity.Request, activity);
                    else activity = activity with { State = "请查看终端", Request = "", Detail = "" };
                }
                if (!isOlder) _sessions[key] = activity;
                if (_sessions.Count > 50) _sessions.Remove(_sessions.MinBy(x => x.Value.Time).Key);
                try { SaveSessions(); }
                catch (System.Security.Cryptography.CryptographicException) { }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                bool restoringCompact = turnCompleted && showingCompactAgent && previous is not null && IsActiveInCompact(previous);
                if (announce) NotifyAgentEvent(QueueReminder, activity, previous, restoringCompact);
                Render();
            }
            RefreshCodexTurnEnds(QueueReminder, restoring, showingCompactAgent);
            RefreshCodexQuestions(QueueReminder);
            CheckReminderTimers(QueueReminder);
            RefreshClaudeModels();
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        AgentReminders.PublishBatch(reminders, publish);
    }

    private bool _loadedWorkBuddySessions;

    private bool RefreshWorkBuddy(Func<IslandEvent, bool> publish)
    {
        var now = DateTimeOffset.UtcNow;
        if (_workBuddyPoll is { IsCompleted: false }) return false;
        bool changed = false;
        if (_workBuddyPoll is { } finished)
        {
            _workBuddyPoll = null;
            if (finished.IsFaulted)
                Trace.TraceWarning("WorkBuddy session detection failed ({0}).", finished.Exception?.GetBaseException().GetType().Name);
            if (finished.IsCompletedSuccessfully)
            {
                var (running, sessions) = finished.Result;
                changed = _workBuddyRunning != running;
                _workBuddyRunning = running;
                var seen = sessions.Select(SessionKey).ToHashSet();
                foreach (var session in sessions)
                {
                    var key = SessionKey(session);
                    var next = _sessions.TryGetValue(key, out var previous) && session.State != "运行中"
                        ? session with { Archived = previous.Archived } : session;
                    if (previous == next) continue;
                    _sessions[key] = next;
                    if (_loadedWorkBuddySessions && DateTimeOffset.UtcNow - next.Time < TimeSpan.FromMinutes(3))
                        NotifyAgentEvent(publish, next, previous, restoringCompact: false);
                    changed = true;
                }
                foreach (var key in _sessions.Keys.Where(key => key.Item1 == "WorkBuddy" && !seen.Contains(key)).ToArray())
                    changed |= _sessions.Remove(key);
                _loadedWorkBuddySessions = true;
            }
        }
        if (Options.Enabled && Options.WorkBuddy && now - _lastWorkBuddyPoll >= TimeSpan.FromSeconds(2))
        {
            _lastWorkBuddyPoll = now;
            _workBuddyPoll = Task.Run(() => WorkBuddySessions.Read(now - SessionRetention));
        }
        return changed;
    }

    private void RefreshClaudeModels()
    {
        var now = DateTimeOffset.UtcNow;
        if (now - _lastModelRefresh < TimeSpan.FromSeconds(2)) return;
        _lastModelRefresh = now;
        bool changed = false;
        foreach (var key in _sessions.Where(pair => pair.Value.Source == "Claude" &&
            pair.Value.State is "运行中" or "待确认" or "已完成").Select(pair => pair.Key).ToArray())
        {
            var item = _sessions[key];
            if (string.IsNullOrWhiteSpace(item.TranscriptPath) || now - item.Time > TimeSpan.FromMinutes(10)) continue;
            var after = string.IsNullOrWhiteSpace(item.Model) ? (DateTimeOffset?)null : item.Time;
            if (ReadClaudeModel(item.TranscriptPath, after) is not { } model || model == item.Model) continue;
            _sessions[key] = item with { Model = model };
            changed = true;
        }
        if (!changed) return;
        try { SaveSessions(); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (System.Security.Cryptography.CryptographicException) { }
        Render();
    }

    private static string? ReadClaudeModel(string path, DateTimeOffset? after)
    {
        try
        {
            if (!Path.IsPathFullyQualified(path) || !Path.GetExtension(path).Equals(".jsonl", StringComparison.OrdinalIgnoreCase))
                return null;
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            const int maxBytes = 256 * 1024;
            file.Position = Math.Max(0, file.Length - maxBytes);
            using var reader = new StreamReader(file, System.Text.Encoding.UTF8);
            var lines = reader.ReadToEnd().Split('\n');
            for (int i = lines.Length - 1; i >= 0; i--)
            {
                if (!lines[i].Contains("\"model\"", StringComparison.Ordinal)) continue;
                try
                {
                    using var json = JsonDocument.Parse(lines[i]);
                    var row = json.RootElement;
                    if (row.ValueKind != JsonValueKind.Object ||
                        !row.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String || type.GetString() != "assistant" ||
                        !row.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object ||
                        !message.TryGetProperty("model", out var model) || model.ValueKind != JsonValueKind.String) continue;
                    if (after is { } cutoff &&
                        (!row.TryGetProperty("timestamp", out var stamp) || stamp.ValueKind != JsonValueKind.String ||
                         !stamp.TryGetDateTimeOffset(out var time) || time < cutoff)) continue;
                    if (model.GetString() is { Length: > 0 } name && !name.StartsWith('<')) return name;
                }
                catch (JsonException) { }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return null;
    }

    public bool Record(IslandEvent message)
    {
        if (!Options.Messages || !ChannelEnabled(message.Source)) return false;
        _history.Insert(0, new MessageEntry(FilterMessageDetails(message), DateTimeOffset.Now, System.Diagnostics.Stopwatch.GetTimestamp(), true));
        if (_history.Count > 100) _history.RemoveAt(100);
        RenderMessages();
        UnreadChanged?.Invoke();
        return true;
    }

    internal static bool ChannelEnabled(string channel) => channel switch
    {
        "微信" => Options.WeChat, "QQ" => Options.Qq, "邮箱" => Options.Mail, "企业微信" => Options.WeCom,
        _ => Options.ExtraChats?.Contains(channel) == true
    };

    public static bool IsMessageChannel(string source) => MessageChannels.Contains(source);

    internal static bool ShowsMessageDetails(string source) =>
        Options.MessageDetails?.TryGetValue(source, out bool enabled) == true ? enabled :
        source == "微信" ? Options.WeChatPreview : source is "QQ" or "邮箱" or "企业微信";

    private static IslandEvent FilterMessageDetails(IslandEvent item) =>
        ShowsMessageDetails(item.Source) || item is { Title: "有新提醒", Subtitle: null } ? item :
        new IslandEvent(item.Source, item.Type, "有新提醒", iconKey: item.IconKey, timeout: item.Timeout);

    private static ActivityOptions SetChannel(string source, bool enabled) => source switch
    {
        "微信" => Options with { WeChat = enabled }, "QQ" => Options with { Qq = enabled },
        "企业微信" => Options with { WeCom = enabled }, "邮箱" => Options with { Mail = enabled },
        _ => Options with { ExtraChats = (Options.ExtraChats ?? []).Where(name => name != source)
            .Concat(enabled ? [source] : Array.Empty<string>()).ToArray() }
    };

    public FrameworkElement NewMessagesView(Action openAll, Action dismissed, bool single = false, IslandEvent? demo = null)
    {
        if (single)
        {
            if (demo is not null) return CreateMessageCard(new MessageEntry(demo, DateTimeOffset.Now, 0, true), dismissed, demo: true);
            if (_history.FirstOrDefault(CanPreview) is { } newest) return CreateMessageCard(newest, dismissed);
        }
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
        var all = ExpandedTabs.MakeFlatButton("全部消息  ›");
        all.Click += (_, _) => openAll();
        DockPanel.SetDock(all, Dock.Right);
        header.Children.Add(all);
        var read = ExpandedTabs.MakeFlatButton("✓✓");
        read.ToolTip = "全部已读并清空";
        System.Windows.Automation.AutomationProperties.SetName(read, "全部已读并清空");
        read.IsEnabled = PreviewMessageCount > 0;
        read.Click += (_, _) =>
        {
            if (demo is null)
            {
                _history.Clear();
                RenderMessages();
                UnreadChanged?.Invoke();
            }
            dismissed();
        };
        DockPanel.SetDock(read, Dock.Right);
        header.Children.Add(read);
        var title = ExpandedTabs.Label("新消息", 13, IslandTheme.Muted);
        title.FontWeight = FontWeights.SemiBold;
        title.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(title);
        var latest = new StackPanel();
        if (demo is not null)
            latest.Children.Add(CreateMessageCard(new MessageEntry(demo, DateTimeOffset.Now, 0, true), dismissed, demo: true));
        else
            foreach (var entry in _history.Where(CanPreview).Take(8))
                latest.Children.Add(CreateMessageCard(entry, dismissed));
        if (latest.Children.Count == 0)
        {
            var empty = ExpandedTabs.Label("暂无新消息", 13, IslandTheme.Muted);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Margin = new Thickness(0, 24, 0, 0);
            latest.Children.Add(empty);
        }
        DockPanel.SetDock(header, Dock.Top);
        return new DockPanel { Children = { header, new ScrollViewer { Content = latest, MaxHeight = 155,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto } } };
    }

    private Button CreateMessageCard(MessageEntry entry, Action? dismissed = null, bool demo = false)
    {
        var item = entry.Event;
        var titleRow = new DockPanel();
        var time = ExpandedTabs.Label(entry.ReceivedAt.ToString("HH:mm"), 11, IslandTheme.Muted);
        DockPanel.SetDock(time, Dock.Right);
        titleRow.Children.Add(time);
        var icon = SourceIcon(item.IconKey ?? item.Source);
        icon.Width = icon.Height = 24;
        icon.VerticalAlignment = VerticalAlignment.Top;
        icon.Margin = new Thickness(0, 0, 10, 0);
        var hasSummary = !string.IsNullOrWhiteSpace(item.Subtitle);
        var title = ExpandedTabs.Label(hasSummary ? item.Title : item.Source, 14);
        title.FontWeight = FontWeights.SemiBold;
        titleRow.Children.Add(title);
        var description = ExpandedTabs.Label(hasSummary ? item.Subtitle! : item.Title,
            12, IslandTheme.Muted);
        description.TextWrapping = TextWrapping.Wrap;
        description.MaxHeight = 56;
        description.Margin = new Thickness(0, 4, 0, 0);
        var card = ExpandedTabs.MakeButton("");
        DockPanel.SetDock(icon, Dock.Left);
        card.Content = new DockPanel { Children = { icon, new StackPanel { Children = { titleRow, description } } } };
        card.Padding = new Thickness(12, 10, 12, 10);
        card.Margin = new Thickness(0, 0, 0, 6);
        card.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        card.Cursor = System.Windows.Input.Cursors.Hand;
        card.Focusable = true;
        System.Windows.Automation.AutomationProperties.SetName(card, $"{item.Source} · {item.Title}");
        card.Click += async (_, _) =>
        {
            var open = demo ? System.Threading.Tasks.Task.CompletedTask : OpenMessageAsync(entry);
            dismissed?.Invoke();
            await open;
        };
        if (VerificationCode(item) is { } code)
        {
            var copy = VerificationCopyButton(code);
            DockPanel.SetDock(copy, Dock.Right);
            titleRow.Children.Insert(1, copy);
        }
        return card;
    }

    private static Button VerificationCopyButton(string code)
    {
        var copy = new Button { Content = $"复制 {code}", Foreground = Brushes.WhiteSmoke,
            FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0), Cursor = System.Windows.Input.Cursors.Hand };
        var face = new FrameworkElementFactory(typeof(Border), "CopyFace");
        face.SetValue(Border.BackgroundProperty, SettingsRows.Brush("#2C2D30"));
        face.SetValue(Border.CornerRadiusProperty, new CornerRadius(13));
        face.SetValue(Border.PaddingProperty, new Thickness(10, 5, 10, 5));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        face.AppendChild(presenter);
        var template = new ControlTemplate(typeof(Button)) { VisualTree = face };
        foreach (var property in new[] { UIElement.IsMouseOverProperty, UIElement.IsKeyboardFocusedProperty })
        {
            var trigger = new Trigger { Property = property, Value = true };
            trigger.Setters.Add(new Setter(Border.BackgroundProperty, SettingsRows.Brush("#414348"), "CopyFace"));
            template.Triggers.Add(trigger);
        }
        copy.Template = template;
        System.Windows.Automation.AutomationProperties.SetName(copy, "复制验证码");
        copy.Click += (_, e) =>
        {
            e.Handled = true;
            try { Clipboard.SetText(code); copy.Content = "已复制"; }
            catch (ExternalException) { copy.Content = "复制失败"; }
        };
        return copy;
    }

    private static string? VerificationCode(IslandEvent item)
    {
        if (!Options.CopyVerificationCode) return null;
        return ExtractVerificationCode(item.Title + " " + item.Subtitle);
    }

    internal static string? ExtractVerificationCode(string text)
    {
        const string label = @"(?:验证码|校验码|verification\s+code|security\s+code|one[- ]time (?:code|password|passcode)|\bOTP\b)";
        var match = System.Text.RegularExpressions.Regex.Match(text,
            $@"(?:{label}[^0-9]{{0,24}}(?<!\d)(\d{{4,8}})(?!\d)|(?<!\d)(\d{{4,8}})(?!\d)\s+(?:is your\s+)?{label})",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return !match.Success ? null : match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
    }

    private async System.Threading.Tasks.Task OpenMessageAsync(MessageEntry entry)
    {
        if (!_history.Contains(entry)) return;
        if (Options.ClearOpenedMessage) _history.Remove(entry);
        else if (entry.Unread) _history[_history.IndexOf(entry)] = entry with { Unread = false };
        RenderMessages();
        UnreadChanged?.Invoke();
        var item = entry.Event;
        if (item.Source is "微信" or "企业微信" && await ChatClientWindow.OpenAsync(item.Source)) return;
        if (ChatSources.ByName(item.Source) is not null && item.Source is not ("微信" or "企业微信") &&
            OpenMessageSource(item.Source)) return;
        var title = ExpandedTabs.Label(item.Title, 16);
        title.FontWeight = FontWeights.SemiBold;
        title.TextWrapping = TextWrapping.Wrap;
        var stamp = ExpandedTabs.Label($"{item.Source} · {entry.ReceivedAt:yyyy-MM-dd HH:mm}", 11, IslandTheme.Muted);
        stamp.Margin = new Thickness(0, 0, 0, 8);
        var body = ExpandedTabs.Label(item.Subtitle ?? "", 13);
        body.TextWrapping = TextWrapping.Wrap;
        var text = new StackPanel { Children = { stamp, title, body } };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0) };
        var close = ExpandedTabs.MakeButton("关闭");
        close.IsCancel = true;
        var open = ExpandedTabs.MakeButton("打开来源应用");
        var panel = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(actions, Dock.Bottom);
        panel.Children.Add(actions);
        panel.Children.Add(new ScrollViewer { Content = text, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var dialog = new Window { Title = $"{item.Source}消息", Width = 430, MaxHeight = 520,
            SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterScreen, Content = panel };
        if (Application.Current.MainWindow is { } island)
        {
            foreach (var key in new[] { IslandTheme.Surface, IslandTheme.Ink, IslandTheme.Muted, IslandTheme.Tile, IslandTheme.Edge, "IslandButton" })
                if (island.TryFindResource(key) is { } resource) dialog.Resources[key] = resource;
        }
        dialog.SetResourceReference(Window.BackgroundProperty, IslandTheme.Surface);
        close.Click += (_, _) => dialog.Close();
        open.Click += async (_, _) =>
        {
            open.IsEnabled = false;
            bool opened = item.Source is "微信" or "企业微信"
                ? await ChatClientWindow.OpenAsync(item.Source) : OpenMessageSource(item.Source);
            if (opened && dialog.IsVisible) dialog.Close();
            else { open.Content = "无法打开来源应用"; open.IsEnabled = false; }
        };
        if (VerificationCode(item) is { } code) actions.Children.Add(VerificationCopyButton(code));
        actions.Children.Add(open);
        actions.Children.Add(close);
        dialog.ShowDialog();
    }

    private static bool OpenMessageSource(string source)
    {
        string[] names = source == "邮箱" ? ["olk", "OUTLOOK"] : ChatSources.ByName(source)?.Processes ?? [];
        foreach (string name in names)
        {
            foreach (var process in Process.GetProcessesByName(name))
            {
                using var app = process;
                try
                {
                    IntPtr window = app.MainWindowHandle;
                    if (window == IntPtr.Zero) continue;
                    ShowWindowAsync(window, IsIconic(window) ? 9 : 5);
                    if (SetForegroundWindow(window)) return true;
                }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }
        }
        return false;
    }

    private void Render()
    {
        Sessions.Children.Clear();
        var rows = new StackPanel();
        RenderApprovals(rows);
        var visible = _sessions.Values.Where(Visible).ToArray();
        if (visible.Any(x => x.Archived))
        {
            var archive = ExpandedTabs.MakeFlatButton(_showArchived ? "返回会话" : "已归档");
            archive.HorizontalAlignment = HorizontalAlignment.Right;
            archive.Click += (_, _) => { _showArchived = !_showArchived; Render(); };
            Sessions.Children.Add(archive);
        }
        else _showArchived = false;
        if (!_showArchived && Options.Enabled && Options.WorkBuddy && _workBuddyRunning &&
            !visible.Any(item => item.Source == "WorkBuddy" && !item.Archived))
        {
            var status = ExpandedTabs.Label("WorkBuddy 已打开", 14, IslandTheme.Muted);
            status.VerticalAlignment = VerticalAlignment.Center;
            rows.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, MinHeight = 34,
                Margin = new Thickness(7, 0, 4, 0), Children = { SourceIcon("WorkBuddy"), status } });
        }
        foreach (var item in visible.Where(x => x.Archived == _showArchived).OrderByDescending(x => x.Time))
        {
            var row = new DockPanel { MinHeight = 34 };
            var details = new StackPanel { Orientation = Orientation.Horizontal };
            var elapsed = DateTimeOffset.UtcNow - item.Time;
            var age = elapsed.TotalMinutes < 1 ? "刚刚" : elapsed.TotalHours < 1 ? $"{(int)elapsed.TotalMinutes} 分" : $"{(int)elapsed.TotalHours} 小时";
            var model = Prefer(item.Model, "模型未知")!;
            if (!string.IsNullOrWhiteSpace(item.Effort))
                model += $" · {char.ToUpperInvariant(item.Effort[0])}{item.Effort[1..]}";
            var tooltip = new List<string> { item.Title, $"{item.State} · {model}" };
            string? permission = item.Permission switch
            {
                "never" => "不询问", "bypassPermissions" => "跳过确认", "on-request" or "default" => "按需确认",
                "acceptEdits" => "自动接受编辑", "plan" => "计划模式", "dontAsk" => "不询问",
                "untrusted" => "不受信任时确认", "on-failure" => "失败时确认", _ => Prefer(item.Permission, null)
            };
            if (permission is not null) tooltip.Add($"权限模式 · {permission}");
            if (item.State is "运行中" or "待确认")
            {
                details.Children.Add(SessionBadge(model, model));
                if (permission is not null)
                    details.Children.Add(SessionBadge(permission, $"权限模式 · {permission}", StatusColor("待确认")));
            }
            if (!string.IsNullOrWhiteSpace(item.Prompt)) tooltip.Add($"你 · {item.Prompt}");
            if (!string.IsNullOrWhiteSpace(item.Tool)) tooltip.Add($"工具 · {item.Tool}");
            if (!string.IsNullOrWhiteSpace(item.Answer))
            {
                string answer = item.Answer.ReplaceLineEndings(" ");
                tooltip.Add($"Agent · {(answer.Length > 240 ? answer[..240] + "…" : answer)}");
            }
            var timestamp = ExpandedTabs.Label(age, 11, IslandTheme.Muted);
            timestamp.Margin = new Thickness(7, 0, 6, 0);
            timestamp.ToolTip = item.Time.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
            timestamp.VerticalAlignment = VerticalAlignment.Center;
            details.Children.Add(timestamp);
            var open = ExpandedTabs.MakeFlatButton("↗");
            open.ToolTip = "打开 Agent 会话";
            open.Click += (_, _) => OpenSessionAndNotify(item);
            details.Children.Add(open);
            if (_failedSession == SessionKey(item))
            {
                timestamp.Visibility = Visibility.Collapsed;
                if (item.Source != "WorkBuddy") open.Visibility = Visibility.Collapsed;
                var notice = ExpandedTabs.Label(IsOrcaSession(item)
                    ? "没找到对应的窗口，会话可能已经关掉了"
                    : item.Source == "WorkBuddy" ? "无法打开 WorkBuddy，会话可能已经关闭" : "无法打开 Agent 会话", 12);
                notice.Foreground = SettingsRows.Brush("#F2C14E");
                notice.Margin = new Thickness(6, 0, 4, 0);
                notice.VerticalAlignment = VerticalAlignment.Center;
                details.Children.Add(notice);
            }
            if (HostIcon(item) is { } hostIcon) details.Children.Add(hostIcon);
            details.Children.Add(SourceIcon(item.Source));
            if (item.State is not ("运行中" or "待确认"))
            {
                var archive = ExpandedTabs.MakeFlatButton(item.Archived ? "↶" : "▣");
                archive.ToolTip = item.Archived ? "恢复会话" : "归档会话";
                archive.Click += (_, _) =>
                {
                    var key = SessionKey(item);
                    _sessions[key] = item with { Archived = !item.Archived };
                    try { SaveSessions(); }
                    catch (Exception) { _sessions[key] = item; archive.ToolTip = "无法保存归档状态"; return; }
                    Render();
                };
                details.Children.Add(archive);
            }
            DockPanel.SetDock(details, Dock.Right);
            row.Children.Add(details);
            var dot = new Ellipse { Width = 7, Height = 7, Fill = StatusColor(item.State),
                Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(dot, Dock.Left);
            row.Children.Add(dot);
            var label = ExpandedTabs.Label(item.Title, 14, item.State is "运行中" or "待确认" ? IslandTheme.Ink : IslandTheme.Muted);
            label.VerticalAlignment = VerticalAlignment.Center;
            label.FontWeight = FontWeights.SemiBold;
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            var titleButton = ExpandedTabs.MakeFlatButton("");
            titleButton.Content = label;
            titleButton.HorizontalContentAlignment = HorizontalAlignment.Left;
            titleButton.ToolTip = new TextBlock { Text = string.Join(Environment.NewLine, tooltip),
                TextWrapping = TextWrapping.Wrap, MaxWidth = 400 };
            titleButton.Click += (_, _) => OpenSessionAndNotify(item);
            row.Children.Add(titleButton);
            var sessionContent = new StackPanel { Children = { row } };
            if (item.State is "运行中" or "待确认")
            {
                if (!string.IsNullOrWhiteSpace(item.Prompt))
                {
                    var prompt = ExpandedTabs.Label($"你：{item.Prompt}", 12, IslandTheme.Muted);
                    prompt.TextTrimming = TextTrimming.CharacterEllipsis;
                    prompt.Margin = new Thickness(16, 0, 7, 3);
                    sessionContent.Children.Add(prompt);
                }
                if (!string.IsNullOrWhiteSpace(item.Tool))
                {
                    var tool = ExpandedTabs.Label(item.Tool, 12, IslandTheme.Accent);
                    tool.FontFamily = new FontFamily("Consolas");
                    tool.TextTrimming = TextTrimming.CharacterEllipsis;
                    tool.Margin = new Thickness(16, 0, 7, 5);
                    sessionContent.Children.Add(tool);
                }
            }
            var highlight = new Border { Child = sessionContent, CornerRadius = new CornerRadius(8), Padding = new Thickness(7, 0, 4, 0),
                Margin = new Thickness(0, 2, 0, 2), BorderThickness = new Thickness(1),
                Background = Brushes.Transparent, BorderBrush = Brushes.Transparent };
            if (item.State is not ("运行中" or "待确认"))
            {
                var remove = new MenuItem { Header = "从灵动岛移除" };
                remove.Click += (_, _) =>
                {
                    var key = SessionKey(item);
                    if (!_sessions.TryGetValue(key, out var current) || current.State is "运行中" or "待确认") return;
                    _sessions.Remove(key);
                    try { SaveSessions(); }
                    catch (Exception)
                    {
                        _sessions[key] = current;
                        highlight.ToolTip = "无法保存会话列表";
                        return;
                    }
                    Render();
                };
                var menu = new ContextMenu { Items = { remove } };
                menu.SetResourceReference(FrameworkElement.StyleProperty, "IslandExcelMenu");
                highlight.ContextMenu = menu;
            }
            highlight.MouseEnter += (_, _) =>
            {
                highlight.SetResourceReference(Border.BackgroundProperty, IslandTheme.Tile);
                highlight.SetResourceReference(Border.BorderBrushProperty, IslandTheme.Edge);
            };
            highlight.MouseLeave += (_, _) =>
            {
                highlight.Background = Brushes.Transparent;
                highlight.BorderBrush = Brushes.Transparent;
            };
            rows.Children.Add(highlight);
        }
        if (rows.Children.Count == 0)
        {
            var empty = ExpandedTabs.Label("最近 2 小时没有 Agent 会话", 14);
            empty.FontWeight = FontWeights.SemiBold;
            empty.TextAlignment = TextAlignment.Center;
            var help = ExpandedTabs.Label("在「设置 · AI 会话」安装钩子并重启对应 Agent，或在 WorkBuddy 中开始对话", 12, IslandTheme.Muted);
            help.TextAlignment = TextAlignment.Center;
            help.TextWrapping = TextWrapping.Wrap;
            help.Margin = new Thickness(0, 5, 0, 0);
            rows.Children.Add(new StackPanel { Margin = new Thickness(12, 58, 12, 12),
                Children = { empty, help } });
        }
        Sessions.Children.Add(new ScrollViewer { Content = rows, MaxHeight = 205, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
    }

    private static string? Prefer(string? current, string? previous) =>
        string.IsNullOrWhiteSpace(current) ? previous : current;

    private static Border SessionBadge(string caption, string hint, Brush? accent = null)
    {
        var label = ExpandedTabs.Label(caption, 11, IslandTheme.Muted);
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        if (accent is not null) label.Foreground = accent;
        var badge = new Border { Child = label, ToolTip = hint, MaxWidth = 150,
            CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 2, 6, 2),
            Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        badge.SetResourceReference(Border.BackgroundProperty, IslandTheme.Tile);
        return badge;
    }

    private FrameworkElement? HostIcon(AgentActivity item)
    {
        if (item.HostPath is not { } path || !File.Exists(path)) return null;
        try
        {
            if (!_hostIcons.TryGetValue(path, out var source))
            {
                using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
                if (icon is null) return null;
                source = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty,
                    BitmapSizeOptions.FromWidthAndHeight(16, 16));
                source.Freeze();
                _hostIcons[path] = source;
            }
            return new Image { Source = source, Width = 16, Height = 16, Margin = new Thickness(3, 0, 1, 0),
                ToolTip = Path.GetFileNameWithoutExtension(path), VerticalAlignment = VerticalAlignment.Center };
        }
        catch (Exception) { return null; }
    }

    private async void OpenSessionAndNotify(AgentActivity item)
    {
        var key = SessionKey(item);
        if (!await OpenSession(item))
        {
            if (_failedSession == key) return;
            _failedSession = key;
        }
        else
        {
            if (_failedSession is null) return;
            _failedSession = null;
        }
        Render();
    }

    private static bool IsOrcaSession(AgentActivity item) =>
        item.WindowKey?.StartsWith("orca:", StringComparison.OrdinalIgnoreCase) == true ||
        string.Equals(Path.GetFileName(item.HostPath), "Orca.exe", StringComparison.OrdinalIgnoreCase);

    private static bool FocusHost(AgentActivity item, string name)
    {
        var hosts = Process.GetProcessesByName(name);
        try
        {
            foreach (var host in hosts.OrderByDescending(process => process.Id == item.HostPid))
            {
                try
                {
                    var window = host.MainWindowHandle;
                    if (window == IntPtr.Zero) continue;
                    ShowWindowAsync(window, IsIconic(window) ? 9 : 5);
                    if (SetForegroundWindow(window) || GetForegroundWindow() == window) return true;
                }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }
            return false;
        }
        finally { foreach (var host in hosts) host.Dispose(); }
    }

    private static async Task<bool> SwitchConversation(AgentActivity item, bool paseo)
    {
        try
        {
            var key = item.WindowKey?.Split(':', 2);
            if (key is not [_, { Length: > 0 } id]) return false;
            ProcessStartInfo info;
            if (paseo)
            {
                if (id.Length > 128 || !char.IsAsciiLetterOrDigit(id[0]) ||
                    !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) return false;
                var shim = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin", "paseo.cmd");
                if (!File.Exists(shim)) return false;
                // The desktop installer writes the bundled CLI location into its user shim.
                // Run the bundled entry point directly so no command interpreter is launched.
                const string prefix = "set \"BUNDLED_CLI=";
                var line = File.ReadLines(shim).FirstOrDefault(x => x.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
                if (line == null) return false;
                var cli = line[prefix.Length..].TrimEnd('"');
                if (!Path.IsPathFullyQualified(cli) || !File.Exists(cli)) return false;
                var resources = Directory.GetParent(cli)?.Parent?.FullName;
                if (resources == null) return false;
                var exe = Path.GetFullPath(Path.Combine(resources, "..", "Paseo.exe"));
                var runner = Path.Combine(resources, "app.asar.unpacked", "dist", "daemon", "node-entrypoint-runner.js");
                if (!File.Exists(exe) || !File.Exists(runner)) return false;
                info = new(exe);
                info.Environment["ELECTRON_RUN_AS_NODE"] = "1";
                info.Environment["PASEO_NODE_ENV"] = "production";
                info.Environment["PASEO_CLI"] = cli;
                info.ArgumentList.Add(runner);
                info.ArgumentList.Add("node-script");
                info.ArgumentList.Add(Path.Combine(resources, "app.asar", "node_modules", "@getpaseo", "cli", "dist", "index.js"));
                info.ArgumentList.Add("agent");
                info.ArgumentList.Add("open");
                info.ArgumentList.Add(id);
            }
            else
            {
                if (int.TryParse(id, out _)) return false; // Older hooks used a process ID.
                var exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Programs", "orca", "resources", "bin", "orca.exe");
                if (!File.Exists(exe)) return false;
                info = new(exe, "terminal switch --json");
                info.Environment["ORCA_PANE_KEY"] = id;
            }
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            using var process = Process.Start(info);
            if (process == null) return false;
            using var timeout = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(8));
            await process.WaitForExitAsync(timeout.Token);
            return process.ExitCode == 0;
        }
        catch (Exception) { return false; }
    }

    internal static async Task<bool> OpenSession(AgentActivity item)
    {
        try
        {
            if (item.Source == "WorkBuddy")
            {
                // WorkBuddy handles this route in its running instance and opens the requested chat.
                try
                {
                    string protocol = item.WorkBuddyGlobal ? "workbuddy-ai" : "workbuddy";
                    string url = $"{protocol}://chat/{Uri.EscapeDataString(item.Id)}";
                    using var opened = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                    return true;
                }
                catch (System.ComponentModel.Win32Exception)
                {
                    // Older installs may not register the URL protocol.
                }
                var hosts = WorkBuddySessions.ProcessNames.SelectMany(Process.GetProcessesByName).ToArray();
                try
                {
                    var window = hosts.Select(host => host.MainWindowHandle).FirstOrDefault(handle => handle != IntPtr.Zero);
                    if (window == IntPtr.Zero) return false;
                    if (IsIconic(window)) ShowWindowAsync(window, 9);
                    return SetForegroundWindow(window) || GetForegroundWindow() == window;
                }
                finally { foreach (var host in hosts) host.Dispose(); }
            }
            bool paseo = item.WindowKey?.StartsWith("paseo:", StringComparison.OrdinalIgnoreCase) == true ||
                string.Equals(Path.GetFileName(item.HostPath), "Paseo.exe", StringComparison.OrdinalIgnoreCase);
            if (paseo || IsOrcaSession(item))
            {
                bool switched = await SwitchConversation(item, paseo);
                return FocusHost(item, paseo ? "Paseo" : "Orca") || switched;
            }
            var hostName = Path.GetFileNameWithoutExtension(item.HostPath)?.ToLowerInvariant();
            if (hostName is "code" or "cursor" or "windsurf" or "trae")
                return FocusHost(item, hostName);
            if (item.Source != "Codex") return false;
            if (Guid.TryParse(item.Id, out var session))
            {
                try
                {
                    using var opened = Process.Start(new ProcessStartInfo($"codex://threads/{session:D}") { UseShellExecute = true });
                    return true;
                }
                catch (System.ComponentModel.Win32Exception) { }
            }
            return FocusHost(item, "Codex");
        }
        catch (Exception) { return false; }
    }

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool ShowWindowAsync(IntPtr window, int command);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

    private static Brush StatusColor(string state) => SettingsRows.Brush(state switch
    {
        "运行中" => "#35C874", "待确认" or "请查看终端" or "等你回复" => "#F2A742", "出错" => "#F46B76", _ => "#9297A2"
    });

    public static FrameworkElement SourceIcon(string source)
    {
        if (AgentInventory.Tools.Any(t => t.Id == source))
        {
            var logo = QuotaBrand.Icon(source, 18);
            logo.ToolTip = source;
            logo.Margin = new Thickness(3, 0, 5, 0);
            return logo;
        }
        string? file = source switch
        {
            "Codex" => "AgentBrands/codex.png", "Claude" or "Claude Code" => "AgentBrands/claude-code.png",
            "微信" => "MessageBrands/wechat.png", "企业微信" => "MessageBrands/wecom.png", "QQ" => "MessageBrands/qq.png",
            "邮箱" => "MessageBrands/mail.png", "QQ 邮箱" => "MessageBrands/mail-qq.png",
            "Gmail" => "MessageBrands/mail-gmail.png", "网易邮箱" => "MessageBrands/mail-netease.png",
            "Outlook" => "MessageBrands/mail-outlook.png", "钉钉" => "MessageBrands/dingtalk.png", "飞书" => "MessageBrands/feishu.png",
            "TIM" => "MessageBrands/tim.png", "Telegram" => "MessageBrands/telegram.png",
            "Discord" => "MessageBrands/discord.png", "WhatsApp" => "MessageBrands/whatsapp.png",
            "Qwen" => "AgentBrands/qwen.png", "OpenCode" => "AgentBrands/opencode.png", "Copilot" => "AgentBrands/copilot.png",
            "WorkBuddy" => "AgentBrands/workbuddy.png", "CodeBuddy" => "AgentBrands/codebuddy.png", "Qoder" => "AgentBrands/qoder.png",
            "Cursor" => "AgentBrands/cursor.png", "Trae" or "TraeCN" => "AgentBrands/trae.png", "DeepSeek" => "AgentBrands/dsh.png",
            "Antigravity" => "AgentBrands/antigravity.png", "ZCode" => "AgentBrands/zcode.png", "Kimi" => "AgentBrands/kimi-code.png",
            "MiMo" => "AgentBrands/mimo.png", "Grok" => "AgentBrands/grok.png", "Droid" => "AgentBrands/droid.png",
            "Pi" => "AgentBrands/pi.png", _ => null
        };
        if (file is not null)
        {
            try
            {
                var icon = new BitmapImage(new Uri($"pack://application:,,,/Island;component/Assets/{file}"));
                return new Image { Source = icon, Width = 16, Height = 16, ToolTip = source,
                    Margin = new Thickness(3, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
            }
            catch (Exception) { }
        }
        var fallback = ExpandedTabs.Label(source switch { "Codex" => "CX", "Claude" => "CC", "邮箱" => "✉", _ => "◈" }, 16,
            source == "邮箱" ? IslandTheme.Accent : IslandTheme.Ink);
        fallback.ToolTip = source;
        fallback.VerticalAlignment = VerticalAlignment.Center;
        fallback.Margin = new Thickness(3, 0, 5, 0);
        return fallback;
    }

    public static FrameworkElement AgentSettings()
    {
        string[] sections = ["钩子与代理", "连接与扩展", "审批", "显示与提醒"];
        var pages = sections.Select(section => Settings("AI 会话", section)).ToArray();
        var body = new ContentControl { Content = pages[0],
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch };
        var tabs = SettingsRows.Choices(0, index => body.Content = pages[index], sections);
        tabs.Margin = new Thickness(0, 0, 0, 16);
        DockPanel.SetDock(tabs, Dock.Top);
        return new DockPanel { Children = { tabs, body } };
    }

    public static FrameworkElement MessageSettings()
    {
        var sources = Settings("消息", "来源");
        var reminders = Settings("消息", "提醒方式");
        var body = new ContentControl { Content = sources, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch };
        var work = WorkMode.Settings();
        var tabs = SettingsRows.Choices(0, index => body.Content = index switch { 0 => sources, 1 => reminders, _ => work }, "来源", "提醒方式", "工作模式");
        tabs.Margin = new Thickness(0, 0, 0, 16);
        DockPanel.SetDock(tabs, Dock.Top);
        return new DockPanel { Children = { tabs, body } };
    }

    public static FrameworkElement Settings(string page, string? agentSection = null)
    {
        var rows = new StackPanel();
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = SettingsRows.Muted,
            Margin = new Thickness(0, 8, 0, 0) };
        void Save(ActivityOptions options)
        {
            try
            {
                LocalDataStore.WriteProtected("activity.bin", options);
                LocalDataStore.WriteAtomic(Path.Combine(Folder, "approval"), ApprovalSources(options));
                Options = options;
                SettingsChanged?.Invoke();
                status.Text = "已保存";
            }
            catch (Exception) { status.Text = "无法保存设置"; }
        }
        void Toggle(string caption, bool value, Func<bool, ActivityOptions> change, Panel? target = null, bool grouped = false)
        {
            var check = new CheckBox { IsChecked = value };
            check.Checked += (_, _) => Save(change(true));
            check.Unchecked += (_, _) => Save(change(false));
            var label = new TextBlock { Text = caption };
            if (target is not null && !grouped)
            {
                var icon = SourceIcon(caption == "Claude Code" ? "Claude" : caption);
                icon.Margin = new Thickness(0, 0, 8, 0);
                label.Inlines.InsertBefore(label.Inlines.FirstInline, new System.Windows.Documents.InlineUIContainer(icon)
                { BaselineAlignment = BaselineAlignment.Center });
            }
            (target ?? rows).Children.Add(SettingsRows.Row(label, check, grouped));
        }
        if (agentSection == "钩子与代理")
        {
            SettingsRows.Section(rows, "AI Agent 状态灯");
            Toggle("启用 AI Agent 状态灯", Options.Enabled, x => Options with { Enabled = x });
            rows.Children.Add(BuildHookSettings(Save));
        }
        else if (agentSection == "连接与扩展")
        {
            rows.Children.Add(BuildConnections(Save));
        }

        else if (agentSection == "显示与提醒")
        {
            SettingsRows.Section(rows, "收起时显示");
            Toggle("运行时显示会话标题和数量", Options.Compact, x => Options with { Compact = x });
            SettingsRows.Section(rows, "提醒");
            rows.Children.Add(new TextBlock { Text = "各事件的岛上通知、提示音与推送在「AI 提醒」中设置。",
                Foreground = SettingsRows.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
        }
        else if (agentSection == "审批")
        {
            SettingsRows.Section(rows, "在岛上审批");
            Toggle("在岛上允许或拒绝 Agent 的操作", Options.Approval, x => Options with { Approval = x });
            Toggle("终端在前台时也在岛上弹出", Options.ApprovalInForeground, x => Options with { ApprovalInForeground = x });
            var providers = SettingsRows.Group(rows, "允许岛上处理的 Agent");
            foreach (var (id, name) in ApprovalAgents)
                Toggle(name, Options.ApprovalAgents?.Contains(id) ?? true, enabled =>
                {
                    var ids = (Options.ApprovalAgents ?? ApprovalAgents.Select(agent => agent.Id).ToArray()).ToHashSet();
                    if (enabled) ids.Add(id);
                    else ids.Remove(id);
                    return Options with { ApprovalAgents = ids.ToArray() };
                }, providers, grouped: true);
            SettingsRows.Section(rows, "AI Agent 审批卡片");
            foreach (var (caption, key) in new[] { ("允许", "Y"), ("拒绝", "N"), ("到终端", "T") })
            {
                var keys = new StackPanel { Orientation = Orientation.Horizontal };
                foreach (var name in new[] { "Ctrl", "Alt", key })
                    keys.Children.Add(new Border { Background = SettingsRows.Field, BorderBrush = SettingsRows.Rule,
                        BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Padding = new Thickness(7, 3, 7, 3),
                        Margin = new Thickness(4, 0, 0, 0), Child = new TextBlock { Text = name } });
                rows.Children.Add(SettingsRows.Row(caption, keys));
            }
            rows.Children.Add(new TextBlock { Text = "先在「钩子与代理」中安装对应钩子。仅有一条待审批请求时可用快捷键，多条请求请逐条点击。约 1 分钟未处理会交回原应用。",
                Foreground = SettingsRows.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
        }
        else if (page == "待办")
        {
            SettingsRows.Section(rows, "待办管理");
            Toggle("启用待办", Options.Todo, x => Options with { Todo = x });
            SettingsRows.Section(rows, "任务");
            Toggle("未完成任务顺延至今天", Options.CarryTodo, x => Options with { CarryTodo = x });
            Toggle("番茄钟到点提醒", Options.Pomodoro, x => Options with { Pomodoro = x });
            var minutes = new Slider { Minimum = 1, Maximum = 90, Value = Options.PomodoroMinutes,
                IsSnapToTickEnabled = true, TickFrequency = 1, AutoToolTipPlacement = System.Windows.Controls.Primitives.AutoToolTipPlacement.TopLeft };
            minutes.ValueChanged += (_, _) => Save(Options with { PomodoroMinutes = (int)minutes.Value });
            rows.Children.Add(SettingsRows.Row("番茄钟时长（分钟）", minutes));
        }
        else if (agentSection == "提醒方式")
        {
            SettingsRows.Section(rows, "新消息提示");
            rows.Children.Add(BuildMessageReminderPreview(Save));
        }
        else
        {
            var summary = new TextBlock { Foreground = SettingsRows.Ink, FontSize = 16, FontWeight = FontWeights.SemiBold };
            var icons = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            void UpdateCount()
            {
                var active = Options.Messages ? MessageChannels.Where(ChannelEnabled).ToArray() : [];
                summary.Text = Options.Messages ? $"已开 {active.Length} 个来源" : "消息提醒已关闭";
                icons.Children.Clear();
                foreach (var source in active.Take(4)) icons.Children.Add(SourceIcon(source));
            }
            UpdateCount();
            var enabled = new CheckBox { IsChecked = Options.Messages };
            enabled.Click += (_, _) =>
            {
                Save(Options with { Messages = enabled.IsChecked == true });
                enabled.IsChecked = Options.Messages;
                UpdateCount();
            };
            var overview = new StackPanel { Children = { summary, new TextBlock { Foreground = SettingsRows.Muted,
                Text = "消息来自系统通知或任务栏提醒，仅保留在本次运行的内存中。", TextWrapping = TextWrapping.Wrap } } };
            rows.Children.Add(MessageSourceRow(new DockPanel { Children = { icons, overview } }, enabled, "启用消息提醒"));
            void AddChannel(string source, Panel target)
            {
                var check = new CheckBox { IsChecked = ChannelEnabled(source) };
                var subtitle = new TextBlock { Foreground = SettingsRows.Muted, TextWrapping = TextWrapping.Wrap };
                var details = new CheckBox();
                void RefreshSource()
                {
                    check.IsChecked = ChannelEnabled(source);
                    details.IsChecked = ShowsMessageDetails(source);
                    details.IsEnabled = ChannelEnabled(source);
                    subtitle.Text = source == "邮箱"
                        ? MessageSources.Accounts.Length == 0 ? "还没有添加邮箱" : $"已添加 {MessageSources.Accounts.Length} 个邮箱"
                        : ShowsMessageDetails(source) ? "有内容时显示联系人和消息摘要" : "只提示有新消息";
                }
                check.Click += (_, _) => { Save(SetChannel(source, check.IsChecked == true)); RefreshSource(); UpdateCount(); };
                details.Click += (_, _) =>
                {
                    var choices = new Dictionary<string, bool>(Options.MessageDetails ?? new()) { [source] = details.IsChecked == true };
                    Save(Options with { MessageDetails = choices });
                    RefreshSource();
                };
                RefreshSource();
                var icon = SourceIcon(source);
                icon.Width = icon.Height = 24;
                icon.Margin = new Thickness(0, 0, 12, 0);
                var label = new StackPanel { Children = { new TextBlock { Text = source, Foreground = SettingsRows.Ink,
                    FontSize = 15, FontWeight = FontWeights.SemiBold }, subtitle } };
                target.Children.Add(MessageSourceRow(new DockPanel { Children = { icon, label } }, check, $"接收{source}消息", inGroup: true));
                if (source == "邮箱") target.Children.Add(MailConfiguration(check, RefreshSource));
                var detailsLabel = new StackPanel { Children = { new TextBlock { Text = "显示联系人和消息摘要", Foreground = SettingsRows.Ink },
                    new TextBlock { Text = source == "邮箱" ? "显示发件人和邮件主题。" : "仅显示 Windows 通知中提供的内容。任务栏闪烁时显示通用提醒。",
                        Foreground = SettingsRows.Muted, TextWrapping = TextWrapping.Wrap } } };
                var detailRow = MessageSourceRow(detailsLabel, details, $"{source}：显示联系人和消息摘要");
                detailRow.Background = SettingsRows.Field;
                detailRow.Margin = new Thickness(36, 0, 10, 8);
                detailRow.SetBinding(UIElement.VisibilityProperty, new System.Windows.Data.Binding(nameof(CheckBox.IsChecked)) { Source = check,
                    Converter = new BooleanToVisibilityConverter() });
                target.Children.Add(detailRow);
            }
            SettingsRows.Section(rows, "常用");
            var common = new StackPanel();
            foreach (string source in new[] { "QQ", "微信", "邮箱" }) AddChannel(source, common);
            rows.Children.Add(WrapMessageSources(common));
            SettingsRows.Section(rows, "更多聊天软件");
            var otherSources = ChatSources.All.Where(source => source.Name is not ("QQ" or "微信")).ToArray();
            var hidden = new StackPanel();
            var additional = new StackPanel();
            var running = Process.GetProcesses().Select(process =>
            {
                using (process)
                {
                    try { return ChatSources.FromProcess(process.ProcessName)?.Name; }
                    catch (InvalidOperationException) { return null; }
                }
            }).OfType<string>().ToHashSet();
            foreach (var source in otherSources)
                AddChannel(source.Name, running.Contains(source.Name) || ChannelEnabled(source.Name) ? additional : hidden);
            if (hidden.Children.Count > 0)
                additional.Children.Add(new Expander { Header = $"还有 {hidden.Children.Count / 2} 个来源", Content = hidden,
                    Foreground = SettingsRows.Muted, Margin = new Thickness(12, 8, 12, 10) });
            rows.Children.Add(WrapMessageSources(additional));
            var access = new Button { Content = "请求 Windows 通知访问权限" };
            access.Click += async (_, _) =>
            {
                try
                {
                    var permission = await Windows.UI.Notifications.Management.UserNotificationListener.Current.RequestAccessAsync();
                    status.Text = permission == Windows.UI.Notifications.Management.UserNotificationListenerAccessStatus.Allowed
                        ? "已取得 Windows 通知访问权限" : "Windows 尚未授予通知访问权限";
                }
                catch (Exception) { status.Text = "当前运行环境无法请求 Windows 通知访问权限"; }
            };
            rows.Children.Add(access);

        }
        rows.Children.Add(status);
        return new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private static Border WrapMessageSources(UIElement content) => new()
    {
        Child = content, Background = SettingsRows.Surface, BorderBrush = SettingsRows.Rule,
        BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(3)
    };

    private static Border MessageSourceRow(UIElement content, CheckBox toggle, string accessibleName, bool inGroup = false)
    {
        SettingsRows.StyleToggle(toggle, accessibleName);
        toggle.VerticalAlignment = VerticalAlignment.Center;
        toggle.Margin = new Thickness(12, 0, 0, 0);
        DockPanel.SetDock(toggle, Dock.Right);
        var row = WrapMessageSources(new DockPanel { Children = { toggle, content } });
        row.Padding = new Thickness(14, 10, 14, 10);
        if (inGroup)
        {
            row.BorderThickness = new Thickness(0, 0, 0, 1);
            row.CornerRadius = new CornerRadius(0);
            row.Background = Brushes.Transparent;
        }
        return row;
    }

    private static readonly WindowsAgentHooks HookManager = new(Folder);
    private static readonly System.Threading.SemaphoreSlim HookGate = new(1,1);
    private static string? _hookNotice;

    private static async Task<string?> ConfigureHooksAsync(AgentTool[] tools, bool repair)
    {
        await HookGate.WaitAsync();
        try
        {
            if (!repair)
            {
                tools = tools.Where(HookManager.HasInstallation).ToArray();
                if (tools.Length == 0) return null;
            }
            await Task.Run(HookManager.Deploy);
            var failure = await HookManager.ProbeAsync();
            if (failure != null) return failure;
            LocalDataStore.WriteAtomic(Path.Combine(Folder, "approval"), ApprovalSources(Options));
            var errors = new List<string>();
            foreach (var tool in tools)
            {
                try { HookManager.Configure(tool, repair); }
                catch (Exception ex) { errors.Add(tool.Name + " · " + ex.Message); }
            }
            return errors.Count == 0 ? null : string.Join("\n",errors);
        }
        finally { HookGate.Release(); }
    }

    private static async Task UpgradeInstalledHookAsync()
    {
        try { _hookNotice = await ConfigureHooksAsync(AgentInventory.Tools, false); }
        catch (Exception ex) { _hookNotice = "自动迁移未完成 · " + ex.Message; }
    }

    private static byte[] ApprovalSources(ActivityOptions options) => System.Text.Encoding.ASCII.GetBytes(
        string.Join(",", ApprovalAgents.Where(agent => ApprovalEnabledFor(options, agent.Id)).Select(agent => agent.Id)));
}
