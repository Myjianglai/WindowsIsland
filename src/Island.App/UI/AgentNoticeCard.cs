using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Island.Core.Events;

namespace Island.App.UI;

internal static partial class AgentNoticeCard
{
    internal const double MaximumHeight = 340;

    public static double PreferredWidth(AgentNoticeStyle style) => style switch
    {
        AgentNoticeStyle.Compact => 340,
        AgentNoticeStyle.Wings => 460,
        _ => 420
    };

    public static FrameworkElement Build(IslandEvent notice, Action? open = null, Action? dismiss = null)
    {
        var options = AgentReminders.Options.Appearance;
        var payload = notice.AgentNotice!;
        var compact = options.Style == AgentNoticeStyle.Compact;
        var wings = options.Style == AgentNoticeStyle.Wings ||
            payload.Kind == AgentNoticeKind.Multiple && options.Stack == AgentNoticeStack.Wings;
        var icon = ActivityPanel.SourceIcon(notice.Source);
        icon.Width = icon.Height = compact ? 15 : 20;
        icon.Margin = new Thickness(0);
        var badge = new Border
        {
            Width = compact ? 28 : 34, Height = compact ? 28 : 34, CornerRadius = new CornerRadius(8),
            Margin = wings ? new Thickness(9, 0, 0, 0) : new Thickness(0, 0, 9, 0),
            VerticalAlignment = VerticalAlignment.Center, Child = icon
        };
        badge.SetResourceReference(Border.BackgroundProperty, IslandTheme.MessageCard);
        var title = ExpandedTabs.Label(notice.Title, compact ? 13 : 16);
        title.FontWeight = FontWeights.SemiBold;
        title.VerticalAlignment = VerticalAlignment.Center;
        var metadata = ExpandedTabs.Label(notice.Subtitle ?? "", 12, IslandTheme.Muted);
        metadata.Margin = new Thickness(0, 2, 0, 0);
        metadata.Visibility = options.InlineMetadata && !string.IsNullOrWhiteSpace(notice.Subtitle)
            ? Visibility.Visible : Visibility.Collapsed;

        var top = new DockPanel();
        if (dismiss is not null)
        {
            var close = ExpandedTabs.MakeButton("×");
            close.FontSize = 17;
            close.Width = close.Height = 27;
            close.Padding = new Thickness(0);
            close.Margin = new Thickness(8, 0, 0, 0);
            close.VerticalAlignment = VerticalAlignment.Center;
            close.ToolTip = "关闭提醒";
            System.Windows.Automation.AutomationProperties.SetName(close, "关闭提醒");
            close.Click += (_, _) => dismiss();
            DockPanel.SetDock(close, Dock.Right);
            top.Children.Add(close);
        }
        DockPanel.SetDock(badge, wings ? Dock.Right : Dock.Left);
        top.Children.Add(badge);
        top.Children.Add(new StackPanel { Children = { title, metadata } });
        title.ToolTip = notice.Title;
        metadata.ToolTip = notice.Subtitle;
        if (!options.InlineMetadata) top.ToolTip = notice.Subtitle;
        var content = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        content.Children.Add(top);

        if (payload.Kind == AgentNoticeKind.Approval && payload.Preview)
        {
            var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            foreach (var (label, key, _) in ApprovalActions())
            {
                var button = ExpandedTabs.MakeButton(label);
                button.IsEnabled = false;
                if (options.ShowShortcuts) button.ToolTip = key;
                actions.Children.Add(button);
            }
            DockPanel.SetDock(actions, Dock.Bottom);
            content.Children.Add(actions);
        }
        else if (open is not null && payload.Open is not null)
        {
            var view = ExpandedTabs.MakeFlatButton("查看会话");
            view.HorizontalAlignment = HorizontalAlignment.Right;
            view.Margin = new Thickness(0, 6, 0, 0);
            view.Click += (_, _) => open();
            DockPanel.SetDock(view, Dock.Bottom);
            content.Children.Add(view);
        }

        if (!string.IsNullOrWhiteSpace(payload.Detail) &&
            !(payload.Kind == AgentNoticeKind.Multiple && options.Stack == AgentNoticeStack.Count))
        {
            int lines = payload.Kind == AgentNoticeKind.Approval ? options.CommandLines : options.MessageLines;
            double lineHeight = compact ? 18 : 21;
            var text = ExpandedTabs.Label("", compact ? 12 : 13);
            text.TextWrapping = TextWrapping.Wrap;
            text.TextTrimming = TextTrimming.None;
            text.LineHeight = lineHeight;
            text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            text.Padding = new Thickness(9, 6, 8, 7);
            SetDetail(text, payload.Detail, options.Markdown && payload.Kind != AgentNoticeKind.Approval);
            var scroll = new ScrollViewer
            {
                Content = text, MaxHeight = Math.Clamp(lines <= 0 ? 12 : lines, 1, 12) * lineHeight + 13,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = options.AlwaysScrollbar ? ScrollBarVisibility.Visible : ScrollBarVisibility.Auto
            };
            scroll.SetResourceReference(FrameworkElement.StyleProperty, "AgentNoticeBodyScroll");
            System.Windows.Automation.AutomationProperties.SetName(scroll, "提醒正文");
            var body = new Border { Margin = new Thickness(0, 8, 0, 0), CornerRadius = new CornerRadius(7), Child = scroll };
            body.SetResourceReference(Border.BackgroundProperty, IslandTheme.MessagePanel);
            content.Children.Add(body);
        }
        else content.LastChildFill = false;

        if (open is not null)
        {
            top.Cursor = Cursors.Hand;
            title.MouseLeftButtonUp += (_, _) => open();
            metadata.MouseLeftButtonUp += (_, _) => open();
            icon.MouseLeftButtonUp += (_, _) => open();
        }
        var shell = new Border { CornerRadius = new CornerRadius(wings ? 14 : 10), Child = content,
            Margin = new Thickness(7, options.BelowNotch ? 8 : 5, 7, 5),
            Padding = new Thickness(compact ? 9 : 11, 8, compact ? 9 : 11, 8),
            BorderThickness = new Thickness(1), MaxHeight = MaximumHeight };
        shell.SetResourceReference(Border.BorderBrushProperty, IslandTheme.Edge);
        shell.SetResourceReference(Border.BackgroundProperty, wings ? IslandTheme.Tile : IslandTheme.BackgroundColor);
        return shell;
    }

    public static IEnumerable<(string Label, string Key, string Decision)> ApprovalActions()
    {
        (string, string, string)[] actions =
            [("拒绝", "Ctrl+Alt+N", "deny"), ("交回原应用", "Ctrl+Alt+T", "terminal"), ("允许本次", "Ctrl+Alt+Y", "allow")];
        return AgentReminders.Options.Appearance.AllowOnLeft ? actions.Reverse() : actions;
    }

    public static void SetDetail(TextBlock text, string value, bool markdown)
    {
        if (!markdown) { text.Text = value; return; }
        string[] lines = value.ReplaceLineEndings("\n").Split('\n');
        for (int index = 0; index < lines.Length; index++)
        {
            if (index > 0) text.Inlines.Add(new LineBreak());
            string line = lines[index];
            string trimmed = line.TrimStart();
            if (trimmed.StartsWith("#")) text.Inlines.Add(new Bold(new Run(trimmed.TrimStart('#', ' '))));
            else
            {
                if (trimmed.StartsWith("- ") || trimmed.StartsWith("* ")) line = "• " + trimmed[2..];
                int start = 0;
                foreach (Match token in InlineMarkup().Matches(line))
                {
                    text.Inlines.Add(new Run(line[start..token.Index]));
                    string markup = token.Value;
                    Inline styled = markup.StartsWith("**") ? new Bold(new Run(markup[2..^2]))
                        : markup.StartsWith('`') ? new Run(markup[1..^1]) { FontFamily = new FontFamily("Consolas") }
                        : new Italic(new Run(markup[1..^1]));
                    text.Inlines.Add(styled);
                    start = token.Index + token.Length;
                }
                text.Inlines.Add(new Run(line[start..]));
            }
        }
    }

    [GeneratedRegex(@"\*\*[^*]+\*\*|`[^`]+`|\*[^*]+\*", RegexOptions.NonBacktracking)]
    private static partial Regex InlineMarkup();
}
