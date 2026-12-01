using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Island.Core.Events;

namespace Island.App.UI;

internal sealed partial class ActivityPanel
{
    private static FrameworkElement BuildMessageReminderPreview(Action<ActivityOptions> save)
    {
        var samples = new[]
        {
            new IslandEvent("QQ", IslandEventType.Notification, "饭搭子", "奶茶到了，下楼拿"),
            new IslandEvent("微信", IslandEventType.Notification, "微信", "有新提醒"),
            new IslandEvent("邮箱", IslandEventType.Mail, "账号服务", "验证码 482913，10 分钟内有效")
        };
        int sampleIndex = 0;
        var preview = new Border { MinHeight = 156, Padding = new Thickness(12), CornerRadius = new CornerRadius(9),
            Background = SettingsRows.MailInset, BorderBrush = SettingsRows.Rule, BorderThickness = new Thickness(1) };
        var description = new TextBlock { Foreground = SettingsRows.Muted, Margin = new Thickness(0, 9, 0, 9),
            TextWrapping = TextWrapping.Wrap };
        var replay = new Button { Content = "↻ 再演示一次" };
        replay.Click += (_, _) => RenderPreview(true);
        var live = new Button { Content = "在真岛上试一下", Margin = new Thickness(8, 3, 0, 0) };
        live.Click += (_, _) => (Application.Current.MainWindow as IslandWindow)?.RequestMessageDemo(samples[sampleIndex]);
        var sampleChoice = SettingsRows.Choices(0, index => { sampleIndex = index; RenderPreview(true); },
            "QQ 消息", "微信提醒", "验证码邮件");
        var toolbar = new WrapPanel { Children = { sampleChoice, replay, live }, Margin = new Thickness(0, 0, 0, 12) };
        replay.Margin = new Thickness(8, 3, 0, 0);
        var body = new StackPanel { Margin = new Thickness(9), Children = { preview, description, toolbar } };
        SettingsRows.Section(body, "提示方式");
        var modes = new[]
        {
            (MessageReminder.Compact, "一行预览", "在收起的岛上显示一行"),
            (MessageReminder.Banner, "横幅", "显示一张消息卡片"),
            (MessageReminder.Panel, "展开面板", "展开并显示多条新消息")
        };
        var picker = SettingsRows.Choices(Math.Max(0, Array.FindIndex(modes, item => item.Item1 == Options.Reminder)), index =>
        {
            save(Options with { Reminder = modes[index].Item1 });
            RenderPreview(true);
        }, modes.Select(item => (object)new StackPanel
        {
            Children =
            {
                ModeIllustration(item.Item1),
                new TextBlock { Text = item.Item2, Foreground = SettingsRows.Ink, FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(0, 7, 0, 2), TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = item.Item3, Foreground = SettingsRows.Muted, FontSize = 12, TextWrapping = TextWrapping.Wrap }
            }
        }).ToArray());
        var modeGrid = (System.Windows.Controls.Primitives.UniformGrid)picker.Child;
        modeGrid.Rows = 0;
        modeGrid.Columns = 3;
        picker.SizeChanged += (_, e) => modeGrid.Columns = e.NewSize.Width < 430 ? 1 : 3;
        for (int i = 0; i < modes.Length; i++)
        {
            var radio = (RadioButton)modeGrid.Children[i];
            radio.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            radio.VerticalContentAlignment = VerticalAlignment.Stretch;
            radio.Margin = new Thickness(2);
            System.Windows.Automation.AutomationProperties.SetName(radio, modes[i].Item2);
        }
        picker.Margin = new Thickness(0, 8, 0, 10);
        body.Children.Add(picker);
        var seconds = new ComboBox { ItemsSource = Enumerable.Range(2, 19).Select(value => $"{value} 秒").ToArray(),
            SelectedIndex = Math.Clamp(Options.Seconds, 2, 20) - 2 };
        seconds.SelectionChanged += (_, _) =>
        {
            if (seconds.SelectedIndex < 0) return;
            save(Options with { Seconds = seconds.SelectedIndex + 2 });
            RenderPreview(false);
        };
        body.Children.Add(SettingsRows.Row("提醒停留时间", seconds));
        var page = new StackPanel { Children = { WrapMessageSources(body) } };
        SettingsRows.Section(page, "消息到了之后");
        var behavior = new StackPanel();
        var codes = new CheckBox { IsChecked = Options.CopyVerificationCode };
        codes.Click += (_, _) => { save(Options with { CopyVerificationCode = codes.IsChecked == true }); RenderPreview(false); };
        behavior.Children.Add(MessageSourceRow(new TextBlock { Text = "识别通知中的验证码", Foreground = SettingsRows.Ink },
            codes, "识别通知中的验证码", inGroup: true));
        var clear = new CheckBox { IsChecked = Options.ClearOpenedMessage };
        clear.Click += (_, _) => save(Options with { ClearOpenedMessage = clear.IsChecked == true });
        behavior.Children.Add(MessageSourceRow(new TextBlock { Text = "点击后从岛上移除消息", Foreground = SettingsRows.Ink },
            clear, "点击后从岛上移除消息", inGroup: true));
        page.Children.Add(WrapMessageSources(behavior));
        RenderPreview(false);
        return page;

        void RenderPreview(bool animate)
        {
            var mode = Options.Reminder;
            var sample = samples[sampleIndex];
            var label = new TextBlock { Text = mode == MessageReminder.Compact
                ? $"{sample.Title} · {sample.Subtitle}" : sample.Title,
                Foreground = Brushes.WhiteSmoke, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
            var text = new StackPanel { Children = { label } };
            if (mode != MessageReminder.Compact)
                text.Children.Add(new TextBlock { Text = sample.Subtitle, Foreground = Brushes.LightGray, TextWrapping = TextWrapping.Wrap });
            var line = new DockPanel();
            if (mode != MessageReminder.Compact && VerificationCode(sample) is { } code)
            {
                var copy = VerificationCopyButton(code);
                DockPanel.SetDock(copy, Dock.Right);
                line.Children.Add(copy);
            }
            var icon = SourceIcon(sample.Source);
            icon.Width = icon.Height = 22;
            line.Children.Add(icon);
            line.Children.Add(text);
            var card = new StackPanel();
            if (mode == MessageReminder.Panel)
            {
                card.Children.Add(new TextBlock { Text = "新消息 · 1", Foreground = Brushes.LightGray,
                    Margin = new Thickness(0, 0, 0, 7) });
                card.Children.Add(new Border { Height = 1, Background = SettingsRows.Brush("#2A2B2E"),
                    Margin = new Thickness(0, 0, 0, 9) });
            }
            card.Children.Add(line);
            var island = new Border { Background = SettingsRows.Brush("#101113"), Child = card, MaxWidth = 424,
                MinHeight = mode == MessageReminder.Panel ? 112 : 0,
                Padding = new Thickness(14, 12, 14, 12), CornerRadius = new CornerRadius(16),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            preview.Child = island;
            description.Text = $"提醒停留 {Options.Seconds} 秒。";
            if (animate) island.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
        }
    }

    private static FrameworkElement ModeIllustration(MessageReminder mode)
    {
        var silhouette = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        silhouette.Children.Add(new Border { Width = mode == MessageReminder.Panel ? 78 : 57,
            Height = mode == MessageReminder.Panel ? 32 : 11, CornerRadius = new CornerRadius(6),
            Background = SettingsRows.Brush("#11151A"), Padding = new Thickness(6, 3, 0, 0),
            Child = new System.Windows.Shapes.Ellipse { Width = 5, Height = 5, Fill = SettingsRows.Brush("#5DD6A3"),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top } });
        if (mode == MessageReminder.Banner)
            silhouette.Children.Add(new Border { Width = 72, Height = 20, CornerRadius = new CornerRadius(6),
                Background = SettingsRows.Brush("#11151A"), Margin = new Thickness(0, 3, 0, 0) });
        return new Border { Child = silhouette, Height = 58, CornerRadius = new CornerRadius(6), Background = SettingsRows.Track };
    }
}
