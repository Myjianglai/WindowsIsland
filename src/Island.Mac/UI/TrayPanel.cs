using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using System.Diagnostics;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private Window? _trayPanel;

    internal void OpenControlPanel()
    {
        if (_trayPanel is { } current) { current.Close(); return; }
        var panel = BuildControlPanel();
        _trayPanel = panel;
        panel.Closed += (_, _) => _trayPanel = null;
        panel.Deactivated += (_, _) => panel.Close();
        panel.KeyDown += (_, args) => { if (args.Key == Key.Escape) panel.Close(); };
        panel.Show();
        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        if (screen is { } monitor)
        {
            var area = monitor.WorkingArea;
            panel.Position = new PixelPoint(area.Right - (int)Math.Round(panel.Width * panel.DesktopScaling) - 12, area.Y + 8);
        }
        panel.Activate();
    }

    private Window BuildControlPanel()
    {
        var panel = new Window { Title = "灵动岛控制面板", Width = 356, SizeToContent = SizeToContent.Height,
            CanResize = false, ShowInTaskbar = false, Topmost = true, SystemDecorations = SystemDecorations.None,
            Background = Brushes.Transparent, TransparencyLevelHint = [WindowTransparencyLevel.Transparent] };
        Button Run(string name, Control content, Action action)
        {
            var button = Button("", () => { panel.Close(); action(); });
            button.Content = content;
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            AutomationProperties.SetName(button, name);
            ToolTip.SetTip(button, name);
            return button;
        }
        Control Tile(string page, string icon, string hint) => new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center,
            Children = { LibraryIcon(icon), Text(page, 14), Muted(hint, 11) } };
        var title = new DockPanel { Margin = new Thickness(0,0,0,10) };
        var settings = Run("设置", LibraryIcon("setting"), OpenSettings);
        DockPanel.SetDock(settings, Dock.Right); title.Children.Add(settings);
        title.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
            Children = { Text("Mac 灵动岛",16), Muted("v" + MacReleaseUpdates.Current,11) } });
        var tiles = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*") };
        var show = Run("显示或隐藏灵动岛", Tile("灵动岛", ModuleIcon("首页"), IsVisible ? "显示中" : "已隐藏"), () =>
        { if (IsVisible) Hide(); else { Show(); ShowCompact(); } });
        show.Classes.Add("primary");
        show.Background=SolidColorBrush.Parse("#1678B7");
        tiles.Children.Add(show);
        var calendar = Run("日历", Tile("日历", ModuleIcon("日历"), "查看日程"), () => Reveal("日历"));
        Grid.SetColumn(calendar,1); tiles.Children.Add(calendar);
        var clipboard = Run("剪贴板", Tile("剪贴板", ModuleIcon("剪贴板"), "查看记录"), () => { Show(); OpenClipboardHistory(); });
        Grid.SetColumn(clipboard,2); tiles.Children.Add(clipboard);
        var shortcuts = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,*,*,*,*,*") };
        shortcuts.Children.Add(Muted("打开",11));
        int index = 1;
        foreach (var page in new[] { "首页", "待办", "日历", "文件", "AI 会话", "消息" })
        {
            string target = page;
            var button = Run(page, LibraryIcon(ModuleIcon(page)), () => Reveal(target));
            button.Classes.Add("flat"); button.Padding = new Thickness(7); button.Margin = new Thickness(1);
            Grid.SetColumn(button,index++); shortcuts.Children.Add(button);
        }
        var content = new StackPanel { Spacing = 8, Children = { title, tiles, Card(shortcuts) } };
        var status = Muted("",11);
        void Toggle(string label, bool enabled, Action<bool> apply, bool available = true)
        {
            var toggle = new ToggleSwitch { IsChecked = enabled, OnContent = null, OffContent = null,
                IsEnabled = available, HorizontalAlignment = HorizontalAlignment.Right };
            AutomationProperties.SetName(toggle,label);
            bool updating = false;
            toggle.IsCheckedChanged += (_, _) =>
            {
                if (updating) return;
                bool next = toggle.IsChecked == true;
                try { apply(next); enabled = next; status.Text = ""; }
                catch (Exception error) { updating = true; toggle.IsChecked = enabled; updating = false; status.Text = FriendlyError(error); }
            };
            content.Children.Add(SettingRow(label,toggle));
        }
        Toggle("全屏应用勿扰",_prefs.HideFullscreen,v=>{_prefs=_prefs with{HideFullscreen=v};SavePreferences();});
        Toggle("记录剪贴板",_prefs.Clipboard,v=>{_prefs=_prefs with{Clipboard=v};SavePreferences();RefreshAgentHotKeys();});
        bool startup = false;
        if (!_previewMode && MacLoginItem.Available) { try { startup = MacLoginItem.Status() is "已启用" or "等待系统批准"; } catch { } }
        Toggle("开机自启",startup,v=>MacLoginItem.SetEnabled(v),!_previewMode && MacLoginItem.Available);
        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var (caption, action) in new (string,Action)[] { ("重置位置",ResetIslandPosition), ("重启",RestartIsland),
            ("退出",()=> (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown()) })
        { var button = Run(caption,Text(caption,12),action); button.Classes.Add("flat"); footer.Children.Add(button); }
        content.Children.Add(new Border { Height = 1, Background = (IBrush)Application.Current!.Resources["IslandEdge"]! });
        content.Children.Add(footer);
        content.Children.Add(status);
        panel.Content = Card(content, true);
        ((Border)panel.Content).Padding = new Thickness(14);
        Resource((Border)panel.Content,Border.BackgroundProperty,"IslandSurface");
        return panel;
    }

    private void RestartIsland()
    {
        if (_previewMode) return;
        var executable = Environment.ProcessPath;
        if (executable is null || !executable.Contains(".app/Contents/MacOS/",StringComparison.Ordinal))
        { OpenSettings("常规"); SettingsFeedback("请从打包的 Island.app 启动后重启。"); return; }
        var bundle = executable[..(executable.IndexOf(".app/Contents/MacOS/",StringComparison.Ordinal) + 4)];
        var start = new ProcessStartInfo("/bin/sh") { UseShellExecute = false };
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add("while kill -0 \"$1\" 2>/dev/null; do sleep 0.2; done; exec /usr/bin/open -n -- \"$2\"");
        start.ArgumentList.Add("island-restart");
        start.ArgumentList.Add(Environment.ProcessId.ToString()); start.ArgumentList.Add(bundle);
        using var process = Process.Start(start) ?? throw new IOException("无法启动重启程序。");
        (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
    }
}
