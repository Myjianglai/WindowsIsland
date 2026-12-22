using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Threading;
using Island.App.Persistence;
using Island.App.Presentation;
using Island.App.Providers;
using Island.App.UI;
using Island.Core.Events;
using Forms = System.Windows.Forms;

namespace Island.App;

public partial class App : Application
{
    private readonly IslandEventBus _events = new();
    private readonly CancellationTokenSource _shutdown = new();
    private readonly SettingsStore _store = new();
    private readonly QuotaAccountStore _quotaAccounts = new();
    private readonly QuotaProvider _quotas;
    private Forms.NotifyIcon? _tray;
    private Icon? _appIcon;
    private SettingsWindow? _settings;
    private Action? _openJiraCreate;
    private ProviderHost? _music;
    private ProviderHost? _clipboard;
    private ProviderHost? _systemMonitor;
    private ProviderHost? _deviceBattery;
    private Mutex? _instance;
    private IslandPreferences _preferences = IslandPreferences.Load();
    private readonly DispatcherTimer _savePreferences = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private readonly MusicProvider _musicProvider = new();
    private const int ClipboardHotkey = 0x517;
    private const int HotkeyMessage = 0x0312;
    private const int WorkHotkey = 0x523;
    private const int MeetingHotkey = 0x522;
    private const int ApprovalHotkey = ClipboardHotkey + 1;
    private static readonly (uint Key, string Decision)[] ApprovalKeys = [('Y', "allow"), ('N', "deny"), ('T', "terminal")];
    private IntPtr _hotkeyWindow;
    private ClipboardOptions? _boundShortcut;
    private ChatWindowAlerts? _chatAlerts;

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr window, int id);

    private (int Key, int Modifiers)? _meetingBound;
    private bool BindMeeting(CalendarOptions options)
    {
        (int Key, int Modifiers)? next = options.JoinShortcut ? (options.MeetingKey, options.MeetingModifiers) : null;
        if (next == _meetingBound) return true;
        if (_meetingBound.HasValue) UnregisterHotKey(_hotkeyWindow, MeetingHotkey);
        bool Register((int Key, int Modifiers) combo) =>
            RegisterHotKey(_hotkeyWindow, MeetingHotkey, (uint)combo.Modifiers | 0x4000, (uint)combo.Key);
        if (next is { } requested && !Register(requested))
        {
            if (_meetingBound is { } previous && !Register(previous)) _meetingBound = null;
            return false;
        }
        _meetingBound = next;
        return true;
    }

    private bool BindClipboardShortcut(ClipboardOptions options)
    {
        if (_hotkeyWindow == IntPtr.Zero) return false;
        if (!ClipboardSettings.Enabled) options = options with { Shortcut = false };
        var old = _boundShortcut;
        if (old is not null && old.Shortcut == options.Shortcut &&
            old.Key == options.Key && old.Modifiers == options.Modifiers) return true;
        UnregisterHotKey(_hotkeyWindow, ClipboardHotkey);
        bool Register(ClipboardOptions value) => RegisterHotKey(_hotkeyWindow, ClipboardHotkey,
            (uint)value.Modifiers | 0x4000, (uint)KeyInterop.VirtualKeyFromKey(value.Key));
        if (options.Shortcut && !Register(options))
        {
            if (old is { Shortcut: true }) Register(old);
            return false;
        }
        _boundShortcut = options;
        return true;
    }

    public App()
    {
        _quotas = new QuotaProvider(_quotaAccounts);
        _savePreferences.Tick += (_, _) => SavePreferences();
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (ReleaseInstaller.TryRun(e.Args))
        {
            Shutdown();
            return;
        }
        using var identity = WindowsIdentity.GetCurrent();
        _instance = new Mutex(false, $@"Local\WindowsIsland.{identity.User?.Value}", out bool firstInstance);
        if (!firstInstance)
        {
            Shutdown();
            return;
        }
        PluginCatalog.Current.Load();
        var window = new IslandWindow(OpenSettings, _quotas.Refresh,
            () => { OpenSettings(); _settings?.ShowMessageSettings?.Invoke(); },
            () => { OpenSettings(); _settings?.ShowCalendarSettings?.Invoke(); },
            item => { OpenSettings(); _settings?.ShowPluginSettings?.Invoke(item); });
        window.DockChanged += preferences =>
        {
            _settings?.SyncDock(preferences);
            ChangePreferences(preferences);
        };
        var presenter = new IslandPresenter(window);
        _openJiraCreate = () => presenter.OpenPage(IslandPage.Jira);
        MainWindow = window;
        QuotaDashboard.AddAccount = () => { OpenSettings(); _settings?.AddQuotaAccount?.Invoke(); };
        Reimbursement.NavigateSettings = target => { OpenSettings(); _settings?.ShowClaimSettings?.Invoke(target); };

        if (Environment.ProcessPath is { } path)
            _appIcon = Icon.ExtractAssociatedIcon(path);
        _tray = new Forms.NotifyIcon
        {
            Icon = _appIcon ?? SystemIcons.Application,
            Text = "Windows 灵动岛",
            Visible = true
        };
        _tray.DoubleClick += (_, _) => OpenSettings();
        _ = ReleaseSettings.WatchAsync(window, () =>
        {
            OpenSettings();
            _settings?.ShowUpdateSettings?.Invoke();
            _settings?.DownloadUpdate?.Invoke();
        }, _shutdown.Token);
        TrayPanel? trayPanel = null;
        _tray.MouseUp += (_, e) =>
        {
            if (e.Button != Forms.MouseButtons.Right) return;
            Dispatcher.InvokeAsync(() =>
            {
                if (trayPanel is not null) { trayPanel.Close(); return; }
                bool startup;
                try { startup = _store.IsStartupEnabled(); }
                catch (Exception) { startup = false; }
                trayPanel = new TrayPanel(window.IsVisible, _preferences.HideForFullscreen, ClipboardSettings.Enabled, startup,
                    OpenSettings, () => { if (window.IsVisible) window.Hide(); else window.Show(); },
                    presenter.OpenPage, () => { if (!window.IsVisible) window.Show(); presenter.OpenClipboard(); },
                    value => ChangePreferences(_preferences with { HideForFullscreen = value }),
                    async value =>
                    {
                        try
                        {
                            var sources = _store.LoadSources();
                            sources[ClipboardProvider.SourceId] = value;
                            _store.SaveSources(sources);
                            await ApplySourcesAsync(sources);
                            ClipboardSettings.SyncEnabled(value);
                        }
                        catch (Exception ex) { System.Windows.MessageBox.Show(ex.Message, "剪贴板"); }
                    },
                    value =>
                    {
                        try { _store.SetStartupEnabled(value); }
                        catch (Exception ex) { System.Windows.MessageBox.Show(ex.Message, "开机自启"); }
                    },
                    window.ResetPosition, () => { _restartRequested = true; Shutdown(); }, Shutdown,
                    IslandTheme.ResolveSkin(_preferences.Skin) != IslandSkin.Dark);
                trayPanel.Closed += (_, _) => trayPanel = null;
                trayPanel.Show();
            });
        };
        window.Show();
        var pluginTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        pluginTimer.Tick += (_, _) => PluginCatalog.Current.Tick();
        pluginTimer.Start();
        PluginCatalog.Current.Tick();
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(8));
            ReleaseInstaller.Cleanup();
        });
        ApplyPreferences(_preferences);
        window.CheckAgentActivity(_events.TryPublish, restoring: true);
        _music = new ProviderHost(_musicProvider, _events,
            () => MusicProvider.Status("请在设置中启用音乐"),
            () => MusicProvider.Status("无法连接 Windows 播放会话"), _shutdown.Token);
        var hwnd = new WindowInteropHelper(window).Handle;
        var messageSources = new MessageSources();
        _chatAlerts = new ChatWindowAlerts(HwndSource.FromHwnd(hwnd), _events, messageSources, window.SyncChatRead);
        _hotkeyWindow = hwnd;
        ClipboardSettings.BindShortcut = BindClipboardShortcut;
        ClipboardSettings.Changed += () => BindClipboardShortcut(ClipboardSettings.Options);
        BindClipboardShortcut(ClipboardSettings.Options);
        WorkMode.Start(enabled => enabled ? RegisterHotKey(hwnd, WorkHotkey, 0x4003, 'M') : UnregisterHotKey(hwnd, WorkHotkey));
        CalendarSettings.BindMeeting = BindMeeting;
        CalendarSettings.MeetingUnavailable = !BindMeeting(CalendarStore.Options);
        presenter.ApprovalVisibilityChanged += visible =>
        {
            for (int i = 0; i < ApprovalKeys.Length; i++)
            {
                if (visible) RegisterHotKey(hwnd, ApprovalHotkey + i, 0x4003, ApprovalKeys[i].Key);
                else UnregisterHotKey(hwnd, ApprovalHotkey + i);
            }
        };
        HwndSource.FromHwnd(hwnd).AddHook((IntPtr target, int message, IntPtr wparam, IntPtr lparam, ref bool handled) =>
        {
            if (message != HotkeyMessage) return IntPtr.Zero;
            long hotkey = wparam.ToInt64();
            if (hotkey == WorkHotkey && WorkMode.Registered)
            {
                WorkMode.Toggle();
                handled = true;
                return IntPtr.Zero;
            }
            if (hotkey == MeetingHotkey && _meetingBound.HasValue)
            {
                window.JoinCurrentMeeting();
                handled = true;
                return IntPtr.Zero;
            }
            if (hotkey == ClipboardHotkey && ClipboardSettings.Enabled)
            {
                var pasteTarget = ClipboardPaste.GetForegroundWindow();
                Dispatcher.BeginInvoke(new Action(() => window.OpenClipboardPopup(pasteTarget)));
                handled = true;
            }
            else if (hotkey >= ApprovalHotkey && hotkey < ApprovalHotkey + ApprovalKeys.Length && window.CanUseApprovalShortcut)
            {
                window.DecideApproval(ApprovalKeys[(int)(hotkey - ApprovalHotkey)].Decision);
                handled = true;
            }
            return IntPtr.Zero;
        });
        _clipboard = new ProviderHost(new ClipboardProvider(HwndSource.FromHwnd(hwnd)), _events,
            () => new IslandEvent(ClipboardProvider.SourceId, IslandEventType.Clipboard, "请在设置中启用剪贴板"),
            () => new IslandEvent(ClipboardProvider.SourceId, IslandEventType.Clipboard, "无法连接系统剪贴板"),
            _shutdown.Token);
        _systemMonitor = new ProviderHost(new SystemMonitorProvider(), _events,
            () => new IslandEvent(SystemMonitorProvider.SourceId, IslandEventType.SystemMetrics, "系统监控已关闭"),
            () => new IslandEvent(SystemMonitorProvider.SourceId, IslandEventType.SystemMetrics, "无法读取系统监控"), _shutdown.Token);
        _deviceBattery = new ProviderHost(new DeviceBatteryProvider(Dispatcher), _events,
            () => new IslandEvent(DeviceBatteryProvider.SourceId, IslandEventType.DeviceBattery, "请在设置中启用设备电量"),
            () => new IslandEvent(DeviceBatteryProvider.SourceId, IslandEventType.DeviceBattery, "无法读取设备电量"), _shutdown.Token);

        try
        {
            var quotaHost = new ProviderHost(_quotas, _events,
                () => new IslandEvent(QuotaProvider.SourceId, IslandEventType.Quota, "AI 额度"),
                () => new IslandEvent(QuotaProvider.SourceId, IslandEventType.Quota, "无法启动额度数据源"), _shutdown.Token);
            await Task.WhenAll(presenter.RunAsync(_events, _shutdown.Token),
                ApplySourcesAsync(_store.LoadSources()), quotaHost.SetEnabledAsync(true),
                messageSources.RunAsync(_events, _shutdown.Token));
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
        {
            // 正常退出，停止横幅调度。
        }
    }

    private bool _restartRequested;

    protected override void OnExit(ExitEventArgs e)
    {
        _chatAlerts?.Dispose();
        PluginCatalog.Current.Stop();
        if (WorkMode.Registered) UnregisterHotKey(_hotkeyWindow, WorkHotkey);
        if (_hotkeyWindow != IntPtr.Zero) UnregisterHotKey(_hotkeyWindow, ClipboardHotkey);
        if (_savePreferences.IsEnabled) SavePreferences();
        _shutdown.Cancel();
        _events.Complete();
        if (_tray is not null)
        {
            _tray.Visible = false;
            _tray.ContextMenuStrip?.Dispose();
            _tray.Dispose();
        }
        _appIcon?.Dispose();
        _shutdown.Dispose();
        _instance?.Dispose();
        base.OnExit(e);
        if (_restartRequested && Environment.ProcessPath is { } path)
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = false });
    }

    private void OpenSettings()
    {
        if (_settings is null)
        {
            _settings = new SettingsWindow(_store, ApplySourcesAsync, _quotaAccounts, _quotas.Refresh,
                _preferences, ChangePreferences, _quotas.MetricsFor);
            _settings.ExitRequested += Shutdown;
            _settings.AgentReminderPreviewRequested += notice => _events.TryPublish(notice);
            _settings.OpenJiraCreateRequested += () => _openJiraCreate?.Invoke();
            if (MainWindow is IslandWindow island)
            {
                _settings.OpenJiraTasksRequested += island.OpenJiraTasksWindow;
                var settings = _settings;
                settings.UpdateDevices(island.Devices);
                island.DevicesChanged += settings.UpdateDevices;
                settings.Closed += (_, _) => island.DevicesChanged -= settings.UpdateDevices;
            }
            _settings.Closed += (_, _) => _settings = null;
            _settings.Show();
        }
        if (_settings.WindowState == WindowState.Minimized) _settings.WindowState = WindowState.Normal;
        _settings.Activate();
    }

    private void ApplyPreferences(IslandPreferences preferences)
    {
        SettingsRows.ApplyTheme(preferences);
        _preferences = preferences;
        _musicProvider.SetLyricsOptions(preferences.LyricsFolder, preferences.NeteaseOnlineLyrics, preferences.GeneralOnlineLyrics);
        if (MainWindow is IslandWindow island)
        {
            island.ApplyPreferences(preferences);
        }
    }

    private void ChangePreferences(IslandPreferences preferences)
    {
        ApplyPreferences(preferences);
        _settings?.SyncTheme(preferences);
        _savePreferences.Stop();
        _savePreferences.Start();
    }

    private void SavePreferences()
    {
        _savePreferences.Stop();
        try
        {
            _preferences.Save();
            _settings?.ShowPreferencesSaveError(null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _settings?.ShowPreferencesSaveError("更改已生效，但无法保存到本机。");
        }
    }

    private async Task ApplySourcesAsync(Dictionary<string, bool> sources)
    {
        if (_music is not null && _clipboard is not null && _systemMonitor is not null && _deviceBattery is not null)
        {
            try
            {
                await Task.WhenAll(
                    _music.SetEnabledAsync(SettingsStore.SourceEnabled(sources, MusicProvider.SourceId)),
                    _clipboard.SetEnabledAsync(SettingsStore.SourceEnabled(sources, ClipboardProvider.SourceId)),
                    _systemMonitor.SetEnabledAsync(SettingsStore.SourceEnabled(sources, SystemMonitorProvider.SourceId)),
                    _deviceBattery.SetEnabledAsync(SettingsStore.SourceEnabled(sources, DeviceBatteryProvider.SourceId)));
            }
            catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
            {
                // 应用正在退出。
            }
        }
    }
}
