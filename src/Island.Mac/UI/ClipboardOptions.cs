using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Island.App.Persistence;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private Window? _historyWindow;
    private readonly Dictionary<string, DateTimeOffset> _copiedAt = Load<Dictionary<string, DateTimeOffset>>("clipboard-times.json") ?? [];
    private DateTimeOffset _nextExpiry;

    private void ExpireClipboard(DateTimeOffset now)
    {
        if (_prefs.ClearMinutes <= 0 || now < _nextExpiry) return;
        _nextExpiry = now.AddMinutes(1);
        foreach (var clip in _clipboard) _copiedAt.TryAdd(clip, now);
        if (_clipboard.RemoveAll(clip => !_clipboardPinned.Contains(clip) && _copiedAt[clip].AddMinutes(_prefs.ClearMinutes) <= now) == 0) return;
        SaveClipboard();
        if (_expanded && _page == "剪贴板") ShowClipboard();
        _historyWindow?.Close();
    }

    private void AddShortcut(bool meeting)
    {
        string Caption() => meeting ? _prefs.JoinKey?.ToString() ?? "设置快捷键" : _prefs.PasteKey?.ToString() ?? "⌃⌥V";
        var record = new Button { Content = Caption() };
        bool recording = false;
        void Reset() { recording = false; record.Content = Caption(); }
        void Change(MacAgentHotKeys.Shortcut? key)
        {
            var previous = _prefs;
            _prefs = meeting ? previous with { JoinKey = key } : previous with { PasteKey = key, ClipboardShortcut = true };
            RefreshAgentHotKeys();
            bool conflict = meeting ? key != null && _agentHotKeys?.MeetingRegistered != true :
                (_prefs.Clipboard || _richClipboard) && _agentHotKeys?.ClipboardRegistered != true;
            if (conflict || (_prefs.JoinKey != null && _prefs.ClipboardShortcut && _prefs.JoinKey == (_prefs.PasteKey ?? new MacAgentHotKeys.Shortcut("V",6144))))
            {
                _prefs = previous;
                RefreshAgentHotKeys();
                SettingsFeedback("无法注册此快捷键，请更换组合。");
            }
            else SavePreferences();
            Reset();
        }
        record.Click += (_, _) => { recording = true; record.Focus(); record.Content = "请按组合键"; };
        record.LostFocus += (_, _) => Reset();
        record.KeyDown += (_, e) =>
        {
            if (!recording) return;
            e.Handled = true;
            if (e.Key == Key.Escape) { Reset(); return; }
            if (e.Key is not (>= Key.A and <= Key.Z or >= Key.D0 and <= Key.D9)) return;
            var mods = e.KeyModifiers;
            uint flags = (mods.HasFlag(KeyModifiers.Meta) ? 256u : 0) | (mods.HasFlag(KeyModifiers.Control) ? 4096u : 0)
                | (mods.HasFlag(KeyModifiers.Alt) ? 2048u : 0);
            if (flags == 0) return;
            if (mods.HasFlag(KeyModifiers.Shift)) flags |= 512;
            Change(new MacAgentHotKeys.Shortcut(e.Key.ToString()[^1..], flags));
        };
        AddSettingsRow(meeting ? "一键加入当前会议" : "打开剪贴板", Row(record, Flat(meeting ? "清除" : "恢复默认", () => Change(null))));
    }

    private void ClipboardPreferences()
    {
        void Update(MacPreferences prefs) { _prefs = prefs; SavePreferences(); }
        AddSettingsToggle("记录图片", _prefs.RecordImages, value => Update(_prefs with { RecordImages = value }));
        AddSettingsToggle("图片、文件与富文本仅保留本次运行", _prefs.SessionOnly, value =>
        {
            Update(_prefs with { SessionOnly = value });
            SaveRich();
        });
        AddSettingsToggle("收藏置顶", _prefs.PinFirst, value => Update(_prefs with { PinFirst = value }));
        AddSettingsSlider("自动清理未收藏文本（分钟，0 关闭）", 0, 1440, _prefs.ClearMinutes, value => Update(_prefs with { ClearMinutes = value }), 15);
        SettingsSection("快捷键");
        AddSettingsToggle("启用剪贴板快捷键", _prefs.ClipboardShortcut, value =>
        {
            Update(_prefs with { ClipboardShortcut = value });
            RefreshAgentHotKeys();
        });
        AddShortcut(false);
        SettingsSection("独立窗口");
        AddSettingsToggle("点击剪贴板时弹出窗口", _prefs.SeparateClipboard, value => Update(_prefs with { SeparateClipboard = value }));
        AddSettingsToggle("在鼠标附近打开", _prefs.NearCursor, value => Update(_prefs with { NearCursor = value }));
        AddSettingsToggle("选中后自动粘贴（需要辅助功能权限）", _prefs.AutoPaste, value => Update(_prefs with { AutoPaste = value }));
        AddSettingsSlider("显示条数", 3, 20, _prefs.VisibleClips, value => Update(_prefs with { VisibleClips = value }));
        AddSettingsToggle("启用文件中转", _prefs.Shelf, value => Update(_prefs with { Shelf = value }));
    }

    private async void OpenClipboardHistory()
    {
        if (!_prefs.SeparateClipboard) { Reveal("剪贴板"); return; }
        if (_historyWindow != null) { _historyWindow.Activate(); return; }
        var target = MacAgentPlatform.ForegroundPid();
        var search = new TextBox { Watermark = "搜索剪贴板" };
        var rows = new StackPanel();
        var layout = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(search, Dock.Top);
        layout.Children.Add(search);
        layout.Children.Add(new ScrollViewer { Content = rows });
        var window = new Window { Title = "剪贴板", Width = 440, Height = 78 + _prefs.VisibleClips * 38,
            Topmost = true, Content = layout, WindowStartupLocation = WindowStartupLocation.CenterScreen };
        _historyWindow = window;
        window.Closed += (_, _) => _historyWindow = null;
        async Task AfterCopy()
        {
            window.Close();
            if (!_prefs.AutoPaste || target <= 0 || target == Environment.ProcessId) return;
            await Task.Delay(180);
            if (MacAgentPlatform.ForegroundPid() == target)
                await MacServices.AppleScript("tell application \"System Events\" to keystroke \"v\" using command down");
        }
        void Filter()
        {
            rows.Children.Clear();
            RenderRichClipboard(rows, "全部", search.Text ?? "", Filter, AfterCopy);
            foreach (var value in ClipboardValues().Where(value => value.Contains(search.Text ?? "", StringComparison.OrdinalIgnoreCase)))
            {
                rows.Children.Add(ActionButton(value.Length > 65 ? value[..65] + "…" : value, async () =>
                {
                    if (window.Clipboard is not { } clipboard) return;
                    await clipboard.SetTextAsync(value);
                    await AfterCopy();
                }));
            }
        }
        search.TextChanged += (_, _) => Filter();
        window.KeyDown += (_, e) => { if (e.Key == Key.Escape) window.Close(); };
        Filter();
        if (_prefs.NearCursor && OperatingSystem.IsMacOS())
        {
            try
            {
                var coords = await MacServices.Run("/usr/bin/osascript", "-l", "JavaScript", "-e",
                    "ObjC.import('CoreGraphics'); var p=$.CGEventGetLocation($.CGEventCreate(null)); [Math.round(p.x),Math.round(p.y)].join(',')");
                var parts = coords.Trim().Split(',');
                var point = new PixelPoint(int.Parse(parts[0]), int.Parse(parts[1]));
                if (Screens.ScreenFromPoint(point) is { } screen)
                {
                    var area = screen.WorkingArea;
                    window.WindowStartupLocation = WindowStartupLocation.Manual;
                    window.Position = new PixelPoint(Math.Clamp(point.X, area.X, Math.Max(area.X, area.Right - (int)window.Width)),
                        Math.Clamp(point.Y, area.Y, Math.Max(area.Y, area.Bottom - (int)window.Height)));
                }
            }
            catch (Exception) { window.WindowStartupLocation = WindowStartupLocation.CenterScreen; }
        }
        window.Show();
        search.Focus();
    }

    private IEnumerable<string> ClipboardValues() => (_prefs.PinFirst ? _clipboardPinned.Concat(_clipboard) : _clipboard.Concat(_clipboardPinned)).Distinct();
}
