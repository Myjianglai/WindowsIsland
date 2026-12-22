using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static Island.App.UI.SettingsRows;

namespace Island.App.UI;

internal sealed partial class PluginSettingsPage
{
    private string? _picked;
    private string _query = "";

    internal void ConfigurePlugin(PluginItem item)
    {
        CloseDialog();
        _picked = item.Info.Id;
        _query = "";
        Navigate(1);
    }

    private void SettingsHub()
    {
        var search = Search("搜索插件");
        search.Text = _query;
        var list = new StackPanel();
        var sidebar = Box(new StackPanel { Margin = new Thickness(9), Children = { SearchBar(search), list } });
        sidebar.VerticalAlignment = VerticalAlignment.Top;
        var right = new StackPanel { Margin = new Thickness(16) };
        var detail = Box(right);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.Children.Add(sidebar);
        grid.Children.Add(detail);
        grid.SizeChanged += (_, e) =>
        {
            bool narrow = e.NewSize.Width < 640;
            grid.ColumnDefinitions[0].Width = narrow ? new GridLength(1, GridUnitType.Star) : new GridLength(215);
            grid.ColumnDefinitions[1].Width = narrow ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            Grid.SetRow(detail, narrow ? 1 : 0);
            Grid.SetColumn(detail, narrow ? 0 : 1);
            detail.Margin = narrow ? new Thickness(0, 12, 0, 0) : new Thickness(14, 0, 0, 0);
        };
        void Filter()
        {
            list.Children.Clear();
            right.Children.Clear();
            var items = Catalog.All.Where(p => $"{p.Info.Name} {p.Info.Id}".Contains(_query.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
            var selected = items.FirstOrDefault(p => p.Info.Id == _picked) ?? items.FirstOrDefault();
            if (selected == null)
            {
                right.Children.Add(SettingsCards.Note("没有匹配的已安装插件。"));
                right.Children.Add(ActionButton("浏览插件市场", Browse));
                return;
            }
            foreach (var p in items)
            {
                var select = ActionButton(p.Info.Name, () => { _picked = p.Info.Id; Filter(); }, true);
                select.Background = p == selected ? Selection : Brushes.Transparent;
                select.Padding = new Thickness(10, 9, 10, 9);
                select.Margin = new Thickness(0, 8, 0, 0);
                var label = new StackPanel { Width = 109, Margin = new Thickness(10,0,0,0), Children = {
                    Text(p.Info.Name, Ink, 14, bold:true), Text(!p.State.Enabled ? "已停用" : p.Error == null ? "运行中" : "需处理")
                } };
                select.Content = Horizontal(Logo(p, 29), label);
                list.Children.Add(select);
            }
            SettingsForm(right, selected);
        }
        Filter();
        search.TextChanged += (_, _) => { _query = search.Text; Filter(); };
        _cards.Children.Add(grid);
    }

    private void SettingsForm(StackPanel panel, PluginItem item, bool dialog = false)
    {
        var m = item.Info;
        if (!dialog)
        {
            var toggle = new CheckBox { IsChecked = item.State.Enabled, VerticalAlignment = VerticalAlignment.Center };
            StyleToggle(toggle, $"启用{m.Name}");
            toggle.Click += (_, _) => Run(() => Catalog.Configure(item, item.State with { Enabled = toggle.IsChecked == true }));
            SetDock(toggle, Dock.Right);
            var desc = new StackPanel { Margin = new Thickness(12,0,10,0), Children = {
                Text(m.Name, Ink, 17, bold:true), SettingsCards.Note($"v{m.Version} · {m.Description ?? m.Id}")
            } };
            panel.Children.Add(new DockPanel { Children = { Logo(item), toggle, desc } });
        }
        void Heading(string name)
        {
            var rule = Separator();
            rule.Margin = new Thickness(0, 16, 0, 14);
            panel.Children.Add(rule);
            var title = Text(name, Ink, 14, bold:true);
            title.Margin = new Thickness(0,0,0,6);
            panel.Children.Add(title);
        }
        void FieldRow(string label, FrameworkElement control)
        {
            var row = Row(label, control, true);
            row.BorderThickness = new Thickness(0);
            row.Padding = new Thickness(0, 4, 0, 4);
            row.MinHeight = 40;
            panel.Children.Add(row);
        }
        Heading(m.Options == null ? "基本设置" : $"{m.Setting}和单位");
        if (WeatherCity.Supports(m))
        {
            CityEditor(panel, item);
            FieldRow("天气数据源", Text("Open-Meteo", Ink, 13));
            int[] periods = [3, 7, 14];
            FieldRow("预报天数", SettingsRows.Choices(Array.IndexOf(periods, item.State.ForecastDays),
                i => Run(() => Catalog.Configure(item, item.State with { ForecastDays = periods[i] })),
                "3 日", "7 日", "14 日"));
        }
        else
        {
            var choice = new ComboBox { ItemsSource = m.Choices.Keys, SelectedItem = item.State.Choice };
            choice.SelectionChanged += (_, _) =>
            {
                if (choice.SelectedItem is string value && value != item.State.Choice)
                    Run(() => Catalog.Configure(item, item.State with { Choice = value }));
            };
            FieldRow(m.Setting, choice);
        }
        void Set(string key, string value)
        {
            var next = new Dictionary<string,string>(item.State.Options ?? new()) { [key] = value };
            Run(() => Catalog.Configure(item, item.State with { Options = next }));
        }
        var options = m.Options ?? new Dictionary<string,string[]>();
        foreach (var (key, values) in options.Where(o => o.Value is not ["开启","关闭"]))
        {
            var buttons = new WrapPanel();
            foreach (string value in values)
            {
                var pick = ActionButton(value, () => Set(key, value), true);
                bool current = value == (item.State.Options?.GetValueOrDefault(key) ?? values[0]);
                pick.Background = current ? Selection : Brushes.Transparent;
                pick.Foreground = current ? Accent : Ink;
                pick.MinHeight = 28;
                pick.MinWidth = 46;
                pick.Padding = new Thickness(9, 3, 9, 3);
                buttons.Children.Add(pick);
            }
            var group = Box(buttons, 11);
            group.Padding = new Thickness(3);
            group.MaxWidth = 210;
            group.Background = Field;
            FieldRow(key, group);
        }
        if (WeatherCity.Supports(m))
        {
            string[] formats = ["跟随系统", "24 小时", "12 小时"];
            FieldRow("时间格式", SettingsRows.Choices(Math.Max(0, Array.IndexOf(formats, item.State.ClockFormat)),
                i => Run(() => Catalog.Configure(item, item.State with { ClockFormat = formats[i] })), formats));
        }
        var interval = new ComboBox { ItemsSource = new[] { 10, 15, 30, 60, 120, m.RefreshMinutes }.Distinct().Order().Select(v => $"{v} 分钟").ToArray(),
            SelectedItem = $"{item.State.Interval ?? m.RefreshMinutes} 分钟" };
        interval.SelectionChanged += (_, _) =>
        {
            if (interval.SelectedItem is string label && int.TryParse(label.Split(' ')[0], out int minutes))
                Run(() => Catalog.Configure(item, item.State with { Interval = minutes }));
        };
        FieldRow("刷新间隔", interval);
        var switches = options.Where(o => o.Value is ["开启","关闭"]).ToArray();
        if (switches.Length != 0) Heading("岛上页面");
        foreach (var (key, values) in switches)
        {
            var check = new CheckBox { IsChecked = (item.State.Options?.GetValueOrDefault(key) ?? values[0]) == "开启" };
            check.Click += (_, _) => Set(key, check.IsChecked == true ? "开启" : "关闭");
            FieldRow(key, check);
        }
        Heading("收起条");
        var compact = new CheckBox { IsChecked = item.State.Compact };
        compact.Click += (_, _) => Run(() => Catalog.Configure(item, item.State with { Compact = compact.IsChecked == true }));
        FieldRow("在收起条显示" + m.Name, compact);
        if (dialog) return;
        var stamp = SettingsCards.Note(item.State.Enabled ? PluginCards.Status(item) : "已停用");
        stamp.Margin = new Thickness(0,10,0,0);
        panel.Children.Add(stamp);
    }

    private void PluginActions()
    {
        _cards.Children.Add(Text("插件动作", Ink, 16, bold:true));
        if (!Catalog.All.Any()) _cards.Children.Add(ActionButton("浏览插件市场", Browse));
        foreach (var item in Catalog.All)
        {
            var run = IconAction("立即刷新", "refresh-cw", () => _ = Catalog.Refresh(item), true);
            run.IsEnabled = item.State.Enabled && item.State.Cities is not [] && item.Request == null;
            var restart = IconAction("重启", "restart", () => _ = Catalog.Restart(item));
            restart.Margin = new Thickness(8,0,8,0);
            restart.IsEnabled = item.State.Enabled && item.State.Cities is not [];
            var actions = new WrapPanel { Children = { run, restart, IconAction("查看日志", "activity", () => Detail(item, 2)) } };
            actions.Margin = new Thickness(0,14,0,0);
            var name = new DockPanel { Children = { Logo(item, 36), new StackPanel { Margin = new Thickness(12,0,0,0),
                Children = { Text(item.Info.Name, Ink, 14, bold:true), Text(item.State.Enabled ? PluginCards.Status(item) : "已停用") } } } };
            var card = Box(new StackPanel { Children = { name, actions } });
            card.Margin = new Thickness(0,12,0,0);
            card.Padding = new Thickness(14);
            _cards.Children.Add(card);
        }
    }
}
