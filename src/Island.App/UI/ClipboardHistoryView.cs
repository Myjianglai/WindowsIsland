using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Island.App.Persistence;
using Island.Core.Events;

namespace Island.App.UI;

internal sealed class ClipboardHistoryView : DockPanel
{
    private const int RowHeight = 58;
    public const int PopupRowHeight = 56;
    private readonly bool _limitVisibleRows;
    private readonly Button[] _filters;
    private readonly TextBlock _count = ExpandedTabs.Label("", 13, IslandTheme.Muted);
    private readonly TextBlock _status = ExpandedTabs.Label("", 13, IslandTheme.Muted);
    private readonly TextBox _search = new() { FontSize = 14, VerticalContentAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    private readonly StackPanel _rows = new();
    private readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly Dictionary<Guid, ImageSource> _thumbnails = new();
    private readonly List<ClipboardPreview> _visible = new();
    private Border? _preview;
    private Button? _previewButton;
    private TextBlock? _pasteHint;
    private ClipboardSnapshot? _snapshot;
    private int _filter;
    private int _selected = -1;
    private bool _choosing;
    private bool _dense;
    public bool IsChoosing => _choosing;
    public Func<Task<bool>>? AfterChoose { get; init; }
    public bool IsEditing { get; private set; }
    public event Action<bool>? EditingChanged;

    public ClipboardHistoryView(bool limitVisibleRows = false)
    {
        _limitVisibleRows = limitVisibleRows;
        string[] filtersForView = ["全部", "收藏", "图片", "文件", "文字"];
        _filters = filtersForView.Select(ExpandedTabs.MakeButton).ToArray();
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var more = IconButton("ellipsis", "剪贴板操作");
        var menu = ActivityPanel.ReaderMenu(more);
        var clear = new MenuItem { Header = "清空历史和系统剪贴板", Icon = Glyph("\uE74D", 15), Foreground = Brushes.Salmon };
        menu.Items.Add(clear);
        clear.Click += async (_, _) => { if (_snapshot is { } data) await RunAsync(data.Clear); };
        more.Click += (_, _) => menu.IsOpen = true;
        SetDock(more, Dock.Right);
        header.Children.Add(more);
        if (!limitVisibleRows)
        {
            var display = ExpandedTabs.MakeFlatButton("显示  ▾");
            display.SetResourceReference(StyleProperty, "IslandPillButton");
            display.FontSize = 12;
            var displayMenu = ActivityPanel.ReaderMenu(display);
            void Density(string title, bool dense)
            {
                var choice = new MenuItem { Header = title, IsCheckable = true };
                displayMenu.Opened += (_, _) => choice.IsChecked = _dense == dense;
                choice.Click += (_, _) => { _dense = dense; Render(); };
                displayMenu.Items.Add(choice);
            }
            Density("舒展列表", false);
            Density("紧凑列表", true);
            display.Click += (_, _) => displayMenu.IsOpen = true;
            SetDock(display, Dock.Right);
            header.Children.Add(display);
            _count.VerticalAlignment = VerticalAlignment.Center;
            _count.Margin = new Thickness(0, 0, 8, 0);
            SetDock(_count, Dock.Right);
            header.Children.Add(_count);
        }
        var filters = new WrapPanel { Orientation = Orientation.Horizontal };
        for (int i = 0; i < _filters.Length; i++)
        {
            int index = i;
            var button = _filters[i];
            button.SetResourceReference(StyleProperty, "IslandPillButton");
            button.FontSize = 13;
            button.Margin = new Thickness(0, 0, 4, 3);
            button.Padding = new Thickness(8, 4, 8, 4);
            button.Click += (_, _) => { _filter = index; _scroll.ScrollToTop(); Render(); };
            filters.Children.Add(button);
        }
        header.Children.Add(filters);
        SetDock(header, Dock.Top);
        if (!limitVisibleRows) Children.Add(header);

        var placeholder = ExpandedTabs.Label("搜索内容", 13, IslandTheme.Muted);
        placeholder.VerticalAlignment = VerticalAlignment.Center;
        placeholder.IsHitTestVisible = false;
        AutomationProperties.SetName(_search, "搜索剪贴内容");
        _search.SetResourceReference(Control.ForegroundProperty, IslandTheme.Ink);
        _search.SetResourceReference(TextBox.CaretBrushProperty, IslandTheme.Ink);
        var searchIcon = SettingsIcons.Create("search", size: 15);
        searchIcon.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, IslandTheme.Muted);
        searchIcon.Margin = new Thickness(0, 0, 8, 0);
        var searchBar = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 7, 10, 7),
            Margin = new Thickness(0, 0, 0, 8), Child = new DockPanel
            {
                Children = { searchIcon, new Grid { Children = { _search, placeholder } } }
            } };
        searchBar.SetResourceReference(Border.BackgroundProperty, IslandTheme.MessagePanel);
        SetDock(searchBar, Dock.Top);
        Children.Add(searchBar);
        searchBar.BorderThickness = new Thickness(1);
        searchBar.SetResourceReference(Border.BorderBrushProperty, IslandTheme.Edge);
        _search.IsKeyboardFocusedChanged += (_, _) => searchBar.SetResourceReference(Border.BorderBrushProperty,
            _search.IsKeyboardFocused ? IslandTheme.Accent : IslandTheme.Edge);
        if (limitVisibleRows) Children.Add(header);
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
            if (_limitVisibleRows || e.Key != Key.Escape) return;
            e.Handled = true;
            _search.Clear();
            ReleaseKeyboard();
        };
        if (_limitVisibleRows)
        {
            PreviewKeyDown += HandlePopupKey;
            var footer = CreatePopupFooter();
            SetDock(footer, Dock.Bottom);
            Children.Add(footer);

            _preview = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(10),
                Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
            _preview.SetResourceReference(Border.BackgroundProperty, IslandTheme.MessagePanel);
            SetDock(_preview, Dock.Bottom);
            Children.Add(_preview);
        }
        Unloaded += (_, _) => ReleaseKeyboard();

        SetDock(_status, Dock.Bottom);
        Children.Add(_status);
        _scroll.Content = _rows;
        Children.Add(_scroll);
        Update(new IslandEvent("clipboard", IslandEventType.Clipboard, "请在设置中启用剪贴板"));
    }

    public void FocusSearch() => _search.Focus();

    private Border CreatePopupFooter()
    {
        var hints = new DockPanel { LastChildFill = false };
        var escape = ExpandedTabs.Label("Esc 关闭", 12, IslandTheme.Muted);
        escape.VerticalAlignment = VerticalAlignment.Center;
        SetDock(escape, Dock.Right);
        hints.Children.Add(escape);
        _pasteHint = ExpandedTabs.Label("", 12, IslandTheme.Muted);
        _pasteHint.VerticalAlignment = VerticalAlignment.Center;
        _pasteHint.Margin = new Thickness(0, 0, 8, 0);
        hints.Children.Add(_pasteHint);
        _previewButton = ExpandedTabs.MakeButton("F2 预览");
        _previewButton.Padding = new Thickness(9, 3, 9, 3);
        _previewButton.Focusable = true;
        _previewButton.Click += (_, _) => TogglePreview();
        hints.Children.Add(_previewButton);
        var footer = new Border { Child = hints, BorderThickness = new Thickness(0, 1, 0, 0),
            Margin = new Thickness(0, 5, 0, 0), Padding = new Thickness(3, 6, 3, 6) };
        footer.SetResourceReference(Border.BorderBrushProperty, IslandTheme.Edge);
        return footer;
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
        if (_pasteHint is not null)
            _pasteHint.Text = ClipboardSettings.Options.AutoPaste ? "Enter 粘贴" : "Enter 复制";
        for (int i = 0; i < _filters.Length; i++)
        {
            if (i == _filter) _filters[i].SetResourceReference(BackgroundProperty, IslandTheme.Tile);
            else _filters[i].Background = Brushes.Transparent;
            _filters[i].SetResourceReference(Control.ForegroundProperty, i == _filter ? IslandTheme.Ink : IslandTheme.Muted);
        }
        var entries = _snapshot?.Entries ?? [];
        Guid? selected = _selected >= 0 && _selected < _visible.Count ? _visible[_selected].Id : null;
        _visible.Clear();
        _rows.Children.Clear();
        string query = _search.Text.Trim();
        var ordered = ClipboardSettings.Options.PinFirst ? entries.OrderByDescending(item => item.IsPinned) : entries.AsEnumerable();
        foreach (var item in ordered.Where(MatchesFilter))
        {
            if (!item.Preview.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                item.SearchText?.Contains(query, StringComparison.OrdinalIgnoreCase) != true) continue;
            _visible.Add(item);
            _rows.Children.Add(CreateRow(item));
        }
        _count.Text = $"{_visible.Count} 条";
        if (_limitVisibleRows && _visible.Count > 0)
            Select(Math.Max(0, _visible.FindIndex(item => item.Id == selected)), scroll: false);
        else
        {
            _selected = -1;
            if (_preview is not null) _preview.Visibility = Visibility.Collapsed;
        }
        if (_previewButton is not null) _previewButton.IsEnabled = _selected >= 0;
        if (_rows.Children.Count == 0 && _snapshot is not null)
        {
            var empty = ExpandedTabs.Label(query.Length > 0 ? "没有匹配的记录" : "暂无剪贴记录", 14, IslandTheme.Muted);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Margin = new Thickness(0, 16, 0, 0);
            _rows.Children.Add(empty);
        }
    }

    private async void HandlePopupKey(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Up or Key.Down)
        {
            e.Handled = true;
            if (_visible.Count > 0) Select(Math.Clamp(_selected + (e.Key == Key.Up ? -1 : 1), 0, _visible.Count - 1));
        }
        else if (e.Key == Key.Enter && (_search.IsKeyboardFocused || Keyboard.FocusedElement is not Button))
        {
            e.Handled = true;
            if (_selected >= 0) await ChooseAsync(_visible[_selected]);
        }
        else if (e.Key == Key.F2)
        {
            e.Handled = true;
            TogglePreview();
        }
        else if (e.Key == Key.Escape && !_choosing)
        {
            e.Handled = true;
            if (_preview?.Visibility == Visibility.Visible) TogglePreview();
            else Window.GetWindow(this)?.Close();
        }
    }

    private void Select(int index, bool scroll = true)
    {
        if (_selected >= 0 && _selected < _visible.Count && _rows.Children[_selected] is Border previous)
        {
            previous.ClearValue(Border.BorderBrushProperty);
            previous.ClearValue(Border.BackgroundProperty);
        }
        _selected = index;
        var row = (Border)_rows.Children[index];
        row.SetResourceReference(Border.BorderBrushProperty, IslandTheme.Accent);
        row.SetResourceReference(Border.BackgroundProperty, IslandTheme.Tile);
        UpdatePreview();
        if (scroll) row.BringIntoView();
    }

    private void TogglePreview()
    {
        if (_preview is null || _selected < 0) return;
        _preview.Visibility = _preview.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        UpdatePreview();
        ((FrameworkElement)_rows.Children[_selected]).BringIntoView();
    }

    private void UpdatePreview()
    {
        if (_preview?.Visibility != Visibility.Visible) return;
        var item = _visible[_selected];
        if (_thumbnails.TryGetValue(item.Id, out var source))
        {
            _preview.Child = new Image { Source = source, Stretch = Stretch.Uniform, MaxHeight = 180 };
            return;
        }
        var text = ExpandedTabs.Label(item.SearchText ?? item.Preview, 14);
        text.TextWrapping = TextWrapping.Wrap;
        _preview.Child = new ScrollViewer { Content = text, MaxHeight = 120, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private async Task ChooseAsync(ClipboardPreview item)
    {
        if (_choosing) return;
        _choosing = true;
        try
        {
            await item.Copy.ExecuteAsync(default);
            if (AfterChoose is null) _status.Text = "已复制";
            else if (!await AfterChoose()) _status.Text = "已复制，请回到原窗口按 Ctrl+V";
        }
        catch (Exception) { _status.Text = "复制失败，请重试"; }
        finally { _choosing = false; }
    }

    private bool MatchesFilter(ClipboardPreview item) => _filter switch
    {
        1 => item.IsPinned,
        2 => item.Kind == ClipboardKind.Image || item.IsImageFile,
        3 => item.Kind == ClipboardKind.Files,
        4 => item.Kind == ClipboardKind.Text,
        _ => true
    };

    private Border CreateRow(ClipboardPreview item)
    {
        var pin = IconButton("star", item.IsPinned ? "取消收藏" : "收藏");
        if (item.IsPinned) ((FrameworkElement)pin.Content).SetResourceReference(
            System.Windows.Documents.TextElement.ForegroundProperty, IslandTheme.Accent);
        pin.Click += async (_, _) => await RunAsync(item.TogglePin);
        var duplicate = IconButton("copy", "复制");
        duplicate.Click += async (_, _) => await RunAsync(item.Copy, "已复制");
        var commands = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
            Children = { pin, duplicate } };
        SetDock(commands, Dock.Right);

        var (headline, kind) = Describe(item);
        FrameworkElement icon = PanelIcons.Page(item.Kind == ClipboardKind.Files ? IslandPage.Shelf : IslandPage.Clipboard);
        if (kind == "JSON") icon = PanelIcons.JsonBrackets();
        if (kind == "网址") icon = Glyph("\uE71B", 16);
        icon.Width = icon.Height = 16;
        bool showImage = item.Kind == ClipboardKind.Image || item.IsImageFile;
        if (showImage)
        {
            if (!_thumbnails.TryGetValue(item.Id, out var thumb) && ExpandedTabs.DecodeArtwork(item.Image) is { } image)
                _thumbnails[item.Id] = thumb = image;
            icon = thumb is null ? Glyph("\uEB9F", 16)
                : new Image { Source = thumb, Width = 34, Height = 34, Stretch = Stretch.UniformToFill };
        }
        var badge = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(8), ClipToBounds = true,
            Child = icon, Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center };
        badge.SetResourceReference(Border.BackgroundProperty, IslandTheme.MessageCard);
        bool multiline = !_limitVisibleRows && !_dense && kind == "JSON";
        var label = ExpandedTabs.Label(headline, kind == "JSON" ? 13 : 14);
        label.FontWeight = FontWeights.Medium;
        if (kind == "JSON") label.FontFamily = new FontFamily("Consolas, Microsoft YaHei UI");
        if (multiline)
        {
            label.TextWrapping = TextWrapping.Wrap;
            label.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            label.LineHeight = 18;
            label.MaxHeight = 36;
        }
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { label } };
        var time = item.AddedAt?.ToLocalTime();
        if (!_dense) text.Children.Add(ExpandedTabs.Label(time is { } value ? $"{kind} · {value:MM-dd HH:mm}" : kind, 11, IslandTheme.Muted));

        var copy = ExpandedTabs.MakeFlatButton("");
        SetDock(badge, Dock.Left);
        copy.Content = new DockPanel { Children = { badge, text } };
        copy.Margin = new Thickness(0);
        copy.Padding = new Thickness(0);
        copy.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        copy.Click += async (_, _) => await ChooseAsync(item);
        copy.ToolTip = AfterChoose is not null && ClipboardSettings.Options.AutoPaste ? "粘贴到原窗口" : "复制";
        var row = new Border { Height = (_limitVisibleRows ? PopupRowHeight : _dense ? 44 : multiline ? 65 : RowHeight) - 4,
            Margin = new Thickness(0, 0, 4, 4), Padding = new Thickness(7, 0, 3, 0),
            BorderThickness = new Thickness(_limitVisibleRows ? 1 : 0),
            Child = new DockPanel { Children = { commands, copy } } };
        row.SetResourceReference(StyleProperty, "ClipboardHistoryRow");
        if (_limitVisibleRows) row.PreviewMouseLeftButtonDown += (_, _) => Select(_visible.IndexOf(item), scroll: false);
        else
        {
            commands.Opacity = 0;
            row.MouseEnter += (_, _) => commands.Opacity = 1;
            row.MouseLeave += (_, _) => commands.Opacity = 0;
        }
        return row;
    }

    internal static (string Headline, string Kind) Describe(ClipboardPreview item)
    {
        if (item.Kind == ClipboardKind.Image || item.IsImageFile) return (item.Preview, "图片");
        if (item.Kind == ClipboardKind.Files) return (item.Preview, "文件");
        if (item.SearchText is not { } text) return (item.Preview, "文本");
        ReadOnlySpan<char> trimmed = text.AsSpan().Trim();
        if (trimmed.Length is > 0 and <= 2048 && Uri.TryCreate(trimmed.ToString(), UriKind.Absolute, out var url) &&
            url.Scheme is "http" or "https" && !string.IsNullOrWhiteSpace(url.Host))
        {
            string path = url.AbsolutePath.Trim('/');
            return (path.Length == 0 ? url.IdnHost : $"{url.IdnHost} › {path}", "网址");
        }
        if (trimmed.Length is > 1 and <= 131072 && trimmed[0] is '{' or '[')
        {
            try { using var json = JsonDocument.Parse(text); return (item.Preview, "JSON"); }
            catch (JsonException) { }
        }
        return (item.Preview, "文本");
    }

    private static TextBlock Glyph(string glyph, double size)
    {
        var text = ExpandedTabs.Label(glyph, size, IslandTheme.Muted);
        if (glyph.Length == 1 && glyph[0] is >= '\uE000' and <= '\uF8FF') text.FontFamily = new FontFamily("Segoe MDL2 Assets");
        text.HorizontalAlignment = HorizontalAlignment.Center;
        text.VerticalAlignment = VerticalAlignment.Center;
        return text;
    }

    internal static Button IconButton(string icon, string label, Brush? stroke = null)
    {
        var button = ExpandedTabs.MakeFlatButton("");
        button.Content = SettingsIcons.Create(icon, stroke, size: 15);
        ((FrameworkElement)button.Content).SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, IslandTheme.Muted);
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
