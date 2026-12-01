using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Island.App.Persistence;

namespace Island.App.UI;

internal sealed record HomeCountdownEntry(string Name, string Date, bool Lunar);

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
        var title = ExpandedTabs.Label("✧  距离" + (entry?.Name ?? "春节"), 13, IslandTheme.Muted);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        var edit = ExpandedTabs.MakeFlatButton("✎");
        edit.ToolTip = "编辑倒计时";
        edit.Click += (_, _) => Edit(entry);
        DockPanel.SetDock(edit, Dock.Right);
        var head = new DockPanel { Children = { edit, title } };
        DockPanel.SetDock(head, Dock.Top);
        var days = ExpandedTabs.Label(target is { } date ? $"{(date - _day).Days} 天" : "—", 34);
        days.Foreground = SettingsRows.Brush("#F778A9");
        days.FontWeight = FontWeights.Bold;
        var body = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Children =
        {
            days, ExpandedTabs.Label(target?.ToString("yyyy年M月d日") ?? "无有效日期", 13, IslandTheme.Muted)
        } };
        if (_entries.Length > 1)
        {
            var next = ExpandedTabs.MakeFlatButton("›");
            next.ToolTip = "切换倒计时";
            next.Click += (_, _) => { _selected = (_selected + 1) % _entries.Length; Render(); };
            DockPanel.SetDock(next, Dock.Right);
            head.Children.Insert(0, next);
        }
        Content = new DockPanel { Children = { head, body } };
    }

    private void Edit(HomeCountdownEntry? entry)
    {
        bool wasEditing = IsEditing;
        IsEditing = true;
        var name = new TextBox { Text = entry?.Name ?? "", MaxLength = 24, ToolTip = "生日、纪念日等" };
        var date = new TextBox { Text = entry?.Date ?? "", MaxLength = 12, Margin = new Thickness(0, 4, 0, 3) };
        var hint = ExpandedTabs.Label("写 12-25 即每年", 11, IslandTheme.Muted);
        var lunar = new CheckBox { Content = "农历", IsChecked = entry?.Lunar == true, VerticalAlignment = VerticalAlignment.Center };
        lunar.SetResourceReference(Control.ForegroundProperty, IslandTheme.Ink);
        var save = ExpandedTabs.MakeFlatButton("✓");
        save.ToolTip = "保存倒计时";
        var add = ExpandedTabs.MakeFlatButton("＋");
        add.ToolTip = "保存并新增";
        var remove = ExpandedTabs.MakeFlatButton("×");
        remove.ToolTip = "删除倒计时";
        remove.Visibility = entry is null ? Visibility.Collapsed : Visibility.Visible;
        var actions = new WrapPanel { Children = { lunar, remove, add, save } };
        foreach (var box in new[] { name, date })
        {
            box.SetResourceReference(Control.BackgroundProperty, IslandTheme.Tile);
            box.SetResourceReference(Control.ForegroundProperty, IslandTheme.Ink);
            box.Padding = new Thickness(3);
        }
        void Save(bool another)
        {
            var value = new HomeCountdownEntry(name.Text.Trim(), date.Text.Trim(), lunar.IsChecked == true);
            if (value.Name.Length == 0 || Target(value, _day) is null) { hint.Text = "请输入名称和有效日期"; return; }
            var updated = _entries.ToList();
            if (entry is null) { if (updated.Count >= 20) { hint.Text = "最多 20 个倒计时"; return; } updated.Add(value); }
            else updated[_selected] = value;
            if (!Write(updated.ToArray())) { hint.Text = "无法保存，请重试"; return; }
            if (entry is null) _selected = updated.Count - 1;
            if (another) Edit(null);
            else Finish();
        }
        remove.Click += (_, _) =>
        {
            if (!Write(_entries.Where((_, index) => index != _selected).ToArray())) { hint.Text = "无法删除，请重试"; return; }
            _selected = 0;
            Finish();
        };
        lunar.Click += (_, _) =>
        {
            bool toLunar = lunar.IsChecked == true;
            var previous = new HomeCountdownEntry("", date.Text.Trim(), !toLunar);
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
            hint.Text = toLunar ? "农历：月-日，支持闰月" : "写 12-25 即每年";
        };
        save.Click += (_, _) => Save(false);
        add.Click += (_, _) => Save(true);
        var form = new StackPanel { Children = { name, date, hint, actions } };
        form.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; Finish(); }
            if (e.Key == Key.Enter && e.OriginalSource is TextBox) { e.Handled = true; Save(false); }
        };
        Content = form;
        if (!wasEditing) EditingChanged?.Invoke(true);
        name.Focus();
    }

    private bool Write(HomeCountdownEntry[] entries)
    {
        try { LocalDataStore.WriteProtected("home-countdowns.bin", entries); _entries = entries; return true; }
        catch (Exception) { return false; }
    }

    internal static DateTime? Target(HomeCountdownEntry entry, DateTime today)
    {
        var fields = entry.Date.Split('-');
        if (fields.Length is not (2 or 3)) return null;
        bool yearly = fields.Length == 2;
        int year = today.Year;
        if (!yearly && (!int.TryParse(fields[0], out year) || year is < 1 or > 9999)) return null;
        string monthText = fields[^2];
        bool leap = entry.Lunar && monthText.StartsWith('闰');
        if (!int.TryParse(leap ? monthText[1..] : monthText, out int month) || month is < 1 or > 12 ||
            !int.TryParse(fields[^1], out int day) || day is < 1 or > 31) return null;
        var lunar = new ChineseLunisolarCalendar();
        for (int candidate = yearly && entry.Lunar ? Math.Max(year - 1, 1) : year;
             candidate <= Math.Min(year + (yearly ? (entry.Lunar && leap ? 20 : 8) : 0), 9999); candidate++)
        {
            DateTime date;
            if (!entry.Lunar)
            {
                if (day > DateTime.DaysInMonth(candidate, month)) continue;
                date = new DateTime(candidate, month, day);
            }
            else
            {
                if (candidate < 1901 || candidate > 2100) continue;
                int inserted = lunar.GetLeapMonth(candidate);
                if (leap && inserted != month + 1) continue;
                int actual = leap || inserted > 0 && month >= inserted ? month + 1 : month;
                if (day > lunar.GetDaysInMonth(candidate, actual)) continue;
                date = lunar.ToDateTime(candidate, actual, day, 0, 0, 0, 0);
            }
            if (!yearly || date >= today.Date) return date;
        }
        return null;
    }
}
