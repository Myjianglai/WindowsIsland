using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Island.App.Persistence;
using Island.Core.Events;

namespace Island.App.UI;

internal sealed partial class ActivityPanel
{
    private static readonly (string Id, string Name)[] ApprovalAgents =
        [("Codex", "Codex"), ("Claude", "Claude Code"), ("Qwen", "Qwen Code")];
    private readonly Dictionary<string, AgentActivity> _approvals = new(StringComparer.Ordinal);

    private static bool ApprovalEnabledFor(ActivityOptions options, string source) =>
        options is { Enabled: true, Approval: true } && (options.ApprovalAgents?.Contains(source) ?? true) &&
        AgentReminders.Rule(AgentNoticeKind.Approval).Island &&
        (source switch { "Codex" => options.Codex, "Claude" => options.Claude, "Qwen" => options.Qwen, _ => false });

    private static bool CanReply(AgentActivity item)
    {
        var age = DateTimeOffset.UtcNow - item.Time;
        return ApprovalEnabledFor(Options, item.Source) && item.State == "待确认" &&
            age >= TimeSpan.Zero && age < TimeSpan.FromSeconds(58) &&
            Guid.TryParseExact(item.Request, "N", out _) &&
            (item.ApprovalVersion == 0 || File.Exists(Path.Combine(Folder, item.Request + ".pending")));
    }

    private static bool RelinquishToForeground(AgentActivity item) =>
        !Options.ApprovalInForeground && item.HostPid > 0 &&
        GetWindowThreadProcessId(GetForegroundWindow(), out var foreground) != 0 &&
        foreground == item.HostPid && Reply(item, "terminal");

    private static bool Reply(AgentActivity item, string decision)
    {
        if (!CanReply(item) || decision is not ("allow" or "deny" or "terminal") ||
            decision == "allow" && item.ApprovalDetailOmitted) return false;
        try
        {
            LocalDataStore.WriteAtomic(Path.Combine(Folder, item.Request + ".reply"), System.Text.Encoding.ASCII.GetBytes(decision));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private bool Decide(AgentActivity item, string decision)
    {
        if (!_approvals.TryGetValue(item.Request, out var current) || !Reply(current, decision)) return false;
        _approvals.Remove(item.Request);
        ClearSessionApproval(item, decision == "terminal" ? "请查看终端" : "运行中");
        if (decision == "terminal") OpenSessionAndNotify(item);
        Render();
        return true;
    }

    private void ClearSessionApproval(AgentActivity item, string fallback)
    {
        var key = SessionKey(item);
        if (!_sessions.TryGetValue(key, out var current) || current.Request != item.Request) return;
        var next = _approvals.Values.Where(other => SessionKey(other) == key && CanReply(other)).MaxBy(other => other.Time);
        _sessions[key] = next is null
            ? current with { Request = "", Detail = "", State = fallback } : next;
    }

    private bool PruneApprovals()
    {
        var expired = _approvals.Values.Where(item => !CanReply(item)).ToArray();
        foreach (var item in expired) _approvals.Remove(item.Request);
        foreach (var item in expired) ClearSessionApproval(item, "请查看终端");
        return expired.Length > 0;
    }

    public bool HasApproval => _approvals.Values.Any(CanReply);
    public bool HasSingleApproval => _approvals.Values.Count(CanReply) == 1;
    public void DecideSingleApproval(string decision)
    {
        var requests = _approvals.Values.Where(CanReply).Take(2).ToArray();
        if (requests.Length == 1) Decide(requests[0], decision);
    }

    private void RenderApprovals(StackPanel rows)
    {
        var requests = _approvals.Values.Where(CanReply).OrderBy(item => item.Time).ToArray();
        foreach (var item in requests)
        {
            var title = ExpandedTabs.Label($"{item.Source} · {item.Title} · 等待审批", 13);
            title.FontWeight = FontWeights.SemiBold;
            var appearance = AgentReminders.Options.Appearance;
            var input = new TextBox { Text = item.Detail, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
                MaxHeight = Math.Clamp(appearance.CommandLines, 1, 8) * 20, Margin = new Thickness(0, 5, 0, 4),
                VerticalScrollBarVisibility = appearance.AlwaysScrollbar ? ScrollBarVisibility.Visible : ScrollBarVisibility.Auto };
            var status = ExpandedTabs.Label("", 12, IslandTheme.Muted);
            status.TextWrapping = TextWrapping.Wrap;
            var actions = new WrapPanel();
            foreach (var (caption, shortcut, decision) in AgentNoticeCard.ApprovalActions())
            {
                var button = ExpandedTabs.MakeButton(caption);
                button.IsEnabled = decision != "allow" || !item.ApprovalDetailOmitted;
                if (requests.Length == 1 && appearance.ShowShortcuts) button.ToolTip = shortcut;
                button.Click += (_, _) =>
                {
                    if (!Decide(item, decision)) status.Text = "未能提交，请在原应用处理";
                };
                actions.Children.Add(button);
            }
            var card = new Border { CornerRadius = new CornerRadius(appearance.Style == AgentNoticeStyle.Wings ? 14 : 8),
                BorderThickness = new Thickness(1), Padding = new Thickness(appearance.Style == AgentNoticeStyle.Compact ? 5 : 10),
                Margin = new Thickness(0, 0, 0, 6),
                Child = new StackPanel { Children = { title, input, actions, status } } };
            card.SetResourceReference(Border.BackgroundProperty, appearance.Style == AgentNoticeStyle.Wings
                ? IslandTheme.Tile : IslandTheme.MessagePanel);
            card.SetResourceReference(Border.BorderBrushProperty, IslandTheme.Edge);
            rows.Children.Add(card);
        }
    }

    private static string HookStatus(AgentTool tool)
    {
        if (tool.Id == "WorkBuddy" && Island.App.Providers.WorkBuddySessions.Detected) return "读取本机会话状态";
        if (tool.HookFile is null) return "仅检测安装与配置";
        return HookManager.Status(tool);
    }

    private static FrameworkElement BuildHookSettings(Action<ActivityOptions> save)
    {
        var body = new StackPanel();
        var current = new TextBlock { Foreground = SettingsRows.Ink, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 6, 0, 4) };
        body.Children.Add(current);
        var stateTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        void RenderCurrent()
        {
            int count = (Application.Current?.MainWindow as IslandWindow)?.RunningAgentCount ?? 0;
            current.Text = !Options.Enabled ? "状态灯已关闭" : count > 0 ? $"当前有 {count} 个活跃 Agent 会话" : "AI Agent 空闲或已完成";
        }
        stateTimer.Tick += (_, _) => RenderCurrent();
        body.Loaded += (_, _) => { RenderCurrent(); stateTimer.Start(); };
        body.Unloaded += (_, _) => stateTimer.Stop();
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var install = new Button { Content = "安装 / 修复" };
        var refresh = new Button { Content = "一键诊断", Margin = new Thickness(8, 0, 0, 0) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Children = { install, refresh } };
        body.Children.Add(SettingsRows.Row(status, actions));
        SettingsRows.Section(body, "会话来源 · 开关控制显示");
        var installed = new UniformGrid { Columns = 3 };
        installed.SizeChanged += (_, e) => installed.Columns = e.NewSize.Width < 540 ? 1 : e.NewSize.Width < 790 ? 2 : 3;
        body.Children.Add(installed);
        var missing = new UniformGrid { Columns = 2 };
        var more = new Expander { Content = missing, Foreground = SettingsRows.Ink, Margin = new Thickness(0, 10, 0, 0) };
        more.SetResourceReference(FrameworkElement.StyleProperty, "SettingsNavGroup");
        body.Children.Add(more);
        AgentTool[] candidates = [];
        void Refresh(string? notice = null, bool error = false)
        {
            installed.Children.Clear();
            missing.Children.Clear();
            var detected = AgentInventory.Tools.Where(tool => tool.Detected).ToArray();
            candidates = detected.Where(tool => tool.HookFile is not null).ToArray();
            install.IsEnabled = candidates.Length > 0;
            status.Text = notice ?? _hookNotice ?? (candidates.Length == 0 ? "未检测到可安装钩子的 Agent。" :
                candidates.All(tool => HookStatus(tool) == "已安装钩子") ? "钩子已配置。Agent 重启后生效。" :
                "部分 Agent 尚未安装钩子。点击「安装 / 修复」，然后重新启动对应工具。");
            status.Foreground = error || _hookNotice != null || candidates.Any(tool => HookStatus(tool) != "已安装钩子")
                ? SettingsRows.Brush(SettingsRows.Canvas.Color.R < 128 ? "#FFD16B" : "#8A5300") : SettingsRows.Muted;
            foreach (var tool in AgentInventory.Tools)
            {
                bool present = detected.Contains(tool);
                string hookStatus = present ? HookStatus(tool) : tool.HookFile != null ? "未检测到 · 支持钩子" : "未检测到";
                var caption = new TextBlock { Text = tool.Name, FontWeight = FontWeights.SemiBold,
                    Foreground = SettingsRows.Ink, TextWrapping = TextWrapping.Wrap };
                var label = new StackPanel { Children = { caption, new TextBlock
                {
                    Text = hookStatus,
                    Foreground = present && tool.HookFile is not null && hookStatus != "已安装钩子"
                        ? SettingsRows.Brush(SettingsRows.Canvas.Color.R < 128 ? "#FFD16B" : "#8A5300") : SettingsRows.Muted,
                    TextWrapping = TextWrapping.Wrap
                } } };
                var icon = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(8),
                    Background = SettingsRows.Field, Child = AgentIcon(tool), Margin = new Thickness(0, 0, 10, 0) };
                DockPanel.SetDock(icon, Dock.Left);
                var content = new DockPanel { Children = { icon } };
                if (present && (tool.HookFile is not null || tool.Id == "WorkBuddy"))
                {
                    var toggle = new CheckBox { IsChecked = SourceEnabled(tool.Id), Margin = new Thickness(6, 0, 0, 0),
                        VerticalAlignment = VerticalAlignment.Center };
                    SettingsRows.StyleToggle(toggle, tool.Name);
                    toggle.Click += (_, _) =>
                    {
                        bool enable = toggle.IsChecked == true;
                        save(tool.Id switch
                        {
                            "Codex" => Options with { Codex = enable }, "Claude" => Options with { Claude = enable },
                            "WorkBuddy" => Options with { WorkBuddy = enable },
                            "Qwen" => Options with { Qwen = enable },
                            _ => Options with { HiddenAgents = enable
                                ? (Options.HiddenAgents ?? []).Where(id => id != tool.Id).ToArray()
                                : [.. Options.HiddenAgents ?? [], tool.Id] }
                        });
                        toggle.IsChecked = SourceEnabled(tool.Id);
                    };
                    DockPanel.SetDock(toggle, Dock.Right);
                    content.Children.Add(toggle);
                }
                if (present && tool.HookFile != null)
                {
                    var action = new Button { Content = hookStatus == WindowsAgentHooks.Installed ? "修复" : "安装钩子",
                        HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0),
                        ToolTip = Path.Combine(tool.Directory, tool.HookFile) };
                    action.Click += async (_, _) => await Diagnose(true, tool);
                    label.Children.Add(action);
                }
                content.Children.Add(label);
                (present ? installed : missing).Children.Add(new Border { Child = content, Background = SettingsRows.Surface,
                    BorderBrush = SettingsRows.Rule, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
                    Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(10), ToolTip = tool.Directory });
            }
            more.Header = $"更多 Agent（未检测到 {missing.Children.Count}）";
        }
        async System.Threading.Tasks.Task Diagnose(bool repair, AgentTool? single = null)
        {
            Refresh();
            if (candidates.Length == 0) return;
            var targets = single is null ? candidates : candidates.Where(t => t == single).ToArray();
            if (targets.Length == 0) return;
            installed.IsEnabled = install.IsEnabled = refresh.IsEnabled = false;
            status.Text = repair ? "正在校验并修复钩子…" : "正在验证程序启动和事件读写…";
            try
            {
                _hookNotice = repair ? await ConfigureHooksAsync(targets, true) : await HookManager.ProbeAsync();
                if (_hookNotice != null) { Refresh(_hookNotice, true); return; }
                var issues = targets.Where(t => HookStatus(t) != WindowsAgentHooks.Installed)
                    .Select(t => t.Name + " · " + HookStatus(t)).ToArray();
                if (issues.Length > 0) { Refresh(string.Join("\n", issues), true); return; }
                Refresh(repair ? "原生钩子已通过自检。请重启对应 Agent，Codex 如提示请重新确认信任。" :
                    Options.Enabled ? "运行正常 · 钩子配置、程序启动和事件读写均已通过自检。" : "钩子自检通过，AI 会话监控当前已关闭。");
            }
            catch (Exception ex) { Refresh("检查未完成 · " + ex.Message, true); }
            finally { installed.IsEnabled = refresh.IsEnabled = true; install.IsEnabled = candidates.Length > 0; }
        }
        refresh.Click += async (_, _) => await Diagnose(false);
        install.Click += async (_, _) => await Diagnose(true);
        body.Loaded += (_, _) => Refresh();
        Refresh();
        return body;
    }

    private static FrameworkElement BuildConnections(Action<ActivityOptions> save)
    {
        var body = new StackPanel();
        SettingsRows.Section(body, "回复状态标记");
        var toggle = new CheckBox { IsChecked = Options.ReplyMarkers };
        body.Children.Add(SettingsRows.Row("在 Agent 的回复末尾添加状态标记", toggle));
        var markers = new UniformGrid { Columns = 3, Margin = new Thickness(0, 8, -8, 8) };
        markers.SizeChanged += (_, e) => markers.Columns = e.NewSize.Width >= 555 ? 3 : 1;
        foreach (var (symbol, title, description, foreground, background) in new[]
        {
            ("↩", "等你回复", "按设置发送等待提醒", "#FFD36E", "#493A20"),
            ("…", "等后台任务", "保持运行 · 不弹提醒", "#82D4F6", "#233E50"),
            ("✓", "本轮完成", "标为完成 · 按设置提醒", "#6ADE91", "#203F30")
        })
        {
            var badge = new Border
            {
                Width = 32, Height = 32, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 9, 0),
                Background = SettingsRows.Brush(background),
                Child = new TextBlock { Text = symbol, Foreground = SettingsRows.Brush(foreground),
                    FontFamily = new FontFamily("Segoe UI Symbol"), FontSize = 17, FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            var copy = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children =
            {
                new TextBlock { Text = title, Foreground = SettingsRows.Ink, FontWeight = FontWeights.SemiBold },
                new TextBlock { Text = description, Foreground = SettingsRows.Muted, FontSize = 12, TextWrapping = TextWrapping.Wrap }
            } };
            DockPanel.SetDock(badge, Dock.Left);
            markers.Children.Add(new Border { Background = SettingsRows.Surface, BorderBrush = SettingsRows.Rule,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 0, 8, 6), Child = new DockPanel { Children = { badge, copy } } });
        }
        body.Children.Add(markers);
        SettingsRows.Section(body, "本机全局提示词文件");
        var prompts = new StackPanel();
        body.Children.Add(prompts);
        var writtenContent = new Expander
        {
            Header = "查看将写入的内容", Foreground = SettingsRows.Muted,
            Content = new TextBox { Text = AgentInventory.PromptPreview, IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap, Padding = new Thickness(10),
                Margin = new Thickness(0, 4, 0, 8) }
        };
        body.Children.Add(new Border { BorderBrush = SettingsRows.Rule, BorderThickness = new Thickness(0, 1, 0, 0),
            Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(8, 9, 8, 0), Child = writtenContent });
        SettingsRows.Section(body, "编辑器扩展");
        var editors = new StackPanel();
        body.Children.Add(editors);
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = SettingsRows.Muted };
        body.Children.Add(status);
        var refresh = new Button { Content = "重新检测", HorizontalAlignment = HorizontalAlignment.Left };
        body.Children.Add(refresh);
        AgentTool[] detected = [];
        void Refresh()
        {
            detected = AgentInventory.Tools.Where(tool => tool.PromptFile.Length > 0 && tool.Detected).ToArray();
            prompts.Children.Clear();
            foreach (var tool in detected)
            {
                var label = new TextBlock { Text = tool.Name + " · " + tool.PromptPath };
                label.Inlines.InsertBefore(label.Inlines.FirstInline,
                    new System.Windows.Documents.InlineUIContainer(AgentIcon(tool)) { BaselineAlignment = BaselineAlignment.Center });
                var entry = SettingsRows.Row(label,
                    new TextBlock { Text = AgentInventory.PromptInstalled(tool.PromptPath) ? "已写入" : "未写入", Foreground = SettingsRows.Muted });
                prompts.Children.Add(entry);
            }
            if (detected.Length == 0) prompts.Children.Add(new TextBlock { Text = "未检测到全局提示词目录", Foreground = SettingsRows.Muted });
            editors.Children.Clear();
            foreach (var editor in AgentInventory.Editors.Where(editor => Directory.Exists(editor.Directory)))
            {
                var extensions = AgentInventory.ReadExtensions(editor.Directory);
                var header = IconLabel(editor.Name + $" · 已检测 {extensions.Length} 个扩展",
                    ToolIcon(editor.Name, AgentInventory.FindEditorIcon(editor.Command, editor.Executable)));
                var group = new Expander { Header = header, Foreground = SettingsRows.Ink,
                    Margin = new Thickness(6), ToolTip = editor.Directory };
                group.Expanded += (_, _) =>
                {
                    if (group.Content is not null) return;
                    var icons = AgentInventory.ReadExtensionIcons(editor.Directory);
                    var list = new StackPanel();
                    foreach (string extension in extensions)
                        list.Children.Add(IconLabel(extension, ToolIcon(extension, icons.GetValueOrDefault(extension))));
                    group.Content = list;
                };
                editors.Children.Add(group);
            }
            if (editors.Children.Count == 0) editors.Children.Add(new TextBlock { Text = "未检测到编辑器扩展目录", Foreground = SettingsRows.Muted });
        }
        refresh.Click += (_, _) => Refresh();
        body.Loaded += (_, _) => Refresh();
        toggle.Click += (_, _) =>
        {
            bool enabled = toggle.IsChecked == true;
            try
            {
                foreach (var tool in detected) AgentInventory.SetPrompt(tool.PromptPath, enabled);
                save(Options with { ReplyMarkers = enabled });
                status.Text = enabled ? "已写入。请重新启动 Agent 以加载提示词。" : "已移除 Windows Island 写入的标记说明。";
            }
            catch (Exception ex) { status.Text = "无法更新提示词 · " + ex.Message; }
            toggle.IsChecked = Options.ReplyMarkers;
            Refresh();
        };
        Refresh();
        return body;
    }

    private static FrameworkElement AgentIcon(AgentTool tool)
    {
        var icon = SourceIcon(tool.Id);
        icon.Width = icon.Height = 20;
        icon.Margin = new Thickness(0);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        return icon;
    }

    private static StackPanel IconLabel(string title, FrameworkElement icon) => new()
    {
        Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2),
        Children = { icon, new TextBlock { Text = title, Foreground = SettingsRows.Ink, VerticalAlignment = VerticalAlignment.Center } }
    };

    private static FrameworkElement ToolIcon(string name, string? path)
    {
        if (path is not null)
        {
            try
            {
                System.Windows.Media.ImageSource? image = null;
                var extension = Path.GetExtension(path).ToLowerInvariant();
                if (extension == ".exe")
                {
                    using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
                    if (icon is not null) image = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(
                        icon.Handle, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromWidthAndHeight(20, 20));
                }
                else if (extension is ".png" or ".jpg" or ".jpeg" or ".ico" or ".bmp")
                {
                    using var stream = File.OpenRead(path);
                    var bitmap = new System.Windows.Media.Imaging.BitmapImage();
                    bitmap.BeginInit();
                    bitmap.StreamSource = stream;
                    bitmap.DecodePixelWidth = 24;
                    bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    bitmap.EndInit();
                    image = bitmap;
                }
                if (image is not null)
                    return new Image { Source = image, Width = 20, Height = 20, Margin = new Thickness(0, 0, 8, 0) };
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or
                NotSupportedException or System.Runtime.InteropServices.ExternalException or FileFormatException) { }
        }
        string mark = name switch { "Qwen Code" => "Q", "VS Code" or "VS Code Insiders" => "VS", _ => name[..Math.Min(name.Length, 2)].ToUpperInvariant() };
        return new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(5), Background = SettingsRows.Field,
            Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = name,
            Child = new TextBlock { Text = mark, FontWeight = FontWeights.SemiBold, FontSize = 10,
                Foreground = SettingsRows.Accent, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
    }
}
