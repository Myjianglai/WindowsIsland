using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Island.App.Persistence;
using static Island.App.UI.SettingsRows;

namespace Island.App.UI;

internal sealed class HomeCardSettings : StackPanel
{
    private readonly ObservableCollection<HomeCard> _order = new();
    private readonly System.Collections.Generic.Dictionary<HomeCard, CheckBox> _checks = new();
    private readonly StackPanel _rows = new();
    private readonly Grid _preview = new() { Height = 94, Margin = new Thickness(0, 8, 0, 12) };
    private readonly TextBlock _status = SettingsCards.Note("");
    private readonly Action _changed;
    internal HomeCardPreference[] Value => _order.Select(id => new HomeCardPreference(id, _checks[id].IsChecked == true)).ToArray();

    internal HomeCardSettings(HomeCardPreference[] settings, Action changed)
    {
        _changed = changed;
        foreach (var entry in settings)
        {
            _order.Add(entry.Card);
            var check = new CheckBox { IsChecked = entry.Enabled };
            _checks.Add(entry.Card, check);
            check.Checked += (_, _) => Update();
            check.Unchecked += (_, _) => Update();
        }
        Children.Add(ResetButton(() =>
        {
            _order.Clear();
            foreach (var id in Enum.GetValues<HomeCard>())
            {
                _order.Add(id);
                _checks[id].IsChecked = true;
            }
            BuildRows();
            Update();
        }));
        Section(this, "主页布局");
        Children.Add(SettingsCards.Note("拖动左侧手柄调整位置，也可以选中手柄后按 Alt + ↑ / ↓。卡片从左向右排列，时钟占两行。"));
        Children.Add(_preview);
        Children.Add(_status);
        Section(this, "显示的卡片");
        Children.Add(_rows);
        BuildRows();
        Loaded += (_, _) => { PluginCatalog.Current.Changed += Preview; Preview(); };
        Unloaded += (_, _) => PluginCatalog.Current.Changed -= Preview;
    }

    private void Update()
    {
        Preview();
        _changed();
    }

    private void BuildRows()
    {
        _rows.Children.Clear();
        foreach (var id in _order)
            _rows.Children.Add(AppearanceSettings.OrderRow(Label(id), _checks[id], id, _order, () =>
            {
                BuildRows();
                Update();
            }));
    }

    private void Preview()
    {
        var plugin = PluginCatalog.Current.All.FirstOrDefault(item => WeatherCity.Supports(item.Info));
        bool active = plugin?.State.Enabled == true;
        var layout = HomeLayout.Arrange(Value, active);
        _status.Text = plugin == null ? "安装并启用天气插件后，主页可显示天气卡片。" :
            !active ? "天气插件已停用，重新启用后会恢复卡片设置。" :
            "天气卡片跟随插件的主城市。点击卡片可打开完整天气页。";
        _preview.Children.Clear();
        _preview.ColumnDefinitions.Clear();
        _preview.RowDefinitions.Clear();
        if (layout.Length == 0)
        {
            _preview.Children.Add(SettingsCards.Note("当前没有可显示的卡片。"));
            return;
        }
        _preview.RowDefinitions.Add(new RowDefinition());
        _preview.RowDefinitions.Add(new RowDefinition());
        int columns = layout.Max(x => x.Column + x.Width);
        for (int i = 0; i < columns; i++) _preview.ColumnDefinitions.Add(new ColumnDefinition());
        foreach (var slot in layout)
        {
            bool weather = slot.Card == HomeCard.Weather;
            var tile = new Border { Background = weather ? Selection : Field, CornerRadius = new CornerRadius(8),
                BorderBrush = weather ? Accent : Rule, BorderThickness = new Thickness(1), Margin = new Thickness(2),
                ToolTip = Label(slot.Card), Child = new TextBlock { Text = Label(slot.Card), FontSize = 12,
                    Foreground = weather ? Accent : Ink, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis } };
            Grid.SetColumn(tile, slot.Column);
            Grid.SetRow(tile, slot.Row);
            Grid.SetColumnSpan(tile, slot.Width);
            Grid.SetRowSpan(tile, slot.Height);
            _preview.Children.Add(tile);
        }
    }

    private static string Label(HomeCard card) => card switch
    {
        HomeCard.Clock => "时钟与待办", HomeCard.Weather => "天气", HomeCard.System => "系统状态",
        HomeCard.Countdown => "倒计时", HomeCard.Focus => "专注", HomeCard.Year => "年度进度",
        HomeCard.Battery => "电池", HomeCard.Network => "网速", HomeCard.Jira => "Jira 工时",
        HomeCard.Water => "喝水", _ => card.ToString()
    };
}
