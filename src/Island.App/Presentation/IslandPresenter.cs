using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Island.App.UI;
using Island.Core.Events;

namespace Island.App.Presentation;

internal enum IslandState
{
    Compact,
    Expanded,
    Banner,
    MessagePreview
}

internal sealed class IslandPresenter
{
    private readonly IslandWindow _view;
    private readonly DispatcherTimer _pointer = new() { Interval = TimeSpan.FromMilliseconds(45) };
    private readonly DispatcherTimer _todoReminder = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly DispatcherTimer _agent = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private IslandState _state;
    private long? _outsideSince;
    private long _shortcutOpened;
    private long _messagePreviewStarted;
    private bool _messageDemo;
    public event Action<bool>? ApprovalVisibilityChanged;
    private bool _approvalVisible;
    private readonly Queue<IslandEvent> _agentNotices = new();
    private IslandEvent? _activeAgentNotice;
    private TimeSpan _agentNoticeElapsed;
    private long _agentNoticeTick;

    public void OpenClipboard()
    {
        if (!ClipboardSettings.Options.Separate)
        {
            if (_view.IsAvoided || _state is IslandState.Banner or IslandState.MessagePreview) return;
            if (!_view.IsVisible) _view.Show();
            _shortcutOpened = Stopwatch.GetTimestamp();
            ChangeState(IslandState.Expanded);
        }
        _view.OpenClipboard();
    }

    public void OpenPage(Island.App.Persistence.IslandPage page)
    {
        if (_view.IsAvoided || _view.IsEditingTodo) return;
        if (!_view.IsVisible) _view.Show();
        _shortcutOpened = Stopwatch.GetTimestamp();
        ChangeState(IslandState.Expanded);
        _view.OpenPage(page);
    }

    public IslandPresenter(IslandWindow view)
    {
        _view = view;
        WorkMode.Transition += active =>
        {
            ActivityPanel.QuietBoundary = Stopwatch.GetTimestamp();
            if (active)
            {
                _agentNotices.Clear();
                _activeAgentNotice = null;
                ClearMessageDemo();
                Reimbursement.DismissReminder();
                AgentReminderAudio.Stop();
            }
            if (_state != IslandState.Expanded) ChangeState(IslandState.Compact);
        };
        _view.CollapseRequested += () =>
        {
            if (_state!=IslandState.Expanded || _view.IsApprovalVisible) return;
            _ignoreHover=true;
            ChangeState(IslandState.Compact);
            if (_view.Behavior.Minimize=="贴边隐藏") _view.SetTucked(true);
        };
        _view.IslandClicked += () =>
        {
            if (_state == IslandState.Compact && !_view.IsAvoided)
            {
                ChangeState(IslandState.Expanded);
            }
        };
        _pointer.Tick += (_, _) =>
        {
            CheckPointer();
            TickAgentNotices();
            bool visible = _view.CanUseApprovalShortcut;
            if (_approvalVisible == visible) return;
            _approvalVisible = visible;
            ApprovalVisibilityChanged?.Invoke(visible);
        };
        _view.AgentNoticeDismissRequested += openPage =>
        {
            if (_activeAgentNotice is null || _state != IslandState.Banner) return;
            _activeAgentNotice = null;
            if (openPage)
            {
                _shortcutOpened = Stopwatch.GetTimestamp();
                ChangeState(IslandState.Expanded);
                _view.OpenAgentPage();
            }
            else ChangeState(IslandState.Compact);
        };
        _view.MessagePreviewChanged += () =>
        {
            bool demo = _messageDemo;
            ClearMessageDemo();
            ChangeState(!demo && _view.HasMessagePreview ? IslandState.MessagePreview : IslandState.Compact);
        };
        _view.AllMessagesRequested += () =>
        {
            ClearMessageDemo();
            _view.OpenAllMessages();
            _shortcutOpened = Stopwatch.GetTimestamp();
            ChangeState(IslandState.Expanded);
        };
        _view.MessageDemoRequested += sample =>
        {
            if (WorkMode.Active || _view.IsAvoided || _view.IsDragging || _state == IslandState.Banner || _view.IsApprovalVisible) return;
            _messageDemo = true;
            _view.SetMessageDemo(sample);
            _messagePreviewStarted = Stopwatch.GetTimestamp();
            ChangeState(ActivityPanel.Options.Reminder == MessageReminder.Compact ? IslandState.Compact : IslandState.MessagePreview);
        };
    }

    private void ClearMessageDemo()
    {
        _messageDemo = false;
        _view.SetMessageDemo(null);
    }

    public async Task RunAsync(IslandEventBus events, CancellationToken cancellationToken)
    {
        EventHandler remind = (_, _) => _view.CheckTodoReminders(events.TryPublish);
        EventHandler agent = (_, _) =>
        {
            WorkMode.Tick(DateTime.Now);
            _view.CheckAgentActivity(events.TryPublish);
        };
        try
        {
            _pointer.Start();
            _todoReminder.Tick += remind;
            _todoReminder.Start();
            _agent.Tick += agent;
            _agent.Start();
            await foreach (var message in events.ReadAllAsync(cancellationToken))
            {
                if (message.Type == IslandEventType.Media)
                {
                    _view.SetMedia(message);
                    continue;
                }
                if (message.Type == IslandEventType.Clipboard)
                {
                    _view.SetClipboard(message);
                    continue;
                }
                if (message.Type == IslandEventType.Quota)
                {
                    foreach (var warning in _view.SetQuota(message.Quota ?? new QuotaSnapshot([])))
                        events.TryPublish(warning);
                    continue;
                }
                if (message.Type == IslandEventType.SystemMetrics)
                {
                    _view.SetSystemMetrics(message.Metrics);
                    continue;
                }
                if (message.Type == IslandEventType.DeviceBattery)
                {
                    _view.SetDevices(message);
                    continue;
                }
                bool recorded = _view.RecordMessage(message);
                if (WorkMode.Active) continue;
                if (recorded && !_view.Quiet) _view.RevealMessage();
                if ((_view.Quiet || _view.SuppressPreview) && message.AgentNotice?.Kind != AgentNoticeKind.Approval) continue;
                if (message.Type is IslandEventType.Notification or IslandEventType.Mail &&
                    ActivityPanel.IsMessageChannel(message.Source))
                {
                    if (recorded && ActivityPanel.Options.Reminder != MessageReminder.Compact &&
                        _state is IslandState.Compact or IslandState.MessagePreview && !_view.IsAvoided && !_view.IsDragging &&
                        _view.HasMessagePreview)
                    {
                        ClearMessageDemo();
                        _messagePreviewStarted = Stopwatch.GetTimestamp();
                        ChangeState(IslandState.MessagePreview);
                    }
                    continue;
                }
                if (message.AgentNotice is { Kind: AgentNoticeKind.Approval, Preview: false } &&
                    _view.HasAgentApproval && !_view.IsAvoided && !_view.IsDragging)
                {
                    _shortcutOpened = Stopwatch.GetTimestamp();
                    ChangeState(IslandState.Expanded);
                    _view.OpenAgentPage();
                    continue;
                }
                if (message.AgentNotice is { } agentNotice)
                {
                    if (agentNotice.Preview && !_view.IsVisible) _view.Show();
                    if (agentNotice.Preview && _activeAgentNotice is not null)
                    {
                        _activeAgentNotice = null;
                        ChangeState(IslandState.Compact);
                    }
                    if (_agentNotices.Count == 12) _agentNotices.Dequeue();
                    _agentNotices.Enqueue(message);
                    TickAgentNotices();
                    continue;
                }
                long boundary = ActivityPanel.QuietBoundary;
                while (!WorkMode.Active && (_view.IsEditingTodo || _view.IsApprovalVisible))
                    await Task.Delay(120, cancellationToken);
                if (WorkMode.Active || boundary != ActivityPanel.QuietBoundary) continue;
                ChangeState(IslandState.Banner, message);
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                {
                    void Interrupt(bool active) { if (active) timeout.Cancel(); }
                    WorkMode.Transition += Interrupt;
                    try { await Task.Delay(message.Timeout, timeout.Token); }
                    catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { continue; }
                    finally { WorkMode.Transition -= Interrupt; }
                }
                if (_state != IslandState.Banner || boundary != ActivityPanel.QuietBoundary) continue;
                // 等待收起动画走完，再消费下一条横幅。
                var collapsed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _view.Display(IslandState.Compact, null, () => collapsed.TrySetResult());
                await collapsed.Task.WaitAsync(cancellationToken);
                _state = IslandState.Compact;
            }
        }
        finally
        {
            _pointer.Stop();
            _todoReminder.Stop();
            _todoReminder.Tick -= remind;
            _agent.Stop();
            _agent.Tick -= agent;
        }
    }

    private void TickAgentNotices()
    {
        if (WorkMode.Active) return;
        long now = Stopwatch.GetTimestamp();
        if (_activeAgentNotice is { } active)
        {
            bool hold = active.AgentNotice?.Kind == AgentNoticeKind.Approval &&
                AgentReminders.Options.Appearance.HoverHold && _view.IsAgentNoticeHovered;
            if (!hold)
                _agentNoticeElapsed += Stopwatch.GetElapsedTime(_agentNoticeTick, now);
            _agentNoticeTick = now;
            if (active.AgentNotice?.UntilSeen == true || _agentNoticeElapsed < active.Timeout) return;
            _activeAgentNotice = null;
            ChangeState(IslandState.Compact);
        }
        if (_state == IslandState.Banner || _view.IsAvoided || !_view.IsVisible || _view.IsEditingTodo ||
            _view.IsApprovalVisible || !_agentNotices.TryDequeue(out var next)) return;
        ChangeState(IslandState.Banner, next);
        _activeAgentNotice = next;
        _agentNoticeElapsed = TimeSpan.Zero;
        _agentNoticeTick = now;
    }

    private bool _clickedInside, _wasDown, _ignoreHover;
    private void CheckPointer()
    {
        _view.TickDisplay(_state == IslandState.Compact && !_view.IsDragging && !_view.IsPointerNear(16));
        bool elapsed = Stopwatch.GetElapsedTime(_messagePreviewStarted).TotalSeconds >= ActivityPanel.Options.Seconds;
        if (_messageDemo && _state == IslandState.Compact && elapsed)
        {
            ClearMessageDemo();
            ChangeState(IslandState.Compact);
        }
        if (_state == IslandState.MessagePreview)
        {
            if (!_view.HasMessagePreview || _view.IsAvoided ||
                elapsed && !_view.IsPointerNear(0) && !_view.IsMessageBannerHovered)
            {
                ClearMessageDemo();
                ChangeState(IslandState.Compact);
            }
            return;
        }
        if (_view.IsAvoided && _state == IslandState.Expanded)
        {
            ChangeState(IslandState.Compact);
        }
        if (_state == IslandState.Banner || _view.IsDragging || _view.IsAvoided)
        {
            _outsideSince = null;
            return;
        }
        if (_view.IsApprovalVisible)
        {
            _outsideSince = null;
            return;
        }

        bool near = _view.IsPointerNear(_state==IslandState.Compact?12:16);
        bool down = System.Windows.Forms.Control.MouseButtons!=System.Windows.Forms.MouseButtons.None;
        bool click=down && !_wasDown;
        _wasDown=down;
        if(_state==IslandState.Compact)
        {
            if(!near)_ignoreHover=false;
            if(!_ignoreHover && _view.CompactPointer(near))
            {
                ChangeState(IslandState.Expanded);
                _clickedInside=false;
            }
            return;
        }
        if(_state!=IslandState.Expanded)return;
        if(near)
        {
            if(down)_clickedInside=true;
            _outsideSince=null;
            return;
        }
        var mode=_view.CollapseMode;
        if(mode=="手动收起")return;
        if(mode=="点击岛外" && _clickedInside)
        {
            if(click) ChangeState(IslandState.Compact);
            return;
        }
        if(Stopwatch.GetElapsedTime(_shortcutOpened)<TimeSpan.FromSeconds(3))return;
        _outsideSince??=Stopwatch.GetTimestamp();
        if(Stopwatch.GetElapsedTime(_outsideSince.Value)>=TimeSpan.FromMilliseconds(_view.Behavior.LeaveDelay))
            ChangeState(IslandState.Compact);
    }

    private void ChangeState(IslandState state, IslandEvent? message = null)
    {
        if (_activeAgentNotice is { } previous && previous != message)
        {
            if (previous.AgentNotice?.UntilSeen == true && _agentNotices.Count < 12) _agentNotices.Enqueue(previous);
            _activeAgentNotice = null;
        }
        if (state is IslandState.Expanded or IslandState.Banner) ClearMessageDemo();
        if(state==IslandState.Expanded)_clickedInside=true;
        _state = state;
        _outsideSince = null;
        _view.Display(state, message);
    }
}
