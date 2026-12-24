using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Island.App.Persistence;
using Island.App.Providers;

namespace Island.App.UI;

internal partial class JiraMonthlyReport : UserControl
{
    private readonly DatePicker _from = JiraTasksView.DateInput();
    private readonly DatePicker _to = JiraTasksView.DateInput();
    internal JiraMultiFilter Person { get; }
    private readonly JiraMultiFilter _projects, _types, _statuses;
    private readonly CancellationTokenSource _lifetime = new();
    private MonthlyHoursSelection _included = new();
    private MonthlyTotalRule[] _rules = [MonthlyTotalRule.Default];
    private JiraMonthlyHoursRow[]? _rows;
    private bool _descending = true;
    private MonthlyWorkStandard _standard = new(0, 8);
    private Dictionary<string, decimal> _dailyHours = new();
    private string? _standardsFile;
    private string? _statusFile;
    private bool _applyingDefaults;
    private string? SelectedPerson => Person.Values is [var user] ? user : null;
    private string? _initial;
    private JiraSettlementPeriod? _defaultPeriod;
    private decimal _ratio;

    public JiraMonthlyReport()
    {
        InitializeComponent();
        Person = new("统计人员", "搜索姓名或账号", single: true, summary: true);
        _projects = new("项目", "全部项目", summary: true);
        _types = new("类型", "按统计规则");
        _statuses = new("状态", "全部状态", summary: true);
        AddGroup(Person, "人员");
        AddGroup(_projects, "项目");
        AddGroup(_types, "类型");
        AddGroup(_statuses, "状态");
        var range = JiraTasksView.DateRange("日期范围", _from, _to);
        var fields = new FrameworkElement[] { Person, range, _projects, _statuses };
        foreach (var field in fields) Filters.Children.Add(field);
        Filters.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Filters.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        bool? compact = null;
        void ArrangeFilters(double width)
        {
            bool narrow = width < 900;
            if (compact == narrow) return;
            compact = narrow;
            Filters.ColumnDefinitions.Clear();
            double[] parts = narrow ? [1,1] : [1.2,1.75,1.1,1.1];
            foreach (var part in parts)
                Filters.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(part, GridUnitType.Star) });
            Filters.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(94) });
            Grid.SetRow(Clear, narrow ? 1 : 0);
            Grid.SetColumn(Clear, parts.Length);
            for (int i = 0; i < fields.Length; i++)
            {
                Grid.SetRow(fields[i], narrow && i >= 2 ? 1 : 0);
                Grid.SetColumn(fields[i], narrow ? i%2 : i);
                Grid.SetColumnSpan(fields[i], narrow && i == 1 ? 2 : 1);
            }
        }
        ArrangeFilters(1000);
        Filters.SizeChanged += (_, e) => ArrangeFilters(e.NewSize.Width);
        SizeChanged += (_, e) => Overview.MaxHeight = Math.Max(135, e.NewSize.Height - 325);
        Track.SizeChanged += (_, _) => UpdateBar();
        Table.MouseDoubleClick += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(Table, e.OriginalSource as DependencyObject) is DataGridRow { Item: JiraMonthlyHoursRow row })
                Process.Start(new ProcessStartInfo(JiraClient.Site + "/browse/" + Uri.EscapeDataString(row.Key)) { UseShellExecute = true });
        };
    }

    private void AddGroup(JiraMultiFilter filter, string label)
    {
        var chip = new Border { CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1),
            Margin = new Thickness(0,2,7,2) };
        chip.SetResourceReference(Border.BackgroundProperty, IslandTheme.Tile);
        chip.SetResourceReference(Border.BorderBrushProperty, IslandTheme.Edge);
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        chip.Child = line;
        Chips.Children.Add(chip);
        Button Part(string text)
        {
            var button = new Button { Content = text, FontSize = 12, FontWeight = FontWeights.Normal,
                Padding = new Thickness(5,1,5,1), MinHeight = 24 };
            button.SetResourceReference(StyleProperty, "SmallAction");
            line.Children.Add(button);
            return button;
        }
        var title = Part("");
        var remove = Part("×");
        remove.ToolTip = "清除" + label;
        AutomationProperties.SetName(remove, "清除" + label);
        Popup? popup = null;
        if (filter == _types)
        {
            TypeEditor.Content = filter;
            title.Click += (_,_) => TypeEditor.Visibility = TypeEditor.IsVisible ? Visibility.Collapsed : Visibility.Visible;
        }
        else
        {
            var body = new Border { Width = 300, Padding = new Thickness(12), CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1), Child = filter.Selections };
            body.SetResourceReference(Border.BackgroundProperty, IslandTheme.MessagePanel);
            body.SetResourceReference(Border.BorderBrushProperty, IslandTheme.Edge);
            filter.Selections.MaxHeight = 180;
            popup = new Popup { Child = body, PlacementTarget = title, Placement = PlacementMode.Bottom,
                AllowsTransparency = true, StaysOpen = false, VerticalOffset = 4 };
            line.Children.Add(popup);
            title.Click += (_,_) => popup.IsOpen = true;
        }
        remove.Click += (_,_) => filter.Clear();
        void Update()
        {
            int count = filter.Selected.Count;
            var values = string.Join("、", filter.Selected.Select(x => filter == Person ? x.Id : x.Label));
            string summary = count == 0 ? "按统计规则  ▾" :
                (filter == _statuses || values.Length > 20) ? $"{count} 项" : values;
            title.Content = $"{label}：{summary}";
            title.ToolTip = (count == 0 ? "" : values + "\n") + (filter == _types ? "点击选择类型" : "点击查看或逐项移除");
            remove.Visibility = count == 0 ? Visibility.Collapsed : Visibility.Visible;
            chip.Visibility = count > 0 || filter == _types ? Visibility.Visible : Visibility.Collapsed;
            if (popup != null && chip.Visibility == Visibility.Collapsed) popup.IsOpen = false;
        }
        filter.SelectionChanged += Update;
        Update();
    }

    internal void Initialize(Window dialog, JiraLoadingPanel loading, string? login, string? initial)
    {
        if (dialog.Resources[IslandTheme.BackgroundColor] is SolidColorBrush background &&
            background.Color == Color.FromRgb(241, 245, 250))
        {
            Resources[IslandTheme.BackgroundColor] = new SolidColorBrush(Color.FromRgb(247, 247, 245));
            Resources[IslandTheme.MessagePanel] = Brushes.White;
            Resources[IslandTheme.MessageCard] = new SolidColorBrush(Color.FromRgb(248, 249, 252));
            Resources[IslandTheme.Edge] = new SolidColorBrush(Color.FromRgb(226, 229, 236));
            Resources[IslandTheme.Tile] = new SolidColorBrush(Color.FromRgb(239, 241, 253));
            Resources[IslandTheme.Accent] = new SolidColorBrush(Color.FromRgb(74, 86, 196));
        }
        Table.SetResourceReference(DataGrid.RowBackgroundProperty, IslandTheme.MessagePanel);
        Table.SetResourceReference(DataGrid.AlternatingRowBackgroundProperty, IslandTheme.MessagePanel);
        Table.SetResourceReference(DataGrid.BackgroundProperty, IslandTheme.MessagePanel);
        _initial = initial;
        var file = string.IsNullOrEmpty(login) ? null : "monthly-" + JiraTasksView.QueryFile(login);
        _standardsFile = file is null ? null : "daily-" + file;
        _statusFile = file is null ? null : "statuses-" + file;
        string[]? statuses = null;
        string? warning = null;
        try
        {
            if (_statusFile != null) statuses = LocalDataStore.ReadProtected<string[]>(_statusFile);
            if (file != null)
            {
                var settings = LocalDataStore.ReadProtected<MonthlyTotalSettings>("totals-" + file);
                if ((settings?.Rules ?? LocalDataStore.ReadProtected<MonthlyTotalRule[]>(file)) is { Length: > 0 } saved)
                    _rules = saved;
                if ((settings?.Included ?? LocalDataStore.ReadProtected<MonthlyHoursSelection>("included-" + file)) is { Any: true } selection)
                    _included = selection;
            }
            if (_standardsFile != null)
                _dailyHours = LocalDataStore.ReadProtected<Dictionary<string,decimal>>(_standardsFile) ?? new();
        }
        catch (Exception) { warning = "无法读取月度设置，已使用默认值。"; }

        ApplyDefaults(statuses);
        Person.SelectionChanged += ResetStandard;
        _projects.SelectionChanged += ClearResults;
        _types.SelectionChanged += ClearResults;
        _statuses.SelectionChanged += () =>
        {
            if (_applyingDefaults) return;
            ClearResults();
            SaveStatuses(_statuses.Values);
        };
        _from.SelectedDateChanged += (_, _) => ResetStandard();
        _to.SelectedDateChanged += (_, _) => ResetStandard();
        Clear.Click += (_, _) => ClearFilters();
        ResetFilters.Click += (_, _) =>
        {
            ApplyDefaults();
            SaveStatuses(null);
        };
        Calculate.Click += async (_, _) => await CalculateHours(loading);
        Configure.Click += (_, _) =>
        {
            if (file is null) { Message("请先登录 Jira 再设置合计。"); return; }
            if (JiraTasksView.EditMonthlyTotals(dialog, "totals-" + file, new(_included, _rules)) is { } updated)
            {
                (_included, _rules) = updated;
                if (_rows != null) _rows = JiraMonthlyHoursRow.Recalculate(_rows, _included);
                Render();
            }
        };
        Edit.Click += (_, _) => EditStandard(dialog);
        Export.Click += (_, _) => ExportReport(dialog);
        Sort.Click += (_, _) =>
        {
            _descending = !_descending;
            Sort.Content = _descending ? "合计工时 ↓" : "合计工时 ↑";
            RenderTable();
        };
        dialog.Loaded += async (_, _) => await Task.WhenAll(LoadPerson(), Options(_projects,"project"), Options(_types,"issuetype"), Options(_statuses,"status"));
        var clock = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        clock.Tick += (_, _) =>
        {
            if (dialog.IsActive && !_from.IsKeyboardFocusWithin && !_to.IsKeyboardFocusWithin &&
                !_from.IsDropDownOpen && !_to.IsDropDownOpen) RefreshPeriod(DateTime.Today);
        };
        dialog.Activated += (_, _) => RefreshPeriod(DateTime.Today);
        clock.Start();
        dialog.Closed += (_, _) => { clock.Stop(); _lifetime.Cancel(); _lifetime.Dispose(); };
        if (warning != null) Message(warning);
    }

    private async Task LoadPerson()
    {
        if (_initial is not string account || account.Length == 0) return;
        try
        {
            var matches = await new JiraClient().TaskUsers("customfield_10108", account);
            if (!_lifetime.IsCancellationRequested && matches.FirstOrDefault(x =>
                x.Id.Equals(account, StringComparison.OrdinalIgnoreCase)) is { } user)
                Person.ShowUserLabel(user);
        }
        catch (Exception) { /* The account remains usable without a display name. */ }
    }

    private async Task Options(JiraMultiFilter control, string resource)
    {
        var token = _lifetime.Token;
        try
        {
            var options = await new JiraClient().TaskFilterOptions(resource, token);
            if (!token.IsCancellationRequested) control.Options(options);
        }
        catch (Exception ex) { if (!token.IsCancellationRequested) control.Notice($"选项加载失败。{ex.Message}"); }
    }

    private void ClearFilters()
    {
        TypeEditor.Visibility = Visibility.Collapsed;
        _projects.Clear();
        _types.Clear();
        _statuses.Clear();
    }

    private void SaveStatuses(string[]? values)
    {
        if (_statusFile == null) return;
        try { LocalDataStore.WriteProtected(_statusFile, values); }
        catch (Exception ex) { Message($"状态筛选保存失败。{ex.Message}"); }
    }

    private void ApplyDefaults(string[]? statuses = null)
    {
        _applyingDefaults = true;
        ClearFilters();
        Person.Clear();
        if (!string.IsNullOrWhiteSpace(_initial)) Person.Add(new JiraOption(_initial, _initial));
        SetPeriod(JiraSettlementPeriod.At(DateTime.Today));
        foreach (string status in statuses ?? MonthlyWorkStandard.DefaultStatuses)
            _statuses.Add(new JiraOption(status, status));
        _applyingDefaults = false;
        ResetStandard();
    }

    private void SetPeriod(JiraSettlementPeriod period)
    {
        _defaultPeriod = period;
        _from.SelectedDate = period.Start.ToDateTime(TimeOnly.MinValue);
        _to.SelectedDate = period.End.ToDateTime(TimeOnly.MinValue);
    }

    private void RefreshPeriod(DateTime today)
    {
        if (!IsEnabled || _defaultPeriod is not { } previous ||
            _from.SelectedDate != previous.Start.ToDateTime(TimeOnly.MinValue) ||
            _to.SelectedDate != previous.End.ToDateTime(TimeOnly.MinValue)) return;
        var current = JiraSettlementPeriod.At(today);
        if (current != previous) SetPeriod(current);
    }

    private int DefaultDays => _from.SelectedDate is DateTime first && _to.SelectedDate is DateTime last
        ? MonthlyWorkStandard.Weekdays(first, last) : 0;

    private void ResetStandard()
    {
        var user = SelectedPerson;
        var daily = user is null ? 8 : _dailyHours.GetValueOrDefault(user.ToUpperInvariant(), 8m);
        _standard = new(DefaultDays, daily);
        Greeting.Text = user is null ? "月度工时" : $"你好，{Person.SelectedLabel}";
        ClearResults();
    }

    private void Message(string message)
    {
        Result.Text = message;
        Result.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ClearResults()
    {
        _rows = null;
        Message("");
        Subtitle.Text = "按计划完成日期统计，设计、开发、测试各阶段完成后计入对应工时";
        Render();
    }

    private async Task CalculateHours(JiraLoadingPanel loading)
    {
        RefreshPeriod(DateTime.Today);
        if (Person.HasPendingInput || SelectedPerson is not string username) { Message("请从下拉列表选择一位统计人员。"); return; }
        if (_from.SelectedDate is not DateTime start || _to.SelectedDate is not DateTime end ||
            start > end || end.Date == DateTime.MaxValue.Date)
        { Message("请选择有效的统计区间。"); return; }
        var token = _lifetime.Token;
        TypeEditor.Visibility = Visibility.Collapsed;
        using var operation = loading.Begin("正在计算本月工时", $"{start:yyyy/MM/dd} 至 {end:yyyy/MM/dd}");
        ClearResults();
        try
        {
            var rows = await new JiraClient().MonthlyTaskHours(username, start, end,
                _projects.Values, _types.Values, _statuses.Values, token);
            token.ThrowIfCancellationRequested();
            _rows = JiraMonthlyHoursRow.Recalculate(rows, _included);
            Subtitle.Text = $"{start:yyyy/MM/dd} 至 {end:yyyy/MM/dd}   ·   更新于 {DateTime.Now:HH:mm:ss}";
            Render();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (OperationCanceledException) { Message("计算工时超时，请重试。"); }
        catch (Exception ex) { Message($"工时计算失败。{ex.Message}"); }
    }

    private void Render()
    {
        Hours.Text = _rows is null ? "—" : _rows.Sum(r => r.Total).ToString("0.##");
        Count.Text = _rows?.Length.ToString() ?? "—";
        HoursNote.Text = _rows is null ? _included.Description : string.Join(" · ", new[]
        {
            _included.Design ? $"设计 {_rows.Sum(r=>r.Design):0.##}" : null,
            _included.Development ? $"开发 {_rows.Sum(r=>r.Development):0.##}" : null,
            _included.Test ? $"测试 {_rows.Sum(r=>r.Test):0.##}" : null
        }.Where(value => value != null));
        HoursNote.ToolTip = HoursNote.Text;
        CountNote.Text = _rows is null ? "按单号去重" : $"已解决或关闭 {_rows.Count(r => r.Status is "已解决" or "关闭" or "Resolved" or "Closed")} 项";
        Export.IsEnabled = Sort.IsEnabled = _rows is { Length: > 0 };
        RenderStandard();
        RenderTable();
        RenderTotals();
    }

    private void RenderStandard()
    {
        Days.Text = _standard.Days.ToString("0.##");
        Daily.Text = $"每天 {_standard.DailyHours:0.##} h" + (_standard.Days == DefaultDays ? "" : "  ·  已调天数");
        var hours = _rows?.Sum(r => r.Total);
        decimal? ratio = hours.HasValue ? _standard.Completion(hours.Value) : null;
        Rate.Text = ratio.HasValue ? $"{ratio:0.0%}" : "—";
        _ratio = ratio ?? 0;
        void Highlight(string text, string color)
        {
            var value = new Run(text) { FontWeight = FontWeights.Bold, FontSize = 13 };
            value.SetResourceReference(TextElement.ForegroundProperty, color);
            Goal.Inlines.Add(value);
        }
        Goal.Inlines.Clear();
        Goal.Inlines.Add("目标 ");
        Highlight($"{_standard.Target:0.##} h", IslandTheme.Accent);
        if (_standard.Target == 0) Goal.Inlines.Add(" · 不计算达成率");
        else if (hours is decimal total)
        {
            decimal diff = total - _standard.Target;
            Goal.Inlines.Add(diff == 0 ? "  ·  " : diff > 0 ? "  ·  超出 " : "  ·  还差 ");
            Highlight(diff == 0 ? "已达标" : $"{Math.Abs(diff):0.##} h",
                diff < 0 ? "JiraInProgressText" : "JiraPositiveText");
        }
        Goal.ToolTip = Goal.Text;
        UpdateBar();
    }

    private void UpdateBar() => Fill.Width = Track.ActualWidth * (double)Math.Clamp(_ratio, 0m, 1m);

    private IEnumerable<JiraMonthlyHoursRow> Ordered() => _descending
        ? (_rows ?? []).OrderByDescending(r => r.Total).ThenBy(r => r.Key)
        : (_rows ?? []).OrderBy(r => r.Total).ThenBy(r => r.Key);

    private void RenderTable()
    {
        int count = _rows?.Length ?? 0;
        Table.ItemsSource = Ordered().ToArray();
        if (Table.Items.Count > 0) Table.ScrollIntoView(Table.Items[0]);
        Empty.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Empty.Text = _rows is null ? "选择统计人员和日期后，点击「开始计算」" : "没有符合条件的单据";
        Summary.Text = count == 0 ? "" : $"共 {count} 项  ·  {_rows!.Sum(r=>r.Total):0.##} h";
    }

    private void RenderTotals()
    {
        Totals.Children.Clear();
        if (_rows is null) return;
        int index = 0;
        foreach (var rule in _rules)
        {
            index++;
            var line = new WrapPanel();
            if (_rules.Length > 1 || rule.Name.Length > 0 || rule.Types.Length > 0 || rule.Statuses.Length > 0)
                line.Children.Add(new TextBlock { Text = rule.Name.Length > 0 ? rule.Name : $"分组 {index}",
                    Margin = new Thickness(0, 5, 12, 5), ToolTip = $"类型：{rule.Types} · 状态：{rule.Statuses}" });
            foreach (var value in rule.Calculate(_rows)) line.Children.Add(JiraTasksView.TotalBadge(value));
            Totals.Children.Add(line);
        }
    }

    private void EditStandard(Window owner)
    {
        if (Person.HasPendingInput || SelectedPerson is not string user) { Message("请先从下拉列表选择统计人员。"); return; }
        if (_from.SelectedDate is not DateTime start || _to.SelectedDate is not DateTime end || start > end)
        { Message("请先选择有效的日期范围。"); return; }
        var dialog = new Window { Title = "编辑工时标准", Owner = owner, Width = 430,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize,
            SizeToContent = SizeToContent.Height, ShowInTaskbar = false, FontFamily = owner.FontFamily };
        IslandTheme.AttachWindow(dialog, IslandPreferences.Load());
        dialog.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Island;component/UI/JiraChrome.xaml", UriKind.Relative) });
        var body = new StackPanel { Margin = new Thickness(22) };
        dialog.Content = body;
        body.Children.Add(new TextBlock { Text = $"{user}  ·  {start:yyyy/MM/dd} 至 {end:yyyy/MM/dd}", FontWeight = FontWeights.SemiBold });
        TextBox Input(string label, decimal value)
        {
            var box = new TextBox { Width = 106, Text = value.ToString("0.##"), TextAlignment = TextAlignment.Center };
            box.SetResourceReference(StyleProperty, "JiraFormInput");
            AutomationProperties.SetName(box, label);
            DockPanel.SetDock(box, Dock.Right);
            body.Children.Add(new DockPanel { Margin = new Thickness(0, 14, 0, 0), Children =
                { box, new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center } } });
            return box;
        }
        var days = Input("工作日（天）", _standard.Days);
        var daily = Input("每日标准工时（小时）", _standard.DailyHours);
        var hint = new TextBlock { Margin = new Thickness(0,14,0,0), TextWrapping = TextWrapping.Wrap,
            Text = $"本区间周一至周五共 {DefaultDays} 天，可按请假或加班调整。更换日期或人员后重新计算天数，每日标准按人员保存。" };
        hint.SetResourceReference(TextBlock.ForegroundProperty, IslandTheme.Muted);
        body.Children.Add(hint);
        var preview = new TextBlock { Margin = new Thickness(0,12,0,16), TextWrapping = TextWrapping.Wrap };
        body.Children.Add(preview);
        var reset = new Button { Content = "恢复默认" };
        var cancel = new Button { Content = "取消", IsCancel = true, Margin = new Thickness(0,0,8,0) };
        var save = new Button { Content = "保存", IsDefault = true };
        reset.SetResourceReference(StyleProperty, "JiraFormAction");
        cancel.SetResourceReference(StyleProperty, "JiraTaskAction");
        save.SetResourceReference(StyleProperty, "JiraTaskPrimaryAction");
        DockPanel.SetDock(save, Dock.Right);
        DockPanel.SetDock(cancel, Dock.Right);
        reset.HorizontalAlignment = HorizontalAlignment.Left;
        body.Children.Add(new DockPanel { Children = { save, cancel, reset } });
        MonthlyWorkStandard value = _standard;
        static bool Parse(string text, out decimal n) =>
            decimal.TryParse(text.Trim().Replace('。','.').Replace(',','.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out n)
            && decimal.Round(n, 2) == n;
        void Validate()
        {
            save.IsEnabled = false;
            if (!Parse(days.Text, out var d) || d < 0 || d > (end-start).Days+1)
                preview.Text = $"工作日请输入 0 至 {(end-start).Days+1} 之间的天数，最多两位小数。";
            else if (!Parse(daily.Text, out var h) || h <= 0 || h > 24)
                preview.Text = "每日工时应大于 0 且不超过 24，最多两位小数。";
            else
            {
                value = new(d,h);
                preview.Text = $"目标工时   {d:0.##} 天 × {h:0.##} h = {value.Target:0.####} h";
                save.IsEnabled = true;
            }
            preview.SetResourceReference(TextBlock.ForegroundProperty, save.IsEnabled ? IslandTheme.Accent : IslandTheme.Alert);
        }
        days.TextChanged += (_,_) => Validate();
        daily.TextChanged += (_,_) => Validate();
        reset.Click += (_,_) => { days.Text = DefaultDays.ToString(); daily.Text = "8"; };
        save.Click += (_,_) =>
        {
            var updated = new Dictionary<string,decimal>(_dailyHours) { [user.ToUpperInvariant()] = value.DailyHours };
            try
            {
                if (_standardsFile != null) LocalDataStore.WriteProtected(_standardsFile, updated);
            }
            catch (Exception ex) { preview.Text = $"保存失败。{ex.Message}"; return; }
            _dailyHours = updated;
            _standard = value;
            RenderStandard();
            dialog.DialogResult = true;
        };
        Validate();
        dialog.ShowDialog();
    }

    private void ExportReport(Window owner)
    {
        if (_rows is not { Length: > 0 }) return;
        var save = new Microsoft.Win32.SaveFileDialog { Filter = "Excel 工作簿|*.xlsx", FileName = $"Jira-工时-{_from.SelectedDate:yyyyMMdd}-{_to.SelectedDate:yyyyMMdd}.xlsx" };
        if (save.ShowDialog(owner) != true) return;
        try { WriteWorkbook(save.FileName); Message(""); }
        catch (Exception ex) { Message($"导出失败。{ex.Message}"); }
    }

    private void WriteWorkbook(string file) => JiraMonthlyWorkbook.Write(file, SelectedPerson!,
        _from.SelectedDate!.Value, _to.SelectedDate!.Value, _standard, Ordered().ToArray());
}
