using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Island.App.UI;

internal static class WeatherHomeCard
{
    private static TextBlock Label(string value, double size, string ink = IslandTheme.Ink, bool bold = false)
    {
        var label = ExpandedTabs.Label(value, size, ink);
        label.VerticalAlignment = VerticalAlignment.Center;
        if (bold) label.FontWeight = FontWeights.SemiBold;
        return label;
    }

    internal static FrameworkElement Build(PluginItem item, Action<PluginItem> open)
    {
        var state = item.State;
        var card = WeatherCard.From(item);
        var button = ExpandedTabs.MakeFlatButton("");
        button.Margin = button.Padding = new Thickness(0);
        button.Cursor = Cursors.Hand;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.VerticalContentAlignment = VerticalAlignment.Stretch;
        button.ToolTip = $"{state.DisplayChoice} · {PluginCards.Status(item)}";
        AutomationProperties.SetName(button, $"打开天气 · {state.DisplayChoice} {card?.Temperature} {card?.Sky}");
        button.Click += (_, _) => open(item);
        var panel = new StackPanel { Width = 137 };
        var arrow = Label("›", 17);
        DockPanel.SetDock(arrow, Dock.Right);
        var name = Label(" 天气  ", 14, bold:true);
        var city = Label(state.Cities is [] ? "" : state.DisplayChoice, 12, IslandTheme.Muted);
        panel.Children.Add(new DockPanel { Children = { arrow, new WeatherGlyph(card?.Sky ?? "多云", 15), name, city } });
        if (card == null)
        {
            var hint = Label(state.Cities is [] ? "添加城市  ›" : item.Request != null ? "正在更新…" : "查看天气  ›", 14, IslandTheme.Accent);
            hint.Margin = new Thickness(0, 23, 0, 22);
            panel.Children.Add(hint);
        }
        else
        {
            string Metric(string prefix) => card.Metrics.FirstOrDefault(s => s.StartsWith(prefix, StringComparison.Ordinal)) ?? "";
            var reading = Label(card.Temperature.TrimEnd('C', 'F'), 28, IslandTheme.Accent, true);
            var apparent = Label(Metric("体感").TrimEnd('C', 'F'), 11, IslandTheme.Muted);
            apparent.Margin = new Thickness(4, 5, 0, 0);
            var numbers = new StackPanel { Margin = new Thickness(6, 0, 0, 0), Children =
            {
                new DockPanel { Children = { reading, apparent } },
                Label(card.Sky, 12, IslandTheme.Muted)
            } };
            panel.Children.Add(new DockPanel { Margin = new Thickness(0, 3, 0, 8), Children =
                { new WeatherGlyph(card.Sky, 39), numbers } });
            void Pair(string left, string right)
            {
                if (left == "" && right == "") return;
                var row = new Grid { Height = 21 };
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition());
                var second = Label(right, 12);
                Grid.SetColumn(second, 1);
                row.Children.Add(Label(left, 12));
                row.Children.Add(second);
                panel.Children.Add(row);
            }
            var range = card.Days[0][3].Split('–', StringSplitOptions.TrimEntries);
            if (range.Length == 2) Pair("最高 " + range[1], "最低 " + range[0]);
            string wind = Metric("风速");
            if (wind != "" && state.WindKmh is double speed) wind = WeatherCard.WindLabel(speed, state.WindDirection);
            Pair(Metric("湿度"), wind);
        }
        var layer = new Grid();
        if (card != null)
        {
            var texture = new Border { CornerRadius = new CornerRadius(14), IsHitTestVisible = false, Opacity = .5,
                OpacityMask = WeatherBackground.For(WeatherCard.Scene(card.Sky, state.WindKmh)) };
            texture.SetResourceReference(Border.BackgroundProperty, IslandTheme.Ink);
            layer.Children.Add(texture);
        }
        layer.Children.Add(new Viewbox { Child = panel, StretchDirection = StretchDirection.DownOnly,
            Margin = new Thickness(6), Stretch = Stretch.Uniform });
        button.Content = layer;
        return button;
    }
}
