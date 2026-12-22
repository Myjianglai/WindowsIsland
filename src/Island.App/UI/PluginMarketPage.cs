using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Automation;
using static Island.App.UI.SettingsRows;

namespace Island.App.UI;

internal sealed partial class PluginSettingsPage
{
    private readonly PluginMarket _market = new(ReleaseSettings.ReadGitLabToken);
    private readonly StackPanel _installed;
    private readonly StackPanel _cards = new();
    private readonly ScrollViewer _viewport = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly WrapPanel _tabs = new();
    private readonly TextBox _keyword = Search("搜索插件名称、描述或 ID");
    private readonly Border _marketSearch;
    private readonly StackPanel _results = new();
    private MarketIndex? _index;
    private int _section;
    private bool _loading, _featured;
    private string? _marketError, _busy, _category;
    private DateTime _fetched;

    private static TextBox Search(string hint)
    {
        var box = new TextBox { Height = 34, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = hint,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(7, 0, 4, 0) };
        AutomationProperties.SetName(box, hint);
        return box;
    }

    private static Border SearchBar(TextBox box)
    {
        var icon = SettingsIcons.Create("search", Muted, 15);
        icon.Margin = new Thickness(12, 0, 0, 0);
        var hint = Text((string)box.ToolTip, left: 9);
        hint.IsHitTestVisible = false;
        hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
        box.TextChanged += (_, _) => hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
        var bar = Box(new DockPanel { Children = { icon, new Grid { Children = { box, hint } } } }, 18);
        bar.Background = Field;
        return bar;
    }

    private static FrameworkElement Emblem(string name, string? icon, int side)
    {
        if (icon == "cloud-sun") return SettingsIcons.Create("cloud-sun", Accent, (int)(side * .58));
        var letter = Text(StringInfo.GetNextTextElement(name), Accent, side * .42, bold: true);
        letter.HorizontalAlignment = HorizontalAlignment.Center;
        return letter;
    }

    private void BuildNavigation()
    {
        string[] names = ["已安装", "插件设置", "市场", "动作", "内存监控"];
        for (int i = 0; i < names.Length; i++)
        {
            int index = i;
            var tab = ActionButton(names[i], () => Navigate(index), true);
            tab.SetResourceReference(StyleProperty, "PluginTabButton");
            tab.FontSize = 14;
            tab.Padding = new Thickness(7, 7, 7, 9);
            _tabs.Children.Add(new Border { Child = tab, Margin = new Thickness(0, 0, 10, 0), BorderThickness = new Thickness(0, 0, 0, 2) });
        }
        var header = new Border { Child = _tabs, BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = Rule,
            Margin = new Thickness(0, 0, 10, 18) };
        SetDock(header, Dock.Top);
        Children.Add(header);
        Children.Add(_viewport);
        _cards.Margin = new Thickness(0, 0, 10, 14);
        _keyword.TextChanged += (_, _) => DrawResults();
        _results.SizeChanged += (_, e) => { if (e.WidthChanged) DrawResults(); };
        _timer.Tick += (_, _) => SampleMemory();
    }

    private void Navigate(int index)
    {
        _section = index;
        _timer.Stop();
        for (int i = 0; i < _tabs.Children.Count; i++)
        {
            var host = (Border)_tabs.Children[i];
            var tab = (Button)host.Child;
            host.BorderBrush = i == index ? Accent : Brushes.Transparent;
            tab.Foreground = i == index ? Ink : Muted;
            tab.FontWeight = i == index ? FontWeights.SemiBold : FontWeights.Normal;
        }
        _viewport.Content = index == 0 ? _installed : _cards;
        _viewport.ScrollToTop();
        RefreshSection();
        if (index == 4) _timer.Start();
    }

    private void RefreshSection()
    {
        if (_section == 0) { Draw(); return; }
        _cards.Children.Clear();
        switch (_section)
        {
            case 1: SettingsHub(); break;
            case 2: MarketPage(); break;
            case 3: PluginActions(); break;
            case 4: SampleMemory(); break;
        }
    }

    private void Browse() => Navigate(2);

    private void BrowseItem(string id)
    {
        _category = null;
        _featured = false;
        _keyword.Text = id;
        Browse();
    }

    private async Task Reload()
    {
        if (_loading) return;
        _loading = true;
        _marketError = null;
        if (_section == 2) RefreshSection();
        try
        {
            var index = await _market.Fetch();
            if (_index != null && index.Revision < _index.Revision) throw new InvalidOperationException("市场索引版本已回退。");
            _index = index;
            _fetched = DateTime.Now;
        }
        catch (Exception e) { _marketError = e is OperationCanceledException ? "连接 GitLab 超时。" : e.Message; }
        finally
        {
            _loading = false;
            if (_section is 0 or 2) RefreshSection();
        }
    }

    private Button InstallButton(MarketEntry entry)
    {
        var old = Catalog.Find(entry.Id);
        bool current = old != null && !entry.CanUpdate(old);
        if (current) return IconAction("设置", "sliders-horizontal", () => ConfigurePlugin(old!));
        var button = IconAction(_busy == entry.Id ? "下载中…" : old == null ? "安装" : "更新",
            old == null ? "file-plus" : "refresh-cw", () => Offer(entry), true);
        button.IsEnabled = _busy == null;
        button.VerticalAlignment = VerticalAlignment.Center;
        button.Foreground = Accent;
        button.Background = Selection;
        return button;
    }

    private async void Offer(MarketEntry entry)
    {
        if (_busy != null) return;
        var old = Catalog.Find(entry.Id);
        _busy = entry.Id;
        RefreshSection();
        _updateDetail?.Invoke();
        try
        {
            var pkg = await _market.Download(entry);
            if (!IsLoaded || Catalog.Find(entry.Id) != old) return;
            string action = old == null ? "安装并启用" : $"从 v{old.Info.Version} 更新";
            string network = pkg.Info.Network.FirstOrDefault() ?? "不联网";
            if (MessageBox.Show(Window.GetWindow(this),
                $"{entry.Name}  v{entry.Version}   ·   {entry.Author}\n{entry.Id}\n\n来源  GitLab / jianglai / island-plugins\n网络  {network}\n\n已核对 SHA-256。插件会运行 JavaScript，未验证作者签名。\n是否{action}？",
                "插件市场", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                await Catalog.Install(pkg, old, fromMarket: true);
        }
        catch (Exception e) { if (IsLoaded) MessageBox.Show(Window.GetWindow(this), e.Message, "安装未完成"); }
        finally { _busy = null; RefreshSection(); _updateDetail?.Invoke(); }
    }

    private void Suggestions()
    {
        if (_index == null) return;
        var entries = _index.Plugins.Where(p => Catalog.Find(p.Id) == null).Take(3).ToArray();
        if (entries.Length > 0)
        {
            var heading = Text("还可以装这些", Ink, 14, bold: true);
            heading.Margin = new Thickness(4, 14, 0, 8);
            _body.Children.Add(heading);
            foreach (var entry in entries)
            {
                var install = InstallButton(entry);
                SetDock(install, Dock.Right);
                var row = new DockPanel { Children = { install, MarketLink(entry), Text(entry.Description, left: 12) } };
                _body.Children.Add(SettingsCards.Card(row));
            }
        }
    }

    private void MarketPage()
    {
        var refresh = IconAction(_loading ? "检查中…" : "检查更新", "refresh-cw", () => _ = Reload());
        refresh.IsEnabled = !_loading;
        SetDock(refresh, Dock.Right);
        var title = new DockPanel { Children = { refresh, new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Children = {
            Text(_index == null ? "GitLab 插件市场" : $"共 {_index.Plugins.Length} 个插件", Ink, 14, bold:true),
            Text(_loading ? "正在连接 GitLab…" : _index == null ? "" : $"GitLab  ·  {_fetched:HH:mm} 更新", left:12)
        } } } };
        _cards.Children.Add(title);
        if (_marketError != null)
        {
            var failure = SettingsCards.Note(_marketError);
            failure.Margin = new Thickness(0, 8, 0, 8);
            _cards.Children.Add(failure);
            var local = IconAction("浏览本地插件包", "folder-open", LocalPackages);
            local.HorizontalAlignment = HorizontalAlignment.Left;
            _cards.Children.Add(local);
        }
        if (_index == null) return;
        if (_marketSearch.Parent is Panel prior) prior.Children.Remove(_marketSearch);
        if (_results.Parent is Panel owner) owner.Children.Remove(_results);
        var bar = _marketSearch;
        var kinds = Horizontal();
        void Kind(string label, bool featured)
        {
            var b = ActionButton(label, () => { _featured = featured; _category = null; RefreshSection(); }, true);
            b.MinHeight = 30;
            b.Padding = new Thickness(10, 4, 10, 4);
            b.Foreground = _featured == featured ? Ink : Muted;
            if (_featured == featured) b.Background = Hover;
            kinds.Children.Add(b);
        }
        Kind($"精选 {_index.Plugins.Count(p => p.Featured)}", true);
        Kind($"全部插件 {_index.Plugins.Length}", false);
        var segment = Box(kinds, 11);
        segment.Padding = new Thickness(3);
        segment.Margin = new Thickness(12, 0, 0, 0);
        SetDock(segment, Dock.Right);
        _cards.Children.Add(new DockPanel { Margin = new Thickness(0, 14, 0, 12), Children = { segment, bar } });
        var chips = new WrapPanel();
        var source = _index.Plugins.Where(p => !_featured || p.Featured).ToArray();
        void Category(string? key, int count)
        {
            var chip = ActionButton($"{key ?? "全部分类"}  {count}", () => { _category = key; RefreshSection(); });
            chip.MinHeight = 28;
            chip.Padding = new Thickness(10, 3, 10, 3);
            chip.Background = _category == key ? Selection : Brushes.Transparent;
            if (_category == key) { chip.BorderBrush = Selection; chip.Foreground = Accent; }
            chip.Margin = new Thickness(0, 0, 6, 6);
            chips.Children.Add(chip);
        }
        Category(null, source.Length);
        foreach (var group in source.GroupBy(p => p.Category)) Category(group.Key, group.Count());
        _cards.Children.Add(chips);
        _cards.Children.Add(_results);
        DrawResults();
    }

    private void DrawResults()
    {
        if (_index == null || _section != 2) return;
        _results.Children.Clear();
        var found = _index.Plugins.Where(p => (!_featured || p.Featured) && (_category == null || p.Category == _category) &&
            $"{p.Name} {p.Description} {p.Id} {p.Author}".Contains(_keyword.Text.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
        if (found.Length == 0) _results.Children.Add(SettingsCards.Note("没有匹配的插件。"));
        foreach (var group in found.GroupBy(p => Catalog.Find(p.Id) != null).OrderBy(g => g.Key))
        {
            var title = Text(group.Key ? "已安装" : "可安装", Ink, 14, bold: true);
            title.Margin = new Thickness(2, 12, 0, 10);
            _results.Children.Add(title);
            var wrap = new WrapPanel();
            var width = Math.Max(260, _results.ActualWidth);
            bool wide = group.Count() == 1 && width >= 680;
            wrap.ItemWidth = Math.Floor(width / (group.Count() == 1 ? 1 : Math.Max(1, Math.Floor(width / 295))));
            foreach (var p in group)
            {
                var item = Catalog.Find(p.Id);
                var panel = new DockPanel();
                var preview = new StackPanel { Margin = new Thickness(16, 12, 12, 12) };
                preview.Children.Add(Text(item?.State.View?.Title ?? p.Name, Ink, 13, bold: true));
                var metric = Text(item?.State.View?.Metric ?? p.Category, Accent, 21, bold: true);
                metric.Margin = new Thickness(0, 5, 0, 6);
                preview.Children.Add(metric);
                preview.Children.Add(Text(item?.State.View?.Lines.FirstOrDefault() ?? "安装后在岛上查看", size:12));
                var tile = Box(preview, 10);
                tile.Margin = new Thickness(14);
                tile.VerticalAlignment = VerticalAlignment.Center;
                tile.Background = SettingsRows.Canvas;
                var cover = new Border { Background = Selection, CornerRadius = wide ? new CornerRadius(11,0,0,11) : new CornerRadius(11,11,0,0), Child = tile };
                if (wide) cover.Width = Math.Min(380, width * .44);
                SetDock(cover, wide ? Dock.Left : Dock.Top);
                panel.Children.Add(cover);
                var info = new StackPanel { Margin = new Thickness(16), VerticalAlignment = VerticalAlignment.Center };
                var icon = Box(Emblem(p.Name, item?.Info.Icon ?? p.Icon, 40), 10);
                icon.Width = icon.Height = 40;
                icon.Background = Selection;
                icon.Margin = new Thickness(0,0,10,0);
                info.Children.Add(new DockPanel { Children = { icon, new StackPanel { Children = {
                    MarketLink(p), Text($"{p.Author}  ·  v{p.Version}  ·  GitLab")
                } } } });
                var desc = SettingsCards.Note(p.Description);
                desc.Margin = new Thickness(0, 12, 0, 14);
                desc.LineHeight = 19;
                info.Children.Add(desc);
                info.Children.Add(Separator());
                var action = InstallButton(p);
                SetDock(action, Dock.Right);
                var labels = Horizontal(Badge(p.Category), Badge(p.Network.Length == 0 ? "不联网" : "联网"), Text($"{p.Size/1024d:F1} KB"));
                labels.VerticalAlignment = VerticalAlignment.Center;
                info.Children.Add(new DockPanel { Margin = new Thickness(0, 10, 0, 0), Children = {
                    action, labels
                } });
                panel.Children.Add(info);
                var card = Box(panel);
                card.Cursor = System.Windows.Input.Cursors.Hand;
                card.MouseEnter += (_, _) => card.BorderBrush = Accent;
                card.MouseLeave += (_, _) => card.BorderBrush = Rule;
                card.MouseLeftButtonUp += (_, e) =>
                {
                    if (action.IsMouseOver || e.Handled) return;
                    e.Handled = true;
                    MarketDetail(p);
                };
                card.Margin = new Thickness(0, 0, group.Count() == 1 ? 0 : 12, 12);
                wrap.Children.Add(card);
            }
            _results.Children.Add(wrap);
        }
    }
}
