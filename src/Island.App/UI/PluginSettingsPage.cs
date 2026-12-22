using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.Win32;
using static Island.App.UI.SettingsRows;

namespace Island.App.UI;

internal sealed partial class PluginSettingsPage : DockPanel
{
    private static PluginCatalog Catalog => PluginCatalog.Current;
    private static readonly Brush Green = Brushes.MediumSeaGreen;
    private static readonly Brush Amber = Brushes.DarkGoldenrod;
    private readonly WrapPanel _summary = new() { Margin = new Thickness(4, 0, 0, 12) };
    private readonly TextBox _search = new() { Width = 196, Height = 30, ToolTip = "搜索已装的插件" };
    private readonly WrapPanel _filters = new();
    private readonly StackPanel _body = new();
    private int _filter;
    internal Action? OpenOverview;
    internal StackPanel Actions { get; } = Horizontal();
    internal Border Overlay { get; } = new()
    {
        Background = new SolidColorBrush(Color.FromArgb(132, 0, 0, 0)),
        Visibility = Visibility.Collapsed, Padding = new Thickness(24)
    };

    internal PluginSettingsPage()
    {
        Actions.HorizontalAlignment = HorizontalAlignment.Right;
        Actions.VerticalAlignment = VerticalAlignment.Center;
        var install = IconAction("从文件安装", "upload", Pick);
        install.Margin = new Thickness(0, 0, 8, 0);
        Actions.Children.Add(install);
        var market = IconAction("浏览插件市场", "store", Browse, true);
        Actions.Children.Add(market);
        var more = More(() => [
            Option("检查更新", "refresh-cw", () => { Browse(); _ = Reload(); }, !_loading),
            Option("浏览本地插件包", "puzzle", LocalPackages),
            Option("打开插件文件夹", "folder-open", () =>
            {
                Directory.CreateDirectory(Catalog.Folder);
                Process.Start(new ProcessStartInfo(Catalog.Folder) { UseShellExecute = true });
            }),
            Option("刷新已启用插件", "restart", () =>
            {
                foreach (var item in Catalog.Active.ToArray()) _ = Catalog.Refresh(item);
            }, Catalog.Active.Any(), separate: true)
        ]);
        more.Margin = new Thickness(8, 0, 0, 0);
        more.BorderThickness = new Thickness(1);
        Actions.Children.Add(more);
        AutomationProperties.SetName(_search, "搜索已装的插件");
        var placeholder = Text("搜索已装的插件", Muted, 12, 9);
        placeholder.IsHitTestVisible = false;
        var clear = Symbol("清除搜索", SettingsIcons.Create("x", Muted, 13), () => _search.Clear());
        clear.HorizontalAlignment = HorizontalAlignment.Right;
        clear.Visibility = Visibility.Collapsed;
        _search.Padding = new Thickness(8, 3, 30, 3);
        _search.TextChanged += (_, _) =>
        {
            placeholder.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            clear.Visibility = _search.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            Draw();
        };
        _searchBox = new Grid { Children = { _search, placeholder, clear }, Margin = new Thickness(0, 0, 8, 8) };
        _marketSearch = SearchBar(_keyword);
        _installed = new StackPanel
        {
            Margin = new Thickness(0, 0, 10, 16),
            Children = { _summary, new WrapPanel { Children = { _searchBox, _filters } }, _body }
        };
        BuildNavigation();
        Loaded += (_, _) => { Catalog.Changed += Changed; Navigate(_section); _ = Reload(); };
        Unloaded += (_, _) => { Catalog.Changed -= Changed; _timer.Stop(); CloseDialog(); };
        Overlay.MouseLeftButtonDown += (_, e) => { if (e.OriginalSource == Overlay) CloseDialog(); };
        Overlay.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { CloseDialog(); e.Handled = true; } };
    }

    private readonly Grid _searchBox;
    private void Changed()
    {
        RefreshSection();
        if (_selected != null && Catalog.Find(_selected.Info.Id) != _selected) CloseDialog();
        else _updateDetail?.Invoke();
    }

    private void Pick()
    {
        var pick = new OpenFileDialog { Filter = "Island 插件|*.island" };
        if (pick.ShowDialog(Window.GetWindow(this)) == true) PluginCards.Import(pick.FileName, CloseDialog);
    }

    private void Run(Action action)
    {
        try { action(); }
        catch (Exception e)
        {
            MessageBox.Show(Window.GetWindow(this), e.Message, "插件操作失败");
            Changed();
        }
    }

    private static StackPanel Horizontal(params UIElement[] children)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var child in children) panel.Children.Add(child);
        return panel;
    }

    private static TextBlock Text(string value, Brush? brush = null, double size = 12.5, double left = 0, bool bold = false)
        => new() { Text = value, FontSize = size, Foreground = brush ?? Muted, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(left, 0, 0, 0),
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };

    private static Button ActionButton(string label, Action action, bool flat = false)
    {
        var button = new Button { Content = label, Cursor = Cursors.Hand, FontSize = 13 };
        button.SetResourceReference(StyleProperty, "PluginButton");
        if (flat) { button.BorderThickness = new Thickness(0); button.Background = Brushes.Transparent; }
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => action();
        return button;
    }

    private static Button IconAction(string label, string glyph, Action click, bool accent = false)
    {
        var button = ActionButton(label, click);
        var color = accent ? Accent : Ink;
        button.Content = Horizontal(SettingsIcons.Create(glyph, color, 15), Text(label, color, 13, 7, true));
        if (accent) { button.Background = Selection; button.BorderBrush = Selection; }
        return button;
    }

    private static Button Symbol(string title, FrameworkElement icon, Action click)
    {
        var button = ActionButton(title, click, true);
        button.ToolTip = title;
        button.Content = icon;
        button.Padding = new Thickness(5);
        button.Width = 32;
        button.Height = 32;
        return button;
    }

    private MenuItem Option(string name, string icon, Action click, bool enabled = true, bool separate = false, bool danger = false)
    {
        var color = danger ? Brush(Surface.Color.R < 128 ? "#FF9AA9" : "#B82740") : Muted;
        var item = new MenuItem { Header = name, IsEnabled = enabled, Icon = SettingsIcons.Create(icon, color, 16),
            Tag = separate ? "separate" : null };
        if (danger) item.Foreground = color;
        item.Click += (_, _) => Run(click);
        return item;
    }

    private static ContextMenu Flyout(Button owner, MenuItem[] items)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = owner, Placement = PlacementMode.Custom, FontFamily = owner.FontFamily,
            Style = (Style)owner.FindResource("PluginFlyout"),
            CustomPopupPlacementCallback = (popup, target, _) =>
            [
                new(new Point(target.Width - popup.Width + 10, target.Height - 1), PopupPrimaryAxis.Horizontal),
                new(new Point(target.Width - popup.Width + 10, 9 - popup.Height), PopupPrimaryAxis.Horizontal)
            ]
        };
        RegisterTheme(menu.Resources);
        foreach (var item in items)
        {
            item.Style = (Style)owner.FindResource("PluginFlyoutItem");
            menu.Items.Add(item);
        }
        return menu;
    }

    private static Button More(Func<MenuItem[]> options)
    {
        var button = Symbol("更多操作", SettingsIcons.Create("ellipsis", Muted), () => { });
        button.Click += (_, _) =>
        {
            if (button.ContextMenu is { IsOpen: true } active) { active.IsOpen = false; return; }
            var menu = Flyout(button, options());
            button.ContextMenu = menu;
            menu.Closed += (_, _) => button.ContextMenu = null;
            menu.IsOpen = true;
        };
        button.Unloaded += (_, _) => { if (button.ContextMenu is { } menu) menu.IsOpen = false; };
        return button;
    }

    private static Border Box(UIElement content, double radius = 12)
        => new() { Background = Surface, BorderBrush = Rule, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(radius), Child = content };

    private static Border Badge(string name, bool warn = false)
    {
        var tag = Box(Text(name, warn ? Amber : Muted, 11.5), 6);
        tag.Background = Field;
        tag.Padding = new Thickness(6, 1, 6, 1);
        tag.Margin = new Thickness(0, 0, 5, 0);
        return tag;
    }

    private static Brush Tone(PluginItem item) => !item.State.Enabled ? Grip : item.Error != null ? Amber : Green;
    private static Grid Logo(PluginItem item, int side = 40)
    {
        var tile = Box(Emblem(item.Info.Name, item.Info.Icon, side), side / 4d);
        tile.Background = Selection;
        var dot = new Ellipse { Width = 11, Height = 11, Fill = Tone(item), Stroke = Surface, StrokeThickness = 2,
            VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 0, -2, -2) };
        return new Grid { Width = side, Height = side, VerticalAlignment = VerticalAlignment.Top, Children = { tile, dot } };
    }

    private static Border Separator() => new() { Height = 1, Background = Rule };

    private void Draw()
    {
        _summary.Children.Clear();
        _filters.Children.Clear();
        _body.Children.Clear();
        var entries = Catalog.All.OrderByDescending(p => p.Error != null).ToArray();
        int count = entries.Length, on = entries.Count(p => p.State.Enabled), bad = entries.Count(p => p.Error != null);
        bool searchable = count >= 6;
        _searchBox.Visibility = searchable ? Visibility.Visible : Visibility.Collapsed;
        _summary.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (Catalog.Warning != null) _body.Children.Add(SettingsCards.Note(Catalog.Warning));
        if (count == 0)
        {
            _filter = 0;
            var empty = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(12, 34, 12, 34) };
            empty.Children.Add(SettingsIcons.Create("puzzle", Muted, 32));
            var title = Text("还没有安装插件", Ink, 16, bold: true);
            title.Margin = new Thickness(0, 14, 0, 6);
            title.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Children.Add(title);
            empty.Children.Add(Text("从 GitLab 插件市场选择，或导入可信的 .island 安装包。"));
            var browse = ActionButton("浏览插件市场", Browse);
            browse.Margin = new Thickness(0, 0, 8, 0);
            var actions = Horizontal(browse, ActionButton("从文件安装…", Pick));
            actions.HorizontalAlignment = HorizontalAlignment.Center;
            actions.Margin = new Thickness(0, 16, 0, 0);
            empty.Children.Add(actions);
            _body.Children.Add(Box(empty));
            return;
        }
        _summary.Children.Add(Text($"已安装 {count} 个插件", Ink, 14, bold: true));
        void Count(string label, Brush color) => _summary.Children.Add(Horizontal(
            new Ellipse { Width = 7, Height = 7, Fill = color, Margin = new Thickness(14, 0, 5, 0) }, Text(label)));
        Count($"运行中 {on - bad}", Green);
        if (count > on) Count($"{count - on} 个已停用", Grip);
        if (bad > 0) Count($"{bad} 个要处理", Amber);
        int[] counts = [count, on, count - on, bad];
        string[] labels = ["全部", "已启用", "已停用", "需处理"];
        if (counts[_filter] == 0 || !searchable && _filter != 3) _filter = 0;
        for (int i = searchable ? 0 : 3; i < counts.Length; i++)
        {
            if (counts[i] == 0) continue;
            int index = i;
            var chip = ActionButton($"{labels[i]}  {counts[i]}", () => { _filter = index == _filter ? 0 : index; Draw(); });
            chip.Background = _filter == i ? Selection : Brushes.Transparent;
            chip.BorderBrush = _filter == i ? Accent : Rule;
            chip.Margin = new Thickness(0, 0, 4, 8);
            _filters.Children.Add(chip);
        }
        var rows = new StackPanel();
        var query = searchable ? _search.Text.Trim() : "";
        foreach (var item in entries)
        {
            var m = item.Info;
            if (_filter == 1 && !item.State.Enabled || _filter == 2 && item.State.Enabled || _filter == 3 && item.Error == null) continue;
            if (!$"{m.Id} {m.Name} {m.Description} {m.Author}".Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
            if (rows.Children.Count > 0) rows.Children.Add(Separator());
            rows.Children.Add(PluginRow(item));
        }
        if (rows.Children.Count == 0)
        {
            var reset = ActionButton("没有匹配的插件，清除搜索", () => { _filter = 0; _search.Clear(); Draw(); }, true);
            reset.Margin = new Thickness(12);
            rows.Children.Add(reset);
        }
        _body.Children.Add(Box(rows));
        DrawBar();
        Suggestions();
        var foot = new WrapPanel { Margin = new Thickness(4, 14, 0, 0) };
        foot.Children.Add(Text("待办、音乐和剪贴板等内置功能可在"));
        var link = ActionButton("概览", () => OpenOverview?.Invoke(), true);
        link.Padding = new Thickness(3, 0, 3, 0);
        link.Foreground = Accent;
        foot.Children.Add(link);
        foot.Children.Add(Text("中查看。"));
        _body.Children.Add(foot);
    }

    private Border PluginRow(PluginItem item)
    {
        var m = item.Info;
        var row = new DockPanel();
        var logo = Logo(item);
        logo.Margin = new Thickness(0, 0, 12, 0);
        row.Children.Add(logo);
        var gear = PanelIcons.Settings();
        gear.Stroke = Muted;
        gear.Width = gear.Height = 16;
        var toggle = new CheckBox { IsChecked = item.State.Enabled, Margin = new Thickness(7, 0, 0, 0) };
        StyleToggle(toggle, $"启用{m.Name}");
        toggle.Click += (_, _) => Run(() => Catalog.Configure(item, item.State with { Enabled = toggle.IsChecked == true }));
        var actions = Horizontal(Symbol("设置", gear, () => ConfigurePlugin(item)), More(() => [
            Option("重启", "restart", () => _ = Catalog.Restart(item), item.State.Enabled),
            Option("查看日志", "activity", () => Detail(item, 2)),
            Option("在市场查看", "store", () => BrowseItem(m.Id)),
            Option("卸载…", "trash", () => Uninstall(item), separate: true, danger: true)
        ]), toggle);
        var update = _index?.Plugins.FirstOrDefault(p => p.Id == m.Id && p.CanUpdate(item));
        if (update != null) actions.Children.Insert(0, InstallButton(update));
        actions.Margin = new Thickness(12, 0, 0, 0);
        actions.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(actions, Dock.Right);
        row.Children.Add(actions);
        var name = ActionButton(m.Name, () => Detail(item, 0), true);
        name.Padding = new Thickness(0);
        name.MinHeight = 0;
        name.FontWeight = FontWeights.SemiBold;
        name.FontSize = 15;
        name.Margin = new Thickness(0, 0, 6, 0);
        var title = new WrapPanel { Children = { name, Text("v" + m.Version) } };
        if (!item.State.Enabled || item.Error != null || item.Request != null)
            title.Children.Add(Text(!item.State.Enabled ? "· 已停用" : item.Error != null ? "· 更新失败" : "· 刷新中", left: 5));
        var desc = Text(m.Description ?? m.Id);
        desc.ToolTip = desc.Text;
        desc.Margin = new Thickness(0, 4, 0, 7);
        var facts = new WrapPanel { Children = { Badge("岛上页面"), Badge("收起的岛"), Badge("有设置"),
            Badge(item.State.FromMarket ? "GitLab 市场" : "从文件安装") } };
        var info = new StackPanel { Children = { title, desc, facts }, Opacity = item.State.Enabled ? 1 : .7 };
        if (item.Error != null) info.Children.Add(SettingsCards.Note(item.Error));
        row.Children.Add(info);
        var wrapper = new Border { Background = Brushes.Transparent, CornerRadius = new CornerRadius(11), Child = row,
            Padding = new Thickness(16, 15, 14, 15), Cursor = Cursors.Hand };
        wrapper.MouseEnter += (_, _) => wrapper.Background = Hover;
        wrapper.MouseLeave += (_, _) => wrapper.Background = Brushes.Transparent;
        wrapper.MouseLeftButtonUp += (_, e) => { if (!actions.IsMouseOver && !name.IsMouseOver) Detail(item, 0); };
        return wrapper;
    }

    private void DrawBar()
    {
        var active = Catalog.Active.ToArray();
        if (active.Length == 0) return;
        var heading = Text("收起条显示", Ink, 14, bold: true);
        heading.Margin = new Thickness(4, 24, 0, 10);
        _body.Children.Add(heading);
        var rows = new StackPanel();
        foreach (var item in active)
        {
            if (rows.Children.Count > 0) rows.Children.Add(Separator());
            string status = !item.State.Compact ? "已隐藏" : item.State.View == null ? "暂无数据" :
                item == Catalog.CompactItem ? $"左侧  ·  {item.State.View.Compact}" : "等待显示";
            var action = new CheckBox { IsChecked = item.State.Compact, VerticalAlignment = VerticalAlignment.Center };
            StyleToggle(action, $"在收起条显示{item.Info.Name}");
            action.Click += (_, _) => Run(() => Catalog.Configure(item, item.State with { Compact = action.IsChecked == true }));
            DockPanel.SetDock(action, Dock.Right);
            var panel = new DockPanel { Margin = new Thickness(16, 12, 14, 12),
                Children = { Emblem(item.Info.Name, item.Info.Icon, 30), Text(item.Info.Name, Ink, 13, 10, true), action, Text(status, left: 14) } };
            rows.Children.Add(panel);
        }
        _body.Children.Add(Box(rows));
    }
}
