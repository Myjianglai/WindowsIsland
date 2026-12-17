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
using System.Windows.Threading;
using Island.App.Persistence;
using Island.App.Providers;

namespace Island.App.UI;

internal sealed record JiraTodoResult(bool Saved, bool AlreadyExists, DateOnly? Day);

internal sealed class JiraTasksWindow : Window
{
    private static JiraTasksWindow? _openWindow;

    public static void Open(IslandPreferences preferences, Func<JiraTaskRow, DateOnly, JiraTodoResult> addToTodo)
    {
        if (_openWindow is null)
        {
            _openWindow = new JiraTasksWindow(preferences, addToTodo);
            _openWindow.Show();
        }
        if (_openWindow.WindowState == WindowState.Minimized) _openWindow.WindowState = WindowState.Normal;
        _openWindow.Activate();
    }

    private JiraTasksWindow(IslandPreferences preferences, Func<JiraTaskRow, DateOnly, JiraTodoResult> addToTodo)
    {
        Title = "Jira 任务列表";
        Width = Math.Min(1450, SystemParameters.WorkArea.Width * .94);
        Height = Math.Min(840, SystemParameters.WorkArea.Height * .91);
        MinWidth = 560;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI");
        UseLayoutRounding = true;
        IslandTheme.AttachWindow(this, preferences);
        var view = new JiraTasksView(addToTodo);
        Content = view;
        Closed += (_, _) => { view.Close(); _openWindow = null; };
    }
}

internal sealed partial class JiraTasksView : DockPanel
{
    private const int PageSize = 50;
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
    private readonly StackPanel _totals = new() { Margin = new Thickness(0, 6, 0, 0) };
    private CancellationTokenSource? _totalsRequest;
    private readonly Button _search = Button("查询", primary: true);
    private readonly Button _refresh = Button("刷新");
    private readonly Button _reset = Button("重置筛选");
    private readonly Button _previous = Button("上一页");
    private readonly Button _next = Button("下一页");
    private readonly Button _openIssue = Button("在 Jira 打开");
    private readonly Button _addTodo = Button("加入待办");
    private readonly Func<JiraTaskRow, DateOnly, JiraTodoResult> _addToTodo;
    private readonly TextBlock _feedback = new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly DataGrid _grid = new()
    {
        AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false,
        CanUserDeleteRows = false, CanUserSortColumns = false, FrozenColumnCount = 1,
        SelectionMode = DataGridSelectionMode.Single, HeadersVisibility = DataGridHeadersVisibility.Column,
        GridLinesVisibility = DataGridGridLinesVisibility.Horizontal, RowHeight = 33,
        EnableRowVirtualization = true, EnableColumnVirtualization = true
    };
    private string? _appliedJql;
    private readonly TextBox _jql = QueryInput("留空时使用基础筛选条件");
    private readonly TextBox _queryName = QueryInput("常用查询名称");
    private readonly ComboBox _savedQueries = QueryChoice("选择常用查询");
    private readonly ComboBox _jiraFavourites = QueryChoice("选择 Jira 收藏");
    private sealed record SavedQuery(string Name, string Jql, string Category = "未分类", int Uses = 0);

    private static string QueryFile(string user) => "jira-saved-" + Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(user.Trim().ToUpperInvariant()))) + ".bin";

    private Grid CustomQueries()
    {
        string Account() => (JiraCredentials.Load() ?? throw new InvalidOperationException("请先保存 Jira 账号。")).Username;
        SavedQuery[] Read(string account) => LocalDataStore.ReadProtected<SavedQuery[]>(QueryFile(account)) ?? [];
        void Reload(string account)
        {
            var entries = Read(account);
            if (_savedQueries.ItemsSource is SavedQuery[] current && current.SequenceEqual(entries)) return;
            _savedQueries.ItemsSource = entries;
        }
        _savedQueries.DropDownOpened += (_, _) =>
        {
            try { Reload(Account()); } catch (Exception ex) { _feedback.Text = ex.Message; }
        };
        _savedQueries.SelectionChanged += (_, _) =>
        {
            if (_savedQueries.SelectedItem is SavedQuery saved) { _jql.Text = saved.Jql; _queryName.Text = saved.Name; }
        };
        Grid QueryRow(Control input, string caption, Func<Task> action)
        {
            var button = Button(caption);
            button.Margin = new Thickness(10, 0, 0, 0);
            button.Click += async (_, _) =>
            {
                button.IsEnabled = false;
                try { await action(); }
                catch (Exception ex) { _feedback.Text = ex.Message; }
                finally { button.IsEnabled = true; }
            };
            var row = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(108) });
            Grid.SetColumn(button, 1);
            row.Children.Add(input);
            row.Children.Add(button);
            return row;
        }

        var saveQuery = QueryRow(_queryName, "保存查询", async () =>
        {
            string account = Account(), name = _queryName.Text.Trim(), jql = JiraQueryText.Validate(_jql.Text);
            if (name.Length is 0 or > 80) throw new ArgumentException("常用查询名称需为 1–80 个字符。");
            await new JiraClient().ValidateQuery(jql, System.Threading.CancellationToken.None);
            if (Account() != account) throw new InvalidOperationException("Jira 账号已切换，请重试。");
            var existing=Read(account);
            var previous=existing.FirstOrDefault(q=>q.Name.Equals(name,StringComparison.OrdinalIgnoreCase));
            var entries = existing.Where(item => item != previous)
                .Append(new(name, jql, previous?.Category ?? "未分类", previous?.Uses ?? 0)).ToArray();
            if (entries.Length > 30) throw new InvalidOperationException("最多可保存 30 条常用查询。");
            LocalDataStore.WriteProtected(QueryFile(account), entries);
            Reload(account);
            _feedback.Text = "常用查询已保存。";
        });
        var chooseQuery = QueryRow(_savedQueries, "删除查询", () =>
        {
            if (_savedQueries.SelectedItem is not SavedQuery selected) return Task.CompletedTask;
            string account = Account();
            LocalDataStore.WriteProtected(QueryFile(account), Read(account).Where(item => item != selected).ToArray());
            Reload(account);
            _feedback.Text = "常用查询已删除。";
            return Task.CompletedTask;
        });

        var reference = QueryInput("过滤器链接或 ID");
        var chooseFavourite = QueryRow(_jiraFavourites, "读取收藏", async () =>
        {
            string account = Account();
            var favourites = await new JiraClient().FavouriteFilters();
            if (Account() == account) _jiraFavourites.ItemsSource = favourites;
        });
        var importFilter = QueryRow(reference, "导入过滤器", async () =>
        {
            string account = Account();
            string input = reference.Text.Trim();
            if (input.Length == 0 && _jiraFavourites.SelectedItem is JiraSavedFilter selected) input = selected.Id;
            var filter = await new JiraClient().SavedFilter(input);
            if (Account() != account) throw new InvalidOperationException("Jira 账号已切换，请重试。");
            _jql.Text = filter.Jql;
            _queryName.Text = filter.Name;
            _feedback.Text = "已导入 JQL 草稿，点击查询后生效。";
        });
        _jql.AcceptsReturn = true;
        _jql.TextWrapping = TextWrapping.Wrap;
        _jql.MaxHeight = 320;
        _jql.VerticalContentAlignment = VerticalAlignment.Stretch;
        _jql.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        AutomationProperties.SetName(_jql, "自定义 JQL");

        var editor = new DockPanel();
        var editorLabel = QueryHeading("自定义 JQL");
        editorLabel.Margin = new Thickness(0, 0, 0, 8);
        DockPanel.SetDock(editorLabel, Dock.Top);
        editor.Children.Add(editorLabel);
        editor.Children.Add(_jql);
        var favouritesHeading = QueryHeading("Jira 收藏与过滤器");
        favouritesHeading.Margin = new Thickness(0, 16, 0, 0);
        var library = new StackPanel { Children =
            { QueryHeading("常用查询"), chooseQuery, saveQuery, favouritesHeading, chooseFavourite, importFilter } };

        var layout = new Grid { Margin = new Thickness(0, 4, 8, 0) };
        layout.ColumnDefinitions.Add(new ColumnDefinition());
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.Children.Add(editor);
        layout.Children.Add(library);
        void ArrangeSections(bool sideBySide)
        {
            layout.ColumnDefinitions[1].Width = sideBySide ? new GridLength(.8, GridUnitType.Star) : new GridLength(0);
            Grid.SetColumn(library, sideBySide ? 1 : 0);
            Grid.SetRow(library, sideBySide ? 0 : 1);
            library.Margin = sideBySide ? new Thickness(24, 0, 0, 0) : new Thickness(0, 18, 0, 0);
        }
        ArrangeSections(false);
        layout.SizeChanged += (_, e) =>
        {
            if (e.WidthChanged) ArrangeSections(e.NewSize.Width >= 740);
        };
        return layout;
    }

    private static TextBlock QueryHeading(string text)
    {
        var heading = new TextBlock { Text = text, FontSize = 13, FontWeight = FontWeights.SemiBold };
        heading.SetResourceReference(TextBlock.ForegroundProperty, IslandTheme.Ink);
        return heading;
    }

    private static TextBox QueryInput(string hint)
    {
        var input = new TextBox { Tag = hint, ToolTip = hint };
        input.SetResourceReference(StyleProperty, "JiraFormInput");
        AutomationProperties.SetName(input, hint);
        return input;
    }

    private static ComboBox QueryChoice(string hint)
    {
        var choice = new ComboBox { Tag = hint, DisplayMemberPath = "Name" };
        choice.SetResourceReference(StyleProperty, "JiraFormChoice");
        AutomationProperties.SetName(choice, hint);
        return choice;
    }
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
    private bool _initialized;
    private readonly Dictionary<string, JiraFieldRule> _rules = JiraFieldPreferences.Load(false);
    private readonly Dictionary<string, FrameworkElement> _extraFilters = [];
    private readonly Dictionary<string, JiraMultiFilter> _mainFilters;

    public bool HoldsKeyboard { get; private set; }
    public event Action<bool>? EditingChanged;

    public JiraTasksView(Func<JiraTaskRow, DateOnly, JiraTodoResult> addToTodo, Action? openStandalone = null)
    {
        _addToTodo = addToTodo;
        bool embedded = openStandalone is not null;
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/Island;component/UI/IslandChrome.xaml", UriKind.Relative)
        });
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/Island;component/UI/JiraChrome.xaml", UriKind.Relative)
        });
        _standalone = !embedded;
        var heading = new TextBlock { Text = "Jira 任务列表", FontSize = embedded ? 18 : 19,
            FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        heading.SetResourceReference(TextBlock.ForegroundProperty, IslandTheme.Ink);
        var headingRow = new DockPanel { Margin = new Thickness(0, 0, 0, embedded ? 5 : 14) };
        SetDock(headingRow, Dock.Top);
        Children.Add(headingRow);
        if (!embedded) BeginDashboard(headingRow, heading);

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
        if (!embedded)
            foreach (StackPanel pair in dates.Children)
            {
                var caption = (TextBlock)pair.Children[0];
                caption.Text = caption.Text.Replace("计划开发完成时间","开发日期").Replace("计划设计完成时间","设计日期");
                caption.VerticalAlignment = VerticalAlignment.Center;
                caption.Margin = new Thickness(0,0,10,0);
                var editor = pair.Children[1];
                pair.Children.Clear();
                DockPanel.SetDock(caption,Dock.Left);
                pair.Children.Add(new DockPanel {Children={caption,editor}});
                pair.Margin = new Thickness(0,0,8,0);
            }
        var basicFilters = new StackPanel { Children = { fields, dates } };
        var customQueries = CustomQueries();
        customQueries.Visibility = Visibility.Collapsed;
        var queryToggle = Button(embedded ? "JQL 与常用查询" : "高级 JQL");
        queryToggle.MinWidth = embedded ? 132 : 92;
        var jqlState = new TextBlock { Text = "查询将使用 JQL", Margin = new Thickness(5, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
        jqlState.SetResourceReference(TextBlock.ForegroundProperty, "JiraActionBlue");
        _jql.TextChanged += (_, _) => jqlState.Visibility = string.IsNullOrWhiteSpace(_jql.Text)
            ? Visibility.Collapsed : Visibility.Visible;
        var filterArea = new ScrollViewer { Content = new Grid { Children = { basicFilters, customQueries } },
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        void SizeFilterArea()
        {
            bool advanced = customQueries.Visibility == Visibility.Visible;
            double height = Math.Min(ActualHeight - 255, ActualHeight * (advanced ? .52 : .34));
            if (!embedded) height = Math.Min(height, ActualHeight - 404);
            filterArea.MaxHeight = embedded ? 116 : Math.Clamp(height, 46, advanced ? 390 : 260);
            if (advanced) _jql.MinHeight = Math.Clamp(filterArea.MaxHeight - 36, 64, 148);
        }
        SizeFilterArea();
        queryToggle.Click += (_, _) =>
        {
            bool expand = customQueries.Visibility != Visibility.Visible;
            customQueries.Visibility = expand ? Visibility.Visible : Visibility.Collapsed;
            basicFilters.Visibility = expand ? Visibility.Collapsed : Visibility.Visible;
            queryToggle.Content = expand ? "返回基础筛选" : embedded ? "JQL 与常用查询" : "高级 JQL";
            SizeFilterArea();
            filterArea.ScrollToTop();
            if (expand)
                Dispatcher.InvokeAsync(() => { if (_jql.IsVisible) _jql.Focus(); }, DispatcherPriority.Loaded);
        };
        filterArea.SizeChanged += (_, e) =>
        {
            if (!e.WidthChanged) return;
            fields.Columns = e.NewSize.Width >= 760 ? 3 : e.NewSize.Width >= 440 ? 2 : 1;
            dates.Columns = e.NewSize.Width >= 680 ? 2 : 1;
        };
        if (!embedded)
            SizeChanged += (_, e) =>
            {
                if (e.HeightChanged) SizeFilterArea();
            };
        var filterActions = new WrapPanel { Margin = new Thickness(0, 12, 0, 0),
            Children = { _search, _reset, queryToggle, jqlState } };
        var filters = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(12, 10, 8, 10),
            Margin = new Thickness(0, 0, 0, 12), Child = new StackPanel { Children = { filterArea, filterActions } } };
        filters.SetResourceReference(Border.BorderBrushProperty, IslandTheme.Edge);
        filters.SetResourceReference(Border.BackgroundProperty, IslandTheme.MessagePanel);
        DockPanel.SetDock(filters, Dock.Top);
        _refresh.ToolTip = "按当前筛选条件重新查询";
        var monthlyHours = Button("计算本月工时", !embedded);
        monthlyHours.Click += (_, _) => ShowMonthlyHours();
        var quick = new StackPanel { Orientation = Orientation.Horizontal, Children = { _refresh, monthlyHours } };
        SetDock(quick, Dock.Right);
        headingRow.Children.Add(quick);
        if (embedded)
        {
            filters.Visibility = Visibility.Collapsed;
            var filterToggle = Button("筛选");
            var standalone = Button("独立窗口");
            filterToggle.Click += (_, _) =>
            {
                bool show = filters.Visibility != Visibility.Visible;
                filters.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                filterToggle.Content = show ? "收起筛选" : "筛选";
            };
            standalone.Click += (_, _) => openStandalone?.Invoke();
            quick.Children.Add(filterToggle);
            quick.Children.Add(standalone);
            PreviewMouseDown += (_, _) =>
            {
                if (HoldsKeyboard) return;
                HoldsKeyboard = true;
                EditingChanged?.Invoke(true);
            };
        }
        if (embedded) headingRow.Children.Add(heading);
        else
        {
            quick.Children.Add(_openIssue);
            headingRow.Children.Add(_sync);
            var panel = (StackPanel)filters.Child;
            panel.Children.Remove(filterActions);
            filterActions.Margin = new Thickness(0);
            SetDock(filterActions, Dock.Right);
            var filterTitle = Command("搜索条件  ⌃",()=>{});
            filterTitle.HorizontalAlignment=HorizontalAlignment.Left;
            filterTitle.Background=Brushes.Transparent;
            filterTitle.BorderBrush=Brushes.Transparent;
            filterTitle.Padding=new Thickness(2,0,6,0);
            filterTitle.SetResourceReference(Control.ForegroundProperty,IslandTheme.Ink);
            filterTitle.Click+=(_,_)=>{
                bool hide=filterArea.Visibility==Visibility.Visible;
                filterArea.Visibility=hide?Visibility.Collapsed:Visibility.Visible;
                filterTitle.Content=hide?"搜索条件  ⌄":"搜索条件  ⌃";
            };
            queryToggle.Click+=(_,_)=>{filterArea.Visibility=Visibility.Visible;filterTitle.Content="搜索条件  ⌃";};
            panel.Children.Insert(0,new DockPanel {Margin=new Thickness(0,0,0,9),Children={filterActions,filterTitle}});
            _advancedToggle = queryToggle;
            _filterArea=filterArea;
            _advancedContent = customQueries;
            _reset.Content="重置";
            _search.MinHeight=_reset.MinHeight=queryToggle.MinHeight=filterTitle.MinHeight=29;
            _search.Padding=_reset.Padding=queryToggle.Padding=new Thickness(11,3,11,3);
            _refresh.Content=ActionContent("刷新",PanelIcons.Refresh());
            monthlyHours.Content=ActionContent("计算本月工时",PanelIcons.Page(IslandPage.Calendar));
            _search.Content=ActionContent("查询",Glyph("M12 7 A5 5 0 1 1 2 7 A5 5 0 1 1 12 7 M11 11 L16 16"));
        }
        Children.Add(filters);

        var configureTotals = Button("自定义合计");
        configureTotals.Click += (_, _) => EditTotals();
        var nav = new WrapPanel { Children = { configureTotals, _addTodo } };
        if (embedded) nav.Children.Add(_openIssue);
        nav.Children.Add(_previous);
        if (!embedded) nav.Children.Add(_pageNumber);
        nav.Children.Add(_next);
        ToolTipService.SetShowOnDisabled(_addTodo, true);
        DockPanel.SetDock(nav, Dock.Right);
        _feedback.SetResourceReference(TextBlock.ForegroundProperty, IslandTheme.Muted);
        _feedback.Margin = new Thickness(0, 0, 12, 0);
        var totalsArea=new ScrollViewer { Content = _totals, MaxHeight = 85, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var pagination = new DockPanel { Children = { nav } };
        var footer = new StackPanel { Margin = new Thickness(0, 10, 0, 0), Children = { pagination } };
        if (embedded) { pagination.Children.Add(_feedback);footer.Children.Add(totalsArea); }
        else
        {
            _totals.Margin=new Thickness(0);
            pagination.Children.Add(totalsArea);
            pagination.SizeChanged+=(_,e)=>SetDock(nav,e.NewSize.Width<800?Dock.Bottom:Dock.Right);
        }
        DockPanel.SetDock(footer, Dock.Bottom);
        Children.Add(footer);
        ConfigureGrid();
        if (embedded) Children.Add(_grid); else FinishDashboard();

        Loaded += async (_, _) =>
        {
            if (_initialized || _closed) return;
            _initialized = true;
            await Search();
        };
        BindUserOptions(_developer, "customfield_10108");
        BindUserOptions(_assignee, "assignee");
        _version.Notice("先选项目，再选解决版本。");
        _project.SelectionChanged += async () =>
        {
            if (!_resetting) await LoadVersions();
        };
        _search.Click += async (_, _) => await Search();
        _refresh.Click += async (_, _) => await Search();
        _reset.Click += async (_, _) =>
        {
            _resetting = true;
            _jql.Clear();
            _savedQueries.SelectedIndex = -1;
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
        _previous.Click += async (_, _) => await Load(_appliedJql, Math.Max(0, _startAt - PageSize));
        _next.Click += async (_, _) => await Load(_appliedJql, _startAt + PageSize);
        _openIssue.Click += (_, _) => OpenSelectedIssue();
        _addTodo.Click += (_, _) => AddSelectedToTodo();
        _grid.SelectionChanged += (_, _) => UpdateButtons();
        _grid.MouseDoubleClick += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(_grid, e.OriginalSource as DependencyObject) is DataGridRow)
                OpenSelectedIssue();
        };
        UpdateButtons();
    }

    public void Close()
    {
        _closed = true;
        _generation++;
        _totalsRequest?.Cancel();
        ReleaseKeyboard();
    }

    public void ReleaseKeyboard()
    {
        if (!HoldsKeyboard) return;
        HoldsKeyboard = false;
        EditingChanged?.Invoke(false);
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

    private void ShowMonthlyHours()
    {
        var person = new JiraMultiFilter("统计人员", "输入 Jira 用户名或姓名并选择一人");
        BindUserOptions(person, "customfield_10108");
        var from = DateInput();
        var to = DateInput();
        var calculate = Button("计算", primary: true);
        var result = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        result.SetResourceReference(TextBlock.ForegroundProperty, IslandTheme.Ink);
        var projects = new JiraMultiFilter("项目", "可多选，留空时不限项目");
        var types = new JiraMultiFilter("类型", "可多选，留空时按工时统计规则匹配类型");
        var statuses = new JiraMultiFilter("状态", "可多选，清空后不限状态");
        foreach (string status in new[] { "设计已审核", "设计完成", "开发完成", "测试完成", "已解决", "关闭" })
            statuses.Add(new JiraOption(status, status));
        var inputs = new StackPanel
        {
            Children =
            {
                new UniformGrid { Columns = 2, Children = { person, DateRange("统计区间", from, to) } },
                new UniformGrid { Columns = 3, Children = { projects, types, statuses } }
            }
        };
        var close = Button("关闭");
        var toolbar = new StackPanel
        {
            Orientation = Orientation.Horizontal, Children = { calculate, close }
        };
        var grid = new DataGrid
        {
            AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false,
            HeadersVisibility = DataGridHeadersVisibility.Column, SelectionMode = DataGridSelectionMode.Single,
            EnableRowVirtualization = true, RowHeight = 32
        };
        ApplyGridTheme(grid);
        AutomationProperties.SetName(grid, "纳入统计的 Jira 单据");
        AddColumn("单号", nameof(JiraMonthlyHoursRow.Key), new DataGridLength(108));
        AddColumn("类型", nameof(JiraMonthlyHoursRow.Type), new DataGridLength(88));
        AddColumn("主题", nameof(JiraMonthlyHoursRow.Summary), new DataGridLength(1, DataGridLengthUnitType.Star));
        grid.Columns.Add(StatusColumn(Resources["JiraTaskStatusCell"], 112));
        AddColumn("开发工时", nameof(JiraMonthlyHoursRow.Development), new DataGridLength(90), hours: true);
        AddColumn("设计工时", nameof(JiraMonthlyHoursRow.Design), new DataGridLength(90), hours: true);
        AddColumn("测试工时", nameof(JiraMonthlyHoursRow.Test), new DataGridLength(90), hours: true);
        AddColumn("合计工时", nameof(JiraMonthlyHoursRow.Total), new DataGridLength(90), hours: true);
        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 12), Children = { inputs, toolbar } };
        SetDock(header, Dock.Top);
        var totals = new StackPanel();
        var configure = Button("自定义合计");
        configure.Margin = new Thickness(12, 0, 0, 0);
        configure.VerticalAlignment = VerticalAlignment.Center;
        SetDock(configure, Dock.Right);
        var summary = new DockPanel { Children = { configure, new ScrollViewer { Content = totals,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 108, VerticalAlignment = VerticalAlignment.Center } } };
        var footer = new Border { Margin = new Thickness(0, 10, 0, 0), Padding = new Thickness(12, 8, 12, 8),
            CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1),
            Child = new StackPanel { Children = { summary, result } } };
        footer.SetResourceReference(Border.BackgroundProperty, IslandTheme.MessagePanel);
        footer.SetResourceReference(Border.BorderBrushProperty, IslandTheme.Edge);
        var resultStyle = new Style(typeof(TextBlock));
        var hideEmpty = new Trigger { Property = TextBlock.TextProperty, Value = "" };
        hideEmpty.Setters.Add(new Setter(VisibilityProperty, Visibility.Collapsed));
        resultStyle.Triggers.Add(hideEmpty);
        result.Style = resultStyle;
        SetDock(footer, Dock.Bottom);
        header.Margin = new Thickness(0);
        var inputScroll = new ScrollViewer { Content = header, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0,0,0,12) };
        SetDock(inputScroll, Dock.Top);
        var layout = new DockPanel { Margin = new Thickness(16), Children = { inputScroll, footer, grid } };
        layout.SizeChanged += (_, e) => inputScroll.MaxHeight = Math.Max(84, e.NewSize.Height * .46);
        var owner = Window.GetWindow(this);
        var dialog = new Window
        {
            Title = "计算本月工时", Owner = owner,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            Width = Math.Min(1000, SystemParameters.WorkArea.Width), Height = Math.Min(700, SystemParameters.WorkArea.Height),
            MinWidth = 640, MinHeight = 360, ShowInTaskbar = owner is null, Content = layout,
            FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"), UseLayoutRounding = true
        };
        dialog.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/Island;component/UI/JiraChrome.xaml", UriKind.Relative)
        });
        IslandTheme.AttachWindow(dialog, IslandPreferences.Load());

        var file = _username is { Length: > 0 } user ? "monthly-" + QueryFile(user) : null;
        MonthlyTotalRule[] rules = [MonthlyTotalRule.Default];
        try
        {
            if (file != null && LocalDataStore.ReadProtected<MonthlyTotalRule[]>(file) is { Length: > 0 } saved)
                rules = saved;
        }
        catch (Exception) { result.Text = "无法加载月度合计设置，已使用默认项目。"; }
        void RenderTotals()
        {
            totals.Children.Clear();
            if (grid.ItemsSource is not JiraMonthlyHoursRow[] rows)
            {
                totals.Children.Add(DashboardText("计算后显示工时合计"));
                return;
            }
            for (int i = 0; i < rules.Length; i++)
            {
                var rule = rules[i];
                var line = new WrapPanel();
                if (rules.Length > 1 || rule.Name.Length > 0 || rule.Types.Length > 0 || rule.Statuses.Length > 0)
                {
                    var name = DashboardText(rule.Name.Length > 0 ? rule.Name : $"分组 {i + 1}", 13, true);
                    name.Margin = new Thickness(0, 5, 12, 5);
                    name.ToolTip = $"类型：{(rule.Types.Length > 0 ? rule.Types : "全部")} · 状态：{(rule.Statuses.Length > 0 ? rule.Statuses : "全部")}";
                    line.Children.Add(name);
                }
                foreach (var value in rule.Calculate(rows)) line.Children.Add(TotalBadge(value));
                totals.Children.Add(line);
            }
        }
        RenderTotals();
        configure.Click += (_, _) =>
        {
            if (file == null) { result.Text = "请先登录 Jira 再设置合计。"; return; }
            if (EditMonthlyTotals(dialog, file, rules) is { } updated)
            {
                rules = updated;
                RenderTotals();
            }
        };
        var today = DateTime.Today;
        var month = new DateTime(today.Year, today.Month, 1);
        from.SelectedDate = month.AddMonths(-1).AddDays(25);
        to.SelectedDate = month.AddDays(24);
        if (_developer.Values is [var developer]) person.Add(new JiraOption(developer, developer));
        else if (_developer.Values.Length == 0 && _username is { Length: > 0 } username)
            person.Add(new JiraOption(username, username));
        person.SelectionChanged += ClearResults;
        projects.SelectionChanged += ClearResults;
        types.SelectionChanged += ClearResults;
        statuses.SelectionChanged += ClearResults;
        from.SelectedDateChanged += (_, _) => ClearResults();
        to.SelectedDateChanged += (_, _) => ClearResults();
        using var lifetime = new CancellationTokenSource();
        var cancellation = lifetime.Token;
        dialog.Closed += (_, _) => lifetime.Cancel();
        dialog.Loaded += async (_, _) => await Task.WhenAll(
            LoadOptions(projects, "project"), LoadOptions(types, "issuetype"), LoadOptions(statuses, "status"));
        close.Click += (_, _) => dialog.Close();
        calculate.Click += async (_, _) =>
        {
            if (person.Values is not [var username])
            {
                result.Text = "请选择一位统计人员。";
                return;
            }
            if (from.SelectedDate is not DateTime start || to.SelectedDate is not DateTime end ||
                start > end || end.Date == DateTime.MaxValue.Date)
            {
                result.Text = "请选择有效的统计区间。";
                return;
            }
            inputs.IsEnabled = calculate.IsEnabled = false;
            grid.ItemsSource = null;
            totals.Children.Clear();
            result.Text = "正在从 Jira 计算工时…";
            try
            {
                var rows = await new JiraClient().MonthlyTaskHours(username, start, end,
                    projects.Values, types.Values, statuses.Values, cancellation);
                cancellation.ThrowIfCancellationRequested();
                grid.ItemsSource = rows;
                result.Text = rows.Length == 0 ? "没有符合条件的单据。" : "";
                RenderTotals();
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            catch (Exception ex) { result.Text = $"工时计算失败。{ex.Message}"; }
            finally
            {
                inputs.IsEnabled = calculate.IsEnabled = true;
            }
        };
        dialog.ShowDialog();

        async Task LoadOptions(JiraMultiFilter control, string endpoint)
        {
            try
            {
                var options = await new JiraClient().TaskFilterOptions(endpoint, cancellation);
                if (!cancellation.IsCancellationRequested) control.Options(options);
            }
            catch (Exception ex)
            {
                if (!cancellation.IsCancellationRequested) control.Notice($"选项加载失败。{ex.Message}");
            }
        }

        void ClearResults()
        {
            grid.ItemsSource = null;
            result.Text = "";
            RenderTotals();
        }

        void AddColumn(string title, string property, DataGridLength width, bool hours = false)
        {
            var binding = new Binding(property) { TargetNullValue = "—" };
            if (hours) binding.StringFormat = "G29";
            grid.Columns.Add(new DataGridTextColumn { Header = title, Binding = binding, Width = width });
        }
    }

    private static MonthlyTotalRule[]? EditMonthlyTotals(Window owner, string file, MonthlyTotalRule[] current)
    {
        var window = new Window
        {
            Owner = owner, Title = "本月工时 · 自定义合计", Width = 654, Height = Math.Min(current.Length > 1 ? 660 : 455, SystemParameters.WorkArea.Height),
            WindowStartupLocation = WindowStartupLocation.CenterOwner, MinWidth = 470, MinHeight = 360,
            FontFamily = owner.FontFamily, ShowInTaskbar = false, UseLayoutRounding = true
        };
        window.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Island;component/UI/JiraChrome.xaml", UriKind.Relative) });
        IslandTheme.AttachWindow(window, IslandPreferences.Load());
        var body = new DockPanel { Margin = new Thickness(20) };
        window.Content = body;
        var add = Button("＋ 添加分组");
        SetDock(add, Dock.Right);
        var hint = DashboardText("按本次计算结果分组。组内类型和状态同时生效，多个值用逗号分隔，留空不限。", 12);
        hint.TextWrapping = TextWrapping.Wrap;
        hint.Margin = new Thickness(0, 6, 0, 14);
        var header = new StackPanel { Children = {
            new DockPanel { Children = { add, DashboardText("月度合计规则", 18, true) } }, hint } };
        SetDock(header, Dock.Top);
        body.Children.Add(header);
        var reset = Button("恢复默认");
        var cancel = Button("取消");
        cancel.IsCancel = true;
        var save = Button("保存并应用", true);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Children = { cancel, save } };
        SetDock(actions, Dock.Right);
        reset.HorizontalAlignment = HorizontalAlignment.Left;
        var error = DashboardText("");
        error.SetResourceReference(TextBlock.ForegroundProperty, IslandTheme.Alert);
        error.TextWrapping = TextWrapping.Wrap;
        var footer = new StackPanel { Margin = new Thickness(0, 12, 0, 0),
            Children = { error, new DockPanel { Children = { actions, reset } } } };
        SetDock(footer, Dock.Bottom);
        body.Children.Add(footer);
        var list = new StackPanel();
        var scroll = Scroll(list);
        body.Children.Add(scroll);
        var readers = new List<Func<MonthlyTotalRule>>();
        void Add(MonthlyTotalRule rule)
        {
            var name = QueryInput("分组名称（可选）");
            name.MaxLength = 40;
            name.Text = rule.Name;
            var types = QueryInput("例：开发，Sub-开发");
            types.Text = rule.Types;
            var statuses = QueryInput("例：测试完成，关闭");
            statuses.Text = rule.Statuses;
            var remove = Button("删除");
            remove.Margin = new Thickness(10, 0, 0, 0);
            SetDock(remove, Dock.Right);
            var fields = new UniformGrid { Columns = 5, Margin = new Thickness(-3, 8, -3, 0) };
            foreach (var label in MonthlyTotalRule.Labels)
            {
                var chip = new CheckBox { Content = label, IsChecked = rule.Fields.Contains(label) };
                chip.SetResourceReference(StyleProperty, "JiraTotalField");
                fields.Children.Add(chip);
            }
            MonthlyTotalRule Read() => new(name.Text.Trim(), types.Text.Trim(), statuses.Text.Trim(),
                fields.Children.OfType<CheckBox>().Where(x => x.IsChecked == true).Select(x => (string)x.Content).ToArray());
            readers.Add(Read);
            types.Margin = statuses.Margin = new Thickness(0, 5, 0, 0);
            var conditions = new UniformGrid { Columns = 2, Margin = new Thickness(0, 12, 0, 12),
                Children = { new StackPanel { Margin = new Thickness(0,0,6,0), Children = { DashboardText("任务类型"), types } },
                    new StackPanel { Margin = new Thickness(6,0,0,0), Children = { DashboardText("任务状态"), statuses } } } };
            var explanation = DashboardText("合计工时包含开发、设计和测试，隐藏分项不改变总数。", 12);
            explanation.Margin = new Thickness(0, 7, 0, 0);
            var card = Card(new StackPanel { Children = {
                new DockPanel { Children = { remove, name } }, conditions, DashboardText("显示字段", 13, true), fields,
                explanation } });
            card.Margin = new Thickness(0, 0, 6, 10);
            list.Children.Add(card);
            remove.Click += (_, _) =>
            {
                if (readers.Count == 1) { error.Text = "请至少保留一组。"; return; }
                readers.Remove(Read);
                list.Children.Remove(card);
                error.Text = "";
            };
        }
        foreach (var rule in current) Add(rule);
        add.Click += (_, _) =>
        {
            Add(MonthlyTotalRule.Default);
            error.Text = "";
            if (window.WindowState == WindowState.Normal)
                window.Height = Math.Max(window.Height, Math.Min(660, SystemParameters.WorkArea.Bottom - window.Top));
            scroll.ScrollToEnd();
        };
        reset.Click += (_, _) => { readers.Clear(); list.Children.Clear(); Add(MonthlyTotalRule.Default); error.Text = ""; };
        MonthlyTotalRule[]? updated = null;
        save.Click += (_, _) =>
        {
            var rules = readers.Select(read => read()).ToArray();
            if (rules.Any(r => r.Fields.Length == 0)) { error.Text = "每组至少选择一个显示字段。"; return; }
            try { LocalDataStore.WriteProtected(file, rules); }
            catch (Exception) { error.Text = "保存失败，请检查本地存储权限。"; return; }
            updated = rules;
            window.DialogResult = true;
        };
        return window.ShowDialog() == true ? updated : null;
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
        if (!string.IsNullOrWhiteSpace(_jql.Text))
        {
            try { await Load(JiraQueryText.Validate(_jql.Text), 0); }
            catch (Exception ex) { _feedback.Text = ex.Message; }
            return;
        }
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
        await Load(null, 0, filter);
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

    private async Task Load(string? jql, int offset, JiraTaskFilter? basic = null)
    {
        jql ??= basic?.ToJql();
        if (_busy || jql is null) return;
        _busy = true;
        _sync.Text = "●  同步中";
        _sync.SetResourceReference(TextBlock.ForegroundProperty,IslandTheme.Muted);
        _feedback.Text = "正在查询 Jira…";
        UpdateButtons();
        try
        {
            var client = new JiraClient();
            var columns = _rules.Values.Where(rule => rule.Visible && !JiraFieldSettings.DefaultColumns.Contains(rule.Id))
                .Select(rule => rule.Id).ToArray();
            var page = await client.SearchTasks(jql, offset, PageSize, columns);
            if (offset > 0 && page.Tasks.Length == 0)
            {
                offset = page.Total == 0 ? 0 : ((page.Total - 1) / PageSize) * PageSize;
                page = await client.SearchTasks(jql, offset, PageSize, columns);
            }
            _appliedJql = jql;
            _startAt = offset;
            _total = page.Total;
            _grid.ItemsSource = page.Tasks;
            if (_standalone) ShowDashboardPage(page.Tasks, offset);
            _feedback.Text = page.Tasks.Length == 0 ? "没有符合条件的任务单。"
                : $"第 {offset + 1}–{offset + page.Tasks.Length} 条 · 共 {_total} 条";
            if (basic is not null && _username is not null)
            {
                try { JiraFieldPreferences.WriteFilter(_username, basic); }
                catch (Exception) { _feedback.Text += " · 无法保存本次筛选条件。"; }
            }
            if (offset == 0 && !_closed) _ = UpdateTotals(client, jql, page.Total);
        }
        catch (Exception ex)
        {
            _sync.Text = "●  同步失败";
            _sync.SetResourceReference(TextBlock.ForegroundProperty,IslandTheme.Alert);
            _feedback.Text = $"查询失败。{ex.Message}";
        }
        finally { _busy = false; UpdateButtons(); }
    }

    private void EditTotals()
    {
        if (_username is not { } account) { _feedback.Text = "请先登录 Jira。"; return; }
        var dialog = CreateTotalsDialog(account, IslandPreferences.Load(), _totalFields.ToArray());
        dialog.Owner = Window.GetWindow(this);
        if (dialog.ShowDialog() == true && _appliedJql is { } applied && !_closed)
            _ = UpdateTotals(new JiraClient(), applied, _total);
    }

    private readonly List<JiraTotalField> _totalFields = [];

    internal static Window CreateTotalsDialog(string account, IslandPreferences preferences, JiraTotalField[]? columns = null)
    {
        columns ??= JiraTotalField.BuiltIn;
        var defaults = JiraTotalGroup.VisibleDefaults(columns);
        var dialog = new Window
        {
            Title = "自定义合计", WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 676, Height = Math.Min(484, SystemParameters.WorkArea.Height), MinWidth = 488, MinHeight = 380,
            ShowInTaskbar = false, FontSize = 13, FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"), UseLayoutRounding = true
        };
        dialog.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Island;component/UI/JiraChrome.xaml", UriKind.Relative) });
        IslandTheme.AttachWindow(dialog, preferences);
        var body = new DockPanel { Margin = new Thickness(22,18,22,18) };
        dialog.Content = body;
        var add = Button("＋ 添加分组");
        add.Margin = new Thickness(8,0,0,0);
        add.VerticalAlignment = VerticalAlignment.Center;
        SetDock(add, Dock.Right);
        var heading = ExpandedTabs.Label("合计规则", 20);
        heading.FontWeight = FontWeights.SemiBold;
        var hint = ExpandedTabs.Label("按列表显示列统计全部页。数值列求和，其他列统计有值的任务数。", 12, IslandTheme.Muted);
        hint.Margin = new Thickness(0,5,0,0);
        hint.TextWrapping = TextWrapping.Wrap;
        var header = new DockPanel { Margin = new Thickness(0,0,0,16),
            Children = { add, new StackPanel { Children = { heading, hint } } } };
        SetDock(header, Dock.Top);
        body.Children.Add(header);
        var reset = Button("恢复默认");
        reset.SetResourceReference(StyleProperty, "JiraFormAction");
        var save = Button("保存并计算", true);
        save.Margin = new Thickness(0);
        var cancel = Button("取消");
        cancel.IsCancel = true;
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(0,0,0,8) };
        error.SetResourceReference(TextBlock.ForegroundProperty, IslandTheme.Alert);
        void ShowError(string message) { error.Text = message; error.Visibility = Visibility.Visible; }
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Children = { cancel, save } };
        SetDock(actions, Dock.Right);
        reset.HorizontalAlignment = HorizontalAlignment.Left;
        var footer = new StackPanel { Margin = new Thickness(0,14,0,0), Children = { error,
            new DockPanel { Children = { actions, reset } } } };
        SetDock(footer, Dock.Bottom);
        body.Children.Add(footer);
        var list = new StackPanel();
        var scroll = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        body.Children.Add(scroll);
        var badges = new List<TextBlock>();
        var readers = new List<Func<JiraTotalGroup>>();
        void AddGroup(JiraTotalGroup group)
        {
            var panel = new StackPanel();
            var card = new Border { Child = panel, CornerRadius = new CornerRadius(14), Padding = new Thickness(18),
                BorderThickness = new Thickness(1), Margin = new Thickness(0,0,4,10) };
            card.SetResourceReference(Border.BackgroundProperty, IslandTheme.Tile);
            card.SetResourceReference(Border.BorderBrushProperty, IslandTheme.Edge);
            var badge = ExpandedTabs.Label($"{badges.Count+1:00}", 13, "JiraActionBlue");
            badge.FontWeight = FontWeights.Bold;
            badge.VerticalAlignment = VerticalAlignment.Center;
            badges.Add(badge);
            var name = new TextBox { Text = group.Name, Tag = "分组名称（可选）", MaxLength = 30, Margin = new Thickness(12,0,8,0) };
            var condition = new TextBox { Text = group.Condition, Tag = "留空统计全部，例：status = Closed", MinHeight = 50,
                MaxHeight = 110, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            foreach (var input in new[] { name, condition }) input.SetResourceReference(StyleProperty, "JiraFormInput");
            AutomationProperties.SetName(name, "分组名称");
            AutomationProperties.SetName(condition, "附加 JQL 条件");
            var remove = Button("删除");
            remove.SetResourceReference(StyleProperty, "JiraFormAction");
            remove.SetResourceReference(Control.ForegroundProperty, IslandTheme.Muted);
            remove.Margin = new Thickness(0);
            SetDock(remove, Dock.Right);
            panel.Children.Add(new DockPanel { Children = { badge, remove, name } });
            var filterLabel = ExpandedTabs.Label("附加条件 · JQL", 12, IslandTheme.Muted);
            filterLabel.Margin = new Thickness(0,14,0,6);
            panel.Children.Add(filterLabel);
            panel.Children.Add(condition);
            var count = ExpandedTabs.Label("", 12, "JiraActionBlue");
            SetDock(count, Dock.Right);
            panel.Children.Add(new DockPanel { Margin = new Thickness(0,16,0,6),
                Children = { count, ExpandedTabs.Label("合计字段", 13) } });
            var options = columns.Where(f => f.Visible || group.Fields.Contains(f.Key)).ToArray();
            var removed = group.Fields.Except(options.Select(f => f.Key)).ToArray();
            if (removed.Length > 0)
            {
                var warning = ExpandedTabs.Label($"已失效字段：{string.Join("、",removed)}。保存后将移除。",12,IslandTheme.Alert);
                warning.TextWrapping = TextWrapping.Wrap;
                panel.Children.Add(warning);
            }
            var boxes = new Dictionary<string, CheckBox>();
            var search = new TextBox { Tag = "搜索列名或字段 ID", Margin = new Thickness(0,3,0,10) };
            search.SetResourceReference(StyleProperty, "JiraFormInput");
            AutomationProperties.SetName(search, "搜索合计字段");
            panel.Children.Add(search);
            void UpdateCount() => count.Text = $"已选 {boxes.Values.Count(box => box.IsChecked == true)} / {boxes.Count}";
            var sections = new List<(StackPanel Stack, JiraTotalField[] Fields)>();
            void AddSection(string caption, JiraTotalField[] items)
            {
                if (items.Length == 0) return;
                var fields = new WrapPanel { Margin = new Thickness(-3,3,-3,8) };
                foreach (var field in items)
                {
                    var label = field.Label + (options.Count(f => f.Label == field.Label) > 1 ? $" ({field.Id})" : "");
                    var box = new CheckBox { Content = label, IsChecked = group.Fields.Contains(field.Key),
                        Width = Math.Clamp(62 + label.Length * 13, 130, 340), ToolTip = $"{field.Label} · {field.Id}" };
                    box.SetResourceReference(StyleProperty, "JiraTotalField");
                    box.Click += (_, _) => UpdateCount();
                    fields.Children.Add(box);
                    boxes.Add(field.Key, box);
                }
                var section = new StackPanel { Children = { ExpandedTabs.Label(caption, 12, IslandTheme.Muted), fields } };
                sections.Add((section,items));
                panel.Children.Add(section);
            }
            AddSection("数值求和与任务数", options.Where(f => f.Visible && !f.CountFilled).ToArray());
            AddSection("非空计数 · 每张任务最多计一次", options.Where(f => f.Visible && f.CountFilled).ToArray());
            AddSection("已隐藏的列 · 取消勾选可移除", options.Where(f => !f.Visible).ToArray());
            var empty = ExpandedTabs.Label("没有匹配的列",12,IslandTheme.Muted);
            empty.Visibility = Visibility.Collapsed;
            panel.Children.Add(empty);
            search.TextChanged += (_,_) =>
            {
                var filter = search.Text.Trim();
                foreach (var (stack, items) in sections)
                {
                    foreach (var field in items)
                        boxes[field.Key].Visibility = field.Label.Contains(filter,StringComparison.OrdinalIgnoreCase) ||
                            field.Id.Contains(filter,StringComparison.OrdinalIgnoreCase) ? Visibility.Visible : Visibility.Collapsed;
                    stack.Visibility = items.Any(f => boxes[f.Key].Visibility == Visibility.Visible) ? Visibility.Visible : Visibility.Collapsed;
                }
                empty.Visibility = sections.Any(x => x.Stack.Visibility == Visibility.Visible) ? Visibility.Collapsed : Visibility.Visible;
            };
            UpdateCount();
            list.Children.Add(card);
            dialog.Height = Math.Min(SystemParameters.WorkArea.Height, list.Children.Count > 1 ? 800 : 690);
            JiraTotalGroup Read() => new(name.Text.Trim(), condition.Text.Trim(),
                group.Fields.Concat(boxes.Keys).Distinct().Where(key => boxes.TryGetValue(key, out var box) && box.IsChecked == true).ToArray());
            readers.Add(Read);
            remove.Click += (_, _) => { list.Children.Remove(card); readers.Remove(Read);
                badges.Remove(badge);
                for (int i = 0; i < badges.Count; i++) badges[i].Text = $"{i+1:00}";
                if (readers.Count == 0) AddGroup(new("", "", [])); };
        }
        void Populate(JiraTotalGroup[] groups)
        {
            badges.Clear();
            readers.Clear();
            list.Children.Clear();
            foreach (var group in groups) AddGroup(group);
        }
        try { Populate(JiraTotalGroup.Load(account, defaults)); }
        catch (Exception) { Populate(defaults); ShowError("读取配置失败，已载入默认值。"); }
        add.Click += (_, _) => { AddGroup(new("", "", ["count"])); scroll.ScrollToEnd(); };
        reset.Click += (_, _) => Populate(defaults);
        cancel.Click += (_, _) => dialog.Close();
        save.Click += (_, _) =>
        {
            try
            {
                JiraTotalGroup.Save(account, readers.Select(read => read()).ToArray(), columns);
                dialog.DialogResult = true;
            }
            catch (Exception ex) { ShowError(ex.Message); }
        };
        return dialog;
    }

    private async Task UpdateTotals(JiraClient client, string jql, int count)
    {
        _totalsRequest?.Cancel();
        using var request = new CancellationTokenSource();
        _totalsRequest = request;
        _totals.Children.Clear();
        if (_standalone) SetMetrics(null);
        else _totals.Children.Add(ExpandedTabs.Label("正在计算合计…", 12, IslandTheme.Muted));
        try
        {
            var defaults = JiraTotalGroup.VisibleDefaults(_totalFields);
            var groups = _username is null ? defaults : JiraTotalGroup.Load(_username, defaults);
            bool custom = groups.Length != 1 || groups[0].Name.Length > 0 || groups[0].Condition.Length > 0 ||
                !groups[0].Fields.SequenceEqual(JiraTotalGroup.Defaults[0].Fields);
            JiraTotalGroup[] requested = _standalone && custom ? [..groups, JiraTotalGroup.Defaults[0]] : groups;
            var total = await client.TaskTotals(jql, requested, count == 0, request.Token, _totalFields.ToArray());
            if (!request.IsCancellationRequested)
            {
                _totals.Children.Clear();
                if (_standalone) SetMetrics(total[^1]);
                foreach (var line in _standalone && custom ? total.Take(groups.Length) : total.AsEnumerable())
                {
                    var row = new WrapPanel { Margin = new Thickness(0,2,0,2) };
                    var title = ExpandedTabs.Label(line.Title, 13);
                    title.FontWeight = FontWeights.SemiBold;
                    title.Margin = new Thickness(0,4,18,4);
                    if (custom || !_standalone) row.Children.Add(title);
                    if (line.Error != null) row.Children.Add(ExpandedTabs.Label(line.Error, 12, IslandTheme.Alert));
                    foreach (var value in line.Values)
                    {
                        if (_standalone) { row.Children.Add(TotalBadge(value)); continue; }
                        var number = ExpandedTabs.Label($"{value.Number:G29} {value.Unit}".TrimEnd(), 14, "JiraActionBlue");
                        number.FontWeight = FontWeights.SemiBold;
                        number.Margin = new Thickness(6,0,18,0);
                        var label = ExpandedTabs.Label(value.Label, 12, IslandTheme.Muted);
                        label.VerticalAlignment = VerticalAlignment.Center;
                        row.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0,3,0,3), Children = { label, number } });
                    }
                    _totals.Children.Add(row);
                }
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception)
        {
            if (!request.IsCancellationRequested)
            {
                _totals.Children.Clear();
                if (_standalone) SetMetrics(new JiraTotalLine("", [], "合计加载失败"));
                _totals.Children.Add(ExpandedTabs.Label("合计加载失败，重新查询可重试。", 12, IslandTheme.Alert));
            }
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
        _search.IsEnabled = _refresh.IsEnabled = _reset.IsEnabled = !_busy;
        _previous.IsEnabled = !_busy && _startAt > 0;
        _next.IsEnabled = !_busy && _startAt + PageSize < _total;
        _openIssue.IsEnabled = _grid.SelectedItem is JiraTaskRow;
        _addTodo.IsEnabled = TryGetPlannedDay(_grid.SelectedItem as JiraTaskRow, out _);
        _addTodo.ToolTip = _grid.SelectedItem is not JiraTaskRow ? "先选择一条 Jira 任务"
            : _addTodo.IsEnabled ? "按计划开发完成日期加入待办" : "这条任务没有计划开发完成日期";
    }

    private static bool TryGetPlannedDay(JiraTaskRow? row, out DateOnly day) =>
        DateOnly.TryParseExact(row?.DevelopmentDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day);

    private void AddSelectedToTodo()
    {
        if (_grid.SelectedItem is not JiraTaskRow row || !TryGetPlannedDay(row, out var day)) return;
        var result = _addToTodo(row, day);
        _feedback.Text = result switch
        {
            { Saved: true, Day: { } added } => $"已将 {row.Key} 加入 {added:yyyy-MM-dd} 的待办。",
            { AlreadyExists: true, Day: { } existing } => $"{row.Key} 已在 {existing:yyyy-MM-dd} 的待办里。",
            { AlreadyExists: true } => $"{row.Key} 已在待办里。",
            _ => "无法保存待办，请检查本地待办数据。"
        };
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
        ApplyGridTheme(_grid);
        AutomationProperties.SetName(_grid, "Jira 任务单表格");
        ConfigureTaskColumns();
    }

    private void ApplyGridTheme(DataGrid grid)
    {
        grid.SetResourceReference(DataGrid.BackgroundProperty, IslandTheme.BackgroundColor);
        grid.SetResourceReference(DataGrid.ForegroundProperty, IslandTheme.Ink);
        grid.SetResourceReference(DataGrid.BorderBrushProperty, IslandTheme.Edge);
        grid.SetResourceReference(DataGrid.HorizontalGridLinesBrushProperty, IslandTheme.Edge);
        grid.SetResourceReference(DataGrid.RowBackgroundProperty, IslandTheme.BackgroundColor);
        grid.SetResourceReference(DataGrid.AlternatingRowBackgroundProperty, IslandTheme.MessagePanel);
        grid.Resources[typeof(ScrollBar)] = Resources["IslandBidirectionalScrollBar"];
        ScrollViewer.SetHorizontalScrollBarVisibility(grid, ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(grid, ScrollBarVisibility.Auto);
        var header = new Style(typeof(DataGridColumnHeader));
        header.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension(IslandTheme.Tile)));
        header.Setters.Add(new Setter(Control.BorderBrushProperty, new DynamicResourceExtension(IslandTheme.Edge)));
        header.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0, 0, 0, 1)));
        header.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension(IslandTheme.Ink)));
        header.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(7, 5, 7, 5)));
        header.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
        grid.ColumnHeaderStyle = header;
        var cellStyle = new Style(typeof(DataGridCell));
        var selected = new Trigger { Property = DataGridCell.IsSelectedProperty, Value = true };
        selected.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension(IslandTheme.Edge)));
        selected.Setters.Add(new Setter(Control.BorderBrushProperty, new DynamicResourceExtension(IslandTheme.Edge)));
        selected.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension(IslandTheme.Ink)));
        cellStyle.Triggers.Add(selected);
        grid.CellStyle = cellStyle;
    }

    private void ConfigureTaskColumns()
    {
        var cells = new Style(typeof(TextBlock));
        cells.Setters.Add(new Setter(TextBlock.ForegroundProperty, new DynamicResourceExtension(IslandTheme.Ink)));
        cells.Setters.Add(new Setter(TextBlock.MarginProperty, new Thickness(7, 0, 7, 0)));
        cells.Setters.Add(new Setter(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center));
        cells.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
        cells.Setters.Add(new Setter(ToolTipProperty, new Binding(nameof(TextBlock.Text)) { RelativeSource = new RelativeSource(RelativeSourceMode.Self) }));
        (string Title, string Member, double Width)[] columns =
        [
            ("任务单号", nameof(JiraTaskRow.Key), 102), ("主题", nameof(JiraTaskRow.Summary), 280),
            ("状态", nameof(JiraTaskRow.Status), 90), ("计划设计工时", nameof(JiraTaskRow.PlannedDesign), 94),
            ("实际设计工时", nameof(JiraTaskRow.ActualDesign), 94), ("计划开发工时", nameof(JiraTaskRow.PlannedDevelopment), 94),
            ("实际开发工时", nameof(JiraTaskRow.ActualDevelopment), 94), ("经办人", nameof(JiraTaskRow.Assignee), 86),
            ("开发人", nameof(JiraTaskRow.Developer), 86), ("测试人", nameof(JiraTaskRow.Tester), 86),
            ("解决版本", nameof(JiraTaskRow.Versions), 165), ("计划设计完成时间", nameof(JiraTaskRow.DesignDate), 132),
            ("计划开发完成时间", nameof(JiraTaskRow.DevelopmentDate), 132), ("项目", nameof(JiraTaskRow.Project), 96),
            ("问题类型", nameof(JiraTaskRow.Type), 100), ("设计人", nameof(JiraTaskRow.Designer), 100),
            ("计划测试工时", nameof(JiraTaskRow.PlannedTest), 104), ("实际测试工时", nameof(JiraTaskRow.ActualTest), 104)
        ];
        _totalFields.Clear();
        _totalFields.Add(JiraTotalField.FromColumn("count", "任务数", null, true));
        foreach (var pair in columns.Zip(JiraFieldSettings.DefaultColumns))
        {
            var rule = _rules.GetValueOrDefault(pair.Second);
            if (pair.Second != "key")
                _totalFields.Add(JiraTotalField.FromColumn(pair.Second, pair.First.Title, rule?.Type, rule?.Visible != false));
            if (rule?.Visible == false) continue;
            AddColumn(pair.First.Title, pair.First.Member, pair.First.Width, _rules.GetValueOrDefault(pair.Second)?.ColumnDefaultValue);
        }
        foreach (var field in _rules.Values.Where(rule => !JiraFieldSettings.DefaultColumns.Contains(rule.Id)))
        {
            if (field.Id != "count") _totalFields.Add(JiraTotalField.FromColumn(field.Id, field.Name, field.Type, field.Visible));
            if (field.Visible) AddColumn(field.Name, $"Extra[{field.Id}]", 150, field.ColumnDefaultValue);
        }
        if (_grid.Columns.Count == 0) _grid.FrozenColumnCount = 0;

        void AddColumn(string title, string member, double width, string? fallback)
        {
            var binding = new Binding(member) { Converter = string.IsNullOrWhiteSpace(fallback) ? null : new EmptyCellFallback(fallback) };
            if (member == nameof(JiraTaskRow.Status))
            {
                _grid.Columns.Add(StatusColumn(Resources["JiraTaskStatusCell"], width, fallback));
                return;
            }
            var style=cells;
            if (_standalone && member == nameof(JiraTaskRow.Key))
            {
                style=new Style(typeof(TextBlock),cells);
                style.Setters.Add(new Setter(TextBlock.ForegroundProperty,new DynamicResourceExtension("JiraActionBlue")));
                style.Setters.Add(new Setter(TextBlock.FontWeightProperty,FontWeights.SemiBold));
            }
            if (_standalone && title.EndsWith("工时")) { title=title[..^2];width=75; }
            _grid.Columns.Add(new DataGridTextColumn { Header = title, Binding = binding, Width = new DataGridLength(width), ElementStyle = style });
        }
    }

    private static DataGridTemplateColumn StatusColumn(object template, double width, string? fallback = null)
    {
        var status = new FrameworkElementFactory(typeof(ContentControl));
        status.SetBinding(ContentControl.ContentProperty, new Binding { Converter = new StatusCellConverter(fallback) });
        status.SetValue(ContentControl.ContentTemplateProperty, template);
        return new DataGridTemplateColumn { Header = "状态", Width = new DataGridLength(width),
            CellTemplate = new DataTemplate { VisualTree = status } };
    }

    private sealed record StatusCell(string Label, JiraStatusTone Tone, Brush? Accent = null)
    {
        public bool HasAccent => Accent is not null;
    }

    private sealed class StatusCellConverter(string? fallback) : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value switch
            {
                JiraMonthlyHoursRow row => new StatusCell(row.Status, row.StatusTone, row.Status switch
                {
                    "设计已审核" => Brushes.DarkMagenta,
                    "设计完成" => Brushes.DarkSlateBlue,
                    "开发完成" => Brushes.RoyalBlue,
                    "测试完成" => Brushes.Teal,
                    "已解决" => Brushes.SeaGreen,
                    "关闭" => Brushes.DarkSlateGray,
                    _ => null
                }),
                JiraTaskRow row when !string.IsNullOrWhiteSpace(row.Status) => new StatusCell(row.Status, row.StatusTone),
                _ => new StatusCell(fallback ?? "", JiraStatusTone.Neutral)
            };

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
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
        button.SetResourceReference(StyleProperty, primary ? "JiraTaskPrimaryAction" : "JiraTaskAction");
        return button;
    }
}
