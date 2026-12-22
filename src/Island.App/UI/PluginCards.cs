using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Island.App.UI;

internal static class PluginCards
{
    private static PluginCatalog Catalog => PluginCatalog.Current;

    internal static async void Import(string path, Action? installed = null)
    {
        try
        {
            if (new FileInfo(path).Length > 262144) throw new InvalidDataException("安装包超过 256 KB。");
            var package = PluginPackage.Read(await File.ReadAllBytesAsync(path));
            var m = package.Info;
            var old = Catalog.Find(m.Id);
            string action = old == null ? "安装并启用" : $"替换已安装的 {old.Info.Version} 版";
            string network = m.Network.Length == 0 ? "不联网" : "访问 " + m.Network[0];
            if (MessageBox.Show($"{m.Name}  ·  {m.Version}\n{m.Id}\n\n将运行 JavaScript，{network}，" +
                $"每 {m.RefreshMinutes} 分钟刷新。\n\n本地包未经签名验证，仅安装可信来源的插件。\n是否{action}？",
                "Island · 插件", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            await Catalog.Install(package, old);
            installed?.Invoke();
        }
        catch (Exception e) { MessageBox.Show(e.Message, "插件安装失败"); }
    }

    internal static string Status(PluginItem item)
    {
        if (item.State.Cities is []) return "请在天气设置中添加城市";
        string format = item.State.ClockFormat switch { "12 小时" => "hh:mm tt", "24 小时" => "HH:mm", _ => "t" };
        string stamp = item.State.Updated is { } time ? $"上次更新 {time:MM-dd} {time.ToString(format)}" : "暂无数据";
        return item.Request != null ? $"正在刷新  ·  {stamp}" : item.Error == null ? stamp : $"{item.Error}  {stamp}";
    }

    private static FrameworkElement DetailLine(string line)
    {
        // Plugins can use four spaces between fields to align successive rows.
        var fields = line.Split("    ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (fields.Length is < 2 or > 5) fields = [line];
        var row = new Grid { Margin = new Thickness(12, 6, 12, 6) };
        for (int i = 0; i < fields.Length; i++)
        {
            double weight = fields.Length == 5 ? i switch { 0 => .65, 1 => .8, 3 => 1.35, _ => 1 } : 1;
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(weight, GridUnitType.Star) });
            var text = ExpandedTabs.Label(fields[i], 13);
            text.TextWrapping = TextWrapping.Wrap;
            text.TextAlignment = i == 0 ? TextAlignment.Left :
                i == fields.Length - 1 ? TextAlignment.Right : TextAlignment.Center;
            Grid.SetColumn(text, i);
            row.Children.Add(text);
        }
        return row;
    }

    internal static ScrollViewer Panel(PluginItem item, Action settings)
    {
        var panel = new StackPanel { Margin = new Thickness(12, 6, 12, 6) };
        var view = item.State.View;
        var heading = ExpandedTabs.Label(view?.Title ?? item.State.DisplayChoice, 15);
        heading.FontWeight = FontWeights.SemiBold;
        heading.VerticalAlignment = VerticalAlignment.Center;
        var refresh = ExpandedTabs.MakeButton(item.Request == null ? "刷新" : "刷新中…");
        refresh.IsEnabled = item.Request == null && item.State.Cities is not [];
        refresh.Padding = new Thickness(12, 5, 12, 5);
        refresh.Click += (_, _) => _ = Catalog.Refresh(item);
        DockPanel.SetDock(refresh, Dock.Right);
        var header = new DockPanel { Children = { refresh } };
        if (WeatherCity.Supports(item.Info))
        {
            var configure = ExpandedTabs.MakeButton("设置");
            configure.Click += (_, _) => settings();
            DockPanel.SetDock(configure, Dock.Right);
            header.Children.Add(configure);
        }
        if (item.Info.Icon == "cloud-sun")
        {
            var logo = SettingsIcons.Create(item.Info.Icon, size: 22);
            logo.SetResourceReference(TextBlock.ForegroundProperty, IslandTheme.Accent);
            logo.Margin = new Thickness(0, 0, 9, 0);
            header.Children.Add(logo);
        }
        header.Children.Add(heading);
        panel.Children.Add(header);
        if (view != null)
        {
            var metric = ExpandedTabs.Label(view.Metric, 30, IslandTheme.Accent);
            metric.FontWeight = FontWeights.SemiBold;
            metric.Margin = new Thickness(0, 2, 0, 8);
            panel.Children.Add(metric);
            var rows = new StackPanel();
            foreach (string line in view.Lines)
            {
                if (rows.Children.Count > 0)
                {
                    var rule = new Border { Height = 1, Margin = new Thickness(12, 0, 12, 0), Opacity = .55 };
                    rule.SetResourceReference(Border.BackgroundProperty, IslandTheme.Edge);
                    rows.Children.Add(rule);
                }
                rows.Children.Add(DetailLine(line));
            }
            if (rows.Children.Count > 0)
            {
                var group = new Border { CornerRadius = new CornerRadius(12), Child = rows, Padding = new Thickness(0, 3, 0, 3) };
                group.SetResourceReference(Border.BackgroundProperty, IslandTheme.Tile);
                panel.Children.Add(group);
            }
        }
        var footer = ExpandedTabs.Label(Status(item), 12, item.Error == null ? IslandTheme.Muted : IslandTheme.Alert);
        footer.Margin = new Thickness(2, 10, 0, 0);
        footer.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(footer);
        return new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }
}
