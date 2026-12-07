using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using Island.App.Persistence;
using Island.Core.Events;
using Microsoft.Win32;

namespace Island.App.UI;

internal static class AgentReminderSettingsView
{
    private static readonly (string Label, string Hint, AgentNoticeKind[] Kinds)[] EventRows =
    [
        ("等待确认或回答", "审批工具操作、Agent 提问或等待你继续", [AgentNoticeKind.Approval, AgentNoticeKind.Question, AgentNoticeKind.YourTurn]),
        ("完成", "本轮回复已完成", [AgentNoticeKind.Done]),
        ("出错", "本轮失败或接口出错", [AgentNoticeKind.Error]),
        ("开始新一轮", "新会话或发出新提问", [AgentNoticeKind.Started]),
        ("发出消息", "向已有会话发送提问", [AgentNoticeKind.Ack]),
        ("上下文快满", "支持的 Agent 开始压缩上下文", [AgentNoticeKind.Compact]),
        ("闲置等你", "完成 5 分钟后还没有查看", [AgentNoticeKind.Idle]),
        ("额度快用完", "Codex 或 Claude 的额度达到提醒线", [AgentNoticeKind.QuotaLow]),
        ("额度已刷新", "已到提醒线的额度窗口重置", [AgentNoticeKind.QuotaReset])
    ];
    private static AgentReminderOptions Current => AgentReminders.Options;

    public static FrameworkElement Build(Action<IslandEvent> previewOnIsland)
    {
        var host = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch };
        void Rebuild(int tab) => host.Content = BuildContent(previewOnIsland, Rebuild, tab);
        Rebuild(0);
        return host;
    }

    private static FrameworkElement BuildContent(Action<IslandEvent> previewOnIsland, Action<int> rebuild, int selectedTab)
    {
        var tabs = new TabControl();
        tabs.SetResourceReference(FrameworkElement.StyleProperty, "SettingsPageTabs");
        var status = new TextBlock { Foreground = SettingsRows.Muted, TextWrapping = TextWrapping.Wrap };
        var preview = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var stylePreview = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var previewButtons = new Dictionary<AgentNoticeKind, Button>();
        var previewKind = AgentNoticeKind.Approval;
        void RefreshPreview()
        {
            preview.Content = PreviewFrame(Sample(previewKind));
            stylePreview.Content = PreviewFrame(Sample(previewKind));
            foreach (var (kind, button) in previewButtons)
            {
                button.Background = kind == previewKind ? SettingsRows.Selection : SettingsRows.Field;
                button.Foreground = kind == previewKind ? SettingsRows.Accent : SettingsRows.Ink;
            }
        }
        void Save(AgentReminderOptions options)
        {
            try { AgentReminders.Save(options); status.Text = "已保存"; RefreshPreview(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
            { status.Text = "无法保存提醒设置"; }
        }
        var events = Tab("事件总表");
        var appearance = Tab("通知样式");
        var sounds = Tab("声音");


        var previews = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        foreach (var kind in new[] { AgentNoticeKind.Approval, AgentNoticeKind.Question, AgentNoticeKind.YourTurn,
            AgentNoticeKind.Done, AgentNoticeKind.Error, AgentNoticeKind.Started, AgentNoticeKind.Multiple })
        {
            var tone = kind switch
            {
                AgentNoticeKind.Approval => "#FFAA39", AgentNoticeKind.Error or AgentNoticeKind.Multiple => "#FD6F70",
                AgentNoticeKind.Started => "#64D69F", AgentNoticeKind.Done => "#A4AAB7", _ => "#8ABBD7"
            };
            var dot = new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, Fill = SettingsRows.Brush(tone),
                Margin = new Thickness(0, 0, 7, 0) };
            var sample = Button("", () => { previewKind = kind; RefreshPreview(); });
            sample.Content = new StackPanel { Orientation = Orientation.Horizontal,
                Children = { dot, new TextBlock { Text = AgentReminders.Title(kind) } } };
            System.Windows.Automation.AutomationProperties.SetName(sample, AgentReminders.Title(kind));
            previewButtons.Add(kind, sample);
            previews.Children.Add(sample);
        }
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        actions.Children.Add(Button("在岛上试一下", () => previewOnIsland(Sample(previewKind))));
        var play = Button("▶ 播放", () =>
        {
            preview.BeginAnimation(UIElement.OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(.35, 1,
                TimeSpan.FromMilliseconds(260)));
            AgentReminderAudio.Play(previewKind == AgentNoticeKind.Multiple ? AgentNoticeKind.Error : previewKind, preview: true);
        });
        play.Background = SettingsRows.Accent;
        play.Foreground = SettingsRows.Canvas;
        actions.Children.Add(play);
        var toolbar = new WrapPanel { Children = { previews, actions } };
        events.Children.Add(new Border { CornerRadius = new CornerRadius(12), Background = SettingsRows.Surface,
            BorderBrush = SettingsRows.Rule, BorderThickness = new Thickness(1), Padding = new Thickness(10),
            Margin = new Thickness(0, 0, 0, 12), Child = new StackPanel { Children = { toolbar, preview } } });

        var table = new StackPanel();
        events.Children.Add(new Border { CornerRadius = new CornerRadius(10), Background = SettingsRows.Surface,
            BorderBrush = SettingsRows.Rule, BorderThickness = new Thickness(1), Child = table });
        var soundSettings = Button($"声音 · {Current.Audio.Volume}%", () => tabs.SelectedIndex = 2);
        soundSettings.HorizontalAlignment = HorizontalAlignment.Center;
        AddRow(new TextBlock { Text = "事件", Foreground = SettingsRows.Muted }, CenterLabel("岛上"), soundSettings);
        foreach (var (label, hint, kinds) in EventRows)
        {
            var kind = kinds[0];
            FrameworkElement island = kind switch
            {
                AgentNoticeKind.Started => Select(Enum.GetValues<AgentStartedNotice>(), Current.Started,
                    x => x switch { AgentStartedNotice.Card => "弹出卡片", AgentStartedNotice.Compact => "仅收起时显示", _ => "关闭" },
                    x => Save(Current with { Started = x })),
                AgentNoticeKind.QuotaLow => Select(new[] { 0, 50, 60, 70, 80, 90, 95 }, Current.QuotaPercent,
                    x => x == 0 ? "关闭" : $"用到 {x}%", x => Save(Current with { QuotaPercent = x })),
                AgentNoticeKind.QuotaReset => CenterLabel("跟随阈值"),
                AgentNoticeKind.Ack or AgentNoticeKind.Compact or AgentNoticeKind.Idle => CenterLabel("—"),
                _ => EventSwitch(label + "岛上显示", AgentReminders.Rule(kind).Island, on => Rule(kinds, r => r with { Island = on }))
            };
            var soundControls = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            foreach (var sound in (kind == AgentNoticeKind.Approval ? kinds.Take(2) : kinds))
            {
                var matching = sound == AgentNoticeKind.Question ? kinds.Skip(1).ToArray() : [sound];
                var controls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
                if (kind == AgentNoticeKind.Approval)
                    controls.Children.Add(CenterLabel(sound == AgentNoticeKind.Approval ? "确认" : "回答"));
                controls.Children.Add(EventSwitch(AgentReminders.Title(sound) + "声音", AgentReminders.Rule(sound).Sound,
                    on => Rule(matching, r => r with { Sound = on })));
                var listen = Button("▶", () => AgentReminderAudio.Play(sound, preview: true));
                listen.ToolTip = "试听" + AgentReminders.Title(sound);
                controls.Children.Add(listen);
                soundControls.Children.Add(controls);
            }
            var title = new TextBlock { TextWrapping = TextWrapping.Wrap,
                Inlines = { new Run(label) { FontWeight = FontWeights.SemiBold }, new LineBreak(),
                    new Run(hint) { FontSize = 12, Foreground = SettingsRows.Muted } } };
            title.Cursor = Cursors.Hand;
            title.MouseLeftButtonUp += (_, _) => { previewKind = kind; RefreshPreview(); };
            AddRow(title, island, soundControls);
        }

        void AddRow(FrameworkElement name, FrameworkElement island, FrameworkElement audio)
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(129) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(139) });
            FrameworkElement[] cells = [name, island, audio];
            for (int i = 0; i < cells.Length; i++)
            {
                cells[i].VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(cells[i], i);
                row.Children.Add(cells[i]);
            }
            table.Children.Add(new Border { BorderBrush = SettingsRows.Rule, BorderThickness = new Thickness(0, table.Children.Count == 0 ? 0 : 1, 0, 0),
                Padding = new Thickness(13, 5, 10, 5), MinHeight = 54, Child = row });
        }
        appearance.Children.Add(stylePreview);
        var look = SettingsRows.Group(appearance, "外观");
        Choice(look, "通知样式", Enum.GetValues<AgentNoticeStyle>(), Current.Appearance.Style,
            x => x switch { AgentNoticeStyle.Status => "状态卡", AgentNoticeStyle.Compact => "紧凑", _ => "双翼" },
            x => Look(o => o with { Style = x }));
        Choice(look, "顶部岛体通知位置", new[] { false, true }, Current.Appearance.BelowNotch,
            x => x ? "岛下方" : "融入顶部", x => Look(o => o with { BelowNotch = x }));
        Choice(look, "消息行数", new[] { 0, 4, 6, 8, 12 }, Current.Appearance.MessageLines,
            x => x == 0 ? "自动" : $"{x} 行", x => Look(o => o with { MessageLines = x }));
        Choice(look, "审批命令行数", new[] { 1, 2, 3, 5 }, Current.Appearance.CommandLines,
            x => $"{x} 行", x => Look(o => o with { CommandLines = x }));
        Switch(look, "渲染 Markdown 文本", Current.Appearance.Markdown, x => Look(o => o with { Markdown = x }));
        Switch(look, "在卡片内显示会话信息", Current.Appearance.InlineMetadata, x => Look(o => o with { InlineMetadata = x }));
        Switch(look, "始终显示滚动条", Current.Appearance.AlwaysScrollbar, x => Look(o => o with { AlwaysScrollbar = x }));
        var stay = SettingsRows.Group(appearance, "停留与点击");
        Choice(stay, "待审批提醒间隔", new[] { 0, 30, 60, 120, 300 }, Current.Appearance.RepeatSeconds,
            x => x == 0 ? "不重复" : $"{x} 秒", x => Look(o => o with { RepeatSeconds = x }));
        Choice(stay, "等待回复", new[] { 0, 10, 15, 30 }, Current.Appearance.YourTurnSeconds, Seconds, x => Look(o => o with { YourTurnSeconds = x }));
        Choice(stay, "完成", new[] { 3, 5, 8, 10, 15, 30 }, Current.Appearance.DoneSeconds, Seconds, x => Look(o => o with { DoneSeconds = x }));
        Choice(stay, "出错", new[] { 0, 10, 30 }, Current.Appearance.ErrorSeconds, Seconds, x => Look(o => o with { ErrorSeconds = x }));
        Switch(stay, "鼠标悬停时暂停收起", Current.Appearance.HoverHold, x => Look(o => o with { HoverHold = x }));
        Switch(stay, "点击通知时打开原会话", Current.Appearance.OpenSession, x => Look(o => o with { OpenSession = x }));
        Choice(stay, "多个会话", Enum.GetValues<AgentNoticeStack>(), Current.Appearance.Stack,
            x => x switch { AgentNoticeStack.Preview => "预览概览", AgentNoticeStack.Count => "仅显示数量", _ => "双翼概览" },
            x => Look(o => o with { Stack = x }));
        var approval = SettingsRows.Group(appearance, "审批卡片");
        Switch(approval, "允许按钮靠左", Current.Appearance.AllowOnLeft, x => Look(o => o with { AllowOnLeft = x }));
        Switch(approval, "显示审批快捷键提示", Current.Appearance.ShowShortcuts, x => Look(o => o with { ShowShortcuts = x }));
        appearance.Children.Add(Button("恢复通知样式默认值", () =>
        {
            Save(Current with { Appearance = new() });
            if (Current.Appearance == new AgentNoticeAppearance()) rebuild(1);
        }));

        var audio = SettingsRows.Group(sounds, "播放");
        Switch(audio, "启用提示音", Current.Audio.Enabled, x => Audio(o => o with { Enabled = x }));
        var volume = new Slider { Minimum = 0, Maximum = 100, Value = Current.Audio.Volume, TickFrequency = 5,
            IsSnapToTickEnabled = true, AutoToolTipPlacement = System.Windows.Controls.Primitives.AutoToolTipPlacement.TopLeft };
        volume.ValueChanged += (_, _) => Audio(o => o with { Volume = (int)volume.Value });
        audio.Children.Add(SettingsRows.Row("音量", volume, grouped: true));
        var pack = new ComboBox();
        void ReloadPacks()
        {
            pack.ItemsSource = new[] { "内置" }.Concat(AgentReminderAudio.Packs()).ToArray();
            pack.SelectedItem = string.IsNullOrEmpty(Current.Audio.Pack) ? "内置" : Current.Audio.Pack;
        }
        ReloadPacks();
        pack.SelectionChanged += (_, _) =>
        {
            if (pack.SelectedItem is not string name) return;
            Audio(o => o with { Pack = name == "内置" ? "" : name });
            AgentReminderAudio.Play(AgentNoticeKind.Done, preview: true);
        };
        audio.Children.Add(SettingsRows.Row("声音包", pack, grouped: true));
        var quiet = SettingsRows.Group(sounds, "静音");
        Switch(quiet, "对应 Agent 窗口在前台时静音", Current.Audio.QuietInForeground, x => Audio(o => o with { QuietInForeground = x }));
        Switch(quiet, "启用静音时段", Current.Audio.QuietHours, x => Audio(o => o with { QuietHours = x }));
        TimeField(quiet, "开始时间（HH:mm）", Current.Audio.QuietStart, x => Audio(o => o with { QuietStart = x }));
        TimeField(quiet, "结束时间（HH:mm）", Current.Audio.QuietEnd, x => Audio(o => o with { QuietEnd = x }));
        var packActions = new WrapPanel { Margin = new Thickness(0, 4, 0, 8) };
        packActions.Children.Add(Button("导入 ZIP", () =>
        {
            var picker = new OpenFileDialog { Filter = "声音包 (*.zip)|*.zip", Title = "导入 Agent 声音包" };
            if (picker.ShowDialog() != true) return;
            try
            {
                Audio(o => o with { Pack = AgentReminderAudio.Import(picker.FileName) });
                ReloadPacks();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            { status.Text = "未能导入声音包。请使用带事件音频文件的 ZIP。"; }
        }));
        packActions.Children.Add(Button("导入文件夹", () =>
        {
            var picker = new OpenFolderDialog { Title = "导入 Agent 声音包文件夹" };
            if (picker.ShowDialog() != true) return;
            try
            {
                Audio(o => o with { Pack = AgentReminderAudio.ImportFolder(picker.FolderName) });
                ReloadPacks();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            { status.Text = "所选文件夹中没有可用声音包"; }
        }));
        packActions.Children.Add(Button("打开声音包文件夹", () =>
        {
            try { AgentReminderAudio.OpenPack(Current.Audio.Pack); }
            catch (Exception) { status.Text = "无法打开声音包文件夹"; }
        }));
        packActions.Children.Add(Button("移除当前声音包", () =>
        {
            string selected = Current.Audio.Pack;
            if (selected.Length == 0) { status.Text = "请选择已导入的声音包"; return; }
            if (MessageBox.Show($"移除已导入的声音包「{selected}」？", "声音包", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            try
            {
                AgentReminderAudio.RemovePack(selected);
                Audio(o => o with { Pack = "" });
                ReloadPacks();
            }
            catch (Exception) { status.Text = "无法移除声音包"; }
        }));
        sounds.Children.Add(packActions);
        sounds.Children.Add(new TextBlock { Text = "支持 WAV、MP3、M4A。按事件命名，例如 approval.wav、complete.wav、error.wav。",
            Foreground = SettingsRows.Muted, TextWrapping = TextWrapping.Wrap });

        RefreshPreview();
        tabs.SelectedIndex = selectedTab;
        DockPanel.SetDock(status, Dock.Bottom);
        return new DockPanel { Children = { status, tabs } };

        StackPanel Tab(string title)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 12, 8, 10) };
            tabs.Items.Add(new TabItem { Header = title, Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } });
            return panel;
        }
        void Rule(AgentNoticeKind[] types, Func<AgentReminderRule, AgentReminderRule> update)
        {
            var rules = new Dictionary<AgentNoticeKind, AgentReminderRule>(Current.Rules);
            foreach (var type in types) rules[type] = update(AgentReminders.Rule(type));
            Save(Current with { Rules = rules });
        }
        void Look(Func<AgentNoticeAppearance, AgentNoticeAppearance> change) => Save(Current with { Appearance = change(Current.Appearance) });
        void Audio(Func<AgentReminderSound, AgentReminderSound> change) => Save(Current with { Audio = change(Current.Audio) });
        void TimeField(Panel panel, string label, string value, Action<string> change) => Field(panel, label, value, next =>
        {
            if (TimeOnly.TryParseExact(next, "HH:mm", out _)) change(next);
            else status.Text = "请输入 HH:mm 格式的时间";
        });
    }

    private static IslandEvent Sample(AgentNoticeKind kind) => AgentReminders.Create(kind, "Codex", "Island · 示例会话", kind switch
    {
        AgentNoticeKind.Approval => "查看当前项目的构建结果",
        AgentNoticeKind.Question => "**请选择**接下来要检查的项目。",
        AgentNoticeKind.YourTurn => "已经准备就绪，等你确认下一步。",
        AgentNoticeKind.Error => "本轮任务未完成，返回会话查看详情。",
        AgentNoticeKind.Multiple => "Codex 等待审批\nClaude Code 已完成\nWorkBuddy 正在运行",
        _ => "这是一条 AI 会话状态示例。"
    }, preview: true);

    private static FrameworkElement PreviewFrame(IslandEvent notice)
    {
        var frame = new Border { Background = new System.Windows.Media.LinearGradientBrush(System.Windows.Media.Color.FromRgb(49, 57, 69), System.Windows.Media.Color.FromRgb(88, 99, 111), 75), CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12), MinHeight = 210 };
        frame.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/Island;component/UI/IslandChrome.xaml", UriKind.Relative)
        });
        IslandTheme.Apply(frame.Resources, IslandSkin.Dark);
        frame.Child = new Border { Background = (System.Windows.Media.Brush)frame.Resources[IslandTheme.BackgroundColor],
            CornerRadius = new CornerRadius(16), Width = 360, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = AgentNoticeCard.Build(notice) };
        return frame;
    }

    private static string Seconds(int value) => value == 0 ? "留到查看" : $"{value} 秒";
    private static Button Button(string title, Action click)
    {
        var button = new Button { Content = title, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 3, 5, 3) };
        button.Click += (_, _) => click();
        return button;
    }
    private static TextBlock CenterLabel(string text) => new() { Text = text, Foreground = SettingsRows.Muted,
        VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
        Margin = new Thickness(4, 0, 4, 0) };

    private static CheckBox EventSwitch(string label, bool value, Action<bool> change)
    {
        var box = new CheckBox { IsChecked = value, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center };
        SettingsRows.StyleToggle(box, label);
        box.Click += (_, _) => change(box.IsChecked == true);
        return box;
    }
    private static CheckBox Check(string text, bool value, Action<bool> change)
    {
        var box = new CheckBox { IsChecked = value, Content = text, Foreground = SettingsRows.Ink, Margin = new Thickness(4, 4, 8, 4),
            VerticalAlignment = VerticalAlignment.Center };
        box.Click += (_, _) => change(box.IsChecked == true);
        return box;
    }
    private static void Switch(Panel panel, string label, bool value, Action<bool> change) =>
        panel.Children.Add(SettingsRows.Row(label, Check(label, value, change), grouped: true));
    private static void Field(Panel panel, string label, string value, Action<string> change)
    {
        var input = new TextBox { Text = value };
        input.LostKeyboardFocus += (_, _) => { if (input.Text.Trim() != value) change(input.Text.Trim()); };
        panel.Children.Add(SettingsRows.Row(label, input, grouped: true));
    }
    private static void Choice<T>(Panel panel, string label, T[] values, T current, Func<T, string> format, Action<T> change) =>
        panel.Children.Add(SettingsRows.Row(label, Select(values, current, format, change), grouped: true));
    private static ComboBox Select<T>(T[] values, T current, Func<T, string> format, Action<T> change)
    {
        var box = new ComboBox { MinWidth = 112, ItemsSource = values.Select(format).ToArray(), SelectedIndex = Array.IndexOf(values, current),
            Margin = new Thickness(3, 0, 5, 0) };
        box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0) change(values[box.SelectedIndex]); };
        return box;
    }
}
