using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using static Island.App.UI.SettingsRows;

namespace Island.App.UI;

internal sealed partial class PluginSettingsPage
{
    private CancellationTokenSource? _marketDocs;

    private Button MarketLink(MarketEntry entry)
    {
        var link = ActionButton(entry.Name, () => MarketDetail(entry), true);
        link.HorizontalAlignment = HorizontalAlignment.Left;
        link.FontSize = 16;
        link.FontWeight = FontWeights.SemiBold;
        link.Padding = new Thickness(0);
        link.MinHeight = 0;
        link.ToolTip = "查看插件详情";
        return link;
    }

    private void MarketDetail(MarketEntry entry)
    {
        CloseDialog();
        _marketDocs = new CancellationTokenSource();
        var token = _marketDocs.Token;
        var icon = Box(Emblem(entry.Name, entry.Icon, 58), 15);
        icon.Background = Selection;
        icon.Height = icon.Width = 58;
        var actions = Horizontal();
        var state = Text("", size: 13, bold: true);
        state.Margin = new Thickness(0, 0, 10, 0);
        var summary = SettingsCards.Note(entry.Description);
        summary.FontSize = 14;
        summary.LineHeight = 21;
        var tags = new WrapPanel { Margin = new Thickness(0, 9, 0, 0), Children = {
            Badge(entry.Author), Badge(entry.Category), Badge(entry.Network.Length == 0 ? "不联网" : "联网") } };
        var intro = Box(new StackPanel { Children = { summary, tags } });
        intro.Padding = new Thickness(15, 12, 15, 12);
        var previews = new Border { Margin = new Thickness(0, 14, 0, 0) };
        var tabs = new TabControl { VerticalAlignment = VerticalAlignment.Top };
        tabs.SetResourceReference(StyleProperty, "PluginDetailTabs");
        var description = new StackPanel();
        var changes = new StackPanel();
        var versions = new StackPanel();
        foreach (var (label, panel) in new[] { ("说明", description), ("更新日志", changes), ("版本", versions) })
        {
            var box = Box(panel);
            box.Padding = new Thickness(15);
            box.Margin = new Thickness(0, 12, 0, 0);
            tabs.Items.Add(new TabItem { Header = label, Content = box });
        }

        var details = new StackPanel();
        void Field(string label, string value)
        {
            details.Children.Add(Text(label, size: 12));
            var line = Text(value, Ink, 13, bold: true);
            line.TextWrapping = TextWrapping.Wrap;
            line.Margin = new Thickness(0, 3, 0, 12);
            details.Children.Add(line);
        }
        Field("市场版本", "v" + entry.Version);
        Field("安装包大小", $"{entry.Size / 1024d:F1} KB");
        Field("平台", string.Join(" · ", entry.Platforms));
        Field("运行环境", entry.Runtime);
        Field("网络访问", entry.Network.Length == 0 ? "不联网" : string.Join("、", entry.Network));
        Field("标识", entry.Id);
        var source = FooterAction("源码仓库", "folder-open", Accent, () => Run(() =>
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                $"https://gitlab.hd123.com/jianglai/island-plugins/-/tree/main/plugins/{entry.Id}") { UseShellExecute = true })));
        source.HorizontalAlignment = HorizontalAlignment.Left;
        details.Children.Add(Separator());
        details.Children.Add(source);
        var sidebar = Box(details);
        sidebar.Padding = new Thickness(14, 14, 14, 8);
        sidebar.VerticalAlignment = VerticalAlignment.Top;
        var lower = new DockPanel { Margin = new Thickness(0, 16, 0, 0), Children = { sidebar, tabs } };
        void ArrangeDetails(bool wide)
        {
            SetDock(sidebar, wide ? Dock.Right : Dock.Bottom);
            sidebar.Width = wide ? 214 : double.NaN;
            sidebar.Margin = wide ? new Thickness(16, 0, 0, 0) : new Thickness(0, 14, 0, 0);
        }
        ArrangeDetails(Overlay.ActualWidth >= 715);
        lower.SizeChanged += (_, e) =>
        {
            if (!e.WidthChanged) return;
            ArrangeDetails(e.NewSize.Width >= 600);
            state.Visibility = e.NewSize.Width >= 440 ? Visibility.Visible : Visibility.Collapsed;
        };
        var page = SettingsCards.Page(intro, previews, lower);
        ((StackPanel)page.Content).Margin = new Thickness(0, 0, 10, 20);
        _updateDetail = () =>
        {
            var item = Catalog.Find(entry.Id);
            actions.Children.Clear();
            if (item != null)
            {
                state.Text = entry.CanUpdate(item) ? "有更新" : "✓ 已安装";
                state.Foreground = entry.CanUpdate(item) ? Accent : Green;
                actions.Children.Add(state);
                var manage = ActionButton("管理", () => { CloseDialog(); Detail(item, 0); });
                manage.Margin = new Thickness(0, 0, entry.CanUpdate(item) ? 7 : 0, 0);
                actions.Children.Add(manage);
            }
            if (item == null || entry.CanUpdate(item)) actions.Children.Add(InstallButton(entry));
            versions.Children.Clear();
            versions.Children.Add(Text($"市场版本   v{entry.Version}", Ink, 15, bold: true));
            versions.Children.Add(Text(item == null ? "本机未安装" : $"本机版本   v{item.Info.Version}"));
            var hash = SettingsCards.Note("SHA-256\n" + entry.Sha256);
            hash.Margin = new Thickness(0, 12, 0, 0);
            versions.Children.Add(hash);
            previews.Child = MarketPreview(entry, item?.State.View);
        };
        _updateDetail();
        ShowDialog(entry.Name, Text(entry.Author + "  ·  v" + entry.Version), page, icon, actions);
        _ = LoadDocument(entry, description, false, token);
        _ = LoadDocument(entry, changes, true, token);
    }

    private static FrameworkElement MarketPreview(MarketEntry entry, PluginView? view)
    {
        var expanded = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        expanded.Children.Add(Text(view?.Title ?? entry.Name, Ink, 13, bold: true));
        var metric = Text(view?.Metric ?? entry.Category, Accent, 20, bold: true);
        metric.Margin = new Thickness(0, 4, 0, 6);
        expanded.Children.Add(metric);
        foreach (string line in view?.Lines.Take(4) ?? ["安装并刷新后显示数据"])
            expanded.Children.Add(Text(line, size: 12));
        var compact = Box(Horizontal(Emblem(entry.Name, entry.Icon, 30),
            Text(view?.Compact ?? entry.Name, Ink, 16, 8, true)), 32);
        compact.Padding = new Thickness(16, 8, 16, 8);
        compact.Background = SettingsRows.Canvas;
        compact.HorizontalAlignment = HorizontalAlignment.Center;
        compact.VerticalAlignment = VerticalAlignment.Center;
        var gallery = new WrapPanel();
        void Add(UIElement child, string caption, double width)
        {
            var box = Box(child);
            box.Height = 154;
            box.Padding = new Thickness(14);
            var label = Text(caption);
            label.Margin = new Thickness(0, 6, 0, 0);
            gallery.Children.Add(new StackPanel { Width = width, Margin = new Thickness(0, 0, 12, 6),
                Children = { box, label } });
        }
        Add(expanded, view == null ? "岛上页面 · 布局示意" : "岛上页面 · 本机数据", 300);
        Add(compact, "收起条预览", 240);
        return gallery;
    }

    private async Task LoadDocument(MarketEntry entry, StackPanel target, bool changes, CancellationToken token)
    {
        target.Children.Add(SettingsCards.Note("正在读取 GitLab 文档…"));
        try
        {
            var markdown = await _market.Document(entry, changes, token);
            if (token.IsCancellationRequested) return;
            target.Children.Clear();
            // Display text only, without loading embedded assets or executing markup.
            foreach (var raw in markdown.Split('\n').Take(300))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith('[') || line.StartsWith("![")) continue;
                if (!changes && line.StartsWith("## 构建")) break;
                bool heading = line.StartsWith('#');
                line = line.TrimStart('#').Trim().Replace("**", "").Replace("`", "");
                if (line.StartsWith("- ")) line = "•  " + line[2..];
                var block = Text(line, heading ? Ink : Muted, heading ? 15 : 13.5, bold: heading);
                block.TextWrapping = TextWrapping.Wrap;
                block.LineHeight = 21;
                block.Margin = new Thickness(0, heading && target.Children.Count > 0 ? 10 : 0, 0, 6);
                target.Children.Add(block);
            }
            if (target.Children.Count == 0) target.Children.Add(SettingsCards.Note(changes ? "暂无更新日志。" : entry.Description));
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or System.IO.InvalidDataException
            or InvalidOperationException or OperationCanceledException)
        {
            if (token.IsCancellationRequested) return;
            target.Children.Clear();
            target.Children.Add(SettingsCards.Note(changes ? "暂时无法读取更新日志，可前往源码仓库查看。" : entry.Description));
        }
    }
}
