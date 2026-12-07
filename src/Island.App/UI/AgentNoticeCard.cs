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
    public static FrameworkElement Build(IslandEvent notice, Action? open = null, Action? dismiss = null)
    {
        var options = AgentReminders.Options.Appearance;
        var payload = notice.AgentNotice!;
        var compact = options.Style == AgentNoticeStyle.Compact;
        var wings = options.Style == AgentNoticeStyle.Wings ||
            payload.Kind == AgentNoticeKind.Multiple && options.Stack == AgentNoticeStack.Wings;
        var icon = ActivityPanel.SourceIcon(notice.Source);
        icon.Width = icon.Height = compact ? 14 : 20;
        var title = ExpandedTabs.Label(notice.Title, compact ? 13 : 16);
        title.FontWeight = FontWeights.SemiBold;
        title.VerticalAlignment = VerticalAlignment.Center;
        var metadata = ExpandedTabs.Label(notice.Subtitle ?? "", 12, IslandTheme.Muted);
        metadata.TextWrapping = TextWrapping.Wrap;
        metadata.Margin = new Thickness(0, 3, 0, 0);

        var top = new DockPanel();
        DockPanel.SetDock(icon, wings ? Dock.Right : Dock.Left);
        top.Children.Add(icon);
        if (dismiss is not null)
        {
            var close = ExpandedTabs.MakeFlatButton("关闭");
            close.FontSize = 11;
            close.Click += (_, _) => dismiss();
            DockPanel.SetDock(close, Dock.Right);
            top.Children.Add(close);
        }
        top.Children.Add(new StackPanel { Children = { title, metadata } });
        var content = new StackPanel { Children = { top } };
        if (!options.InlineMetadata)
        {
            metadata.Visibility = Visibility.Collapsed;
            top.ToolTip = notice.Subtitle;
        }
        if (payload.Detail is { Length: > 0 } detail &&
            !(payload.Kind == AgentNoticeKind.Multiple && options.Stack == AgentNoticeStack.Count))
        {
            int lines = payload.Kind == AgentNoticeKind.Approval ? options.CommandLines : options.MessageLines;
            var text = ExpandedTabs.Label("", compact ? 11 : 13);
            text.TextWrapping = TextWrapping.Wrap;
            text.TextTrimming = TextTrimming.None;
            SetDetail(text, detail, options.Markdown && payload.Kind != AgentNoticeKind.Approval);
            var scroll = new ScrollViewer { Content = text, Margin = new Thickness(0, 6, 0, 0),
                MaxHeight = (lines <= 0 ? 12 : lines) * 19,
                VerticalScrollBarVisibility = options.AlwaysScrollbar ? ScrollBarVisibility.Visible : ScrollBarVisibility.Auto };
            content.Children.Add(scroll);
        }
        if (payload.Kind == AgentNoticeKind.Approval && payload.Preview)
        {
            var actions = new WrapPanel { Margin = new Thickness(0, 7, 0, 0) };
            foreach (var (label, key, _) in ApprovalActions())
            {
                var button = ExpandedTabs.MakeButton(label);
                button.IsEnabled = false;
                if (options.ShowShortcuts) button.ToolTip = key;
                actions.Children.Add(button);
            }
            content.Children.Add(actions);
        }
        if (open is not null)
        {
            top.Cursor = Cursors.Hand;
            title.MouseLeftButtonUp += (_, _) => open();
            metadata.MouseLeftButtonUp += (_, _) => open();
            icon.MouseLeftButtonUp += (_, _) => open();
        }
        var shell = new Border { CornerRadius = new CornerRadius(wings ? 14 : 8), Child = content,
            Margin = new Thickness(10, options.BelowNotch ? 13 : 6, 10, 5),
            Padding = new Thickness(compact ? 9 : 13, compact ? 5 : 9, compact ? 9 : 13, 7),
            BorderThickness = new Thickness(wings ? 1 : 0) };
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
