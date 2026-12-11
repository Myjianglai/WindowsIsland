using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Island.App.Persistence;
using Island.App.Providers;

namespace Island.App.UI;

internal sealed record ClipboardOptions(bool Images = true, int Keep = 30, int Visible = 8,
    bool Separate = true, bool Shortcut = true, Key Key = Key.W,
    ModifierKeys Modifiers = ModifierKeys.Control | ModifierKeys.Shift, int ClearMinutes = 0, bool Shelf = true,
    bool AutoPaste = true, bool NearCursor = false, bool PinFirst = true, bool RichSessionOnly = false);

internal static class ClipboardSettings
{
    public static ClipboardOptions Options { get; private set; } = Load();
    public static bool Enabled { get; private set; } = SettingsStore.SourceEnabled(new SettingsStore().LoadSources(), ClipboardProvider.SourceId);
    public static event Action? Changed;
    public static void SyncEnabled(bool enabled)
    {
        if (Enabled == enabled) return;
        Enabled = enabled;
        Changed?.Invoke();
    }
    public static Func<ClipboardOptions, bool>? BindShortcut;

    private static ClipboardOptions Load()
    {
        try { return LocalDataStore.ReadProtected<ClipboardOptions>("clipboard-options.bin") ?? new(); }
        catch (Exception) { return new(); }
    }

    public static FrameworkElement Build(SettingsStore store, Func<System.Collections.Generic.Dictionary<string, bool>, System.Threading.Tasks.Task> apply)
    {
        var tabs = new TabControl();
        tabs.SetResourceReference(FrameworkElement.StyleProperty, "SettingsPageTabs");
        StackPanel AddTab(string title)
        {
            var body = new StackPanel { Margin = new Thickness(0, 14, 8, 0) };
            tabs.Items.Add(new TabItem { Header = title, Content = new ScrollViewer
            {
                Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            } });
            return body;
        }
        var opening = AddTab("打开与粘贴");
        var history = AddTab("历史记录");
        var shelf = AddTab("文件中转");
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = SettingsRows.Muted };
        bool Save(ClipboardOptions next)
        {
            var previous = Options;
            if ((next.Shortcut != previous.Shortcut || next.Key != previous.Key || next.Modifiers != previous.Modifiers) &&
                BindShortcut?.Invoke(next) == false)
            { status.Text = "这个快捷键无法注册"; return false; }
            try
            {
                LocalDataStore.WriteProtected("clipboard-options.bin", next);
                Options = next;
                Changed?.Invoke();
                status.Text = "已保存";
                return true;
            }
            catch (Exception) { BindShortcut?.Invoke(previous); status.Text = "无法保存剪贴板设置"; return false; }
        }
        void Toggle(Panel panel, string title, bool value, Func<bool, ClipboardOptions> update)
        {
            var box = new CheckBox { IsChecked = value };
            box.Click += (_, _) =>
            {
                bool selected = box.IsChecked == true;
                if (!Save(update(selected))) box.IsChecked = !selected;
            };
            panel.Children.Add(SettingsRows.Row(title, box, grouped: true));
        }
        void Stepper(Panel panel, string title, int min, int max, Func<int> read, Func<int, ClipboardOptions> update)
        {
            var value = new TextBlock { Text = read().ToString(), Margin = new Thickness(10, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            var controls = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (int delta in new[] { -1, 1 })
            {
                var button = new Button { Content = delta < 0 ? "−" : "+", Width = 28, Padding = new Thickness(0, 4, 0, 4) };
                button.Click += (_, _) => { Save(update(Math.Clamp(read() + delta, min, max))); value.Text = read().ToString(); };
                if (delta > 0) controls.Children.Add(value);
                controls.Children.Add(button);
            }
            panel.Children.Add(SettingsRows.Row(title, controls, grouped: true));
        }
        var historyGroup = SettingsRows.Group(history, "记录与保留");
        var enabled = new CheckBox { IsChecked = SettingsStore.SourceEnabled(store.LoadSources(), ClipboardProvider.SourceId) };
        enabled.Click += async (_, _) =>
        {
            try
            {
                var sources = store.LoadSources();
                sources[ClipboardProvider.SourceId] = enabled.IsChecked == true;
                store.SaveSources(sources);
                await apply(sources);
                SyncEnabled(enabled.IsChecked == true);
                if (Enabled && BindShortcut?.Invoke(Options) == false)
                    status.Text = "快捷键已被占用，请更换组合键";
            }
            catch (Exception) { status.Text = "无法更新剪贴板数据源"; }
        };
        historyGroup.Children.Add(SettingsRows.Row("启用剪贴板历史", enabled, grouped: true));
        Toggle(historyGroup, "记录图片", Options.Images, x => Options with { Images = x });
        Toggle(historyGroup, "新图片、文件和富文本仅保留本次运行", Options.RichSessionOnly,
            x => Options with { RichSessionOnly = x });
        Stepper(historyGroup, "最多保存几条", 1, 100, () => Options.Keep, x => Options with { Keep = x });
        Toggle(historyGroup, "收藏的条目置顶", Options.PinFirst, x => Options with { PinFirst = x });
        var shortcuts = SettingsRows.Group(opening, "全局快捷键");
        Toggle(shortcuts, "启用剪贴板快捷键", Options.Shortcut, x => Options with { Shortcut = x });
        string Caption() => $"{Options.Modifiers.ToString().Replace(", ", "+")}+{Options.Key}";
        var shortcut = new Button { Content = Caption() };
        bool capture = false;
        shortcut.Click += (_, _) => { capture = true; shortcut.Content = "按下组合键，Esc 取消"; };
        shortcut.LostKeyboardFocus += (_, _) => { capture = false; shortcut.Content = Caption(); };
        shortcut.PreviewKeyDown += (_, e) =>
        {
            if (!capture) return;
            e.Handled = true;
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key != Key.Escape)
            {
                if (key is >= Key.LeftShift and <= Key.RightAlt or Key.LWin or Key.RWin ||
                    Keyboard.Modifiers == ModifierKeys.None) return;
                Save(Options with { Key = key, Modifiers = Keyboard.Modifiers });
            }
            capture = false;
            shortcut.Content = Caption();
        };
        shortcuts.Children.Add(SettingsRows.Row("打开独立剪贴板窗口", shortcut, grouped: true));
        var window = SettingsRows.Group(opening, "窗口与粘贴");
        Toggle(window, "点击岛上剪贴板时弹出窗口", Options.Separate, x => Options with { Separate = x });
        Toggle(window, "在鼠标附近打开独立窗口", Options.NearCursor, x => Options with { NearCursor = x });
        Toggle(window, "独立窗口选中后自动粘贴", Options.AutoPaste, x => Options with { AutoPaste = x });
        Stepper(window, "独立窗口显示条数", 1, 10, () => Options.Visible, x => Options with { Visible = x });
        var files = SettingsRows.Group(shelf, "暂存与清理");
        Toggle(files, "启用文件中转", Options.Shelf, x => Options with { Shelf = x });
        int[] expiry = [0, 5, 30, 60, 1440];
        var clear = new ComboBox { ItemsSource = new[] { "从不", "5 分钟", "30 分钟", "1 小时", "1 天" },
            SelectedIndex = Math.Max(0, Array.IndexOf(expiry, Options.ClearMinutes)) };
        clear.SelectionChanged += (_, _) =>
        {
            if (clear.SelectedIndex >= 0 && expiry[clear.SelectedIndex] != Options.ClearMinutes &&
                !Save(Options with { ClearMinutes = expiry[clear.SelectedIndex] }))
                clear.SelectedIndex = Math.Max(0, Array.IndexOf(expiry, Options.ClearMinutes));
        };
        files.Children.Add(SettingsRows.Row("自动清理", clear, grouped: true));
        tabs.SelectionChanged += (_, e) => { if (e.OriginalSource == tabs) status.Text = ""; };
        DockPanel.SetDock(status, Dock.Bottom);
        return new DockPanel { Children = { status, tabs } };
    }
}
