using System;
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

    public void OpenClipboard()
    {
        if (!ClipboardSettings.Options.Separate)
        {
            if (_view.IsAvoided || _state is IslandState.Banner or IslandState.MessagePreview) return;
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
            bool visible = _view.IsApprovalVisible;
            if (_approvalVisible == visible) return;
            _approvalVisible = visible;
            ApprovalVisibilityChanged?.Invoke(visible);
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
            if (_view.IsAvoided || _view.IsDragging || _state == IslandState.Banner || _view.IsApprovalVisible) return;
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
        EventHandler agent = (_, _) => _view.CheckAgentActivity(events.TryPublish);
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
                    if (_view.SetQuota(message.Quota ?? new QuotaSnapshot([])) is { } warning)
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
                if (message.Title == "待确认" && message.Source is "Codex" or "Claude" or "Qwen" &&
                    _view.HasAgentApproval && !_view.IsAvoided && !_view.IsDragging)
                {
                    _shortcutOpened = Stopwatch.GetTimestamp();
                    ChangeState(IslandState.Expanded);
                    _view.OpenAgentPage();
                    continue;
                }
                while (_view.IsEditingTodo)
                    await Task.Delay(120, cancellationToken);
                ChangeState(IslandState.Banner, message);
                await Task.Delay(message.Timeout, cancellationToken);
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

        if (_view.IsPointerNear(_state == IslandState.Compact ? 12 : 16))
        {
            _outsideSince = null;
            if (_state == IslandState.Compact)
            {
                ChangeState(IslandState.Expanded);
            }
        }
        else if (_state == IslandState.Expanded && Stopwatch.GetElapsedTime(_shortcutOpened) >= TimeSpan.FromSeconds(3))
        {
            _outsideSince ??= Stopwatch.GetTimestamp();
            if (Stopwatch.GetElapsedTime(_outsideSince.Value) >= TimeSpan.FromMilliseconds(135))
            {
                ChangeState(IslandState.Compact);
            }
        }
    }

    private void ChangeState(IslandState state, IslandEvent? message = null)
    {
        if (state is IslandState.Expanded or IslandState.Banner) ClearMessageDemo();
        _state = state;
        _outsideSince = null;
        _view.Display(state, message);
    }
}
