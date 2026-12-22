using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Island.App.UI;

internal static class WeatherPanel
{
    private static TextBlock Text(string value, double size, string ink = IslandTheme.Ink, bool bold = false)
    {
        var text = ExpandedTabs.Label(value, size, ink);
        text.VerticalAlignment = VerticalAlignment.Center;
        if (bold) text.FontWeight = FontWeights.SemiBold;
        return text;
    }

    private static Border Tile(UIElement child, Thickness padding)
    {
        var tile = new Border { Child = child, CornerRadius = new CornerRadius(16), Padding = padding };
        tile.SetResourceReference(Border.BackgroundProperty, IslandTheme.Tile);
        return tile;
    }

    private static Border Divider(UIElement child)
    {
        var line = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Child = child };
        line.SetResourceReference(Border.BorderBrushProperty, IslandTheme.Edge);
        return line;
    }

    private static Button ActionButton(string title, Action run)
    {
        var button = ExpandedTabs.MakeButton(title);
        button.Margin = new Thickness(5, 0, 0, 0);
        button.Padding = new Thickness(9, 4, 9, 4);
        button.Click += (_, _) => run();
        return button;
    }

    internal static Button Compact(PluginItem item, WeatherCard card, Action open)
    {
        var temp = ExpandedTabs.Label(card.Temperature, 16, IslandTheme.Accent);
        temp.FontWeight = FontWeights.SemiBold;
        temp.Margin = new Thickness(7, 0, 10, 0);
        var city = ExpandedTabs.Label(item.State.DisplayChoice + (item.Error == null ? "" : " *"), 14);
        city.MaxWidth = 110;
        var rule = new Border { Width = 1, Height = 16, Margin = new Thickness(12, 0, 12, 0) };
        rule.SetResourceReference(Border.BackgroundProperty, IslandTheme.Edge);
        var row = new StackPanel { Orientation = Orientation.Horizontal,
            Children = { new WeatherGlyph(card.Sky, 20), temp, ExpandedTabs.Label(card.Sky, 14), rule, city } };
        foreach (FrameworkElement child in row.Children) child.VerticalAlignment = VerticalAlignment.Center;
        var button = ActionButton("", open);
        button.Background = Brushes.Transparent;
        button.Padding = new Thickness(5, 0, 6, 0);
        button.Margin = new Thickness(0);
        button.Content = row;
        button.ToolTip = $"{item.State.DisplayChoice} · {PluginCards.Status(item)}";
        AutomationProperties.SetName(button, $"{item.State.DisplayChoice} {card.Temperature} {card.Sky}，打开天气");
        return button;
    }

    private static FrameworkElement RainChance(string field)
    {
        var text = Text("—", 12);
        text.TextAlignment = TextAlignment.Right;
        text.Width = 36;
        DockPanel.SetDock(text, Dock.Right);
        var group = new DockPanel { VerticalAlignment = VerticalAlignment.Center, Children = { text } };
        if (int.TryParse(field.Replace("降水", "").Trim().TrimEnd('%'), out int percent) && percent is >= 0 and <= 100)
        {
            text.Text = $"{percent}%";
            var bar = new ProgressBar { Minimum = 0, Maximum = 100, Value = percent, Height = 5,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 3, 0) };
            bar.SetResourceReference(FrameworkElement.StyleProperty, "QuotaProgress");
            bar.SetResourceReference(Control.ForegroundProperty, IslandTheme.Accent);
            bar.SetResourceReference(Control.BackgroundProperty, IslandTheme.Edge);
            AutomationProperties.SetName(bar, "降水概率");
            group.Children.Add(bar);
        }
        group.ToolTip = "降水概率 " + text.Text;
        return group;
    }

    private sealed class ForecastList : ScrollViewer { }

    internal static bool OverForecastList(DependencyObject? target)
    {
        while (target is Visual)
        {
            if (target is ForecastList list) return list.ScrollableHeight > 0;
            target = VisualTreeHelper.GetParent(target);
        }
        return false;
    }

    internal static Border Build(PluginItem item, WeatherCard card, Action settings)
    {
        var body = new StackPanel();
        var header = new DockPanel { Margin = new Thickness(4, 0, 0, 0) };
        var configure = ActionButton("设置", settings);
        configure.ToolTip = "打开天气设置";
        AutomationProperties.SetName(configure, "天气设置");
        var refresh = ActionButton(item.Request == null ? "刷新" : "刷新中…", () => _ = PluginCatalog.Current.Refresh(item));
        refresh.IsEnabled = item.Request == null;
        foreach (var action in new[] { configure, refresh })
        {
            DockPanel.SetDock(action, Dock.Right);
            header.Children.Add(action);
        }
        var stamp = Text(PluginCards.Status(item), 12);
        stamp.MaxWidth = 240;
        stamp.Margin = new Thickness(6, 0, 8, 0);
        stamp.ToolTip = stamp.Text;
        DockPanel.SetDock(stamp, Dock.Right);
        header.Children.Add(stamp);
        var pin = new Path { Width = 14, Height = 18, Stretch = Stretch.Uniform,
            Data = Geometry.Parse("F0 M10,23 Q1,13 1,9 A9,9 0 1 1 19,9 Q19,13 10,23 Z M7,9 A3,3 0 1 1 13,9 A3,3 0 1 1 7,9") };
        pin.SetResourceReference(Shape.FillProperty, IslandTheme.Ink);
        header.Children.Add(pin);
        var title = Text(item.State.DisplayChoice + "  ·  天气预报", 17, bold:true);
        title.ToolTip = title.Text;
        title.Margin = new Thickness(8, 0, 0, 0);
        header.Children.Add(title);
        body.Children.Add(header);

        var forecast = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        forecast.ColumnDefinitions.Add(new ColumnDefinition());
        forecast.ColumnDefinitions.Add(new ColumnDefinition());
        forecast.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        forecast.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var current = new StackPanel();
        var reading = new StackPanel { Margin = new Thickness(18, 0, 0, 0),
            Children = { Text(card.Temperature, 38, IslandTheme.Accent, true), Text(card.Sky, 17, bold:true) } };
        if (card.Metrics.Length > 0) reading.Children.Add(Text(string.Join("    ", card.Metrics), 14));
        current.Children.Add(new DockPanel { Margin = new Thickness(12, 0, 0, 10), Height = 94,
            Children = { new WeatherGlyph(card.Sky, 74), reading } });
        var hourly = new StackPanel();
        var label = Text("小时预报", 16, bold:true);
        label.Margin = new Thickness(15, 8, 0, 3);
        hourly.Children.Add(label);
        FrameworkElement chart;
        if (item.State.Hours is { Length: >= 2 } hours)
        {
            chart = new HourlyCurve(hours, card.Temperature.EndsWith('F'), item.State.ClockFormat);
            AutomationProperties.SetName(chart, "小时气温变化");
        }
        else chart = new Border { Padding = new Thickness(17, 0, 0, 0),
            Child = Text(item.Request != null ? "正在获取小时预报…" : "暂无小时预报，请点击刷新。", 14) };
        chart.Height = 116;
        hourly.Children.Add(chart);
        current.Children.Add(Tile(hourly, new Thickness(0, 0, 0, 6)));
        forecast.Children.Add(current);
        var days = new StackPanel();
        string period = $"{item.State.ForecastDays} 日天气";
        if (card.Days.Length < item.State.ForecastDays) period += $"  ·  当前可用 {card.Days.Length} 日";
        var heading = Text(period, 16, bold:true);
        heading.Margin = new Thickness(0, 0, 0, 6);
        var caption = new DockPanel();
        if (card.Days[0].Length == 5)
        {
            var rainLabel = Text("降水概率", 12, IslandTheme.Muted);
            rainLabel.Margin = new Thickness(0, 0, 6, 6);
            DockPanel.SetDock(rainLabel, Dock.Right);
            caption.Children.Add(rainLabel);
        }
        caption.Children.Add(heading);
        days.Children.Add(caption);
        var rows = new StackPanel();
        bool scroll = card.Days.Length > 3;
        var list = new ForecastList { Content = rows, Height = 180,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = scroll ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled };
        AutomationProperties.SetName(list, period);
        days.Children.Add(list);
        foreach (var day in card.Days)
        {
            var row = new Grid();
            void Cell(FrameworkElement child, double weight)
            {
                Grid.SetColumn(child, row.ColumnDefinitions.Count);
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(weight, GridUnitType.Star) });
                row.Children.Add(child);
            }
            Cell(Text(day[0], 14), .72);
            Cell(Text(day[1], 13, IslandTheme.Muted), .82);
            Cell(new WeatherGlyph(day[2], 20) { HorizontalAlignment = HorizontalAlignment.Left }, .44);
            Cell(Text(day[2], 13), .92);
            Cell(Text(day[3], 13, IslandTheme.Accent), 1.25);
            if (day.Length == 5) Cell(RainChance(day[4]), 1.35);
            var line = Divider(row);
            line.Height = scroll ? 36 : 60;
            rows.Children.Add(line);
        }
        var credit = Divider(Text(card.Credit, 12, IslandTheme.Muted));
        credit.Padding = new Thickness(0, 8, 0, 0);
        days.Children.Add(credit);
        var daily = Tile(days, new Thickness(14, 11, 14, 10));
        forecast.Children.Add(daily);
        // Stack only when the shared island size is constrained by the screen.
        forecast.SizeChanged += (_, e) =>
        {
            bool narrow = e.NewSize.Width < 840;
            forecast.ColumnDefinitions[1].Width = narrow ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            Grid.SetColumn(daily, narrow ? 0 : 1);
            Grid.SetRow(daily, narrow ? 1 : 0);
            daily.Margin = narrow ? new Thickness(0, 14, 0, 0) : new Thickness(16, 0, 0, 0);
        };
        body.Children.Add(forecast);
        var viewport = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        // Share available height between the chart and daily list when the navigation wraps.
        viewport.SizeChanged += (_, e) =>
        {
            double extra = Math.Clamp(Math.Floor((e.NewSize.Height - 300) / 3) * 3, 0, 60);
            chart.Height = 116 + extra;
            list.Height = 180 + extra;
            foreach (Border line in rows.Children) line.Height = scroll ? 36 : list.Height / 3;
        };
        var texture = new Border
        {
            IsHitTestVisible = false, CornerRadius = new CornerRadius(16),
            OpacityMask = WeatherBackground.For(WeatherCard.Scene(card.Sky, item.State.WindKmh))
        };
        texture.SetResourceReference(Border.BackgroundProperty, IslandTheme.Ink);
        viewport.Margin = new Thickness(14, 10, 14, 12);
        return new Border { Child = new Grid { Children = { texture, viewport } } };
    }
}
