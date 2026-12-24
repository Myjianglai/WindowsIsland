using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Automation;
using Island.App.Providers;
using Island.App.Persistence;

namespace Island.App.UI;

internal sealed partial class JiraTasksView
{
    private bool _standalone;
    private readonly TextBlock _sync = DashboardText("●  等待查询", 12);
    private readonly TextBlock _pageNumber = DashboardText("1", 13, true);
    private readonly TextBlock _account = DashboardText("未登录", 13, true);
    private readonly UniformGrid _metrics = new() { Columns = 3, Rows = 1, Margin = new Thickness(-6, 0, -6, 13) };
    private readonly Grid _main = new();
    private readonly DockPanel _detail = new();
    private readonly DockPanel _list = new();
    private readonly List<Button> _sections = [];
    private TextBlock _title = null!;
    private Button _advancedToggle = null!;
    private Grid _advancedContent = null!;
    private int _generation;
    private ScrollViewer _filterArea = null!;
    private JiraTaskRow[] _rows = [];
    private static readonly string[] Sections = ["全部任务", "工时看板", "版本发布", "收藏 JQL"];
    private static readonly string[] MetricBrushes = [IslandTheme.Accent, "JiraActionBlue", "JiraPositiveText", IslandTheme.Muted];

    private static TextBlock DashboardText(string text, double size = 13, bool bold = false)
    {
        var t = new TextBlock
        {
            Text = text,
            FontSize = size,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        t.SetResourceReference(TextBlock.ForegroundProperty, bold ? IslandTheme.Ink : IslandTheme.Muted);
        return t;
    }
    private static Border Card(UIElement child, double pad = 13)
    {
        var b = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(pad), Child = child };
        b.SetResourceReference(Border.BackgroundProperty, IslandTheme.MessagePanel);
        b.SetResourceReference(Border.BorderBrushProperty, IslandTheme.Edge);
        return b;
    }
    private static FrameworkElement Glyph(string data)
    {
        var path = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(data),
            Stretch = Stretch.Uniform,
            Width = 15,
            Height = 15,
            StrokeThickness = 1.3,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };
        path.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, IslandTheme.Muted);
        return path;
    }
    private static StackPanel ActionContent(string label, FrameworkElement icon)
    {
        icon.Margin = new Thickness(0, 0, 7, 0);
        icon.VerticalAlignment = VerticalAlignment.Center;
        if (icon is System.Windows.Shapes.Shape shape) shape.SetBinding(System.Windows.Shapes.Shape.StrokeProperty,
            new System.Windows.Data.Binding("Foreground") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1) });
        return new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center } } };
    }
    private void BeginDashboard(DockPanel header, TextBlock title)
    {
        _title = title; title.Text = "项目任务列表";
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.Margin = new Thickness(0, 0, 12, 0);
        title.MaxWidth = 320;
        SetDock(title, Dock.Left);
        header.Children.Add(title);
        header.Margin = new Thickness(0, 0, 0, 14);
        _sync.SetResourceReference(TextBlock.ForegroundProperty, IslandTheme.Muted);
        _pageNumber.Margin = new Thickness(7, 0, 14, 0);
        SetDock(_metrics, Dock.Top); Children.Add(_metrics);
        SetMetrics(null);
    }
    private void FinishDashboard()
    {
        var rail = new DockPanel { Width = 208 };
        rail.SetResourceReference(BackgroundProperty, "ReleaseRail");
        var mark = Glyph("M1 5 L7 8 L6 5 L14 8");
        mark.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "ReleaseRail");
        var logo = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(10), Child = mark,
            RenderTransformOrigin = new Point(.5, .5), RenderTransform = new RotateTransform(-12),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { ShadowDepth = 3, BlurRadius = 14, Opacity = .23, Color = Color.FromRgb(104, 209, 247) } };
        logo.SetResourceReference(Border.BackgroundProperty, AccentBlue);
        var text = new StackPanel { Margin = new Thickness(11, 0, 0, 0), Children = {
            ReleaseText("Jira 任务列表", IslandTheme.Ink, 16, true),
            ReleaseText("R E L E A S E   C O N T R O L", Muted, 8, true) } };
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(19, 22, 0, 28),
            Children = { logo, text } };
        SetDock(brand, Dock.Top);
        rail.Children.Add(brand);
        var user = new StackPanel { Margin = new Thickness(20, 12, 10, 18), Children = { _account, DashboardText("Jira 工作区", 11) } };
        SetDock(user, Dock.Bottom); rail.Children.Add(user);
        var links = new StackPanel { Margin = new Thickness(9, 0, 9, 0) };
        var icons = new[]{Glyph("M1 4 H3 M6 4 H17 M1 9 H3 M6 9 H17 M1 14 H3 M6 14 H17"), Glyph("M2 2 H16 V16 H2 Z M5 5 V10 M8 5 V8 M11 5 V13 M5 13 H8"),
            Glyph("M3 11 L9 5 Q12 2 16 2 Q16 6 13 9 L7 15 Z M5 14 L2 17 M7 7 H3 L1 10 H4 M10 13 V17 L13 15 V10"),
            Glyph("M9 1 L11.5 6 L17 7 L13 11 L14 17 L9 14 L4 17 L5 11 L1 7 L6.5 6 Z")};
        for (int i = 0; i < Sections.Length; i++)
        {
            int index = i;
            var button = new Button();
            button.SetResourceReference(StyleProperty, "JiraNavigation");
            var content = ActionContent(Sections[i], icons[i]);
            icons[i].Margin = new Thickness(0, 0, 15, 0);
            button.Content = content;
            AutomationProperties.SetName(button, Sections[i]);
            button.Click += (_, _) => SwitchSection(index);
            links.Children.Add(button); _sections.Add(button);
        }
        rail.Children.Add(links);
        var divider = new Border { Child = rail, BorderThickness = new Thickness(0, 0, 1, 0) };
        divider.SetResourceReference(Border.BorderBrushProperty, IslandTheme.Edge);
        SetDock(divider, Dock.Left);
        foreach (var item in Children.Cast<UIElement>().ToArray()) { Children.Remove(item); _list.Children.Add(item); }
        var table = new DockPanel();
        var label = DashboardText("任务明细", 14, true); label.Margin = new Thickness(13, 9, 18, 9);
        _feedback.MaxHeight = 36;
        _feedback.TextTrimming = TextTrimming.CharacterEllipsis;
        _feedback.SetBinding(ToolTipProperty, new System.Windows.Data.Binding("Text") { Source = _feedback });
        var tableTitle = new DockPanel { Children = { label, _feedback } };
        SetDock(tableTitle, Dock.Top);
        table.Children.Add(tableTitle);
        _grid.BorderThickness = new Thickness(0); _grid.RowHeight = 32; _grid.ColumnHeaderHeight = 32;
        _grid.SetResourceReference(DataGrid.RowBackgroundProperty, IslandTheme.MessagePanel);
        _grid.SetResourceReference(DataGrid.BackgroundProperty, IslandTheme.MessagePanel);
        table.Children.Add(_grid);
        var frame = Card(table, 0); frame.Padding = new Thickness(1, 0, 1, 5); _list.Children.Add(frame);
        _main.Children.Add(_list); _main.Children.Add(_detail);
        _main.Margin = new Thickness(18, 14, 12, 10);
        var compactNav = new WrapPanel { Margin = new Thickness(12, 4, 0, 0), Visibility = Visibility.Collapsed };
        for (int i = 0; i < Sections.Length; i++) { int n = i; compactNav.Children.Add(Command(Sections[n], () => SwitchSection(n))); }
        SetDock(compactNav, Dock.Top);
        Children.Add(divider); Children.Add(compactNav); Children.Add(_main);
        SizeChanged += (_, _) =>
        {
            divider.Visibility = ActualWidth < 980 ? Visibility.Collapsed : Visibility.Visible;
            compactNav.Visibility = ActualWidth < 980 ? Visibility.Visible : Visibility.Collapsed;
            _metrics.Visibility = ActualHeight < 620 || ActualWidth < 720 ? Visibility.Collapsed : Visibility.Visible;
            _sync.Visibility = ActualWidth < 800 ? Visibility.Collapsed : Visibility.Visible;
            var available = ActualWidth - (ActualWidth < 980 ? 30 : 239);
            _title.MaxWidth = Math.Max(120, Math.Min(320, available - (ActualWidth < 800 ? 330 : 450)));
        };
        SwitchSection(0);
    }
    private void ShowDashboardPage(JiraTaskRow[] rows, int offset)
    {
        _rows = rows;
        _account.Text = _username ?? "Jira";
        _title.Text = (rows.Select(x => x.Project).Distinct().ToArray() is [var p] && !string.IsNullOrWhiteSpace(p) ? p + " " : "") + "项目任务列表";
        _sync.SetResourceReference(TextBlock.ForegroundProperty, "JiraPositiveText");
        _sync.Text = "●  已同步  " + DateTime.Now.ToString("HH:mm");
        _pageNumber.Text = (offset / PageSize + 1).ToString();
        if (offset > 0) SetMetrics(_lastMetrics);
    }
    private JiraTotalLine? _lastMetrics;
    private void SetMetrics(JiraTotalLine? totals)
    {
        _lastMetrics = totals;
        _metrics.Children.Clear();
        for (int i = 0; i < 3; i++)
        {
            var color = MetricBrushes[i];
            var value = totals?.Values.ElementAtOrDefault(i);
            var number = DashboardText(value == null ? totals == null ? "…" : "—" : $"{value.Number:0.##} h", 23, true);
            number.Margin = new Thickness(0, 2, 0, 1);
            var data = _rows.Select(x => Hours(x, i)).ToArray();
            var note = DashboardText(totals?.Error ?? $"全部结果 · {_total} 个任务", 12);
            var text = new StackPanel { Children = { DashboardText(JiraTotalGroup.Labels[i] + "工时"), number, note } };
            var chart = new Grid { Width = 108, HorizontalAlignment = HorizontalAlignment.Right, ToolTip = "本页任务按查询顺序的计划工时分布" };
            var dot = new Border
            {
                Width = 12,
                Height = 12,
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(3),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top
            };
            dot.SetResourceReference(Border.BorderBrushProperty, color);
            chart.Children.Add(dot);
            if (data.Length > 1 && data.Max() > 0)
            {
                var max = data.Max();
                var plot = new System.Windows.Shapes.Polyline { StrokeThickness = 1.7, Height = 33, VerticalAlignment = VerticalAlignment.Bottom };
                for (int n = 0; n < data.Length; n++) plot.Points.Add(new Point(2 + 102d * n / (data.Length - 1), 30 - 27 * (double)(data[n] / max)));
                plot.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, color);
                chart.Children.Add(plot);
            }
            var card = Card(new Grid { Children = { text, chart } });
            card.SizeChanged += (_, e) => chart.Visibility = e.NewSize.Width < 253 ? Visibility.Collapsed : Visibility.Visible;
            card.Margin = new Thickness(6, 0, 6, 0);
            _metrics.Children.Add(card);
        }
    }
    private static decimal Hours(JiraTaskRow task, int field)
    {
        var value = field switch { 0 => task.PlannedDevelopment, 1 => task.PlannedDesign, 2 => task.PlannedTest, 3 => task.ActualDevelopment, 4 => task.ActualDesign, _ => task.ActualTest };
        return decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var hours) ? hours : 0;
    }
    private static decimal Planned(JiraTaskRow task) => Hours(task, 0) + Hours(task, 1) + Hours(task, 2);
    private static decimal Actual(JiraTaskRow task) => Hours(task, 3) + Hours(task, 4) + Hours(task, 5);
    private static Button Command(string text, Action onClick, bool primary = false)
    {
        var b = Button(text, primary);
        b.Click += (_, _) => onClick();
        return b;
    }
    private static ScrollViewer Scroll(UIElement child) => new() { Content = child, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private static Border Meter(double percent, string brushKey)
    {
        var bar = new Border { CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left };
        bar.SetResourceReference(Border.BackgroundProperty, brushKey);
        var track = new Border { Height = 6, CornerRadius = new CornerRadius(3), Child = bar, Margin = new Thickness(0, 7, 0, 8) };
        track.SetResourceReference(Border.BackgroundProperty, IslandTheme.Edge);
        track.SizeChanged += (_, e) => bar.Width = Math.Clamp(percent, 0, 100) * e.NewSize.Width / 100;
        return track;
    }
    private sealed record ReleaseRefresh(JiraLoadingPanel Panel, Action<ReleaseSnapshot> Apply);
    private ReleaseRefresh? _releaseRefresh;

    private void SwitchSection(int index)
    {
        _releaseRefresh = null;
        if (index != 2)
        {
            _releaseTab = -1;
            _releaseSnapshots.Clear();
        }
        int generation = ++_generation;
        for (int i = 0; i < _sections.Count; i++) _sections[i].Tag = i == index ? "active" : null;
        _list.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        _detail.Visibility = index == 0 ? Visibility.Collapsed : Visibility.Visible;
        _detail.Children.Clear();
        _main.Margin = index == 2 ? new Thickness(31, 27, 24, 14) : new Thickness(18, 14, 12, 10);
        if (index == 0) return;
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        var buttons = new WrapPanel(); SetDock(buttons, Dock.Right); top.Children.Add(buttons);
        var heading = new StackPanel();
        if (index == 2)
        {
            buttons.VerticalAlignment = VerticalAlignment.Top;
            buttons.Margin = new Thickness(0, 4, 0, 0);
            var kicker = ReleaseText("  R E L E A S E   O P E R A T I O N S", "ReleaseMuted", 9, true);
            heading.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Height = 14,
                Children = { ReleaseDot(), kicker } });
            heading.Children.Add(ReleaseText(Sections[index], IslandTheme.Ink, 28, true));
            top.Margin = new Thickness(0, 0, 0, 6);
        }
        else
        {
            buttons.Children.Add(Command("刷新", () => SwitchSection(index)));
            heading.Children.Add(DashboardText(Sections[index], 20, true));
        }
        top.Children.Add(heading); SetDock(top, Dock.Top); _detail.Children.Add(top);
        if (index == 3) { ShowSaved(buttons); return; }
        var info = DashboardText("正在读取全部匹配任务…"); SetDock(info, Dock.Top);
        info.Margin = new Thickness(0, 0, 0, index == 2 ? 18 : 12); _detail.Children.Add(info);
        var host = new Border();
        var filters = new WrapPanel { Margin = new Thickness(0, 0, 0, 14) };
        SetDock(filters, Dock.Top); _detail.Children.Add(filters);
        var panel = index == 2 ? new JiraLoadingPanel().Wrap(host) : Loading;
        _detail.Children.Add(index == 2 ? panel : host);
        if (index == 2)
        {
            Button refresh = null!;
            refresh = ReleaseAction("刷新数据", "M2 8 A7 7 0 0 1 15 5 L16 7 M16 2 V7 H11 M16 10 A7 7 0 0 1 3 13 L2 11 M2 16 V11 H7", () => _ = Load(true), false);
            buttons.Children.Add(refresh);
            async Task Load(bool reload)
            {
                if (generation != _generation || _closed) return;
                refresh.IsEnabled = false;
                var target = _releaseRefresh;
                try
                {
                    await LoadAnalysis(index, generation, host, info, filters, buttons, reload, target?.Panel ?? panel, target?.Apply);
                }
                finally { refresh.IsEnabled = true; }
            }
            _ = Load(false);
        }
        else _ = LoadAnalysis(index, generation, host, info, filters, buttons, false, panel);
    }
    private async Task LoadAnalysis(int index, int generation, Border host, TextBlock info, WrapPanel filters, WrapPanel actions,
        bool refresh, JiraLoadingPanel panel, Action<ReleaseSnapshot>? update = null)
    {
        void Notice(string message, string detail)
        {
            filters.Children.Clear();
            filters.Visibility = Visibility.Visible;
            var notice = DashboardText(message, 11);
            notice.ToolTip = detail;
            filters.Children.Add(notice);
        }
        void ShowLocal(string reason)
        {
            if (_closed || generation != _generation) return;
            if (update != null) { Notice(reason, reason); return; }
            info.Text = reason;
            info.ToolTip = reason;
            if (index != 2 || host.Child != null || _username is not { } login) return;
            try
            {
                var local = LocalDataStore.ReadProtected<Dictionary<string, Plan[]>>(PlanFile)?.GetValueOrDefault(login);
                if (local is not { Length: > 0 }) return;
                RenderReleases([], host, info, filters, actions, login, "", local);
                Notice(reason, reason);
            }
            catch (Exception error) { info.Text = reason + " · " + error.Message; }
        }
        int tab = _releaseTab;
        if (index == 2 && !refresh && _releaseSnapshots.TryGetValue(tab, out var cached))
        {
            RenderReleases(cached.Rows, host, info, filters, actions, cached.User, cached.Query, cached.Plans);
            return;
        }
        using var loading = panel.Begin($"正在加载{Sections[index]}", "读取全部匹配的任务");
        if (index == 2) filters.Visibility = Visibility.Collapsed;
        if (index == 2 && tab is 2 or 3)
        {
            try
            {
                string account = _username ?? await new JiraClient().CurrentUsername();
                if (_closed || generation != _generation) return;
                if (tab == 3 || (!refresh && !ReadReleaseFilters(account).GetValueOrDefault(2, ReleaseCriteria.Empty).HasPeople))
                {
                    var local = LocalDataStore.ReadProtected<Dictionary<string, Plan[]>>(PlanFile)?.GetValueOrDefault(account) ?? [];
                    var localSnapshot = new ReleaseSnapshot([], local, account, "", DateTime.Now);
                    if (tab == 3) _releaseSnapshots[tab] = localSnapshot;
                    if (update != null) update(localSnapshot);
                    else RenderReleases([], host, info, filters, actions, account, "", local);
                    return;
                }
            }
            catch (Exception ex) { ShowLocal("读取本机排期失败 · " + ex.Message); return; }
        }
        var query = _appliedJql;
        if (_busy || (query == null && index != 2)) { ShowLocal("请先在全部任务中完成查询，再点击刷新。"); return; }
        bool Stale() => _closed || generation != _generation;
        try
        {
            var client = new JiraClient();
            var currentUser = index == 2 ? await client.CurrentUsername() : "";
            if (Stale()) return;
            Plan[] plans = index == 2
                ? LocalDataStore.ReadProtected<Dictionary<string, Plan[]>>(PlanFile)?.GetValueOrDefault(_username ?? currentUser) ?? []
                : [];
            if (index == 2 && (tab < 0 || (tab == 0 && plans.Length == 0))) tab = _releaseTab = 1;
            string scope = "";
            if (index == 2 && tab == 1) scope = JiraTaskFilter.MyReleaseTasks;
            if (index == 2 && tab == 2)
            {
                var criteria = ReadReleaseFilters(_username ?? currentUser).GetValueOrDefault(tab, ReleaseCriteria.Empty);
                scope = JiraTaskFilter.OtherReleaseTasks(ReleasePeople(criteria.Developer), ReleasePeople(criteria.Tester));
            }
            if (query == null && plans.Length == 0) { ShowLocal("请先在全部任务中完成查询，再点击刷新。"); return; }
            var rows = new List<JiraTaskRow>();
            var warnings = new List<string>();
            if (query != null)
            {
                try
                {
                    if (index == 2 && tab == 2 && _appliedBasic is { } others)
                        query = await client.TaskJql(others.ForOtherReleaseTasks());
                    else if (index == 2 && _appliedBasic is { } basic && basic.Developer.Any(d =>
                        string.Equals(d, currentUser, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(d, _username, StringComparison.OrdinalIgnoreCase)))
                        query = await client.TaskJql(basic, includeTesting: true);
                    if (scope.Length > 0) query = JiraTotalGroup.Combine(query, scope);
                    while (!Stale())
                    {
                        var page = await client.SearchTasks(query, rows.Count, PageSize, index == 2 ? ["customfield_10204"] : null);
                        if (Stale()) return;
                        rows.AddRange(page.Tasks);
                        if (update == null) info.Text = $"正在加载 {rows.Count} / {page.Total}";
                        loading.Report($"已读取 {rows.Count} / {page.Total} 张任务单");
                        if (rows.Count >= page.Total) break;
                        if (page.Tasks.Length == 0) throw new InvalidOperationException("结果已变化，请刷新后重试。");
                    }
                }
                catch (Exception ex) when (plans.Length > 0) { warnings.Add("全部任务读取失败 · " + ex.Message); }
            }
            if (Stale()) return;
            if (index != 2)
            {
                RenderAnalysis(rows.DistinctBy(r => r.Key).ToArray(), host, info, filters, actions);
                return;
            }

            var planned = new List<JiraTaskRow>();
            foreach (var plan in plans.Where(p => p.Released != true))
            {
                if (Stale()) return;
                string label = $"{plan.Project} · {plan.Version}";
                loading.Report($"正在读取版本工单  {label}");
                try { planned.AddRange(await client.ReleaseTasks(plan.Project, plan.Version, Stale, scope)); }
                catch (Exception ex) { warnings.Add(label + " 读取失败 · " + ex.Message); }
            }
            if (Stale()) return;
            var tasks = planned.Concat(rows).DistinctBy(r => r.Key).ToArray();
            string description = query ?? "按本机版本查询";
            var snapshot = new ReleaseSnapshot(tasks, plans, currentUser, description, DateTime.Now);
            if (warnings.Count == 0)
                _releaseSnapshots[tab] = snapshot;
            else
                _releaseSnapshots.Remove(tab);
            if (update != null) update(snapshot);
            else RenderReleases(tasks, host, info, filters, actions, currentUser, description, plans);
            if (warnings.Count > 0) Notice(warnings[0], string.Join(Environment.NewLine, warnings));
        }
        catch (Exception ex) { ShowLocal("读取失败 · " + ex.Message); }
    }
    private void RenderAnalysis(JiraTaskRow[] rows, Border host, TextBlock info, WrapPanel filters, WrapPanel actions)
    {
        var search = QueryInput("搜索任务单号或主题"); search.Width = 200; search.Margin = new Thickness(0, 0, 8, 0);
        ComboBox Choice(string name, IEnumerable<string> values)
        {
            var box = QueryChoice(name); box.ItemsSource = values.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().Order().Prepend(name).ToArray();
            box.DisplayMemberPath = ""; box.SelectedIndex = 0; box.Width = 152; box.MinWidth = 0; box.Margin = new Thickness(0, 0, 8, 0);
            filters.Children.Add(box);
            return box;
        }
        static string[] Versions(JiraTaskRow t) => t.Releases.Length > 0 ? t.Releases.Select(r => r.Name).Distinct().ToArray() : string.IsNullOrWhiteSpace(t.Versions) ? ["未指定版本"] : t.Versions.Split('、');
        var project = Choice("全部项目", rows.Select(t => t.Project));
        var version = Choice("全部版本", rows.SelectMany(Versions));
        var person = Choice("全部人员", rows.SelectMany(t => new[] { t.Developer, t.Assignee, t.Tester, t.Designer }));
        filters.Children.Add(search);
        var grouping = Choice("按阶段分组", ["按经办人分组"]);

        bool sorted = false;
        JiraTaskRow[] visible = [];
        void Render()
        {
            var matches = rows.Where(t => (project.SelectedIndex == 0 || t.Project == (string)project.SelectedItem)
                && (version.SelectedIndex == 0 || Versions(t).Contains((string)version.SelectedItem))
                && (person.SelectedIndex == 0 || new[] { t.Developer, t.Assignee, t.Tester, t.Designer }.Contains((string)person.SelectedItem))
                && (t.Key + " " + t.Summary).Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase));
            visible = (sorted ? matches.OrderByDescending(Planned) : matches).ToArray();
            var planned = visible.Sum(Planned); var actual = visible.Sum(Actual);
            int done = visible.Count(t => t.StatusTone == JiraStatusTone.Complete);
            info.Text = $"沿用全部任务查询   ·   {visible.Length} 个任务     总计划  {planned:0.##} h     总实际  {actual:0.##} h     已完成  {done} / {visible.Length}";
            info.ToolTip = _appliedJql;
            if (visible.Length == 0) { host.Child = DashboardText("没有匹配的任务。"); return; }
            var lanes = new StackPanel { Orientation = Orientation.Horizontal };
            void Lane(string name, JiraTaskRow[] tasks, string color)
            {
                var panel = new DockPanel();
                var header = new StackPanel
                {
                    Margin = new Thickness(11),
                    Children ={DashboardText(name,15,true),
                    DashboardText($"{tasks.Length} 个任务 · 计划 {tasks.Sum(Planned):0.##} h · 实际 {tasks.Sum(Actual):0.##} h",11)}
                };
                var head = new Border { Child = header, BorderThickness = new Thickness(0, 4, 0, 0) };
                head.SetResourceReference(Border.BorderBrushProperty, color);
                head.SetResourceReference(Border.BackgroundProperty, IslandTheme.Tile);
                SetDock(head, Dock.Top); panel.Children.Add(head);
                var items = new StackPanel { Margin = new Thickness(8) };
                foreach (var t in tasks)
                {
                    var p = Planned(t); var a = Actual(t);
                    var text = new StackPanel
                    {
                        Children ={DashboardText(t.Key+"    ·    "+t.Status,11),DashboardText(t.Summary,13,true),
                        DashboardText($"计划 {p:0.##} h   /   实际 {a:0.##} h",12),Meter(p==0?0:(double)(a/p*100),color),
                        DashboardText($"开发 {t.Developer}    经办 {t.Assignee}",11)}
                    };
                    var item = Card(text, 11); item.SetResourceReference(Border.BackgroundProperty, IslandTheme.MessageCard); item.Margin = new Thickness(0, 0, 0, 9);
                    item.ToolTip = t.Summary + "\n点击在 Jira 打开"; item.Cursor = System.Windows.Input.Cursors.Hand;
                    item.MouseLeftButtonUp += (_, _) => OpenTask(t);
                    items.Children.Add(item);
                }
                panel.Children.Add(Scroll(items));
                var lane = Card(panel, 0); lane.Width = Math.Max(252, (host.ActualWidth - 40) / 4); lane.Margin = new Thickness(0, 0, 10, 0); lanes.Children.Add(lane);
            }
            if (grouping.SelectedIndex == 1)
            {
                foreach (var group in visible.GroupBy(t => string.IsNullOrWhiteSpace(t.Assignee) ? "未分配" : t.Assignee)) Lane(group.Key, group.ToArray(), IslandTheme.Accent);
            }
            else
            {
                string[] labels = ["设计中", "开发中", "测试中", "已完成"];
                string[] colors = [IslandTheme.Accent, "JiraActionBlue", "JiraInProgressText", "JiraPositiveText"];
                for (int n = 0; n < 4; n++) Lane(labels[n], visible.Where(t => Stage(t) == n).ToArray(), colors[n]);
            }
            var laneScroll = new ScrollViewer { Content = lanes, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
            laneScroll.Resources[typeof(ScrollBar)] = Resources["IslandBidirectionalScrollBar"];
            laneScroll.SizeChanged += (_, e) => { foreach (Border lane in lanes.Children) lane.Width = Math.Max(252, (e.NewSize.Width - 42) / 4); };
            host.Child = laneScroll;
        }
        var order = Button("按计划工时排序"); order.Click += (_, _) => { sorted = !sorted; order.Content = sorted ? "恢复原顺序" : "按计划工时排序"; Render(); };
        actions.Children.Add(Command("导出工时报表", () => ExportReport(visible, info)));
        foreach (var box in new[] { project, version, person, grouping }) box.SelectionChanged += (_, _) => Render();
        search.TextChanged += (_, _) => Render();
        Render();
    }
    private static int Stage(JiraTaskRow t) => t.StatusTone == JiraStatusTone.Complete ? 3 :
        t.Status.Contains("测试") || t.Status.Contains("验证") || t.Status.Contains("验收") ? 2 :
        t.Status.Contains("设计") || t.Status.Contains("需求") || t.Status == "开始" ? 0 : 1;
    private void OpenTask(JiraTaskRow task)
    {
        try { Process.Start(new ProcessStartInfo(JiraClient.Site + "/browse/" + Uri.EscapeDataString(task.Key)) { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show(ex.Message, "无法打开 Jira"); }
    }
    private void ExportReport(JiraTaskRow[] tasks, TextBlock info)
    {
        var save = new Microsoft.Win32.SaveFileDialog { Filter = "CSV 文件|*.csv", FileName = "Jira-工时-" + DateTime.Today.ToString("yyyyMMdd") };
        if (save.ShowDialog(Window.GetWindow(this)) != true) return;
        static string Quote(string val)
        {
            if (val.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@') val = "'" + val;
            return "\"" + val.Replace("\"", "\"\"") + "\"";
        }
        try
        {
            var lines = tasks.Select(t => string.Join(",", new[] { t.Key, t.Summary, t.Status, t.Assignee, t.Versions, t.PlannedDesign, t.ActualDesign, t.PlannedDevelopment, t.ActualDevelopment, t.PlannedTest, t.ActualTest }.Select(Quote)));
            System.IO.File.WriteAllLines(save.FileName, lines.Prepend("任务单号,主题,状态,经办人,解决版本,计划设计,实际设计,计划开发,实际开发,计划测试,实际测试"), new System.Text.UTF8Encoding(true));
        }
        catch (Exception ex) { info.Text = ex.Message; }
    }
    private void ShowSaved(WrapPanel actions)
    {
        try
        {
            var account = (JiraCredentials.Load() ?? throw new InvalidOperationException("请先在设置中登录 Jira。")).Username;
            var entries = LocalDataStore.ReadProtected<SavedQuery[]>(QueryFile(account)) ?? [];
            RenderSaved(actions, account, entries);
        }
        catch (Exception ex) { _detail.Children.Add(DashboardText(ex.Message)); }
    }

    private void RenderSaved(WrapPanel actions, string account, SavedQuery[] entries)
    {
        var message = DashboardText("本机收藏 · 可在高级 JQL 中导入 Jira 过滤器");
        message.Margin = new Thickness(0, 10, 0, 0); SetDock(message, Dock.Bottom); _detail.Children.Add(message);
        var search = QueryInput("搜索收藏的 JQL、名称或分类"); search.Width = 295; search.Margin = new Thickness(0, 0, 12, 0);
        var category = QueryChoice("分类"); category.DisplayMemberPath = ""; category.Width = 155;
        var sort = QueryChoice("排序"); sort.DisplayMemberPath = ""; sort.ItemsSource = new[] { "最近保存", "使用次数", "名称排序" }; sort.SelectedIndex = 0;
        sort.Width = 130; sort.Margin = new Thickness(10, 0, 0, 0);
        var filters = new WrapPanel { Children = { search, category, sort }, Margin = new Thickness(0, 0, 0, 13) };
        SetDock(filters, Dock.Top); _detail.Children.Add(filters);
        var list = new StackPanel(); _detail.Children.Add(Scroll(list));
        void Edit(SavedQuery? q)
        {
            SwitchSection(0);
            if (_advancedContent.Visibility != Visibility.Visible) _advancedToggle.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            _filterArea.Visibility = Visibility.Visible;
            _filterArea.ScrollToTop();
            _queryName.Text = q?.Name ?? ""; _jql.Text = q?.Jql ?? "";
        }
        actions.Children.Add(Command("＋ 新建 JQL 查询", () => Edit(null), true));
        try
        {
            string file = QueryFile(account);
            SavedQuery[] Read() => LocalDataStore.ReadProtected<SavedQuery[]>(file) ?? [];
            void Save(SavedQuery original, SavedQuery? next)
            {
                var current = Read();
                if (!current.Contains(original)) throw new InvalidOperationException("收藏已变更，请刷新。");
                LocalDataStore.WriteProtected(file, current.Where(q => q != original).Concat(next is null ? [] : new[] { next }).ToArray());
            }
            var tools = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            SetDock(tools, Dock.Bottom); _detail.Children.Insert(_detail.Children.Count - 1, tools);
            tools.Children.Add(Command("导入 JQL", () =>
            {
                var picker = new Microsoft.Win32.OpenFileDialog { Filter = "JQL 收藏配置|*.json" };
                if (picker.ShowDialog(Window.GetWindow(this)) != true) return;
                try
                {
                    if (new System.IO.FileInfo(picker.FileName).Length > 2000000) throw new ArgumentException("配置文件过大。");
                    var imported = System.Text.Json.JsonSerializer.Deserialize<SavedQuery[]>(System.IO.File.ReadAllText(picker.FileName))
                        ?? throw new ArgumentException("配置为空。");
                    var merged = Read().ToList();
                    foreach (var item in imported)
                    {
                        if (item?.Name is not { Length: > 0 and <= 80 } || string.IsNullOrWhiteSpace(item.Name) || item.Category is not { Length: <= 32 })
                            throw new ArgumentException("名称或分类无效。");
                        string jql = JiraQueryText.Validate(item.Jql);
                        if (merged.Any(x => x.Name.Equals(item.Name, StringComparison.OrdinalIgnoreCase))) continue;
                        merged.Add(item with { Jql = jql, Uses = 0 });
                    }
                    if (merged.Count > 30) throw new ArgumentException("每个账号最多保存 30 条查询。");
                    if (merged.Count == entries.Length) { message.Text = "没有新增查询，已跳过同名项。"; return; }
                    LocalDataStore.WriteProtected(file, merged.ToArray());
                    SwitchSection(3);
                }
                catch (Exception ex) { message.Text = ex.Message; }
            }));
            tools.Children.Add(Command("导出配置", () =>
            {
                var picker = new Microsoft.Win32.SaveFileDialog { Filter = "JQL 收藏配置|*.json", FileName = "Jira-JQL.json" };
                if (picker.ShowDialog(Window.GetWindow(this)) != true) return;
                try
                {
                    System.IO.File.WriteAllText(picker.FileName, System.Text.Json.JsonSerializer.Serialize(Read(), new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
                    message.Text = "本机收藏已导出。";
                }
                catch (Exception ex) { message.Text = ex.Message; }
            }));
            category.ItemsSource = entries.Select(q => q.Category).Distinct().Prepend("全部收藏").ToArray(); category.SelectedIndex = 0;
            void Render()
            {
                list.Children.Clear();
                var filtered = entries.Where(q => (category.SelectedIndex == 0 || q.Category == (string)category.SelectedItem)
                    && (q.Name + " " + q.Jql + " " + q.Category).Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase));
                var ordered = sort.SelectedIndex switch { 1 => filtered.OrderByDescending(q => q.Uses), 2 => filtered.OrderBy(q => q.Name), _ => filtered.Reverse() };
                foreach (var q in ordered)
                {
                    var text = new StackPanel();
                    var title = DashboardText("", 15, true);
                    var star = new System.Windows.Documents.Run("★   ");
                    star.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "JiraInProgressText");
                    title.Inlines.Add(star);
                    title.Inlines.Add(q.Name); title.Margin = new Thickness(0, 0, 0, 8); text.Children.Add(title);
                    var code = DashboardText(q.Jql, 13); code.FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"); code.ToolTip = q.Jql;
                    var face = Card(code, 8); face.SetResourceReference(Border.BackgroundProperty, IslandTheme.BackgroundColor); text.Children.Add(face);
                    var group = QueryInput("分类"); group.Width = 120; group.Text = q.Category; group.MaxLength = 32;
                    void Guard(Action action) { try { action(); } catch (Exception ex) { message.Text = ex.Message; } }
                    var apply = Command("保存分类", () => Guard(() => { Save(q, q with { Category = string.IsNullOrWhiteSpace(group.Text) ? "未分类" : group.Text.Trim() }); SwitchSection(3); }));
                    var meta = new WrapPanel { Margin = new Thickness(0, 7, 0, 0), Children = { group, apply, DashboardText($"运行 {q.Uses} 次", 12) } }; text.Children.Add(meta);
                    var buttons = new UniformGrid { Columns = 2, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
                    buttons.Children.Add(Command("运行查询", () => Guard(() =>
                    {
                        if (JiraCredentials.Load()?.Username != account) throw new InvalidOperationException("账号已变更，请刷新。");
                        if (_busy) { message.Text = "请等待当前查询结束。"; return; }
                        Save(q, q with { Uses = q.Uses + 1 }); Edit(q); _ = Search();
                    }), true));
                    buttons.Children.Add(Command("编辑", () => Edit(q)));
                    buttons.Children.Add(Command("取消收藏", () => Guard(() =>
                    {
                        if (MessageBox.Show(Window.GetWindow(this), "从本机移除「" + q.Name + "」？", "取消收藏", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
                        Save(q, null); SwitchSection(3);
                    })));
                    buttons.Children.Add(Command("复制", () => Guard(() => { Clipboard.SetText(q.Jql); message.Text = "已复制 JQL"; })));
                    foreach (Button b in buttons.Children) b.Margin = new Thickness(3);
                    SetDock(buttons, Dock.Right);
                    var card = Card(new DockPanel { Children = { buttons, text } }); card.Margin = new Thickness(0, 0, 0, 10); list.Children.Add(card);
                }
                if (list.Children.Count == 0) list.Children.Add(Card(DashboardText(entries.Length == 0 ? "暂无本机收藏，点击右上角新建 JQL 查询。" : "没有匹配的收藏。")));
            }
            category.SelectionChanged += (_, _) => Render(); sort.SelectionChanged += (_, _) => Render(); search.TextChanged += (_, _) => Render(); Render();
        }
        catch (Exception ex) { message.Text = ex.Message; }
    }
    internal static Border TotalBadge(JiraTotalValue value)
    {
        int n = Array.IndexOf(JiraTotalGroup.Labels, value.Label);
        int kind = value.Label == "合计工时" ? 4 : n < 0 || n == 6 ? 3 : n % 3;
        var color = kind == 4 ? IslandTheme.Accent : MetricBrushes[kind];
        var icon = Glyph(kind switch
        {
            0 => "M9 1 Q14 6 14 11 A6 6 0 1 1 3 8 L6 10 Q5 6 9 1 Z",
            1 => "M1 6 L5 2 H13 L17 6 L9 16 Z M1 6 H17 M6 6 L9 16 L12 6 M6 6 L9 2 L12 6",
            2 => "M6 2 H12 M7 2 V7 L2 16 H16 L11 7 V2 M5 11 H13",
            4 => "M15 3 H4 L10 9 L4 15 H15",
            _ => "M3 4 H15 M3 9 H15 M3 14 H15"
        });
        icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, color); icon.Width = icon.Height = 13;
        var label = DashboardText("  " + value.Label + "  ", 12);
        var number = DashboardText($"{value.Number:G29} {value.Unit}", 13, true);
        number.SetResourceReference(TextBlock.ForegroundProperty, color);
        var badge = new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(9, 4, 9, 4),
            Margin = new Thickness(0, 2, 8, 2),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, label, number } }
        };
        badge.SetResourceReference(Border.BackgroundProperty, IslandTheme.Tile);
        return badge;
    }
}
