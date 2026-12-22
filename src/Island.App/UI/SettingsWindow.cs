using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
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
    public Action? ShowUpdateSettings { get; private set; }
    public Action? DownloadUpdate { get; private set; }
    public Action? ShowMessageSettings { get; private set; }
    public Action? AddQuotaAccount { get; private set; }
    internal Action<Reimbursement.Target>? ShowClaimSettings { get; private set; }
    internal Action<PluginItem>? ShowPluginSettings { get; private set; }
    public Action? ShowCalendarSettings { get; private set; }
    public event Action? ExitRequested;
    public event Action? OpenJiraCreateRequested;
    public event Action? OpenJiraTasksRequested;
    public event Action<IslandEvent>? AgentReminderPreviewRequested;
    private IslandPreferences _appearance = new();

    public void SyncTheme(IslandPreferences preferences)
    {
        _appearance = preferences;
        SettingsRows.ApplyTheme(preferences);
        SyncTitleBar();
    }

    private void SystemThemeChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e) =>
        Dispatcher.InvokeAsync(() =>
        {
            if (_appearance.Skin == IslandSkin.System) SyncTheme(_appearance);
            else SyncTitleBar();
        });

    private void SyncTitleBar() =>
        WindowTitleBar.Apply(this, SettingsRows.Canvas.Color, SettingsRows.Ink.Color);

    private readonly GeneralSettings _general;
    private readonly TextBlock _saveError = new() { Foreground = SettingsRows.Brush("#FF8890"),
        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10), Visibility = Visibility.Collapsed };

    private static FrameworkElement BuildFeedbackPage(bool showGitHub)
    {
        var status = SettingsCards.Note("在浏览器登录对应平台后，可以报告问题或提交功能建议。");
        System.Windows.Automation.AutomationProperties.SetLiveSetting(status, System.Windows.Automation.AutomationLiveSetting.Polite);
        var gitlab = IssueCard("GitLab", "公司仓库 · 需有项目访问权限", Island.Core.SettingsIconPaths.WorkbenchIcon,
            "https://gitlab.hd123.com/jianglai/island/-/issues/new");
        if (!showGitHub) return SettingsCards.Page(gitlab, status);
        var github = IssueCard("GitHub", "公开仓库 · 请勿提交内部信息或敏感数据", Island.Core.SettingsIconPaths.DiscussionIcon,
            "https://github.com/Myjianglai/WindowsIsland/issues/new");
        return SettingsCards.Page(SettingsCards.CardPair(gitlab, github, 580), status);

        Border IssueCard(string platform, string detail, string icon, string url)
        {
            var button = SettingsCards.PrimaryButton($"在 {platform} 新建 Issue");
            button.HorizontalAlignment = HorizontalAlignment.Left;
            button.Click += (_, _) =>
            {
                try
                {
                    using var opened = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                    status.Text = "请在浏览器中填写并提交反馈。";
                }
                catch (Win32Exception)
                {
                    status.Text = $"无法打开浏览器，请在浏览器中访问 {url}";
                }
            };
            return SettingsCards.Card(new StackPanel { Children = { SettingsCards.SectionHeader(platform, detail, icon), button } });
        }
    }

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
        Width = Math.Min(1200, SystemParameters.WorkArea.Width * .95);
        Height = Math.Min(880, SystemParameters.WorkArea.Height * .92);
        MinWidth = 650;
        MinHeight = 380;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI");
        UseLayoutRounding = true;
        SyncTheme(preferences);
        SourceInitialized += (_, _) => SyncTitleBar();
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
        const string feedbackFile = "show-github-feedback.bin";
        var publicFeedback = new CheckBox();
        var feedbackStatus = SettingsCards.Note("");
        feedbackStatus.Visibility = Visibility.Collapsed;
        try { publicFeedback.IsChecked = LocalDataStore.ReadProtected<bool>(feedbackFile); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException or System.Text.Json.JsonException)
        {
            feedbackStatus.Text = "无法读取反馈设置，已仅显示 GitLab。";
            feedbackStatus.Visibility = Visibility.Visible;
        }
        var feedback = new ContentControl
        {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Content = BuildFeedbackPage(publicFeedback.IsChecked == true)
        };
        publicFeedback.Click += (_, _) =>
        {
            bool enabled = publicFeedback.IsChecked == true;
            try { LocalDataStore.WriteProtected(feedbackFile, enabled); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
            {
                publicFeedback.IsChecked = !enabled;
                feedbackStatus.Text = "无法保存反馈设置，请重试。";
                feedbackStatus.Visibility = Visibility.Visible;
                return;
            }
            feedbackStatus.Visibility = Visibility.Collapsed;
            feedback.Content = BuildFeedbackPage(enabled);
        };
        startupPage.Children.Add(SettingsRows.Row("显示 GitHub 公开反馈入口", publicFeedback));
        startupPage.Children.Add(feedbackStatus);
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
        var sidebar = new StackPanel { Margin = new Thickness(12, 0, 10, 8) };
        var pinnedNavigation = new StackPanel { Margin = new Thickness(12, 6, 10, 0) };
        var navigation = new List<(Button Button, string Keywords)>();
        var groups = new List<(Expander Group, StackPanel Items)>();
        Panel navigationTarget = sidebar;
        string? category = null;
        var breadcrumb = new TextBlock { Foreground = SettingsRows.Muted, FontSize = 12, FontWeight = FontWeights.Medium };
        var heading = new TextBlock { FontSize = 28, FontWeight = FontWeights.SemiBold,
            Foreground = SettingsRows.Ink, Margin = new Thickness(0, 3, 0, 0) };
        var page = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch, Margin = new Thickness(26, 18, 18, 12) };
        var plugins = new PluginSettingsPage();
        var titleContent = new Grid { Children = { new StackPanel { Children = { breadcrumb, heading, _saveError } }, plugins.Actions } };
        var titleBar = new Border { BorderBrush = SettingsRows.Rule, BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(26, 16, 22, 14), Child = titleContent };
        var main = new DockPanel();
        DockPanel.SetDock(titleBar, Dock.Top);
        main.Children.Add(titleBar);
        main.Children.Add(page);
        void Category(string label, string glyph, FrameworkElement? icon = null)
        {
            category = label;
            var children = new StackPanel();
            var symbol = icon ?? SettingsIcons.Create(glyph, SettingsRows.Muted);
            symbol.Margin = new Thickness(0, 0, 8, 0);
            var group = new Expander { Header = new StackPanel { Orientation = Orientation.Horizontal,
                    Children = { symbol,
                        new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, FontSize = 12,
                            FontWeight = FontWeights.SemiBold } } },
                IsExpanded = true, Content = children,
                Foreground = SettingsRows.Muted, Margin = new Thickness(0, 4, 0, 10) };
            group.SetResourceReference(StyleProperty, "SettingsNavGroup");
            System.Windows.Automation.AutomationProperties.SetName(group, label);
            groups.Add((group, children));
            sidebar.Children.Add(group);
            navigationTarget = children;
        }
        Button AddPage(string title, string glyph, FrameworkElement body, string? section = null, string keywords = "")
        {
            var icon = SettingsIcons.Create(glyph);
            icon.Margin = new Thickness(0, 0, 8, 0);
            string? parent = category;
            var name = new TextBlock { Text = title, FontSize = 14, Foreground = SettingsRows.Ink, VerticalAlignment = VerticalAlignment.Center };
            var button = new Button
            {
                Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, name } }
            };
            System.Windows.Automation.AutomationProperties.SetName(button, title);
            button.SetResourceReference(StyleProperty, "SettingsNav");
            button.Click += (_, _) =>
            {
                int direction=navigation.FindIndex(x=>x.Button==button)-navigation.FindIndex(x=>x.Button.Tag as string=="selected");
                if (_appearance.Interaction is {} transition)
                {
                    IslandTransitions.Play(page,transition.SettingsEffect,transition,direction);
                    IslandTransitions.Play(button,transition.Indicator,transition,direction);
                }
                foreach (var item in navigation) item.Button.Tag = item.Button == button ? "selected" : null;
                breadcrumb.Text = parent is null ? "设置" : $"设置 / {parent}";
                heading.Text = title;
                plugins.Actions.Visibility = body == plugins ? Visibility.Visible : Visibility.Collapsed;
                page.Content = body;
                if (section is not null) general.ShowSection(section);
            };
            navigation.Add((button, $"{parent} {title} {keywords}"));
            navigationTarget.Children.Add(button);
            return button;
        }
        var overview = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        var home = AddPage("概览", "compass", new ScrollViewer { Content = overview, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            keywords: "首页");
        Category("基础", "settings-2");
        var basics = AddPage("常规", "sliders-horizontal", startupPage, keywords: "启动 开机 退出 GitHub 公开反馈入口");
        AddPage("本地存储", "database", new ScrollViewer { Content = new StorageSettings(), VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, keywords: "保存位置 数据目录 清理 缓存 凭证 迁移");
        var appearance = AddPage("主题与配色", "palette", general, "外观", "主题 深色 浅色 皮肤 颜色 透明 圆角 材质 玻璃 闲置 预设");
        AddPage("收起样式", "panel-top", general, "岛体外观", "刘海 胶囊 形状 缩放 位置 Jira 工时 三段式");
        AddPage("主页卡片", "layout-dashboard", general, "主页卡片", "首页 天气 卡片 排序 位置 隐藏");
        AddPage("展开外观", "layout-dashboard", general, "展开外观", "功能页 标签 排序 小红书");
        AddPage("显示器与时钟", "monitor", general, "岛体显示", "屏幕 时钟 时间 歌词");
        AddPage("展开与贴边", "mouse-pointer-2", general, "窗口行为", "窗口行为 置顶 全屏 避让 鼠标 任务栏 开合动画 展开 收起 弹簧 贴边 悬停 预览 节能 游戏");
        Category("功能", "grid-2x2");
        var pluginPage = AddPage("插件", "puzzle", plugins, keywords: "插件 安装 卸载 天气 island 市场");
        ShowPluginSettings = item =>
        {
            pluginPage.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            plugins.ConfigurePlugin(item);
        };
        plugins.OpenOverview = () => home.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var data = AddPage("数据源", "database", new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            keywords: "音乐 电量 系统监控");
        var todo = AddPage("待办", "list-todo", ActivityPanel.Settings("待办"), keywords: "日历 笔记 番茄钟 提醒");
        var calendar = AddPage("日历", "calendar-days", CalendarSettings.Build(), keywords: "日程 订阅 ICS 会前提醒 农历");
        ShowCalendarSettings = () => calendar.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var messages = AddPage("消息", "message-circle", ActivityPanel.MessageSettings(), keywords: "工作模式 会议 勿扰 快捷键 QQ 微信 企业微信 邮箱 IMAP 通知 飞书 钉钉 TIM Telegram Discord WhatsApp");
        ShowMessageSettings = () => messages.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var clipboard = AddPage("剪贴板与文件", "clipboard-list", ClipboardSettings.Build(store, applySources), keywords: "文件中转 图片 快捷键");
        var batteries = AddPage("显示与设备", "battery-charging", new ScrollViewer
        {
            Content = general.BatteryAppearance, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        });
        general.OpenBatterySettings += () => batteries.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Category("AI Agent", "bot");
        var claims = AddPage("AI 报销", "file-plus", Reimbursement.SettingsPage(out var selectClaimTab), keywords: "发票 OCR 检测 安装 邮箱 报销");
        ShowClaimSettings = target =>
        {
            claims.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            selectClaimTab(target);
        };
        var agent = AddPage("AI 会话", "bot", ActivityPanel.AgentSettings(), keywords: "Codex Claude Orca 审批 钩子 权限 提示音");
        AddPage("AI 提醒", "bell", AgentReminderSettingsView.Build(notice => AgentReminderPreviewRequested?.Invoke(notice)),
            keywords: "通知 声音 审批 额度");
        var accountsPanel = new QuotaSettingsPanel(quotaAccounts, refreshQuotas, metricsFor, general.QuotaAppearance);
        var quotaBody = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        Border? sections = null;
        void NewAccount()
        {
            SettingsRows.SelectChoice(sections!, 1);
            Dispatcher.BeginInvoke(new Action(accountsPanel.BeginAdd));
        }
        var overviewPanel = new ScrollViewer { Content = new QuotaDashboard(refreshQuotas, NewAccount),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        quotaBody.Content = overviewPanel;
        sections = SettingsRows.Choices(0, i => quotaBody.Content = i == 0 ? overviewPanel : accountsPanel, "额度总览", "账号与显示");
        sections.Margin = new Thickness(0,0,0,16);
        DockPanel.SetDock(sections,Dock.Top);
        var quota = AddPage("AI 额度", "gauge", new DockPanel { Children = { sections, quotaBody } },
            keywords: "配额 用量 账户 " + string.Join(" ", QuotaBrand.All.Select(b => b.Title)));
        AddQuotaAccount = () => { quota.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); NewAccount(); };
        var jiraIcon = PanelIcons.Jira("SettingsInk");
        jiraIcon.Margin = new Thickness(0, 0, 7, 0);
        Category("Jira", "", jiraIcon);
        AddPage("基础配置", "sliders-horizontal", JiraSettings.Build(), keywords: "Jira 用户名 密码 连接");
        var createLoading = new JiraLoadingPanel(settings: true);
        AddPage("建单", "file-plus", createLoading.Wrap(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new StackPanel { Margin = new Thickness(0, 0, 10, 0), Children = {
                JiraSettings.CreateHistorySettings(() => OpenJiraCreateRequested?.Invoke()),
                new JiraFieldSettings(true, createLoading) } } }),
            keywords: "Jira 新建 工单 字段 默认值 清理 上次记录 保留天数");
        var openJiraTasks = JiraSettings.ActionButton("打开任务列表", "\uE8A9");
        openJiraTasks.Click += (_, _) => OpenJiraTasksRequested?.Invoke();
        var listLoading = new JiraLoadingPanel(settings: true);
        AddPage("任务列表", "list-filter", listLoading.Wrap(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new StackPanel { Children = { SettingsRows.Row("查询 Jira 任务", openJiraTasks), new JiraFieldSettings(false, listLoading) } } }),
            keywords: "Jira 搜索 筛选 开发人 工单 字段 默认值");
        navigationTarget = pinnedNavigation;
        category = null;
        var releasePage = new ReleaseSettings(() => ExitRequested?.Invoke());
        DownloadUpdate = releasePage.BeginDownload;
        var updates = AddPage("版本与更新", "refresh-cw", SettingsCards.Page(releasePage),
            keywords: "下载 检查更新 安装 自动提醒");
        ShowUpdateSettings = () => updates.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        AddPage("问题反馈", "message-circle", feedback, keywords: "建议 Bug Issue GitLab");
        SettingsOverview.Build(overview,
            [
                ("岛体外观", "切换主题，调整颜色、透明度和圆角。", "palette", appearance),
                ("登录时启动", "管理 Windows 登录启动项。", "power", basics),
                ("版本与更新", "查看当前版本和可用更新。", "refresh-cw", updates)
            ],
            [
                ("待办与日历", "按日期管理任务，记录笔记和专注时长。", "list-todo", todo),
                ("数据源", "配置音乐、系统监控和设备电量。", "database", data),
                ("剪贴板与文件", "管理复制历史、快捷键和文件中转。", "clipboard-list", clipboard),
                ("消息", "设置微信、企业微信、QQ 和邮箱通知。", "message-circle", messages),
                ("AI 会话", "管理会话来源、岛上提醒和审批。", "bot", agent),
                ("AI 额度", "配置账号、额度环和固定显示。", "gauge", quota),
                ("显示与设备", "设置设备电量及其显示方式。", "battery-charging", batteries)
            ]);
        var search = new TextBox { Margin = new Thickness(10, 10, 10, 7), ToolTip = "搜索设置（Ctrl+F）" };
        System.Windows.Automation.AutomationProperties.SetName(search, "搜索设置");
        var placeholder = new TextBlock { Text = "搜索设置", Foreground = SettingsRows.Muted,
            Margin = new Thickness(44, 3, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        var magnifier = SettingsIcons.Create("search", SettingsRows.Muted, size: 16);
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
            pinnedNavigation.Visibility = updates.Visibility;
        };
        PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.FocusedElement is Button { Name: "MeetingShortcutRecorder", Tag: true }) return;
            if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { search.Focus(); search.SelectAll(); e.Handled = true; }
            else if (e.Key == Key.Escape && search.IsKeyboardFocusWithin) { search.Clear(); e.Handled = true; }
            else if (e.Key == Key.Enter && search.IsKeyboardFocusWithin &&
                     navigation.FirstOrDefault(item => item.Button.Visibility == Visibility.Visible).Button is { } match)
            { match.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); e.Handled = true; }
        };
        var railTitle = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 17, 12, 10),
            Children = { new Border { Child = SettingsIcons.Create("settings-2", SettingsRows.Muted), Margin = new Thickness(0, 0, 8, 0) },
                new TextBlock { Text = "Island 设置", FontSize = 17, FontWeight = FontWeights.SemiBold } } };
        var railContent = new DockPanel();
        DockPanel.SetDock(railTitle, Dock.Top);
        DockPanel.SetDock(pinnedNavigation, Dock.Bottom);
        DockPanel.SetDock(searchBox, Dock.Top);
        railContent.Children.Add(railTitle);
        railContent.Children.Add(pinnedNavigation);
        railContent.Children.Add(searchBox);
        railContent.Children.Add(new ScrollViewer { Content = sidebar, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var rail = new Border { Width = 224, BorderBrush = SettingsRows.Rule, BorderThickness = new Thickness(0, 0, 1, 0),
            Padding = new Thickness(0, 0, 0, 12), Background = SettingsRows.Surface,
            Child = railContent };
        SizeChanged += (_, e) =>
        {
            rail.Width = e.NewSize.Width >= 900 ? 224 : 184;
            page.Margin = e.NewSize.Width >= 900 ? new Thickness(26, 18, 18, 12) : new Thickness(14, 14, 10, 10);
        };
        DockPanel.SetDock(rail, Dock.Left);
        var shell = new DockPanel
        {
            Background = SettingsRows.Canvas,
            Children = { rail, main }
        };
        Content = new Grid { Children = { shell, plugins.Overlay } };
        plugins.Overlay.IsVisibleChanged += (_, _) =>
        {
            shell.IsEnabled = !plugins.Overlay.IsVisible;
            shell.Effect = plugins.Overlay.IsVisible ? new System.Windows.Media.Effects.BlurEffect { Radius = 8 } : null;
        };
        home.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += SystemThemeChanged;
        Closed += (_, _) => Microsoft.Win32.SystemEvents.UserPreferenceChanged -= SystemThemeChanged;
        Closing += (_, _) => general.Flush();
    }
}
