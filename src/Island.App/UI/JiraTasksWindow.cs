using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Island.App.Persistence;
using Island.App.Providers;

namespace Island.App.UI;

internal sealed class JiraTasksWindow : Window
{
    private const int PageSize = 50;
    private static JiraTasksWindow? _openWindow;
    private readonly JiraMultiFilter _project = new("项目", "按项目代号或名称筛选并选择");
    private readonly JiraMultiFilter _type = new("问题类型", "按类型名称筛选并选择");
    private readonly JiraMultiFilter _statusFilter = new("状态", "按状态名称筛选并选择");
    private readonly JiraMultiFilter _version = new("解决版本", "从所选项目的版本中筛选并选择");
    private readonly JiraMultiFilter _developer = new("开发人", "输入 Jira 用户名或姓名");
    private readonly JiraMultiFilter _assignee = new("经办人", "输入 Jira 用户名或姓名");
    private readonly DatePicker _developmentFrom = DateInput();
    private readonly DatePicker _developmentTo = DateInput();
    private readonly DatePicker _designFrom = DateInput();
    private readonly DatePicker _designTo = DateInput();
    private readonly TextBlock _totals = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) };
    private CancellationTokenSource? _totalsRequest;
    private readonly Button _search = Button("查询", primary: true);
    private readonly Button _reset = Button("重置筛选");
    private readonly Button _previous = Button("上一页");
    private readonly Button _next = Button("下一页");
    private readonly Button _openIssue = Button("在 Jira 打开");
    private readonly TextBlock _feedback = new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly DataGrid _grid = new()
    {
        AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false,
        CanUserDeleteRows = false, CanUserSortColumns = false, FrozenColumnCount = 1,
        SelectionMode = DataGridSelectionMode.Single, HeadersVisibility = DataGridHeadersVisibility.Column,
        GridLinesVisibility = DataGridGridLinesVisibility.Horizontal, RowHeight = 33,
        EnableRowVirtualization = true, EnableColumnVirtualization = true
    };
    private JiraTaskFilter? _appliedFilter;
    private int _startAt;
    private int _total;
    private bool _busy;
    private bool _needsDefault = true;
    private Task? _loadOptions;
    private int _versionRequest;
    private bool _resetting;
    private string? _username;
    private bool _readHistory = true;
    private bool _closed;
    private readonly Dictionary<string, JiraFieldRule> _rules = JiraFieldPreferences.Load(false);
    private readonly Dictionary<string, FrameworkElement> _extraFilters = [];
    private readonly Dictionary<string, JiraMultiFilter> _mainFilters;

    public static void Open(IslandPreferences preferences)
    {
        if (_openWindow is null)
        {
            var window = new JiraTasksWindow(preferences);
            _openWindow = window;
            window.Closed += (_, _) => _openWindow = null;
            window.Show();
        }
        if (_openWindow is not { } active) return;
        if (active.WindowState == WindowState.Minimized) active.WindowState = WindowState.Normal;
        active.Activate();
    }

    private JiraTasksWindow(IslandPreferences preferences)
    {
        Title = "Jira 任务列表";
        Width = Math.Min(1450, SystemParameters.WorkArea.Width * .94);
        Height = Math.Min(840, SystemParameters.WorkArea.Height * .91);
        MinWidth = 560;
        MinHeight = 380;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI");
        UseLayoutRounding = true;
        IslandTheme.Apply(Resources, preferences);
        foreach (var name in new[] { "IslandChrome", "JiraChrome" })
            Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri($"/Island;component/UI/{name}.xaml", UriKind.Relative) });
        SetResourceReference(BackgroundProperty, IslandTheme.BackgroundColor);
        SetResourceReference(ForegroundProperty, IslandTheme.Ink);

        var layout = new DockPanel { Margin = new Thickness(20) };
        var heading = new TextBlock { Text = Title, FontSize = 24, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 14) };
        DockPanel.SetDock(heading, Dock.Top);
        layout.Children.Add(heading);

        var fields = new UniformGrid { Columns = 3 };
        _mainFilters = new()
        {
            ["project"] = _project, ["issuetype"] = _type, ["status"] = _statusFilter,
            ["fixVersions"] = _version, ["customfield_10108"] = _developer, ["assignee"] = _assignee
        };
        foreach (var (id, field) in _mainFilters)
            if (_rules.GetValueOrDefault(id)?.Filter != false) fields.Children.Add(field);
        foreach (var rule in _rules.Values.Where(rule => rule.Filter && rule.Clause.Length > 0
                 && !JiraFieldSettings.BuiltInFilters.Contains(rule.Id)))
        {
            var editor = ExtraFilter(rule);
            _extraFilters.Add(rule.Id, editor);
            if (editor is JiraMultiFilter multi) fields.Children.Add(multi);
            else
            {
                var label = new TextBlock { Text = rule.Name, Margin = new Thickness(0, 0, 0, 4) };
                label.SetResourceReference(TextBlock.ForegroundProperty, IslandTheme.Muted);
                fields.Children.Add(new StackPanel { Margin = new Thickness(0, 0, 8, 9), Children = { label, editor } });
            }
        }
        var dates = new UniformGrid { Columns = 2 };
        if (_rules.GetValueOrDefault("customfield_10205")?.Filter != false)
            dates.Children.Add(DateRange("计划开发完成时间", _developmentFrom, _developmentTo));
        if (_rules.GetValueOrDefault("customfield_10302")?.Filter != false)
            dates.Children.Add(DateRange("计划设计完成时间", _designFrom, _designTo));
        var filterActions = new StackPanel { Orientation = Orientation.Horizontal, Children = { _search, _reset } };
        var filterArea = new ScrollViewer { Content = new StackPanel { Children = { fields, dates } },
            MaxHeight = 260, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var filters = new Border { CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1), Padding = new Thickness(12, 10, 8, 10),
            Margin = new Thickness(0, 0, 0, 12), Child = new StackPanel { Children = { filterArea, filterActions } } };
        filters.SetResourceReference(Border.BorderBrushProperty, IslandTheme.Edge);
        DockPanel.SetDock(filters, Dock.Top);
        layout.Children.Add(filters);

        var nav = new StackPanel { Orientation = Orientation.Horizontal, Children = { _openIssue, _previous, _next } };
        DockPanel.SetDock(nav, Dock.Right);
        _feedback.SetResourceReference(TextBlock.ForegroundProperty, IslandTheme.Muted);
        var pagination = new DockPanel { Children = { nav, _feedback } };
        var footer = new StackPanel { Margin = new Thickness(0, 10, 0, 0), Children = { pagination, _totals } };
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);
        ConfigureGrid();
        layout.Children.Add(_grid);
        Content = layout;

        Loaded += async (_, _) => await Search();
        Closed += (_, _) => { _closed = true; _totalsRequest?.Cancel(); };
        BindUserOptions(_developer, "customfield_10108");
        BindUserOptions(_assignee, "assignee");
        _version.Notice("先选项目，再选解决版本。");
        _project.SelectionChanged += async () =>
        {
            if (!_resetting) await LoadVersions();
        };
        _search.Click += async (_, _) => await Search();
        _reset.Click += async (_, _) =>
        {
            _resetting = true;
            foreach (var box in new[] { _project, _type, _statusFilter, _version, _developer, _assignee }) box.Clear();
            _developmentFrom.SelectedDate = _developmentTo.SelectedDate = _designFrom.SelectedDate = _designTo.SelectedDate = null;
            foreach (var editor in _extraFilters.Values)
            {
                if (editor is JiraMultiFilter multi) multi.Clear();
                if (editor is TextBox input) input.Clear();
                if (editor is DatePicker date) date.SelectedDate = null;
            }
            _resetting = false;
            await LoadVersions();
            _needsDefault = true;
            await Search();
        };
        _previous.Click += async (_, _) => await Load(_appliedFilter, Math.Max(0, _startAt - PageSize));
        _next.Click += async (_, _) => await Load(_appliedFilter, _startAt + PageSize);
        _openIssue.Click += (_, _) => OpenSelectedIssue();
        _grid.SelectionChanged += (_, _) => UpdateButtons();
        _grid.MouseDoubleClick += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(_grid, e.OriginalSource as DependencyObject) is DataGridRow)
                OpenSelectedIssue();
        };
        UpdateButtons();
    }

    private async Task LoadOptions()
    {
        var client = new JiraClient();
        await Task.WhenAll(Fill(_project, "project"), Fill(_type, "issuetype"), Fill(_statusFilter, "status"));
        await FillExtraOptions(client);

        async Task Fill(JiraMultiFilter control, string endpoint)
        {
            try
            {
                control.Options(await client.TaskFilterOptions(endpoint));
                control.Notice("");
            }
            catch (Exception)
            {
                control.Notice("选项加载失败，点「查询」重试。");
                throw;
            }
        }
    }

    private FrameworkElement ExtraFilter(JiraFieldRule rule)
    {
        if (rule.Type == "date") return DateInput();
        if (rule.Type is "user" or "option" or "priority" or "resolution" or "component" or "version" ||
            rule.Type is "array:option" or "array:user" or "array:component" or "array:version" ||
            rule.Id is "customfield_12914" or "customfield_20900" or "customfield_16100" or "customfield_19100")
        {
            var picker = new JiraMultiFilter(rule.Name, "输入关键词筛选并选择");
            if (rule.Type is "user" or "array:user") BindUserOptions(picker, rule.Id);
            return picker;
        }
        var input = new TextBox();
        input.SetResourceReference(StyleProperty, "JiraFormInput");
        return input;
    }

    private async Task FillExtraOptions(JiraClient client)
    {
        var pickers = _extraFilters.Where(field => field.Value is JiraMultiFilter
            && _rules[field.Key].Type is not ("user" or "array:user")).ToArray();
        if (pickers.Length == 0) return;
        var project = _project.Values.FirstOrDefault() ?? "HB";
        try
        {
            var metadata = await client.Metadata(project, "开发");
            foreach (var (id, value) in pickers)
            {
                var picker = (JiraMultiFilter)value;
                if (id is "priority" or "resolution")
                    picker.Options(await client.TaskFilterOptions(id));
                else if (id == "customfield_19100")
                {
                    var projectId = JiraClient.Text(JiraClient.Items(metadata["fields"]?["project"]?["allowedValues"]).FirstOrDefault()?["id"]);
                    var options = await client.StandardProducts(projectId, JiraClient.Text(metadata["id"]));
                    picker.Options(options.Select(name => new JiraOption(name, name)));
                }
                else
                    picker.Options(JiraClient.Items(metadata["fields"]?[id]?["allowedValues"]).Select(option =>
                    {
                        string label = JiraClient.Text(option["value"] ?? option["name"]);
                        return new JiraOption(label, label);
                    }));
            }
        }
        catch (Exception)
        {
            foreach (var item in pickers) ((JiraMultiFilter)item.Value).Notice("选项加载失败，请重新打开任务列表。");
        }
    }

    private async Task LoadVersions()
    {
        int request = ++_versionRequest;
        var projects = _project.Values;
        if (projects.Length == 0)
        {
            _version.Clear();
            _version.Options([]);
            _version.Notice("先选项目，再选解决版本。");
            return;
        }
        _version.Options([]);
        _version.Notice("正在加载所选项目的版本…");
        try
        {
            var client = new JiraClient();
            var groups = await Task.WhenAll(projects.Select(client.TaskVersions));
            if (request != _versionRequest) return;
            var options = groups.SelectMany(group => group).DistinctBy(option => option.Id, StringComparer.OrdinalIgnoreCase).ToArray();
            var valid = options.Select(option => option.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var kept = _version.Values.Where(valid.Contains).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (kept.Count != _version.Values.Length)
            {
                _version.Clear();
                foreach (var option in options.Where(x => kept.Contains(x.Id))) _version.Add(option);
            }
            _version.Options(options);
            _version.Notice(options.Length == 0 ? "所选项目没有版本。" : "");
        }
        catch (Exception)
        {
            if (request == _versionRequest) _version.Notice("解决版本加载失败，请重新选择项目。");
        }
    }

    private void BindUserOptions(JiraMultiFilter control, string field)
    {
        int request = 0;
        control.QueryChanged += async query =>
        {
            int current = ++request;
            if (query.Length == 0) return;
            await Task.Delay(240);
            if (current != request) return;
            try
            {
                var options = await new JiraClient().TaskUsers(field, query);
                if (current != request) return;
                control.Options(options);
                control.Notice(options.Length == 0 ? "没有匹配的 Jira 用户。" : "");
            }
            catch (Exception)
            {
                if (current == request) control.Notice("人员选项加载失败，请重新输入关键词。");
            }
        };
    }

    private async Task Search()
    {
        if (_busy) return;
        if (_needsDefault)
        {
            try
            {
                string username = (JiraCredentials.Load() ??
                    throw new InvalidOperationException("请先在「设置 → Jira → 基础配置」保存账号和密码。")).Username;
                _username = username;
                var account = new JiraOption(username, username);
                _developer.Options([account]);
                _assignee.Options([account]);
                var saved = _readHistory ? JiraFieldPreferences.ReadFilter(username) : null;
                RestoreFilters(saved, username);
                _readHistory = false;
                _needsDefault = false;
                if (_project.Values.Length > 0) _ = LoadVersions();
            }
            catch (Exception ex)
            {
                _feedback.Text = ex.Message;
                return;
            }
        }
        if (_loadOptions is null || _loadOptions.IsFaulted) _loadOptions = LoadOptions();
        if (_developmentFrom.SelectedDate > _developmentTo.SelectedDate || _designFrom.SelectedDate > _designTo.SelectedDate)
        {
            _feedback.Text = "开始日期不能晚于结束日期。";
            return;
        }
        string[] Selected(string id) => _rules.GetValueOrDefault(id)?.Filter == false ? [] : _mainFilters[id].Values;
        var extra = _extraFilters.Select(entry => _rules[entry.Key] with { DefaultValue = FilterValue(entry.Value) }).ToArray();
        var missing = _rules.Values.FirstOrDefault(rule => rule.Filter && rule.Required && (rule.Id switch
        {
            "customfield_10205" => _developmentFrom.SelectedDate is null && _developmentTo.SelectedDate is null,
            "customfield_10302" => _designFrom.SelectedDate is null && _designTo.SelectedDate is null,
            _ when _mainFilters.ContainsKey(rule.Id) => Selected(rule.Id).Length == 0,
            _ => extra.FirstOrDefault(x => x.Id == rule.Id)?.DefaultValue.Length == 0
        }));
        if (missing is not null)
        {
            _feedback.Text = $"请填写筛选条件「{missing.Name}」。";
            return;
        }
        var filter = new JiraTaskFilter(Selected("project"), Selected("issuetype"), Selected("status"), Selected("fixVersions"),
            Selected("customfield_10108"), Selected("assignee"),
            _developmentFrom.SelectedDate, _developmentTo.SelectedDate, _designFrom.SelectedDate, _designTo.SelectedDate,
            _rules.Values.Where(rule => rule.Visible && !JiraFieldSettings.DefaultColumns.Contains(rule.Id)).Select(rule => rule.Id).ToArray(), extra);
        await Load(filter, 0, remember: true);
        try { await _loadOptions; }
        catch (Exception) { /* Individual filters display their own load errors. */ }
    }

    private void RestoreFilters(JiraTaskFilter? saved, string username)
    {
        _resetting = true;
        Restore("project", saved?.Project);
        Restore("issuetype", saved?.Type);
        Restore("status", saved?.Status);
        Restore("fixVersions", saved?.Version);
        Restore("customfield_10108", saved?.Developer, username);
        Restore("assignee", saved?.Assignee);
        if (_rules.GetValueOrDefault("customfield_10205")?.Filter != false)
        {
            _developmentFrom.SelectedDate = saved is null ? DefaultDate("customfield_10205") : saved.DevelopmentFrom;
            _developmentTo.SelectedDate = saved is null ? DefaultDate("customfield_10205") : saved.DevelopmentTo;
        }
        if (_rules.GetValueOrDefault("customfield_10302")?.Filter != false)
        {
            _designFrom.SelectedDate = saved is null ? DefaultDate("customfield_10302") : saved.DesignFrom;
            _designTo.SelectedDate = saved is null ? DefaultDate("customfield_10302") : saved.DesignTo;
        }
        foreach (var (id, editor) in _extraFilters)
        {
            string value = saved?.ExtraFilters?.FirstOrDefault(rule => rule.Id == id)?.DefaultValue ?? _rules[id].DefaultValue;
            if (editor is JiraMultiFilter picker)
                foreach (var item in Split(value)) picker.Add(new JiraOption(item, item));
            if (editor is TextBox text) text.Text = value;
            if (editor is DatePicker date) date.SelectedDate = ParseDate(value);
        }
        _resetting = false;

        void Restore(string id, string[]? previous, string fallback = "")
        {
            var rule = _rules.GetValueOrDefault(id);
            if (rule?.Filter == false) return;
            foreach (var value in previous ?? Split(rule is null || rule.HasFilterDefault == false ? fallback : rule.DefaultValue))
                _mainFilters[id].Add(new JiraOption(value, value));
        }
        DateTime? DefaultDate(string id) => ParseDate(_rules.GetValueOrDefault(id)?.DefaultValue ?? "");
    }

    private static string[] Split(string value) => value.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    private static DateTime? ParseDate(string value) => DateTime.TryParse(value, CultureInfo.InvariantCulture, out var date) ? date : null;
    private static string FilterValue(FrameworkElement editor) => editor switch
    {
        JiraMultiFilter picker => string.Join("\n", picker.Values),
        TextBox text => text.Text.Trim(),
        DatePicker date => date.SelectedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "",
        _ => ""
    };

    private async Task Load(JiraTaskFilter? filter, int offset, bool remember = false)
    {
        if (_busy || filter is null) return;
        _busy = true;
        _feedback.Text = "正在查询 Jira…";
        UpdateButtons();
        try
        {
            var client = new JiraClient();
            var page = await client.SearchTasks(filter, offset, PageSize);
            if (offset > 0 && page.Tasks.Length == 0)
            {
                offset = page.Total == 0 ? 0 : ((page.Total - 1) / PageSize) * PageSize;
                page = await client.SearchTasks(filter, offset, PageSize);
            }
            _appliedFilter = filter;
            _startAt = offset;
            _total = page.Total;
            _grid.ItemsSource = page.Tasks;
            _feedback.Text = page.Tasks.Length == 0 ? "没有符合条件的任务单。"
                : $"第 {offset + 1}–{offset + page.Tasks.Length} 条 · 共 {_total} 条";
            if (remember && _username is not null)
            {
                try { JiraFieldPreferences.WriteFilter(_username, filter); }
                catch (Exception) { _feedback.Text += " · 无法保存本次筛选条件。"; }
            }
            if (offset == 0 && !_closed) _ = UpdateTotals(client, filter, page.Total);
        }
        catch (Exception ex)
        {
            _feedback.Text = $"查询失败。{ex.Message}";
        }
        finally { _busy = false; UpdateButtons(); }
    }

    private async Task UpdateTotals(JiraClient client, JiraTaskFilter filter, int count)
    {
        _totalsRequest?.Cancel();
        using var request = new CancellationTokenSource();
        _totalsRequest = request;
        _totals.SetResourceReference(TextBlock.ForegroundProperty, IslandTheme.Muted);
        _totals.Text = "正在计算全部筛选结果的工时…";
        try
        {
            var total = count == 0 ? new JiraTaskTotals(0, 0) : await client.TaskTotals(filter, request.Token);
            if (!request.IsCancellationRequested)
            {
                _totals.SetResourceReference(TextBlock.ForegroundProperty, "JiraPositiveText");
                _totals.Text = $"全部结果合计 · 计划开发 {total.Development:0.##} 小时 · 计划设计 {total.Design:0.##} 小时";
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception)
        {
            if (!request.IsCancellationRequested) _totals.Text = "工时合计加载失败，重新查询可重试。";
        }
        finally
        {
            if (ReferenceEquals(_totalsRequest, request)) _totalsRequest = null;
        }
    }

    private static FrameworkElement DateRange(string label, DatePicker from, DatePicker to)
    {
        AutomationProperties.SetName(from, label + "开始");
        AutomationProperties.SetName(to, label + "结束");
        var caption = new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 4) };
        caption.SetResourceReference(TextBlock.ForegroundProperty, IslandTheme.Muted);
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        var separator = new TextBlock { Text = "至", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(7, 0, 7, 0) };
        Grid.SetColumn(separator, 1);
        Grid.SetColumn(to, 2);
        row.Children.Add(from);
        row.Children.Add(separator);
        row.Children.Add(to);
        return new StackPanel { Margin = new Thickness(0, 0, 8, 10), Children = { caption, row } };
    }

    private void UpdateButtons()
    {
        _search.IsEnabled = _reset.IsEnabled = !_busy;
        _previous.IsEnabled = !_busy && _startAt > 0;
        _next.IsEnabled = !_busy && _startAt + PageSize < _total;
        _openIssue.IsEnabled = _grid.SelectedItem is JiraTaskRow;
    }

    private void OpenSelectedIssue()
    {
        if (_grid.SelectedItem is not JiraTaskRow row) return;
        try
        {
            Process.Start(new ProcessStartInfo(JiraClient.Site + "/browse/" + Uri.EscapeDataString(row.Key)) { UseShellExecute = true });
        }
        catch (Exception ex) { _feedback.Text = $"无法打开任务。{ex.Message}"; }
    }

    private void ConfigureGrid()
    {
        _grid.SetResourceReference(DataGrid.BackgroundProperty, IslandTheme.BackgroundColor);
        _grid.SetResourceReference(DataGrid.ForegroundProperty, IslandTheme.Ink);
        _grid.SetResourceReference(DataGrid.BorderBrushProperty, IslandTheme.Edge);
        _grid.SetResourceReference(DataGrid.HorizontalGridLinesBrushProperty, IslandTheme.Edge);
        _grid.SetResourceReference(DataGrid.RowBackgroundProperty, IslandTheme.BackgroundColor);
        _grid.SetResourceReference(DataGrid.AlternatingRowBackgroundProperty, IslandTheme.BackgroundColor);
        _grid.Resources[typeof(ScrollBar)] = Resources["IslandBidirectionalScrollBar"];
        ScrollViewer.SetHorizontalScrollBarVisibility(_grid, ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(_grid, ScrollBarVisibility.Auto);
        AutomationProperties.SetName(_grid, "Jira 任务单表格");
        var header = new Style(typeof(DataGridColumnHeader));
        header.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension(IslandTheme.BackgroundColor)));
        header.Setters.Add(new Setter(Control.BorderBrushProperty, new DynamicResourceExtension(IslandTheme.Edge)));
        header.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0, 0, 0, 1)));
        header.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension(IslandTheme.Ink)));
        header.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(7, 5, 7, 5)));
        _grid.ColumnHeaderStyle = header;
        var cells = new Style(typeof(TextBlock));
        cells.Setters.Add(new Setter(TextBlock.MarginProperty, new Thickness(7, 0, 7, 0)));
        cells.Setters.Add(new Setter(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center));
        cells.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
        cells.Setters.Add(new Setter(ToolTipProperty, new Binding(nameof(TextBlock.Text)) { RelativeSource = new RelativeSource(RelativeSourceMode.Self) }));
        (string Title, string Member, double Width)[] columns =
        [
            ("任务单号", nameof(JiraTaskRow.Key), 120), ("主题", nameof(JiraTaskRow.Summary), 300),
            ("状态", nameof(JiraTaskRow.Status), 96), ("计划设计工时", nameof(JiraTaskRow.PlannedDesign), 104),
            ("实际设计工时", nameof(JiraTaskRow.ActualDesign), 104), ("计划开发工时", nameof(JiraTaskRow.PlannedDevelopment), 104),
            ("实际开发工时", nameof(JiraTaskRow.ActualDevelopment), 104), ("经办人", nameof(JiraTaskRow.Assignee), 100),
            ("开发人", nameof(JiraTaskRow.Developer), 100), ("测试人", nameof(JiraTaskRow.Tester), 100),
            ("解决版本", nameof(JiraTaskRow.Versions), 165), ("计划设计完成时间", nameof(JiraTaskRow.DesignDate), 132),
            ("计划开发完成时间", nameof(JiraTaskRow.DevelopmentDate), 132), ("项目", nameof(JiraTaskRow.Project), 96),
            ("问题类型", nameof(JiraTaskRow.Type), 100), ("设计人", nameof(JiraTaskRow.Designer), 100),
            ("计划测试工时", nameof(JiraTaskRow.PlannedTest), 104), ("实际测试工时", nameof(JiraTaskRow.ActualTest), 104)
        ];
        foreach (var pair in columns.Zip(JiraFieldSettings.DefaultColumns))
        {
            if (_rules.GetValueOrDefault(pair.Second)?.Visible == false) continue;
            AddColumn(pair.First.Title, pair.First.Member, pair.First.Width, _rules.GetValueOrDefault(pair.Second)?.ColumnDefaultValue);
        }
        foreach (var field in _rules.Values.Where(rule => rule.Visible && !JiraFieldSettings.DefaultColumns.Contains(rule.Id)))
            AddColumn(field.Name, $"Extra[{field.Id}]", 150, field.ColumnDefaultValue);
        if (_grid.Columns.Count == 0) _grid.FrozenColumnCount = 0;

        void AddColumn(string title, string member, double width, string? fallback) =>
            _grid.Columns.Add(new DataGridTextColumn { Header = title, Binding = new Binding(member)
                { Converter = string.IsNullOrWhiteSpace(fallback) ? null : new EmptyCellFallback(fallback) },
                Width = new DataGridLength(width), ElementStyle = cells });
    }

    private sealed class EmptyCellFallback(string fallback) : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is null || value is string text && string.IsNullOrWhiteSpace(text) ? fallback : value;
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
    }

    private static DatePicker DateInput()
    {
        var picker = new DatePicker { SelectedDateFormat = DatePickerFormat.Short };
        picker.SetResourceReference(StyleProperty, "JiraFormDate");
        return picker;
    }

    private static Button Button(string title, bool primary = false)
    {
        var button = new Button { Content = title, Margin = new Thickness(0, 0, 7, 0) };
        button.SetResourceReference(StyleProperty, primary ? "JiraFormPrimaryAction" : "JiraFormAction");
        return button;
    }
}
