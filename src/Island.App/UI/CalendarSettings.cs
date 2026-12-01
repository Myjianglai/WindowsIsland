using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Island.App.Persistence;

namespace Island.App.UI;

internal static class CalendarSettings
{
    public static FrameworkElement Build()
    {
        var status = new TextBlock { Foreground = SettingsRows.Muted, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0) };
        var sources = new StackPanel();
        var reminders = new StackPanel();
        var page = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch };
        var pages = new[] { Scroll(sources), Scroll(reminders) };
        page.Content = pages[0];
        var tabs = SettingsRows.Choices(0, index => page.Content = pages[index], "日历", "提醒");
        tabs.Margin = new Thickness(0, 0, 0, 14);
        DockPanel.SetDock(tabs, Dock.Top);

        void Save(CalendarOptions options)
        {
            try { CalendarStore.Save(options); }
            catch (Exception) { status.Text = "无法保存日历配置。"; }
        }

        var hero = new StackPanel { Orientation = Orientation.Horizontal,
            Children = { SettingsRows.Icon("\uE787", SettingsRows.Accent), new TextBlock { Text = "日历", FontSize = 17, FontWeight = FontWeights.SemiBold } } };
        sources.Children.Add(SettingsRows.Row("查看日程并接收会前提醒", hero));
        SettingsRows.Section(sources, "已添加的日历");
        var list = new StackPanel();
        sources.Children.Add(list);

        void Rebuild()
        {
            list.Children.Clear();
            foreach (var source in CalendarStore.Sources)
            {
                var remove = new Button { Content = "移除" };
                remove.Click += (_, _) =>
                {
                    Save(CalendarStore.Options with { Sources = CalendarStore.Sources.Where(item => item.Id != source.Id).ToArray() });
                    Rebuild();
                };
                var description = CalendarStore.TryLocation(source.Location, out var url) ? "订阅 · " + url!.Host : "本地 ICS · " + Path.GetFileName(source.Location);
                list.Children.Add(SettingsRows.Row(source.Name + " · " + description, remove));
            }
            if (list.Children.Count == 0)
                list.Children.Add(new TextBlock { Text = "还没有添加日历", Foreground = SettingsRows.Muted, Margin = new Thickness(0, 8, 0, 4) });
        }

        async Task Run(Button button, Func<Task> action)
        {
            button.IsEnabled = false;
            try { await action(); status.Text = "日历已更新"; Rebuild(); }
            catch (Exception ex) { status.Text = ex.Message; }
            finally { button.IsEnabled = true; }
        }

        Rebuild();
        var refresh = new Button { Content = "立即刷新", Foreground = SettingsRows.Accent };
        refresh.Click += async (_, _) => await Run(refresh, CalendarStore.RefreshAsync);
        var form = new StackPanel { Visibility = Visibility.Collapsed };
        var add = new Button { Content = "＋ 添加日历", Foreground = SettingsRows.Accent };
        add.Click += (_, _) => form.Visibility = form.IsVisible ? Visibility.Collapsed : Visibility.Visible;
        var import = new Button { Content = "导入 ICS 文件" };
        import.Click += async (_, _) =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "iCalendar 文件 (*.ics)|*.ics" };
            if (dialog.ShowDialog() == true)
                await Run(import, () => CalendarStore.AddAsync(Path.GetFileNameWithoutExtension(dialog.FileName), dialog.FileName, local: true));
        };
        sources.Children.Add(new WrapPanel { Children = { refresh, add, import }, Margin = new Thickness(0, 6, 0, 4) });
        var name = new TextBox();
        var address = new TextBox { ToolTip = "https:// 或 webcal:// 地址" };
        form.Children.Add(SettingsRows.Row("日历名称", name));
        form.Children.Add(SettingsRows.Row("订阅地址", address));
        var subscribe = new Button { Content = "订阅", HorizontalAlignment = HorizontalAlignment.Right };
        subscribe.Click += async (_, _) => await Run(subscribe, async () =>
        {
            await CalendarStore.AddAsync(string.IsNullOrWhiteSpace(name.Text) ? "订阅日历" : name.Text.Trim(), address.Text.Trim());
            form.Visibility = Visibility.Collapsed;
            address.Clear();
        });
        form.Children.Add(subscribe);
        sources.Children.Add(form);
        var regions = new[] { ("中国节假日", "cn_zh"), ("中国香港节假日", "hk_zh"), ("中国台湾节假日", "tw_zh"),
            ("美国节假日", "us_en"), ("英国节假日", "gb_en"), ("日本节假日", "jp_ja"), ("韩国节假日", "kr_ko"),
            ("新加坡节假日", "sg_en"), ("加拿大节假日", "ca_en"), ("澳大利亚节假日", "au_en") };
        var region = new ComboBox { ItemsSource = regions.Select(item => item.Item1).ToArray(), SelectedIndex = 0, MinWidth = 136 };
        var holiday = new Button { Content = "订阅", Margin = new Thickness(8, 0, 0, 0) };
        holiday.Click += async (_, _) => await Run(holiday, () => CalendarStore.AddAsync(regions[region.SelectedIndex].Item1,
            $"https://calendars.icloud.com/holidays/{regions[region.SelectedIndex].Item2}.ics"));
        sources.Children.Add(SettingsRows.Row("国家／地区节假日订阅", new StackPanel { Orientation = Orientation.Horizontal, Children = { region, holiday } }));
        sources.Children.Add(status);

        void Toggle(StackPanel host, string caption, bool value, Func<bool, CalendarOptions> next)
        {
            var toggle = new CheckBox { IsChecked = value };
            toggle.Click += (_, _) => Save(next(toggle.IsChecked == true));
            host.Children.Add(SettingsRows.Row(caption, toggle));
        }
        var options = CalendarStore.Options;
        SettingsRows.Section(sources, "日历面板");
        sources.Children.Add(SettingsRows.Row("默认日程视图", SettingsRows.Choices(options.WeekView ? 1 : 0,
            index => Save(CalendarStore.Options with { WeekView = index == 1 }), "近两日", "未来 7 天")));
        sources.Children.Add(SettingsRows.Row("每周起始日", SettingsRows.Choices(options.FirstDay,
            index => Save(CalendarStore.Options with { FirstDay = index }), "默认", "周一", "周日")));
        Toggle(sources, "月历显示 ISO 周数", options.WeekNumbers, value => CalendarStore.Options with { WeekNumbers = value });
        Toggle(sources, "显示国际节日", options.International, value => CalendarStore.Options with { International = value });
        Toggle(sources, "在列表中折叠全天日程", options.FoldAllDay, value => CalendarStore.Options with { FoldAllDay = value });
        SettingsRows.Section(sources, "日程筛选");
        Toggle(sources, "隐藏已取消的日程", options.HideDeclined, value => CalendarStore.Options with { HideDeclined = value });
        Toggle(sources, "空闲日程不触发提醒", options.IgnoreFree, value => CalendarStore.Options with { IgnoreFree = value });
        Toggle(sources, "以时间开头的待办并入日程", options.IncludeTodos, value => CalendarStore.Options with { IncludeTodos = value });
        SettingsRows.Section(sources, "快捷键");
        Toggle(sources, "加入当前会议 · Alt＋Shift＋J", options.JoinShortcut, value => CalendarStore.Options with { JoinShortcut = value });

        SettingsRows.Section(reminders, "会前提醒");
        Toggle(reminders, "启用日程提醒", options.Reminders, value => CalendarStore.Options with { Reminders = value });
        var minutes = new Slider { Minimum = 0, Maximum = 60, Value = options.LeadMinutes,
            IsSnapToTickEnabled = true, TickFrequency = 1,
            AutoToolTipPlacement = System.Windows.Controls.Primitives.AutoToolTipPlacement.TopLeft };
        var lead = new TextBlock { Foreground = SettingsRows.Muted, Margin = new Thickness(0, 6, 0, 0) };
        lead.Text = $"提前 {(int)minutes.Value} 分钟";
        minutes.ValueChanged += (_, _) => { lead.Text = $"提前 {(int)minutes.Value} 分钟"; Save(CalendarStore.Options with { LeadMinutes = (int)minutes.Value }); };
        reminders.Children.Add(SettingsRows.Row("提醒提前量", minutes));
        reminders.Children.Add(lead);
        return new DockPanel { Children = { tabs, page } };
    }

    private static ScrollViewer Scroll(Panel content) => new() { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
}
