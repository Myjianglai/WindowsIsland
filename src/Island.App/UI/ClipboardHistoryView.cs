using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Island.App.Persistence;
using Island.Core.Events;

namespace Island.App.UI;

internal sealed class ClipboardHistoryView : DockPanel
{
    private const int RowHeight = 58;
    private readonly bool _limitVisibleRows;
    private readonly Button[] _filters = new[] { "全部", "收藏", "图片", "文件" }.Select(ExpandedTabs.MakeButton).ToArray();
    private readonly TextBlock _count = ExpandedTabs.Label("", 13, IslandTheme.Muted);
    private readonly TextBlock _status = ExpandedTabs.Label("", 13, IslandTheme.Muted);
    private readonly TextBox _search = new() { FontSize = 14, VerticalContentAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    private readonly StackPanel _rows = new();
    private readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly Dictionary<Guid, ImageSource> _thumbnails = new();
    private ClipboardSnapshot? _snapshot;
    private int _filter;
    public bool IsEditing { get; private set; }
    public event Action<bool>? EditingChanged;

    public ClipboardHistoryView(bool limitVisibleRows = false)
    {
        _limitVisibleRows = limitVisibleRows;
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var more = IconButton("…", "剪贴板操作");
        var menu = ActivityPanel.ReaderMenu(more);
        var clear = new MenuItem { Header = "清空历史和系统剪贴板", Icon = Glyph("\uE74D", 15), Foreground = Brushes.Salmon };
        menu.Items.Add(clear);
        clear.Click += async (_, _) => { if (_snapshot is { } data) await RunAsync(data.Clear); };
        more.Click += (_, _) => menu.IsOpen = true;
        SetDock(more, Dock.Right);
        header.Children.Add(more);
        _count.VerticalAlignment = VerticalAlignment.Center;
        _count.Margin = new Thickness(0, 0, 8, 0);
        SetDock(_count, Dock.Right);
        header.Children.Add(_count);
        var filters = new WrapPanel { Orientation = Orientation.Horizontal };
        for (int i = 0; i < _filters.Length; i++)
        {
            int index = i;
            var button = _filters[i];
            button.FontSize = 13;
            button.Margin = new Thickness(0, 0, 4, 3);
            button.Padding = new Thickness(8, 4, 8, 4);
            button.Click += (_, _) => { _filter = index; _scroll.ScrollToTop(); Render(); };
            filters.Children.Add(button);
        }
        header.Children.Add(filters);
        SetDock(header, Dock.Top);
        Children.Add(header);

        var placeholder = ExpandedTabs.Label("搜索剪贴内容", 14, IslandTheme.Muted);
        placeholder.VerticalAlignment = VerticalAlignment.Center;
        placeholder.IsHitTestVisible = false;
        _search.SetResourceReference(Control.ForegroundProperty, IslandTheme.Ink);
        var searchIcon = Glyph("\uE721", 15);
        searchIcon.Margin = new Thickness(0, 0, 8, 0);
        var searchBar = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 7, 10, 7),
            Margin = new Thickness(0, 0, 0, 8), Child = new DockPanel
            {
                Children = { searchIcon, new Grid { Children = { _search, placeholder } } }
            } };
        searchBar.SetResourceReference(Border.BackgroundProperty, IslandTheme.MessagePanel);
        SetDock(searchBar, Dock.Top);
        Children.Add(searchBar);
        _search.TextChanged += (_, _) =>
        {
            placeholder.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            _scroll.ScrollToTop();
            Render();
        };
        _search.PreviewMouseLeftButtonDown += (_, _) =>
        {
            if (IsEditing || Window.GetWindow(this) is not IslandWindow) return;
            IsEditing = true;
            EditingChanged?.Invoke(true);
        };
        _search.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            _search.Clear();
            ReleaseKeyboard();
        };
        Unloaded += (_, _) => ReleaseKeyboard();

        SetDock(_status, Dock.Bottom);
        Children.Add(_status);
        _scroll.Content = _rows;
        Children.Add(_scroll);
        Update(new IslandEvent("clipboard", IslandEventType.Clipboard, "请在设置中启用剪贴板"));
    }

    public void ReleaseKeyboard()
    {
        if (!IsEditing) return;
        IsEditing = false;
        EditingChanged?.Invoke(false);
    }

    public void Update(IslandEvent message)
    {
        _snapshot = message.Clipboard;
        _status.Text = message.Title == "剪贴板" ? "" : message.Title;
        var active = _snapshot?.Entries.Select(item => item.Id).ToHashSet() ?? [];
        foreach (var key in _thumbnails.Keys.Where(key => !active.Contains(key)).ToArray()) _thumbnails.Remove(key);
        Render();
    }

    public void Render()
    {
        _scroll.MaxHeight = _limitVisibleRows ? ClipboardSettings.Options.Visible * RowHeight : double.PositiveInfinity;
        for (int i = 0; i < _filters.Length; i++)
        {
            _filters[i].SetResourceReference(BackgroundProperty, i == _filter ? IslandTheme.Tile : IslandTheme.Surface);
            _filters[i].SetResourceReference(Control.ForegroundProperty, i == _filter ? IslandTheme.Ink : IslandTheme.Muted);
        }
        var entries = _snapshot?.Entries ?? [];
        _count.Text = $"共 {entries.Count} 条";
        _rows.Children.Clear();
        string query = _search.Text.Trim();
        foreach (var item in entries.Where(MatchesFilter))
        {
            if (!item.Preview.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                item.SearchText?.Contains(query, StringComparison.OrdinalIgnoreCase) != true) continue;
            _rows.Children.Add(CreateRow(item));
        }
        if (_rows.Children.Count == 0 && _snapshot is not null)
        {
            var empty = ExpandedTabs.Label(query.Length > 0 ? "没有匹配的记录" : "暂无剪贴记录", 14, IslandTheme.Muted);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Margin = new Thickness(0, 16, 0, 0);
            _rows.Children.Add(empty);
        }
    }

    private bool MatchesFilter(ClipboardPreview item) => _filter switch
    {
        1 => item.IsPinned,
        2 => item.Kind == ClipboardKind.Image || item.IsImageFile,
        3 => item.Kind == ClipboardKind.Files,
        _ => true
    };

    private Border CreateRow(ClipboardPreview item)
    {
        var pin = IconButton(item.IsPinned ? "★" : "☆", item.IsPinned ? "取消收藏" : "收藏");
        pin.Click += async (_, _) => await RunAsync(item.TogglePin);
        var duplicate = IconButton("\uE8C8", "复制");
        duplicate.Click += async (_, _) => await RunAsync(item.Copy, "已复制");
        SetDock(pin, Dock.Right);
        SetDock(duplicate, Dock.Right);

        FrameworkElement icon = PanelIcons.Page(item.Kind == ClipboardKind.Files ? IslandPage.Shelf : IslandPage.Clipboard);
        icon.Width = icon.Height = 16;
        bool showImage = item.Kind == ClipboardKind.Image || item.IsImageFile;
        if (showImage)
        {
            if (!_thumbnails.TryGetValue(item.Id, out var thumb) && ExpandedTabs.DecodeArtwork(item.Image) is { } image)
                _thumbnails[item.Id] = thumb = image;
            icon = thumb is null ? Glyph("\uEB9F", 16)
                : new Image { Source = thumb, Width = 58, Height = 42, Stretch = Stretch.Uniform };
        }
        var badge = new Border { Width = showImage ? 64 : 30,
            Height = showImage ? 46 : 30, CornerRadius = new CornerRadius(7),
            Child = icon, Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center };
        badge.SetResourceReference(Border.BackgroundProperty, IslandTheme.MessagePanel);
        var label = ExpandedTabs.Label(item.Preview, 14);
        label.FontWeight = FontWeights.SemiBold;
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { label } };
        var kind = item.Kind switch { ClipboardKind.Image => "图片", ClipboardKind.Files => "文件", _ => "文本" };
        var time = item.AddedAt?.ToLocalTime();
        text.Children.Add(ExpandedTabs.Label(time is { } value ? $"{kind} · {value:MM-dd HH:mm}" : kind, 12, IslandTheme.Muted));

        var copy = ExpandedTabs.MakeFlatButton("");
        SetDock(badge, Dock.Left);
        copy.Content = new DockPanel { Children = { badge, text } };
        copy.Margin = new Thickness(0);
        copy.Padding = new Thickness(0);
        copy.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        copy.Click += async (_, _) => await RunAsync(item.Copy, "已复制");
        copy.ToolTip = item.Preview;
        var row = new Border { Height = RowHeight - 4, Margin = new Thickness(0, 0, 5, 4), Padding = new Thickness(7, 0, 3, 0),
            Child = new DockPanel { Children = { duplicate, pin, copy } } };
        row.SetResourceReference(StyleProperty, "ClipboardHistoryRow");
        return row;
    }

    private static TextBlock Glyph(string glyph, double size)
    {
        var text = ExpandedTabs.Label(glyph, size, IslandTheme.Muted);
        if (glyph.Length == 1 && glyph[0] is >= '\uE000' and <= '\uF8FF') text.FontFamily = new FontFamily("Segoe MDL2 Assets");
        text.HorizontalAlignment = HorizontalAlignment.Center;
        text.VerticalAlignment = VerticalAlignment.Center;
        return text;
    }

    private static Button IconButton(string glyph, string label)
    {
        var button = ExpandedTabs.MakeFlatButton("");
        button.Content = Glyph(glyph, 15);
        button.Width = 30;
        button.Height = 30;
        button.Padding = new Thickness(0);
        button.Margin = new Thickness(0);
        button.ToolTip = label;
        System.Windows.Automation.AutomationProperties.SetName(button, label);
        return button;
    }

    private async Task RunAsync(IslandAction action, string? success = null)
    {
        try
        {
            await action.ExecuteAsync(default);
            if (success is not null) _status.Text = success;
        }
        catch (Exception) { _status.Text = "操作失败，请重试"; }
    }
}
