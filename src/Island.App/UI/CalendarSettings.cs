using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Island.App.Persistence;

namespace Island.App.UI;

internal static class CalendarSettings
{
    internal static Func<CalendarOptions, bool>? BindMeeting;
    internal static bool MeetingUnavailable;

    public static FrameworkElement Build()
    {
        var status = new TextBlock { Foreground = SettingsRows.Muted, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0) };
        var sources = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
        void Save(CalendarOptions options)
        {
            try { CalendarStore.Save(options); }
            catch (Exception) { status.Text = "无法保存日历配置。"; }
        }

        var subscriptions = new StackPanel();
        sources.Children.Add(new Border { Child = subscriptions, Background = SettingsRows.Surface, BorderBrush = SettingsRows.Rule,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 0, 12) });
        var list = new StackPanel();
        subscriptions.Children.Add(list);

        Action? updateSubscription = null;
        void Rebuild()
        {
            updateSubscription?.Invoke();
            list.Children.Clear();
            foreach (var source in CalendarStore.Sources)
            {
                var remove = new Button { Content = "移除", Margin = new Thickness(6, 0, 0, 0) };
                remove.Click += (_, _) =>
                {
                    Save(CalendarStore.Options with { Sources = CalendarStore.Sources.Where(item => item.Id != source.Id).ToArray() });
                    Rebuild();
                };
                var description = CalendarStore.TryLocation(source.Location, out var url) ? "订阅 · " + url!.Host : "本地 ICS · " + Path.GetFileName(source.Location);
                var visibility = new Button { Content = source.Hidden ? "显示" : "隐藏" };
                visibility.Click += (_, _) =>
                {
                    Save(CalendarStore.Options with { Sources = CalendarStore.Sources.Select(item =>
                        item.Id == source.Id ? item with { Hidden = !item.Hidden } : item).ToArray() });
                    Rebuild();
                };
                var caption = new TextBlock();
                caption.Inlines.Add(new System.Windows.Documents.Run(source.Name) { FontWeight = FontWeights.SemiBold });
                caption.Inlines.Add(new System.Windows.Documents.Run("\n" + description + "   ·   " + CalendarStore.SyncStatus(source))
                    { FontSize = 12, Foreground = SettingsRows.Muted });
                list.Children.Add(SettingsRows.Row(caption,
                    new StackPanel { Orientation = Orientation.Horizontal, Children = { visibility, remove } }, grouped: true));
            }
            if (list.Children.Count == 0)
                list.Children.Add(new TextBlock { Text = "还没有添加日历", Foreground = SettingsRows.Muted, Margin = new Thickness(14, 8, 0, 8) });
        }

        async Task Run(Button button, Func<Task> action)
        {
            button.IsEnabled = false;
            try { await action(); status.Text = "日历已更新"; Rebuild(); }
            catch (Exception ex) { status.Text = ex.Message; }
            finally { button.IsEnabled = true; updateSubscription?.Invoke(); }
        }

        Rebuild();
        var refresh = new Button { Content = "立即刷新", Foreground = SettingsRows.Accent };
        refresh.Click += async (_, _) => await Run(refresh, CalendarStore.RefreshAsync);
        var form = new StackPanel { Visibility = Visibility.Collapsed };
        var add = new Button { Content = "＋ 添加", Foreground = SettingsRows.Accent };
        add.Click += (_, _) =>
        {
            form.Visibility = form.IsVisible ? Visibility.Collapsed : Visibility.Visible;
            add.Content = form.IsVisible ? "取消" : "＋ 添加";
        };
        var import = new Button { Content = "导入 ICS 文件" };
        import.Click += async (_, _) =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "iCalendar 文件 (*.ics)|*.ics" };
            if (dialog.ShowDialog() == true)
                await Run(import, () => CalendarStore.AddAsync(Path.GetFileNameWithoutExtension(dialog.FileName), dialog.FileName, local: true));
        };
        refresh.HorizontalAlignment = HorizontalAlignment.Right;
        refresh.VerticalAlignment = VerticalAlignment.Center;
        refresh.Margin = new Thickness(0, 0, 10, 0);
        var heading = new Grid();
        subscriptions.Children.Insert(0, heading);
        heading.Children.Add(new TextBlock { Text = "已添加的日历", FontWeight = FontWeights.SemiBold,
            Foreground = SettingsRows.Ink, Margin = new Thickness(14, 13, 0, 13) });
        heading.Children.Add(refresh);
        import.Margin = new Thickness(0, 0, 8, 0);
        subscriptions.Children.Add(SettingsRows.Row("添加日历", new WrapPanel { Children = { import, add } }, true));
        subscriptions.Children.Insert(2, new TextBlock { Margin = new Thickness(14, 6, 14, 12), TextWrapping = TextWrapping.Wrap, FontSize = 12, Text = "每 15 分钟自动同步，打开日历时立即刷新。", Foreground = SettingsRows.Muted });
        sources.Loaded += (_, _) => { CalendarStore.Changed += Rebuild; Rebuild(); };
        sources.Unloaded += (_, _) => CalendarStore.Changed -= Rebuild;
        var name = new TextBox { Width = 208 };
        var address = new TextBox { Width = 208, ToolTip = "https:// 或 webcal:// 地址" };
        form.Children.Add(SettingsRows.Row("日历名称", name));
        form.Children.Add(SettingsRows.Row("订阅地址", address));
        var subscribe = new Button { Content = "订阅", HorizontalAlignment = HorizontalAlignment.Right };
        subscribe.Click += async (_, _) => await Run(subscribe, async () =>
        {
            await CalendarStore.AddAsync(string.IsNullOrWhiteSpace(name.Text) ? "订阅日历" : name.Text.Trim(), address.Text.Trim());
            form.Visibility = Visibility.Collapsed;
            add.Content = "＋ 添加";
            address.Clear();
            name.Clear();
        });
        form.Children.Add(subscribe);
        subscriptions.Children.Add(form);
        var regions = new[] { ("中国大陆", "cn_zh"), ("中国香港节假日", "hk_zh"), ("中国台湾节假日", "tw_zh"),
            ("美国节假日", "us_en"), ("英国节假日", "gb_en"), ("日本节假日", "jp_ja"), ("韩国节假日", "kr_ko"),
            ("新加坡节假日", "sg_en"), ("加拿大节假日", "ca_en"), ("澳大利亚节假日", "au_en") };
        var region = new ComboBox { ItemsSource = regions.Select(item => item.Item1).ToArray(), SelectedIndex = 0, MinWidth = 136 };
        var holiday = new Button { Content = "订阅", Margin = new Thickness(8, 0, 0, 0) };
        updateSubscription = () =>
        {
            string address = $"https://calendars.icloud.com/holidays/{regions[region.SelectedIndex].Item2}.ics";
            bool subscribed = CalendarStore.Sources.Any(item => item.Location.Equals(address, StringComparison.OrdinalIgnoreCase));
            holiday.Content = subscribed ? "已订阅" : "订阅";
            holiday.IsEnabled = !subscribed;
        };
        region.SelectionChanged += (_, _) => updateSubscription();
        updateSubscription();
        holiday.Click += async (_, _) => await Run(holiday, () => CalendarStore.AddAsync(region.SelectedIndex == 0 ? "中国节假日" : regions[region.SelectedIndex].Item1,
            $"https://calendars.icloud.com/holidays/{regions[region.SelectedIndex].Item2}.ics"));
        subscriptions.Children.Add(SettingsRows.Row("国家／地区节假日订阅", new StackPanel { Orientation = Orientation.Horizontal, Children = { region, holiday } }, true));
        status.Margin = new Thickness(10, 0, 10, 6);

        void Toggle(StackPanel host, string caption, bool value, Func<bool, CalendarOptions> next)
        {
            var toggle = new CheckBox { IsChecked = value };
            toggle.Click += (_, _) => Save(next(toggle.IsChecked == true));
            host.Children.Add(SettingsRows.Row(caption, toggle, true));
        }
        var options = CalendarStore.Options;
        var panel = SettingsRows.Group(sources, "日历面板");
        panel.Children.Add(SettingsRows.Row("默认日程视图", SettingsRows.Choices(options.DefaultView,
            index => Save(CalendarStore.Options with { WeekView = index == 1, CalendarWeek = index == 2 }), "近两日", "未来 7 天", "周视图"), true));
        panel.Children.Add(SettingsRows.Row("每周起始日", SettingsRows.Choices(options.FirstDay,
            index => Save(CalendarStore.Options with { FirstDay = index }), "默认", "周一", "周日"), true));
        Toggle(panel, "月历显示 ISO 周数", options.WeekNumbers, value => CalendarStore.Options with { WeekNumbers = value });
        Toggle(panel, "中国大陆放假与调休标记", options.ChinaDays, value => CalendarStore.Options with { ChinaDays = value });
        Toggle(panel, "显示国际节日", options.International, value => CalendarStore.Options with { International = value });
        Toggle(panel, "在列表中折叠全天日程", options.FoldAllDay, value => CalendarStore.Options with { FoldAllDay = value });
        panel = SettingsRows.Group(sources, "日程筛选");
        Toggle(panel, "隐藏已取消的日程", options.HideDeclined, value => CalendarStore.Options with { HideDeclined = value });
        Toggle(panel, "空闲日程不触发提醒", options.IgnoreFree, value => CalendarStore.Options with { IgnoreFree = value });
        Toggle(panel, "合并多来源重复日程", options.MergeDuplicates, value => CalendarStore.Options with { MergeDuplicates = value });
        Toggle(panel, "以时间开头的待办并入日程", options.IncludeTodos, value => CalendarStore.Options with { IncludeTodos = value });
        var shortcuts = SettingsRows.Group(sources, "快捷键");
        var record = new Button { MinWidth = 114 };
        var clear = new Button { Content = "清除", Margin = new Thickness(6, 0, 0, 0) };
        var hint = new TextBlock { Foreground = SettingsRows.Muted, FontSize = 12, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(14, 0, 14, 12) };
        shortcuts.Children.Add(SettingsRows.Row("一键加入当前会议",
            new StackPanel { Orientation = Orientation.Horizontal, Children = { record, clear } }, true));
        shortcuts.Children.Add(hint);
        bool recording = false;
        void ShowBinding(string? error = null)
        {
            recording = false;
            record.Tag = null;
            var current = CalendarStore.Options;
            record.Content = current.JoinShortcut ? new KeyGesture(KeyInterop.KeyFromVirtualKey(current.MeetingKey),
                (ModifierKeys)current.MeetingModifiers).GetDisplayStringForCulture(System.Globalization.CultureInfo.InvariantCulture)
                : "设置快捷键";
            clear.Visibility = current.JoinShortcut ? Visibility.Visible : Visibility.Collapsed;
            hint.Text = error ?? (MeetingUnavailable ? "快捷键已被占用，请重新设置。" :
                "打开正在进行或 15 分钟内开始的会议链接。推荐 Alt + Shift + J。");
        }
        void ChangeBinding(CalendarOptions next)
        {
            var previous = CalendarStore.Options;
            if (BindMeeting?.Invoke(next) != true) { ShowBinding("快捷键已被占用，请换一个组合。"); return; }
            try { CalendarStore.Save(next); MeetingUnavailable = false; }
            catch (Exception)
            {
                MeetingUnavailable = BindMeeting(previous) == false;
                ShowBinding("无法保存快捷键，请重试。");
                return;
            }
            ShowBinding();
        }
        record.Name = "MeetingShortcutRecorder";
        record.Click += (_, _) =>
        {
            record.Focus();
            recording = true;
            record.Tag = true;
            record.Content = "请按组合键";
            hint.Text = "按 Ctrl、Alt 或 Win 加字母、数字或功能键，Esc 取消。";
        };
        record.LostKeyboardFocus += (_, _) => { if (recording) ShowBinding(); };
        record.PreviewKeyDown += (_, e) =>
        {
            if (!recording) return;
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape) { ShowBinding(); return; }
            var modifiers = Keyboard.Modifiers;
            if ((modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) == 0 ||
                key is not (>= Key.A and <= Key.Z or >= Key.D0 and <= Key.D9 or >= Key.F1 and <= Key.F24)) return;
            ChangeBinding(CalendarStore.Options with { JoinShortcut = true, MeetingKey = KeyInterop.VirtualKeyFromKey(key),
                MeetingModifiers = (int)modifiers });
        };
        clear.Click += (_, _) => ChangeBinding(CalendarStore.Options with { JoinShortcut = false });
        ShowBinding();
        var reminders = SettingsRows.Group(sources, "会前提醒");
        Toggle(reminders, "启用日程提醒", options.Reminders, value => CalendarStore.Options with { Reminders = value });
        var minutes = new Slider { Minimum = 0, Maximum = 60, Value = options.LeadMinutes,
            IsSnapToTickEnabled = true, TickFrequency = 1,
            AutoToolTipPlacement = System.Windows.Controls.Primitives.AutoToolTipPlacement.TopLeft };
        var lead = new TextBlock { Foreground = SettingsRows.Muted, Margin = new Thickness(0, 6, 0, 0) };
        lead.Text = $"提前 {(int)minutes.Value} 分钟";
        minutes.ValueChanged += (_, _) => { lead.Text = $"提前 {(int)minutes.Value} 分钟"; Save(CalendarStore.Options with { LeadMinutes = (int)minutes.Value }); };
        minutes.Width = 150;
        lead.Margin = new Thickness(12, 0, 0, 0);
        lead.VerticalAlignment = VerticalAlignment.Center;
        reminders.Children.Add(SettingsRows.Row("提前提醒", new StackPanel { Orientation = Orientation.Horizontal,
            Children = { minutes, lead } }, true));
        DockPanel.SetDock(status, Dock.Bottom);
        return new DockPanel { Children = { status, Scroll(sources) } };
    }

    private static ScrollViewer Scroll(Panel content) => new() { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
}
