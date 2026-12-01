using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using Island.App.Persistence;
using Island.Core.Events;

namespace Island.App.UI;

internal sealed class SettingsWindow : Window
{
    public Action? ShowMessageSettings { get; private set; }
    public Action? ShowCalendarSettings { get; private set; }
    public event Action? ExitRequested;
    public event Action? OpenJiraCreateRequested;
    public event Action? OpenJiraTasksRequested;
    private IslandPreferences _appearance = new();

    public void SyncTheme(IslandPreferences preferences)
    {
        _appearance = preferences;
        SettingsRows.ApplyTheme(preferences);
    }

    private void SystemThemeChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e) =>
        Dispatcher.InvokeAsync(() =>
        {
            if (_appearance.Skin == IslandSkin.System) SettingsRows.ApplyTheme(_appearance);
        });

    private readonly GeneralSettings _general;
    private readonly TextBlock _saveError = new() { Foreground = SettingsRows.Brush("#FF8890"),
        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10), Visibility = Visibility.Collapsed };

    public void UpdateDevices(IReadOnlyList<DeviceBattery> devices) => _general.UpdateDevices(devices);
    public void SyncDock(IslandPreferences preferences) => _general.SyncDock(preferences);
    public void ShowPreferencesSaveError(string? message)
    {
        _saveError.Text = message ?? "";
        _saveError.Visibility = message is null ? Visibility.Collapsed : Visibility.Visible;
    }

    public SettingsWindow(SettingsStore store, Func<Dictionary<string, bool>, Task> applySources,
        QuotaAccountStore quotaAccounts, Action refreshQuotas, IslandPreferences preferences, Action<IslandPreferences> applyPreferences,
        Func<Guid, IReadOnlyList<QuotaMetric>> metricsFor)
    {
        Title = "灵动岛设置";
        Width = Math.Min(1360, SystemParameters.WorkArea.Width * .95);
        Height = Math.Min(960, SystemParameters.WorkArea.Height * .92);
        MinWidth = 600;
        MinHeight = 380;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI");
        UseLayoutRounding = true;
        SyncTheme(preferences);
        SettingsRows.RegisterTheme(Resources);
        Background = SettingsRows.Canvas;
        Foreground = SettingsRows.Ink;
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/Island;component/UI/SettingsChrome.xaml", UriKind.Relative)
        });

        var content = new StackPanel();
        var status = new TextBlock { Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap };
        var startupStatus = new TextBlock { Margin = new Thickness(0, 10, 0, 0), Foreground = SettingsRows.Muted };
        var startup = new CheckBox { Content = "登录 Windows 时启动", Margin = new Thickness(0, 0, 0, 18) };
        try
        {
            startup.IsChecked = store.IsStartupEnabled();
            startup.Click += (_, _) =>
            {
                var enabled = startup.IsChecked == true;
                try
                {
                    store.SetStartupEnabled(enabled);
                    startupStatus.Text = enabled ? "已添加启动项。" : "已移除启动项。";
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or InvalidOperationException)
                {
                    startup.IsChecked = !enabled;
                    startupStatus.Text = "无法修改当前用户启动项。";
                }
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            startup.IsEnabled = false;
            startupStatus.Text = "无法读取当前用户的启动项。";
        }
        var startupPage = new StackPanel { Children = { SettingsRows.Row("开机自动启动", startup), startupStatus } };
        var exit = new Button { Content = "退出灵动岛" };
        exit.Click += (_, _) => ExitRequested?.Invoke();
        startupPage.Children.Add(SettingsRows.Row("关闭程序", exit));
        var sources = store.LoadSources();
        var toggles = new Dictionary<string, CheckBox>();
        foreach (var (id, label) in new (string, string)[]
        {
            ("music", "音乐"), ("notifications", "微信及企业微信通知"),
            ("files", "文件变动"), ("mail", "邮件"), ("tasks", "微软待办"),
            ("system-monitor", "系统监控（收起时常驻）"), ("device-battery", "设备电量")
        })
        {
            var toggle = new CheckBox
            {
                IsChecked = SettingsStore.SourceEnabled(sources, id),
                Content = label,
                Margin = new Thickness(0, 0, 0, 9)
            };
            toggles.Add(id, toggle);
            content.Children.Add(SettingsRows.Row(label, toggle));
        }
        var save = new Button
        {
            Content = "保存数据源设置",
            HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(12, 5, 12, 5),
            Margin = new Thickness(0, 8, 0, 0)
        };
        save.Click += async (_, _) =>
        {
            sources = store.LoadSources();
            foreach (var (id, toggle) in toggles)
            {
                sources[id] = toggle.IsChecked == true;
            }
            try
            {
                store.SaveSources(sources);
                await applySources(sources);
                status.Text = "已保存到本机。";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                status.Text = "保存失败，请检查本机配置目录的写入权限。";
            }
        };
        content.Children.Add(save);
        content.Children.Add(status);
        var general = _general = new GeneralSettings(preferences, applyPreferences);
        var sidebar = new StackPanel { Margin = new Thickness(8, 0, 8, 8) };
        var navigation = new List<(Button Button, string Keywords)>();
        var groups = new List<(Expander Group, StackPanel Items)>();
        Panel navigationTarget = sidebar;
        var heading = new TextBlock { FontSize = 27, FontWeight = FontWeights.SemiBold,
            Foreground = SettingsRows.Ink, Margin = new Thickness(0, 0, 0, 19) };
        var page = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch };
        var main = new DockPanel { Margin = new Thickness(22, 22, 10, 14) };
        DockPanel.SetDock(heading, Dock.Top);
        DockPanel.SetDock(_saveError, Dock.Top);
        main.Children.Add(heading);
        main.Children.Add(_saveError);
        main.Children.Add(page);
        void Category(string label, string glyph, FrameworkElement? icon = null)
        {
            var children = new StackPanel { Margin = new Thickness(5, 0, 0, 0) };
            var group = new Expander { Header = new StackPanel { Orientation = Orientation.Horizontal,
                    Children = { icon ?? SettingsRows.Icon(glyph, SettingsRows.Muted),
                        new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, FontSize = 14 } } },
                IsExpanded = true, Content = children,
                Foreground = SettingsRows.Ink, Margin = new Thickness(0, 0, 0, 12) };
            group.SetResourceReference(StyleProperty, "SettingsNavGroup");
            System.Windows.Automation.AutomationProperties.SetName(group, label);
            groups.Add((group, children));
            sidebar.Children.Add(group);
            navigationTarget = children;
        }
        Button AddPage(string title, string glyph, FrameworkElement body, string? section = null, string keywords = "")
        {
            var icon = SettingsRows.Icon(glyph);
            var name = new TextBlock { Text = title, FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
            var button = new Button
            {
                Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, name } }
            };
            System.Windows.Automation.AutomationProperties.SetName(button, title);
            button.SetResourceReference(StyleProperty, "SettingsNav");
            button.Click += (_, _) =>
            {
                foreach (var item in navigation) item.Button.Tag = item.Button == button ? "selected" : null;
                heading.Text = title;
                page.Content = body;
                if (section is not null) general.ShowSection(section);
            };
            navigation.Add((button, $"{title} {keywords}"));
            navigationTarget.Children.Add(button);
            return button;
        }
        var overview = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        var home = AddPage("概览", "\uE80F", new ScrollViewer { Content = overview, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            keywords: "首页");
        Category("基础", "\uE713");
        var basics = AddPage("常规", "\uE713", startupPage, keywords: "启动 开机 退出");
        var appearance = AddPage("外观", "\uE8A9", general, "外观", "主题 深色 浅色 皮肤 颜色 透明 圆角");
        AddPage("收起样式", "\uE8A9", general, "岛体外观", "刘海 胶囊 形状 缩放 位置");
        AddPage("展开外观", "\uE740", general, "展开外观", "功能页 标签 排序 小红书");
        AddPage("显示器与时钟", "\uE7F4", general, "岛体显示", "屏幕 时钟 时间 歌词");
        AddPage("窗口行为", "\uE737", general, "窗口行为", "置顶 全屏 避让 鼠标 任务栏 开合动画 展开 收起 弹簧");
        Category("功能", "\uE80A");
        var data = AddPage("数据源", "\uE90F", new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            keywords: "音乐 电量 系统监控");
        var todo = AddPage("待办", "\uE9D5", ActivityPanel.Settings("待办"), keywords: "日历 笔记 番茄钟 提醒");
        var calendar = AddPage("日历", "\uE787", CalendarSettings.Build(), keywords: "日程 订阅 ICS 会前提醒 农历");
        ShowCalendarSettings = () => calendar.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var messages = AddPage("消息", "\uEA8F", ActivityPanel.MessageSettings(), keywords: "QQ 微信 企业微信 邮箱 IMAP 通知 飞书 钉钉 TIM Telegram Discord WhatsApp");
        ShowMessageSettings = () => messages.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var clipboard = AddPage("剪贴板与文件", "\uE77F", ClipboardSettings.Build(store, applySources), keywords: "文件中转 图片 快捷键");
        var batteries = AddPage("显示与设备", "\uE850", new ScrollViewer
        {
            Content = general.BatteryAppearance, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        });
        general.OpenBatterySettings += () => batteries.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Category("AI Agent", "\uE99A");
        var agent = AddPage("AI 会话", "\uE8BD", ActivityPanel.AgentSettings(), keywords: "Codex Claude Orca 审批 钩子 权限 提示音");
        var quota = AddPage("AI 额度", "\uE9D9", new QuotaSettingsPanel(quotaAccounts, refreshQuotas, metricsFor, general.QuotaAppearance),
            keywords: "配额 用量 账户 DeepSeek WorkBuddy");
        var jiraIcon = PanelIcons.Jira("SettingsInk");
        jiraIcon.Margin = new Thickness(0, 0, 7, 0);
        Category("Jira", "", jiraIcon);
        AddPage("基础配置", "\uE713", JiraSettings.Build(), keywords: "Jira 用户名 密码 连接");
        var openJiraCreate = JiraSettings.ActionButton("打开建单", "\uE8A5");
        openJiraCreate.Click += (_, _) => OpenJiraCreateRequested?.Invoke();
        AddPage("建单", "\uE8A5", new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new StackPanel { Children = { SettingsRows.Row("创建开发任务或子任务", openJiraCreate), new JiraFieldSettings(true) } } },
            keywords: "Jira 新建 工单 字段 默认值");
        var openJiraTasks = JiraSettings.ActionButton("打开任务列表", "\uE8A9");
        openJiraTasks.Click += (_, _) => OpenJiraTasksRequested?.Invoke();
        AddPage("任务列表", "\uE8A9", new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new StackPanel { Children = { SettingsRows.Row("查询 Jira 任务", openJiraTasks), new JiraFieldSettings(false) } } },
            keywords: "Jira 搜索 筛选 开发人 工单 字段 默认值");
        navigationTarget = sidebar;
        var updates = AddPage("版本与更新", "\uE895", new ReleaseSettings(() => ExitRequested?.Invoke()), keywords: "下载 检查更新 安装");
        SettingsOverview.Build(overview,
            [
                ("岛体外观", "切换主题，调整颜色、透明度和圆角。", "\uE8A9", "#87CFF4", appearance),
                ("登录时启动", "管理 Windows 登录启动项。", "\uE7E8", "#A9C2E2", basics),
                ("版本与更新", "查看当前版本和可用更新。", "\uE895", "#AEACF5", updates)
            ],
            [
                ("待办与日历", "按日期管理任务，记录笔记和专注时长。", "\uE8EF", "#6CD8AE", todo),
                ("数据源", "配置音乐、系统监控和设备电量。", "\uE90F", "#EF9BBE", data),
                ("剪贴板与文件", "管理复制历史、快捷键和文件中转。", "\uE77F", "#F0C477", clipboard),
                ("消息", "设置微信、企业微信、QQ 和邮箱通知。", "\uEA8F", "#84D597", messages),
                ("AI 会话", "管理会话来源、岛上提醒和审批。", "\uE8BD", "#F5AB75", agent),
                ("AI 额度", "配置账号、额度环和固定显示。", "\uE9D9", "#87CFF4", quota),
                ("显示与设备", "设置设备电量及其显示方式。", "\uE850", "#93CCC8", batteries)
            ]);
        var search = new TextBox { Margin = new Thickness(10, 10, 10, 7), ToolTip = "搜索设置（Ctrl+F）" };
        System.Windows.Automation.AutomationProperties.SetName(search, "搜索设置");
        var placeholder = new TextBlock { Text = "搜索设置", Foreground = SettingsRows.Muted,
            Margin = new Thickness(44, 3, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        var magnifier = SettingsRows.Icon("\uE721", SettingsRows.Muted);
        magnifier.Margin = new Thickness(20, 3, 0, 0);
        magnifier.HorizontalAlignment = HorizontalAlignment.Left;
        magnifier.IsHitTestVisible = false;
        search.Padding = new Thickness(33, 4, 8, 4);
        var searchBox = new Grid { Children = { search, magnifier, placeholder } };
        var empty = new TextBlock { Text = "没有匹配的设置", Margin = new Thickness(12), Foreground = SettingsRows.Muted,
            Visibility = Visibility.Collapsed };
        sidebar.Children.Add(empty);
        search.TextChanged += (_, _) =>
        {
            var query = search.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            placeholder.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            foreach (var item in navigation)
                item.Button.Visibility = query.All(word => item.Keywords.Contains(word, StringComparison.OrdinalIgnoreCase))
                    ? Visibility.Visible : Visibility.Collapsed;
            foreach (var (group, children) in groups)
            {
                group.Visibility = children.Children.OfType<Button>().Any(button => button.Visibility == Visibility.Visible)
                    ? Visibility.Visible : Visibility.Collapsed;
                if (query.Length > 0 && group.Visibility == Visibility.Visible) group.IsExpanded = true;
            }
            empty.Visibility = navigation.Any(item => item.Button.Visibility == Visibility.Visible)
                ? Visibility.Collapsed : Visibility.Visible;
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { search.Focus(); search.SelectAll(); e.Handled = true; }
            else if (e.Key == Key.Escape && search.IsKeyboardFocusWithin) { search.Clear(); e.Handled = true; }
            else if (e.Key == Key.Enter && search.IsKeyboardFocusWithin &&
                     navigation.FirstOrDefault(item => item.Button.Visibility == Visibility.Visible).Button is { } match)
            { match.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); e.Handled = true; }
        };
        var railContent = new DockPanel();
        DockPanel.SetDock(searchBox, Dock.Top);
        railContent.Children.Add(searchBox);
        railContent.Children.Add(new ScrollViewer { Content = sidebar, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var rail = new Border { Width = 232, BorderBrush = SettingsRows.Rule, BorderThickness = new Thickness(1),
            Margin = new Thickness(8), CornerRadius = new CornerRadius(12), Background = SettingsRows.Surface,
            Child = railContent };
        DockPanel.SetDock(rail, Dock.Left);
        Content = new DockPanel
        {
            Background = SettingsRows.Canvas,
            Children = { rail, main }
        };
        home.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += SystemThemeChanged;
        Closed += (_, _) => Microsoft.Win32.SystemEvents.UserPreferenceChanged -= SystemThemeChanged;
        Closing += (_, _) => general.Flush();
    }
}
