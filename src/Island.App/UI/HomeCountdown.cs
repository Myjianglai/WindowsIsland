using System;
using static Island.App.Persistence.CountdownDates;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Island.App.Persistence;

namespace Island.App.UI;



internal sealed class HomeCountdown : ContentControl
{
    private HomeCountdownEntry[] _entries = [];
    private int _selected;
    private DateTime _day = DateTime.Today;
    public bool IsEditing { get; private set; }
    public event Action<bool>? EditingChanged;

    public HomeCountdown()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        try { _entries = LocalDataStore.ReadProtected<HomeCountdownEntry[]>("home-countdowns.bin") ?? []; }
        catch (Exception) { }
        Render();
    }

    public void Tick(DateTime day)
    {
        if (_day == day.Date) return;
        _day = day.Date;
        if (!IsEditing) Render();
    }

    public void Cancel() { if (IsEditing) Finish(); }

    private void Finish()
    {
        IsEditing = false;
        Render();
        EditingChanged?.Invoke(false);
    }

    private void Render()
    {
        var entry = _entries.ElementAtOrDefault(_selected);
        var target = Target(entry ?? new("春节", "01-01", true), _day);
        var title = ExpandedTabs.Label(entry?.Name ?? "春节", 13);
        title.FontWeight = FontWeights.SemiBold;
        title.VerticalAlignment = VerticalAlignment.Center;
        title.ToolTip = title.Text;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        var edit = ExpandedTabs.MakeFlatButton("✎");
        edit.ToolTip = "编辑倒计时";
        AutomationProperties.SetName(edit, "编辑倒计时");
        edit.Width = 22;
        edit.Padding = new Thickness(0);
        edit.Margin = new Thickness(4, 0, 0, 0);
        edit.Click += (_, _) => Edit(entry);
        DockPanel.SetDock(edit, Dock.Right);
        var head = new DockPanel { Children = { edit, title } };
        DockPanel.SetDock(head, Dock.Top);
        int? delta = target is { } date ? (date - _day).Days : null;
        var days = ExpandedTabs.Label(delta switch
            { 0 => "就是今天", int count => $"{Math.Abs(count)}", _ => "—" }, delta == 0 ? 22 : 35, IslandTheme.Accent);
        days.FontWeight = FontWeights.Bold;
        var amount = new StackPanel { Orientation = Orientation.Horizontal, Children = { days } };
        if (delta is int remaining && remaining != 0)
        {
            var unit = ExpandedTabs.Label(remaining < 0 ? " 天前" : " 天后", 11, IslandTheme.Muted);
            unit.VerticalAlignment = VerticalAlignment.Bottom;
            unit.Margin = new Thickness(2, 0, 0, 6);
            amount.Children.Add(unit);
        }
        var when = ExpandedTabs.Label(target?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "无有效日期", 12, IslandTheme.Muted);
        string meta = entry?.Lunar == true || entry is null
            ? target is { } lunarTarget ? "农历 " + CalendarStore.LunarDateText(lunarTarget) : ""
            : entry.Date.Count(ch => ch == '-') == 1 ? "每年重复" : "";
        var metadata = ExpandedTabs.Label(meta, 11, IslandTheme.Muted);
        metadata.Visibility = meta.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        var body = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Children = { amount, when, metadata } };
        var layout = new DockPanel { Children = { head } };
        if (_entries.Length > 1)
        {
            var next = ExpandedTabs.MakeFlatButton("");
            next.Margin = new Thickness(0);
            next.Padding = new Thickness(0);
            next.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            next.Content = body;
            next.ToolTip = "切换倒计时";
            AutomationProperties.SetName(next, "切换倒计时");
            next.Click += (_, _) => { _selected = (_selected + 1) % _entries.Length; Render(); };
            var position = ExpandedTabs.Label($"{_selected + 1}/{_entries.Length}", 10, IslandTheme.Muted);
            position.HorizontalAlignment = HorizontalAlignment.Right;
            DockPanel.SetDock(position, Dock.Bottom);
            layout.Children.Add(position);
            layout.Children.Add(next);
        }
        else layout.Children.Add(body);
        Content = layout;
    }

    private void Edit(HomeCountdownEntry? entry)
    {
        bool wasEditing = IsEditing;
        IsEditing = true;
        bool lunar = entry?.Lunar == true;
        var name = Field("事项名称", "生日或纪念日", entry?.Name, 24);
        var date = Field("目标日期", "", entry?.Date, 24);
        var hint = ExpandedTabs.Label("", 10.5, IslandTheme.Muted);
        hint.Margin = new Thickness(0, 4, 0, 4);
        var solar = Action("公历", "使用公历", 27);
        var lunarButton = Action("农历", "使用农历", 27);
        var save = Action("✓", "保存倒计时");
        save.SetResourceReference(Control.ForegroundProperty, IslandTheme.Accent);
        var add = Action("＋", "保存并新增");
        if (_entries.Length + (entry is null ? 1 : 0) >= 20) add.Visibility = Visibility.Collapsed;
        var remove = Action("×", "删除倒计时");
        remove.Visibility = entry is null ? Visibility.Collapsed : Visibility.Visible;
        var calendars = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(1),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { solar, lunarButton } } };
        calendars.SetResourceReference(Border.BackgroundProperty, IslandTheme.MessagePanel);
        var commands = new StackPanel { Orientation = Orientation.Horizontal, Children = { remove, add, save } };
        DockPanel.SetDock(commands, Dock.Right);
        var actions = new DockPanel { Children = { commands, calendars } };
        void Hint()
        {
            string normalized = Normalize(date.Text, lunar);
            var target = Target(new("", normalized, lunar), _day);
            hint.SetResourceReference(TextBlock.ForegroundProperty, IslandTheme.Muted);
            hint.Text = target is { } day
                ? $"{(normalized.Count(ch => ch == '-') == 1 ? "每年 · " : "")}{day:yyyy-MM-dd}"
                : lunar ? "月-日 · 可写闰月" : "月-日表示每年";
            hint.ToolTip = target is { } preview && lunar ? CalendarStore.LunarDateText(preview) + " · " + hint.Text : hint.Text;
        }
        void Error(string message)
        {
            hint.Text = message;
            hint.ToolTip = message;
            hint.SetResourceReference(TextBlock.ForegroundProperty, IslandTheme.Alert);
        }
        void Save(bool another)
        {
            var value = new HomeCountdownEntry(name.Text.Trim(), Normalize(date.Text, lunar), lunar);
            if (value.Name.Length == 0) { Error("请输入事项名称"); name.Focus(); return; }
            if (Target(value, _day) is null) { Error("请输入有效日期"); date.Focus(); return; }
            var updated = _entries.ToList();
            if (entry is null) { if (updated.Count >= 20) { Error("最多 20 个倒计时"); return; } updated.Add(value); }
            else updated[_selected] = value;
            if (!Write(updated.ToArray())) { Error("无法保存，请重试"); return; }
            if (entry is null) _selected = updated.Count - 1;
            if (another) Edit(null);
            else Finish();
        }
        remove.Click += (_, _) =>
        {
            if (!Write(_entries.Where((_, index) => index != _selected).ToArray())) { Error("无法删除，请重试"); return; }
            _selected = Math.Clamp(_selected, 0, Math.Max(0, _entries.Length - 1));
            Finish();
        };
        void UpdateCalendar()
        {
            date.Tag = lunar ? "八月十五 / 08-15" : "2027-01-01";
            solar.SetResourceReference(Control.BackgroundProperty, lunar ? IslandTheme.MessagePanel : IslandTheme.MessageCard);
            lunarButton.SetResourceReference(Control.BackgroundProperty, lunar ? IslandTheme.MessageCard : IslandTheme.MessagePanel);
        }
        void SwitchCalendar(bool toLunar)
        {
            if (lunar == toLunar) return;
            var previous = new HomeCountdownEntry("", Normalize(date.Text, lunar), lunar);
            lunar = toLunar;
            if (Target(previous, _day) is { } target)
            {
                bool yearly = previous.Date.Count(ch => ch == '-') == 1;
                var calendar = new ChineseLunisolarCalendar();
                if (!toLunar) date.Text = target.ToString(yearly ? "MM-dd" : "yyyy-MM-dd", CultureInfo.InvariantCulture);
                else if (target >= calendar.MinSupportedDateTime && target <= calendar.MaxSupportedDateTime)
                {
                    int year = calendar.GetYear(target);
                    int month = calendar.GetMonth(target);
                    int inserted = calendar.GetLeapMonth(year);
                    string monthName = inserted == month ? $"闰{month - 1:00}" : $"{(inserted > 0 && month > inserted ? month - 1 : month):00}";
                    string suffix = $"{monthName}-{calendar.GetDayOfMonth(target):00}";
                    date.Text = yearly ? suffix : $"{year:0000}-{suffix}";
                }
            }
            UpdateCalendar();
            Hint();
        }
        solar.Click += (_, _) => SwitchCalendar(false);
        lunarButton.Click += (_, _) => SwitchCalendar(true);
        date.TextChanged += (_, _) => Hint();
        save.Click += (_, _) => Save(false);
        add.Click += (_, _) => Save(true);
        var form = new StackPanel { Children = { name, date, hint, actions } };
        form.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; Finish(); }
            if (e.Key == Key.Enter && e.OriginalSource is TextBox) { e.Handled = true; Save(false); }
        };
        UpdateCalendar();
        Hint();
        Content = form;
        if (!wasEditing) EditingChanged?.Invoke(true);
        name.Focus();
    }

    private static TextBox Field(string label, string hint, string? value, int limit)
    {
        var input = new TextBox { Text = value ?? "", Tag = hint, MaxLength = limit };
        AutomationProperties.SetName(input, label);
        input.SetResourceReference(StyleProperty, "CountdownInput");
        return input;
    }

    private static Button Action(string glyph, string label, double width = 20)
    {
        var button = ExpandedTabs.MakeButton(glyph);
        button.Width = width;
        button.Height = 23;
        button.FontSize = 11;
        button.Margin = new Thickness(0);
        button.Padding = new Thickness(0);
        button.Focusable = true;
        button.ToolTip = label;
        AutomationProperties.SetName(button, label);
        return button;
    }

    private bool Write(HomeCountdownEntry[] entries)
    {
        try { LocalDataStore.WriteProtected("home-countdowns.bin", entries); _entries = entries; return true; }
        catch (Exception) { return false; }
    }

}
