using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using static Island.App.UI.SettingsRows;

namespace Island.App.UI;

internal sealed partial class PluginSettingsPage
{
    private PluginItem? _selected;
    private Action? _updateDetail;
    private string _source = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Island", "PluginPackages");

    private void CloseDialog()
    {
        _marketDocs?.Cancel();
        _marketDocs?.Dispose();
        _marketDocs = null;
        _selected = null;
        _updateDetail = null;
        Overlay.Visibility = Visibility.Collapsed;
        Overlay.Child = null;
    }

    private void ShowDialog(string title, TextBlock subtitle, FrameworkElement content,
        FrameworkElement? logo = null, FrameworkElement? toggle = null, FrameworkElement? footer = null)
    {
        var close = Symbol("关闭", SettingsIcons.Create("x", Muted, 17), CloseDialog);
        DockPanel.SetDock(close, Dock.Right);
        var header = new DockPanel { Margin = new Thickness(22, 20, 18, 12), Children = { close } };
        if (toggle != null)
        {
            DockPanel.SetDock(toggle, Dock.Right);
            toggle.Margin = new Thickness(10, 0, 10, 0);
            toggle.VerticalAlignment = VerticalAlignment.Center;
            header.Children.Add(toggle);
        }
        if (logo != null)
        {
            logo.Margin = new Thickness(0, 0, 16, 0);
            header.Children.Add(logo);
        }
        subtitle.Margin = new Thickness(0, 4, 0, 0);
        header.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center,
            Children = { Text(title, Ink, 20, bold: true), subtitle } });
        DockPanel.SetDock(header, Dock.Top);
        var layout = new DockPanel { Children = { header } };
        if (footer != null)
        {
            DockPanel.SetDock(footer, Dock.Bottom);
            layout.Children.Add(footer);
        }
        content.Margin = new Thickness(22, 0, 22, 0);
        layout.Children.Add(content);
        var card = Box(layout, 18);
        card.Background = SettingsRows.Canvas;
        card.MaxWidth = 900;
        card.MaxHeight = footer == null ? 670 : 510;
        card.Focusable = true;
        card.FocusVisualStyle = null;
        KeyboardNavigation.SetTabNavigation(card, KeyboardNavigationMode.Cycle);
        Overlay.Child = card;
        Overlay.Visibility = Visibility.Visible;
        card.Focus();
    }

    private static Border InfoCard(string label, string value)
    {
        var detail = Text(value, Ink, 14, bold: true);
        detail.TextWrapping = TextWrapping.Wrap;
        detail.Margin = new Thickness(0, 3, 0, 0);
        var card = Box(new StackPanel { Children = { Text(label), detail } }, 10);
        card.Padding = new Thickness(13, 10, 13, 10);
        return card;
    }

    private static Button FooterAction(string label, string icon, Brush color, Action click)
    {
        var button = ActionButton(label, click, true);
        button.Content = Horizontal(SettingsIcons.Create(icon, color, 16), Text(label, color, 13, 7, true));
        return button;
    }

    private void Uninstall(PluginItem item)
    {
        if (MessageBox.Show(Window.GetWindow(this), $"卸载「{item.Info.Name}」并删除配置和缓存？原始安装包会保留。",
            "卸载插件", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
            Run(() => Catalog.Remove(item));
    }

    private void Detail(PluginItem item, int tab)
    {
        _selected = item;
        var m = item.Info;
        var tabs = new TabControl();
        tabs.SetResourceReference(StyleProperty, "PluginDetailTabs");
        void Add(string title, params UIElement[] content)
        {
            var page = SettingsCards.Page(content);
            var body = (StackPanel)page.Content;
            body.Margin = new Thickness(0, 16, 0, 16);
            page.ScrollChanged += (_, _) => body.Margin = new Thickness(0, 16,
                page.ComputedVerticalScrollBarVisibility == Visibility.Visible ? 10 : 0, 16);
            tabs.Items.Add(new TabItem { Header = title, Content = page });
        }
        var state = Text("", size: 13);
        var logo = new Border();
        var enabled = new CheckBox();
        StyleToggle(enabled, $"启用{m.Name}");
        enabled.Click += (_, _) => Run(() => Catalog.Configure(item, item.State with { Enabled = enabled.IsChecked == true }));
        var market = FooterAction("在市场查看", "store", Muted, () => { CloseDialog(); BrowseItem(m.Id); });
        var remove = FooterAction("卸载", "trash", Brush(Surface.Color.R < 128 ? "#FF9AA9" : "#B82740"), () => Uninstall(item));
        remove.HorizontalAlignment = HorizontalAlignment.Right;
        var footer = new Border { BorderBrush = Rule, BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(16, 12, 16, 12), Child = new DockPanel { Children = { market, remove } } };

        var description = Text(m.Description ?? m.Name, Ink, 14);
        description.TextWrapping = TextWrapping.Wrap;
        description.Margin = new Thickness(0, 0, 0, 18);
        var access = InfoCard("网络访问", m.Network.Length == 0 ? "不联网" : string.Join("、", m.Network));
        access.Margin = new Thickness(0, 0, 0, 14);

        Add("概览", description, SettingsCards.CardPair(InfoCard("作者", m.Author ?? "未声明"),
                InfoCard("标识", m.Id), 500), access,
            SettingsCards.CardPair(InfoCard("来源", item.State.FromMarket ? "GitLab 插件市场" : "从文件安装"),
                InfoCard("安装包校验", item.State.FromMarket ? "已核对摘要" : "未验证"), 500));

        var form = new StackPanel();
        PluginState? shown = null;
        Add("设置", form);

        var status = SettingsCards.Note("");
        var preview = Text("", Ink, 16, bold: true);
        preview.Margin = new Thickness(0, 10, 0, 12);
        var refresh = ActionButton("立即刷新", () => _ = Catalog.Refresh(item));
        refresh.HorizontalAlignment = HorizontalAlignment.Left;
        var logs = SettingsCards.Note("");
        logs.Margin = new Thickness(0, 12, 0, 0);
        Add("运行情况", status, preview, refresh, logs);
        var diagnosis = SettingsCards.Note("");
        Add("诊断", Row("插件接口", Text(m.Runtime)), Row("平台", Text("Windows")),
            Row("安装包", Text($"{item.Package.Bytes.Length:N0} 字节")), diagnosis);
        _updateDetail = () =>
        {
            var s = item.State;
            string label = !s.Enabled ? "已停用" : item.Error != null ? "更新失败" : item.Request != null ? "刷新中" : "运行中";
            state.Text = $"v{m.Version}  ·  {label}";
            enabled.IsChecked = s.Enabled;
            logo.Child = Logo(item, 58);
            if (shown == null || shown.Choice != s.Choice || shown.Options != s.Options ||
                shown.Interval != s.Interval || shown.Compact != s.Compact || shown.Cities != s.Cities ||
                shown.ForecastDays != s.ForecastDays || shown.ClockFormat != s.ClockFormat || shown.Enabled != s.Enabled)
            {
                shown = s;
                form.Children.Clear();
                SettingsForm(form, item, true);
            }
            status.Text = s.Enabled ? PluginCards.Status(item) : "已停用，不会自动刷新。";
            preview.Text = s.View == null ? "" : $"{s.View.Title}    {s.View.Metric}";
            refresh.IsEnabled = s.Enabled && s.Cities is not [] && item.Request == null;
            logs.Text = string.Join(Environment.NewLine, item.Log.Reverse());
            diagnosis.Text = item.Error ?? (s.Enabled ? s.View == null ? "等待首次刷新。" : "最近一次刷新成功。" : "插件已停用。");
        };
        _updateDetail();
        tabs.SelectedIndex = tab;
        ShowDialog(m.Name, state, tabs, logo, enabled, footer);
    }

    private async void LocalPackages()
    {
        var files = new StackPanel();
        var source = SettingsCards.Note("");
        var choose = ActionButton("选择插件目录…", () =>
        {
            var dialog = new OpenFolderDialog { Title = "选择含 .island 安装包的目录" };
            if (dialog.ShowDialog(Window.GetWindow(this)) == true)
            {
                _source = dialog.FolderName;
                LocalPackages();
            }
        });
        var install = ActionButton("从文件安装…", Pick);
        install.Margin = new Thickness(8, 0, 0, 0);
        var toolbar = Horizontal(choose, install);
        toolbar.Margin = new Thickness(0, 12, 0, 12);
        var page = SettingsCards.Page(source, toolbar, files);
        var folder = _source;
        ShowDialog("插件市场", Text("本地插件源"), page);
        source.Text = folder;
        files.Children.Add(SettingsCards.Note("正在读取安装包…"));
        try
        {
            var packages = await Task.Run(() =>
            {
                if (!Directory.Exists(folder)) return [];
                return Directory.EnumerateFiles(folder, "*.island").Take(100).Select(file =>
                {
                    try
                    {
                        if (new FileInfo(file).Length <= 262144)
                            return (File: file, Info: (PluginManifest?)PluginPackage.Read(File.ReadAllBytes(file)).Info);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                        or System.Text.Json.JsonException or ArgumentException or NotSupportedException) { }
                    return (File: file, Info: (PluginManifest?)null);
                }).ToArray();
            });
            files.Children.Clear();
            if (packages.Length == 0)
                files.Children.Add(SettingsCards.Note("没有找到 .island 安装包。请选择存放插件的目录。"));
            foreach (var (file, m) in packages)
            {
                if (m == null)
                {
                    files.Children.Add(SettingsCards.Note($"{Path.GetFileName(file)}  ·  安装包无效或不兼容"));
                    continue;
                }
                var previous = Catalog.Find(m.Id);
                bool installed = previous != null && Version.Parse(previous.Info.Version) >= Version.Parse(m.Version);
                var action = ActionButton(installed ? "已安装" : previous == null ? "安装" : "更新",
                    () => PluginCards.Import(file, CloseDialog));
                action.IsEnabled = !installed;
                DockPanel.SetDock(action, Dock.Right);
                var row = new DockPanel { Children = { action, new StackPanel { Children = {
                    Text($"{m.Name}    v{m.Version}", Ink, 14, bold: true), Text(m.Description ?? m.Id),
                    Text($"{m.Id}  ·  未验证", size: 12)
                } } } };
                files.Children.Add(SettingsCards.Card(row));
            }
            if (packages.Length == 100) files.Children.Add(SettingsCards.Note("仅显示前 100 个安装包。"));
        }
        catch (Exception ex)
        {
            files.Children.Clear();
            files.Children.Add(SettingsCards.Note($"读取插件目录失败。{ex.Message}"));
        }
    }
}
