using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Runtime.InteropServices;
using Island.App.Providers;
using Island.App.Persistence;

namespace Island.App.UI;

internal sealed partial class ActivityPanel
{
    private long? _selectedMessage;
    private enum ReaderLayout { Single, Inbox, Columns, People, Sources, Timeline }
    private ReaderLayout _readerLayout = ReaderLayout.Columns;

    public void SyncChatRead(string source, long boundary)
    {
        if (!Options.Messages || !Options.ClearOpenedMessage ||
            _history.RemoveAll(entry => entry.Event.Source == source && entry.ReceivedTick <= boundary) == 0) return;
        RenderMessages();
        UnreadChanged?.Invoke();
        MessageDetailsChanged?.Invoke();
    }

    private void RenderMessages()
    {
        Messages.Children.Clear();
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 5) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(63) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56, GridUnitType.Star) });

        var rail = new StackPanel();
        var readerList = new DockPanel();
        var detail = new DockPanel { Margin = new Thickness(3, 0, 0, 0) };
        var listCard = MessageTile(readerList, 15, 10);
        listCard.SetResourceReference(Border.BackgroundProperty, IslandTheme.MessagePanel);
        listCard.Margin = new Thickness(6, 0, 10, 0);
        Grid.SetColumn(listCard, 1);
        Grid.SetColumn(detail, 2);
        grid.Children.Add(new ScrollViewer { Content = rail, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        grid.Children.Add(listCard);
        grid.Children.Add(detail);

        foreach (string source in new[] { "全部" }.Concat(MessageChannels.Where(source => source == "邮箱" ||
                     ChannelEnabled(source) || _history.Any(entry => entry.Event.Source == source))))
        {
            int count = _history.Count(entry => entry.Unread && (source == "全部" || entry.Event.Source == source));
            FrameworkElement icon = source == "全部" ? AllSourcesIcon() : SourceIcon(source);
            icon.Width = 23;
            icon.Height = 23;
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            var caption = ExpandedTabs.Label(source, 11, source == _messageChannel ? IslandTheme.Ink : IslandTheme.Muted);
            caption.HorizontalAlignment = HorizontalAlignment.Center;
            var lines = new StackPanel { Children = { icon, caption } };
            var badge = new Grid { Children = { lines } };
            if (count > 0)
            {
                var value = new TextBlock { Text = count > 99 ? "99+" : count.ToString(), Foreground = Brushes.White,
                    FontSize = 10, FontWeight = FontWeights.SemiBold };
                badge.Children.Add(new Border { Child = value, CornerRadius = new CornerRadius(9),
                    Padding = new Thickness(4, 1, 4, 1), Background = SettingsRows.Brush("#DB4758"),
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, -3, -4, 0) });
            }
            var select = ExpandedTabs.MakeFlatButton("");
            select.Content = badge;
            select.Padding = new Thickness(5, 7, 5, 7);
            select.Margin = new Thickness(0, 0, 3, 4);
            select.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            if (source == _messageChannel) select.SetResourceReference(Control.BackgroundProperty, IslandTheme.Tile);
            System.Windows.Automation.AutomationProperties.SetName(select, source);
            select.Click += (_, _) => { _messageChannel = source; _selectedMessage = null; RenderMessages(); };
            rail.Children.Add(select);
        }

        var sourceEntries = _history.Where(entry => _messageChannel == "全部" || entry.Event.Source == _messageChannel).ToArray();
        var entries = sourceEntries;
        var selected = entries.FirstOrDefault(entry => entry.ReceivedTick == _selectedMessage) ?? entries.FirstOrDefault();
        _selectedMessage = selected?.ReceivedTick;
        var title = ExpandedTabs.Label($"{_messageChannel}  {sourceEntries.Count(entry => entry.Unread)} 条未读", 14);
        title.VerticalAlignment = VerticalAlignment.Center;
        var more = ReaderToolbarButton("消息操作", "M 3,8 A 0.65,0.65 0 1 0 4.3,8 A 0.65,0.65 0 1 0 3,8 M 7.35,8 A 0.65,0.65 0 1 0 8.65,8 A 0.65,0.65 0 1 0 7.35,8 M 11.7,8 A 0.65,0.65 0 1 0 13,8 A 0.65,0.65 0 1 0 11.7,8", filled: true);
        var allRead = new MenuItem { Header = "全部已读", Icon = MenuGlyph("✓✓"), IsEnabled = UnreadCount > 0 };
        allRead.Click += (_, _) =>
        {
            for (int i = 0; i < _history.Count; i++) _history[i] = _history[i] with { Unread = false };
            RenderMessages();
            UnreadChanged?.Invoke();
        };
        var clear = new MenuItem { Header = "清空全部记录", Icon = MenuGlyph("\uE74D", fluent: true),
            IsEnabled = _history.Count > 0, Foreground = SettingsRows.Brush("#EF7077") };
        clear.Click += (_, _) => { _history.Clear(); _selectedMessage = null; RenderMessages(); UnreadChanged?.Invoke(); };
        var menu = ReaderMenu(more);
        var refresh = new MenuItem { Header = "刷新", Icon = MenuGlyph("↻") };
        refresh.Click += (_, _) => RenderMessages();
        menu.Items.Add(allRead);
        menu.Items.Add(refresh);
        var menuSources = MessageChannels.Where(source => source == "邮箱" || ChannelEnabled(source)).ToArray();
        foreach (var source in menuSources)
        {
            var open = new MenuItem { Header = $"打开{source}", Icon = MenuGlyph("↗") };
            open.Click += async (_, _) =>
            {
                bool opened = source is "微信" or "企业微信" ? await ChatClientWindow.OpenAsync(source) : OpenMessageSource(source);
                if (!opened) more.ToolTip = $"未找到{source}窗口";
            };
            menu.Items.Add(open);
        }
        foreach (var source in menuSources)
        {
            var settings = new MenuItem { Header = $"{source}详情与设置", Icon = MenuGlyph("\uE713", fluent: true) };
            settings.Click += (_, _) => OpenMessageSettings?.Invoke();
            menu.Items.Add(settings);
        }
        menu.Items.Add(clear);
        more.Click += (_, _) => menu.IsOpen = true;
        DockPanel.SetDock(more, Dock.Right);
        var filter = ReaderToolbarButton("切换消息布局",
            "M 2,3 Q 2,2 3,2 L 13,2 Q 14,2 14,3 L 14,13 Q 14,14 13,14 L 3,14 Q 2,14 2,13 Z M 6,2 L 6,14 M 10,2 L 10,14");
        var layouts = ReaderMenu(filter);
        foreach (var (mode, label) in new[]
        {
            (ReaderLayout.Single, "一次一条"), (ReaderLayout.Inbox, "统一收件箱"), (ReaderLayout.Columns, "三栏"),
            (ReaderLayout.People, "按人叠卡"), (ReaderLayout.Sources, "来源看板"), (ReaderLayout.Timeline, "时间轴")
        })
        {
            var option = new MenuItem { Header = label, IsCheckable = true, IsChecked = _readerLayout == mode };
            option.Click += (_, _) => { _readerLayout = mode; RenderMessages(); };
            layouts.Items.Add(option);
        }
        filter.Click += (_, _) => layouts.IsOpen = true;
        DockPanel.SetDock(filter, Dock.Right);
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 7), Children = { more, filter } };
        if (_messageChannel != "全部")
        {
            var power = ExpandedTabs.MakeFlatButton("⏻");
            power.ToolTip = ChannelEnabled(_messageChannel) ? "关闭此来源提醒" : "开启此来源提醒";
            power.Click += (_, _) =>
            {
                var next = SetChannel(_messageChannel, !ChannelEnabled(_messageChannel));
                try { LocalDataStore.WriteProtected("activity.bin", next); }
                catch (Exception) { power.ToolTip = "无法保存通知设置"; return; }
                Options = next;
                SettingsChanged?.Invoke();
            };
            DockPanel.SetDock(power, Dock.Right);
            header.Children.Add(power);
        }
        header.Children.Add(title);
        DockPanel.SetDock(header, Dock.Top);
        readerList.Children.Add(header);

        var rows = new StackPanel();
        if ((_messageChannel is "全部" or "邮箱") && MessageSources.Accounts.Length == 0)
        {
            var settings = ExpandedTabs.MakeFlatButton("去设置");
            settings.SetResourceReference(Control.BackgroundProperty, IslandTheme.Edge);
            settings.Click += (_, _) => OpenMessageSettings?.Invoke();
            DockPanel.SetDock(settings, Dock.Right);
            var mailLabel = ExpandedTabs.Label("还没添加邮箱", 13);
            mailLabel.VerticalAlignment = VerticalAlignment.Center;
            rows.Children.Add(MessageTile(new DockPanel { Children = { settings, SourceIcon("邮箱"), mailLabel } }, 11, 7));
        }
        string Group(MessageEntry entry) => _readerLayout switch
        {
            ReaderLayout.People => entry.Event.Subtitle is null ? entry.Event.Source : entry.Event.Title,
            ReaderLayout.Sources => entry.Event.Source,
            ReaderLayout.Timeline => entry.ReceivedAt.ToString("yyyy-MM-dd"),
            _ => ""
        };
        foreach (var group in entries.GroupBy(Group))
        {
        if (group.Key.Length > 0)
        {
            var groupTitle = ExpandedTabs.Label($"{group.Key} · {group.Count()}", 12, IslandTheme.Muted);
            groupTitle.Margin = new Thickness(5, 7, 0, 2);
            rows.Children.Add(groupTitle);
        }
        foreach (var entry in _readerLayout == ReaderLayout.Single ? group.Where(entry => ReferenceEquals(entry, selected)) : group)
        {
            var item = entry.Event;
            var sender = ExpandedTabs.Label(item.Subtitle is null ? item.Source : item.Title, 13);
            sender.TextTrimming = TextTrimming.CharacterEllipsis;
            var summary = ExpandedTabs.Label(item.Subtitle ?? item.Title, 11, IslandTheme.Muted);
            summary.TextTrimming = TextTrimming.CharacterEllipsis;
            var stamp = ExpandedTabs.Label(entry.ReceivedAt.ToString("HH:mm") + (entry.Unread ? "  ●" : ""), 10, IslandTheme.Muted);
            DockPanel.SetDock(stamp, Dock.Right);
            var icon = SourceIcon(item.IconKey ?? item.Source);
            icon.Width = icon.Height = 25;
            var text = new StackPanel { Children = { new DockPanel { Children = { stamp, sender } }, summary } };
            var row = ExpandedTabs.MakeFlatButton("");
            row.Content = new DockPanel { Children = { icon, text } };
            row.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            row.Padding = new Thickness(6, 5, 6, 5);
            row.Margin = new Thickness(0, 3, 0, 0);
            if (ReferenceEquals(entry, selected)) row.SetResourceReference(Control.BackgroundProperty, IslandTheme.Edge);
            row.Click += (_, _) => { _selectedMessage = entry.ReceivedTick; RenderMessages(); };
            rows.Children.Add(row);
        }
        }
        if (_readerLayout == ReaderLayout.Single && entries.Length > 1)
        {
            var next = ExpandedTabs.MakeFlatButton("下一条 ›");
            next.Click += (_, _) =>
            {
                _selectedMessage = entries[(Array.IndexOf(entries, selected) + 1) % entries.Length].ReceivedTick;
                RenderMessages();
            };
            rows.Children.Add(next);
        }
        if (entries.Length == 0)
        {
            var empty = ExpandedTabs.Label("这里没有消息", 13, IslandTheme.Muted);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Margin = new Thickness(0, 26, 0, 0);
            rows.Children.Add(empty);
        }
        readerList.Children.Add(new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        if (_readerLayout == ReaderLayout.Inbox)
        {
            grid.Children.Remove(detail);
            Grid.SetColumnSpan(listCard, 2);
            if (selected is not null)
            {
                var inline = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
                RenderMessageDetail(inline, selected);
                rows.Children.Add(inline);
            }
        }
        else if (selected is not null) RenderMessageDetail(detail, selected);
        else detail.Children.Add(MessageReaderEmpty());
        Messages.Children.Add(grid);
    }

    internal static ContextMenu ReaderMenu(Button target)
    {
        var menu = new ContextMenu { PlacementTarget = target, Placement = System.Windows.Controls.Primitives.PlacementMode.Custom,
            StaysOpen = false, MinWidth = 188 };
        menu.CustomPopupPlacementCallback = (popup, anchor, _) =>
        [
            new System.Windows.Controls.Primitives.CustomPopupPlacement(new Point(anchor.Width - popup.Width, anchor.Height + 4),
                System.Windows.Controls.Primitives.PopupPrimaryAxis.Horizontal),
            new System.Windows.Controls.Primitives.CustomPopupPlacement(new Point(anchor.Width - popup.Width, -popup.Height - 4),
                System.Windows.Controls.Primitives.PopupPrimaryAxis.Horizontal)
        ];
        target.ContextMenu = menu;
        menu.SetResourceReference(FrameworkElement.StyleProperty, "MessageReaderMenu");
        menu.SetResourceReference(Control.BackgroundProperty, IslandTheme.MessagePanel);
        menu.SetResourceReference(Control.ForegroundProperty, IslandTheme.Ink);
        menu.SetResourceReference(Control.BorderBrushProperty, IslandTheme.Edge);
        var watch = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        bool down = false;
        watch.Tick += (_, _) =>
        {
            bool pressed = (GetAsyncKeyState(1) & 0x8000) != 0 || (GetAsyncKeyState(2) & 0x8000) != 0;
            if (pressed && !down && PresentationSource.FromVisual(menu) is not null)
            {
                var cursor = System.Windows.Forms.Cursor.Position;
                var point = menu.PointFromScreen(new Point(cursor.X, cursor.Y));
                if (!new Rect(menu.RenderSize).Contains(point)) menu.IsOpen = false;
            }
            down = pressed;
        };
        menu.Opened += (_, _) =>
        {
            foreach (var item in menu.Items.OfType<MenuItem>()) item.SetResourceReference(FrameworkElement.StyleProperty, "MessageMenuItem");
            down = (GetAsyncKeyState(1) & 0x8000) != 0 || (GetAsyncKeyState(2) & 0x8000) != 0;
            watch.Start();
        };
        menu.Closed += (_, _) => watch.Stop();
        target.Unloaded += (_, _) => menu.IsOpen = false;
        return menu;
    }

    private static Button ReaderToolbarButton(string label, string geometry, bool filled = false)
    {
        var icon = new System.Windows.Shapes.Path
        {
            Width = 15, Height = filled ? 5 : 15, Data = Geometry.Parse(geometry),
            Stretch = Stretch.Uniform, StrokeThickness = 1.3, StrokeLineJoin = PenLineJoin.Round
        };
        icon.SetResourceReference(filled ? System.Windows.Shapes.Shape.FillProperty : System.Windows.Shapes.Shape.StrokeProperty,
            IslandTheme.Muted);
        var button = new Button { Content = icon, ToolTip = label };
        button.SetResourceReference(FrameworkElement.StyleProperty, "MessageToolbarButton");
        System.Windows.Automation.AutomationProperties.SetName(button, label);
        return button;
    }

    private static TextBlock MenuGlyph(string glyph, bool fluent = false) => new()
    {
        Text = glyph, FontSize = 13, FontFamily = new FontFamily(fluent ? "Segoe MDL2 Assets" : "Segoe UI Symbol")
    };

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    private void RenderMessageDetail(DockPanel detail, MessageEntry entry)
    {
        var item = entry.Event;
        var icon = SourceIcon(item.IconKey ?? item.Source);
        icon.Width = icon.Height = 33;
        var identity = new StackPanel { Children =
        {
            ExpandedTabs.Label(item.Subtitle is null ? item.Source : item.Title, 17),
            ExpandedTabs.Label($"{item.Source} · {entry.ReceivedAt:HH:mm}", 12, IslandTheme.Muted)
        } };
        var head = new DockPanel { Margin = new Thickness(0, 3, 0, 14), Children = { icon, identity } };
        DockPanel.SetDock(head, Dock.Top);
        detail.Children.Add(head);

        var actions = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        var footer = new DockPanel();
        var launch = ExpandedTabs.MakeButton($"↗  在{item.Source}中打开");
        launch.SetResourceReference(Control.BackgroundProperty, IslandTheme.MessageCard);
        launch.Click += async (_, _) =>
        {
            launch.IsEnabled = false;
            bool opened = item.Source is "微信" or "企业微信" ? await ChatClientWindow.OpenAsync(item.Source) : OpenMessageSource(item.Source);
            if (opened) MarkRead(entry);
            else { launch.Content = "未找到来源应用"; launch.IsEnabled = true; }
        };
        actions.Children.Add(launch);
        var copy = ExpandedTabs.MakeFlatButton("▢ 复制");
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(item.Subtitle ?? item.Title); copy.Content = "已复制"; }
            catch (ExternalException) { copy.Content = "复制失败"; }
        };
        actions.Children.Add(copy);
        if (VerificationCode(item) is { } code) actions.Children.Add(VerificationCopyButton(code));
        var read = ExpandedTabs.MakeFlatButton(entry.Unread ? "✓ 已读" : "已读");
        read.IsEnabled = entry.Unread;
        read.Click += (_, _) => MarkRead(entry);
        foreach (var button in new[] { launch, copy, read })
        {
            button.MinHeight = 33;
            button.Padding = new Thickness(10, 5, 10, 5);
            button.Margin = new Thickness(0, 0, 6, 0);
            button.VerticalAlignment = VerticalAlignment.Center;
            button.FontSize = 13;
        }
        read.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(read, Dock.Right);
        footer.Children.Add(read);
        footer.Children.Add(actions);
        var actionBar = new Border { Child = footer, BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, 8, 0, 3) };
        actionBar.SetResourceReference(Border.BorderBrushProperty, IslandTheme.Edge);
        DockPanel.SetDock(actionBar, Dock.Bottom);
        detail.Children.Add(actionBar);
        var text = ExpandedTabs.Label(item.Subtitle ?? item.Title, 14);
        text.TextWrapping = TextWrapping.Wrap;
        var bubble = MessageTile(text, 12, 10);
        bubble.HorizontalAlignment = HorizontalAlignment.Left;
        var stamp = ExpandedTabs.Label($"{entry.ReceivedAt:HH:mm}", 10, IslandTheme.Muted);
        stamp.VerticalAlignment = VerticalAlignment.Bottom;
        stamp.Margin = new Thickness(6, 0, 1, 2);
        DockPanel.SetDock(stamp, Dock.Right);
        var content = new StackPanel { Children = { new DockPanel { Children = { stamp, bubble }, HorizontalAlignment = HorizontalAlignment.Left } } };
        if (item.Subtitle is null && item.Source != "邮箱")
        {
            var hint = ExpandedTabs.Label("系统只提供了新消息提醒。", 12, IslandTheme.Muted);
            hint.Margin = new Thickness(0, 7, 0, 0);
            content.Children.Add(hint);
        }
        detail.Children.Add(new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
    }

    private void MarkRead(MessageEntry entry)
    {
        int index = _history.IndexOf(entry);
        if (index < 0) return;
        if (Options.ClearOpenedMessage) _history.RemoveAt(index);
        else _history[index] = entry with { Unread = false };
        RenderMessages();
        UnreadChanged?.Invoke();
    }

    private static Border MessageTile(UIElement child, double radius, double padding)
    {
        var tile = new Border { Child = child, Padding = new Thickness(padding), CornerRadius = new CornerRadius(radius) };
        tile.SetResourceReference(Border.BackgroundProperty, IslandTheme.MessageCard);
        return tile;
    }

    private static FrameworkElement AllSourcesIcon()
    {
        var icon = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M2 7 L10 3 L18 7 L10 11 Z M2 11 L10 15 L18 11 M2 15 L10 19 L18 15"),
            Stretch = Stretch.Uniform, StrokeThickness = 1.6, Margin = new Thickness(3)
        };
        icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, IslandTheme.Ink);
        return MessageTile(icon, 7, 2);
    }

    private FrameworkElement MessageReaderEmpty()
    {
        var sources = MessageChannels.Where(source => ChannelEnabled(source) || source == "邮箱").ToArray();
        var icons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var source in sources.Take(5))
        {
            var icon = SourceIcon(source);
            icon.Width = icon.Height = 32;
            icons.Children.Add(icon);
        }
        var check = ExpandedTabs.Label("✓", 15);
        check.Foreground = SettingsRows.Brush("#153F31");
        icons.Children.Add(new Border { Child = check, Background = SettingsRows.Brush("#A3E7CE"),
            Padding = new Thickness(5, 0, 5, 0), CornerRadius = new CornerRadius(12), VerticalAlignment = VerticalAlignment.Bottom });
        var title = ExpandedTabs.Label("都看完了", 18);
        title.FontWeight = FontWeights.Bold;
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.Margin = new Thickness(0, 8, 0, 9);
        var hint = ExpandedTabs.Label(string.Join("  ·  ", sources.Take(5).Select(source =>
            source == "邮箱" && MessageSources.Accounts.Length == 0 ? "还没添加邮箱" : source + "已开启")), 12, IslandTheme.Muted);
        hint.TextWrapping = TextWrapping.Wrap;
        hint.TextAlignment = TextAlignment.Center;
        return new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Children = { icons, title, hint } };
    }
}
