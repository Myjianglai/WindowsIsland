using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Island.App.Persistence;
using Island.App.Providers;

namespace Island.App.UI;

internal sealed partial class JiraTasksView
{
    private int _releaseTab = -1;
    private sealed record ReleaseSnapshot(JiraTaskRow[] Rows, Plan[] Plans, string User, string Query, DateTime Updated)
    {
        public int? Count { get; set; }
    }
    private readonly Dictionary<int, ReleaseSnapshot> _releaseSnapshots = new();
    private static Dictionary<int, ReleaseCriteria> ReadReleaseFilters(string account) =>
        LocalDataStore.ReadProtected<Dictionary<int, ReleaseCriteria>>("release-" + QueryFile(account)) ?? new();
    private static readonly string[] ReleaseStates = ["未发布", "已发布", "已过期"];
    private const string PlanFile = "jira-release-plans.dat";
    private const string Blue = "JiraActionBlue", Green = "ReleaseGreen", Amber = "ReleaseYellow", Red = "ReleaseRed";
    private sealed record Plan(string Project, string Version, string Customer, DateTime? Acceptance, DateTime? Publish, bool? Released, string ProjectName = "", string Description = "", bool Expired = false);
    private sealed record Batch(Plan Data, JiraTaskRow[] Tasks)
    {
        public int? Days => (Data.Publish - DateTime.Today)?.Days;
        public string Tone => State switch { "已发布" => Green, "已过期" => Red, _ => AccentBlue };
        public string State => Data.Released == true ? "已发布" : Data.Expired || Days < 0 ? "已过期" : "未发布";
    }

    private static TextBlock ReleaseText(string value, string color = IslandTheme.Ink, double size = 12, bool bold = false)
    {
        var label = DashboardText(value, size, bold);
        label.SetResourceReference(TextBlock.ForegroundProperty, color);
        if (bold) label.FontWeight = FontWeights.Bold;
        label.ToolTip = value;
        return label;
    }

    private const string AccentBlue = "ReleaseAccent", Muted = "ReleaseMuted", Edge = "ReleaseEdge";
    private static Border ReleaseDot()
    {
        var dot = new Border { Width = 5, Height = 5, CornerRadius = new CornerRadius(3),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { ShadowDepth = 0, BlurRadius = 8, Color = Color.FromRgb(104, 209, 247) } };
        dot.SetResourceReference(Border.BackgroundProperty, AccentBlue);
        return dot;
    }

    private static Button ReleaseAction(string title, string path, Action click, bool primary)
    {
        var button = Command(title, click);
        var icon = Glyph(path);
        icon.Width = icon.Height = 12;
        button.Content = ActionContent(title, icon);
        button.Width = 99;
        button.Margin = new Thickness(10, 0, 0, 0);
        button.FontSize = 12;
        button.Height = 34;
        button.SetResourceReference(Control.BackgroundProperty, primary ? Blue : "ReleaseSelected");
        button.SetResourceReference(Control.BorderBrushProperty, primary ? Blue : "JiraPrimaryBlue");
        if (primary) button.SetResourceReference(Control.ForegroundProperty, IslandTheme.BackgroundColor);
        else button.Foreground = Brushes.White;
        return button;
    }

    private static Border Tint(FrameworkElement content, string tone, double radius, double opacity = .12)
    {
        var back = new Border { CornerRadius = new CornerRadius(radius), Opacity = opacity };
        back.SetResourceReference(Border.BackgroundProperty, tone);
        return new Border { Child = new Grid { Children = { back, content } }, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left };
    }

    private static Border TagLabel(string value, string tone, double radius = 5)
    {
        var label = ReleaseText(value, tone, 11, tone == AccentBlue);
        label.Margin = new Thickness(7, 0, 7, 0);
        label.TextAlignment = TextAlignment.Center;
        var badge = Tint(label, tone, radius);
        badge.Height = 24;
        badge.MinWidth = 34;
        return badge;
    }

    private static Border ReleaseState(Batch batch)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 9, 0) };
        FrameworkElement Icon(string path, int size)
        {
            var icon = Glyph(path);
            icon.Width = icon.Height = size;
            icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, batch.Tone);
            return icon;
        }
        var symbol = batch.Tone switch { Green => "M5 9 L8 12 L13 6", Red => "M9 5 V10 M9 13 V13.5", _ => "M9 4 V9 L12 11" };
        line.Children.Add(Icon("M17 9 A8 8 0 1 1 1 9 A8 8 0 1 1 17 9 " + symbol, 11));
        line.Children.Add(ReleaseText("  " + batch.State, batch.Tone, 11, true));
        var arrow = Icon("M1 1 L5 5 L9 1", 7);
        arrow.Margin = new Thickness(9, 0, 0, 0);
        line.Children.Add(arrow);
        var pill = Tint(line, batch.Tone, 12, .09);
        pill.Height = 24;
        var outline = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Opacity = .15 };
        outline.SetResourceReference(Border.BorderBrushProperty, batch.Tone);
        ((Grid)pill.Child).Children.Add(outline);
        return pill;
    }

    private void RenderReleases(JiraTaskRow[] rows, Border host, TextBlock info, WrapPanel filters, WrapPanel actions, string currentUser, string releaseQuery, Plan[] plans)
    {
        string account = _username ?? currentUser;
        const int myTasks = 1;
        int tab = _releaseTab < 0 ? myTasks : _releaseTab;
        bool published = tab == 3;
        bool resetting = false;

        Dictionary<(string Project, string Name), Batch> BuildSource() => rows.SelectMany(t => t.Releases
            .Select(v => (Task: t, Version: v)))
            .GroupBy(x => (x.Task.Project, x.Version.Name))
            .ToDictionary(g => g.Key, g => new Batch(new Plan(g.Key.Project, g.Key.Name, g.Select(x => x.Task.Extra.GetValueOrDefault("customfield_10204")).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "", null,
                DateTime.TryParse(g.First().Version.Date, out var date) ? date.Date : null, g.First().Version.Released, g.First().Task.ProjectName),
                g.Select(x => x.Task).DistinctBy(t => t.Key).ToArray()));
        var source = BuildSource();
        filters.Visibility = Visibility.Collapsed;
        info.ToolTip = releaseQuery;
        var layout = new DockPanel();
        var root = new Grid { Children = { layout } };
        host.Child = root;
        void Top(FrameworkElement element, int gap = 12)
        {
            element.Margin = new Thickness(0, 0, 0, gap);
            SetDock(element, Dock.Top);
            layout.Children.Add(element);
        }
        var tabs = new WrapPanel();
        Top(tabs, 13);
        var metrics = new UniformGrid { Columns = 5 };
        Top(metrics, 14);
        metrics.Margin = new Thickness(-5.5, 0, -5.5, 14);
        var tools = new WrapPanel();
        var toolbar = new DockPanel();
        var bulk = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        SetDock(bulk, Dock.Right);
        toolbar.Children.Add(bulk);
        toolbar.Children.Add(tools);
        Top(toolbar, 10);
        var extra = new StackPanel();
        var fields = new UniformGrid { Columns = 3, Margin = new Thickness(-5, 0, -5, 0) };
        extra.Children.Add(fields);
        void Field(string title, Control input)
        {
            var caption = ReleaseText(title, IslandTheme.Ink, 12, true);
            caption.Margin = new Thickness(0, 0, 0, 7);
            input.Width = double.NaN;
            input.Margin = new Thickness(0);
            input.SetResourceReference(Control.BackgroundProperty, "ReleaseInput");
            input.SetResourceReference(Control.BorderBrushProperty, "ReleaseOutline");
            fields.Children.Add(new StackPanel { Margin = new Thickness(5, 0, 5, 0), Children = { caption, input } });
        }
        var count = DashboardText("", 11);
        Top(count, 10);
        var list = new StackPanel { MinWidth = 830, SnapsToDevicePixels = true };
        Grid.SetIsSharedSizeScope(list, true);
        var scroll = Scroll(list);
        scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        scroll.Resources[typeof(ScrollBar)] = Resources["IslandBidirectionalScrollBar"];
        var listLoading = new JiraLoadingPanel().Wrap(scroll);
        layout.Children.Add(listLoading);
        var search = QueryInput("搜索单号、标题或版本");
        search.Width = 275;
        search.FontSize = 12;
        search.SetResourceReference(StyleProperty, "JiraReleaseSearch");
        search.Padding = new Thickness(37, 4, 45, 4);
        search.SetResourceReference(Control.BackgroundProperty, "ReleaseInput");
        search.SetResourceReference(Control.BorderBrushProperty, Edge);
        var magnifier = Glyph("M12 12 L17 17 M14 8 A6 6 0 1 1 2 8 A6 6 0 1 1 14 8");
        magnifier.HorizontalAlignment = HorizontalAlignment.Left;
        magnifier.Margin = new Thickness(12, 0, 0, 0);
        magnifier.IsHitTestVisible = false;
        var shortcut = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
            VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(4, 2, 4, 2),
            Child = ReleaseText("Ctrl K", Muted, 10) };
        shortcut.SetResourceReference(Border.BorderBrushProperty, Edge);
        shortcut.SetResourceReference(Border.BackgroundProperty, "ReleaseRow");
        shortcut.HorizontalAlignment = HorizontalAlignment.Right;
        shortcut.Margin = new Thickness(0, 0, 9, 0);
        shortcut.IsHitTestVisible = false;
        tools.Children.Add(new Grid { Margin = new Thickness(0, 0, 8, 0), Children = { search, magnifier, shortcut } });
        search.TextChanged += (_, _) => shortcut.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        void FocusSearch(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.K || Keyboard.Modifiers != ModifierKeys.Control) return;
            search.Focus();
            search.SelectAll();
            e.Handled = true;
        }
        layout.Loaded += (_, _) => PreviewKeyDown += FocusSearch;
        layout.Unloaded += (_, _) => PreviewKeyDown -= FocusSearch;
        ComboBox Choice(Panel parent, string title, IEnumerable<string> items, bool sort = true)
        {
            var box = QueryChoice(title);
            box.DisplayMemberPath = "";
            box.ItemsSource = (sort ? items.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct().Order() : items).Prepend(title).ToArray();
            box.SelectedIndex = 0;
            box.Width = parent == extra ? 106 : 108;
            box.FontSize = 12;
            box.FontWeight = FontWeights.SemiBold;
            box.Padding = new Thickness(parent == extra ? 8 : 12, 4, 24, 4);
            box.SetResourceReference(Control.BackgroundProperty, "ReleaseInput");
            box.SetResourceReference(Control.BorderBrushProperty, Edge);
            box.MinWidth = 0;
            box.Margin = new Thickness(0, 0, 8, 0);
            if (parent == extra) Field("版本号", box); else parent.Children.Add(box);
            return box;
        }
        var project = Choice(tools, "全部项目", rows.Select(t => t.Project).Concat(plans.Select(p => p.Project)));
        var status = Choice(tools, "全部状态", ReleaseStates, sort: false);
        var type = Choice(tools, "全部类型", ReleaseTypes, sort: false);
        var version = Choice(extra, "全部版本", source.Keys.Select(k => k.Name).Concat(plans.Select(p => p.Version)));
        TextBox PersonSearch(string role)
        {
            var field = QueryInput(role + "姓名或账号");
            field.Width = 145;
            field.Margin = new Thickness(0, 0, 8, 0);
            field.FontSize = 12;
            field.SetResourceReference(Control.BackgroundProperty, "ReleaseInput");
            field.SetResourceReference(Control.BorderBrushProperty, "ReleaseOutline");
            Field(role, field);
            return field;
        }
        var developer = PersonSearch("开发人");
        var tester = PersonSearch("测试人");
        var filter = Button("筛选");
        filter.Content = ActionContent("筛选", Glyph("M1 3 H17 M4 9 H14 M7 15 H11"));
        filter.SetResourceReference(Control.ForegroundProperty, IslandTheme.Ink);
        filter.SetResourceReference(Control.BackgroundProperty, "ReleaseRow");
        filter.Height = 36;
        filter.Width = 75;
        filter.SetResourceReference(Control.BorderBrushProperty, Edge);
        tools.Children.Add(filter);
        var advanced = new ReleaseFilters(filter, project.Items.Cast<string>().Skip(1), type, extra);
        advanced.Attach(this, root);

        IEnumerable<string> ProjectKeys() => project.SelectedIndex > 0 ? [(string)project.SelectedItem]
            : advanced.Projects.Any() ? advanced.Projects : project.Items.Cast<string>().Skip(1);
        if (!published) BindReleaseVersions(version, ProjectKeys, () =>
        {
            var keys = ProjectKeys().ToHashSet();
            return source.Keys.Where(k => keys.Contains(k.Project)).Select(k => k.Name)
                .Concat(plans.Where(p => keys.Contains(p.Project)).Select(p => p.Version));
        });
        var expanders = new List<Action<bool>>();
        bulk.Children.Add(Command("展开全部", () => expanders.ForEach(set => set(true))));
        bulk.Children.Add(Command("收起全部", () => expanders.ForEach(set => set(false))));
        string filterFile = "release-" + QueryFile(account);
        var confirmed = ReadReleaseFilters(account);
        ReleaseCriteria Criteria(int index)
        {
            var saved = confirmed.GetValueOrDefault(index)?.NormalizeStates() ?? ReleaseCriteria.Empty;
            return index == 3 ? ReleaseCriteria.Empty with { Search = saved.Search, Project = saved.Project, Version = saved.Version } : saved;
        }
        bool idle = tab == 2 && !Criteria(2).HasPeople && releaseQuery.Length == 0;
        var expanded = new HashSet<(string, string)>();
        bool first = true;
        var allVersions = Button("全部版本");
        var confirm = Button("确认", true);
        confirm.Height = 36;

        tools.Children.Add(confirm);
        var applyPanel = Button("确认", true);
        applyPanel.Width = 72;

        var footer = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 14, 0, 0) };
        var context = DashboardText("", 11);
        context.Margin = new Thickness(0, 8, 0, 9);
        extra.Children.Add(context);
        var rule = new Border { Child = footer, BorderThickness = new Thickness(0, 1, 0, 0) };
        rule.SetResourceReference(Border.BorderBrushProperty, "ReleaseOutline");
        extra.Children.Add(rule);
        applyPanel.Margin = new Thickness(0);
        SetDock(applyPanel, Dock.Right);
        footer.Children.Add(applyPanel);
        var developers = new ReleasePeoplePicker(developer, "customfield_10108", tab == 2, MarkDraft);
        var testers = new ReleasePeoplePicker(tester, "customfield_10109", tab == 2, MarkDraft);
        confirm.Click += (_, _) => Apply();
        applyPanel.Click += (_, _) => Apply();
        var reset = Command("重置", () => { Restore(ReleaseCriteria.Empty); MarkDraft(); });
        reset.Width = 70;
        SetDock(reset, Dock.Right);
        footer.Children.Add(reset);
        void MarkDraft()
        {
            if (resetting) return;
            confirm.SetResourceReference(Control.BackgroundProperty, "ReleaseSelected");
            confirm.ToolTip = "有未应用的条件，点击确认重新查询";
            context.Text = "条件已修改，确认后重新查询    ";
        }
        static string Selected(ComboBox box) => box.SelectedIndex > 0 ? (string)box.SelectedItem : "";
        static void Select(ComboBox box, string value)
        {
            if (value.Length > 0 && !box.Items.Contains(value))
                box.ItemsSource = box.Items.Cast<string>().Append(value).ToArray();
            box.SelectedIndex = value.Length == 0 ? 0 : box.Items.IndexOf(value);
        }
        void Restore(ReleaseCriteria saved)
        {
            resetting = true;
            search.Text = saved.Search;
            developers.Restore(saved.Developer);
            testers.Restore(saved.Tester);
            Select(project, saved.Project);
            Select(status, saved.State);
            Select(version, saved.Version);
            advanced.Restore(saved);
            context.Text = "确认后保存当前页签的筛选条件    ";
            confirm.SetResourceReference(Control.BackgroundProperty, "JiraPrimaryBlue");
            confirm.ToolTip = published ? "筛选本机已发布版本" : "保存筛选并重新查询 Jira";
            resetting = false;
        }
        void Apply()
        {
            var next = advanced.Capture(search.Text.Trim(), Selected(project), Selected(status), Selected(version),
                developers.Value, testers.Value);
            try
            {
                var latest = ReadReleaseFilters(account);
                latest[tab] = next;
                LocalDataStore.WriteProtected(filterFile, latest);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "无法保存筛选条件");
                return;
            }
            _releaseSnapshots.Remove(tab);
            _releaseTab = tab;
            SwitchSection(2);
        }
        void SelectTab(int index)
        {
            if (index == tab) return;
            _releaseTab = index;
            SwitchSection(2);
        }
        bulk.Children.Add(Command("重置筛选", () => { Restore(ReleaseCriteria.Empty); MarkDraft(); }));
        foreach (Button button in bulk.Children)
        {
            button.Width = 70;
            button.Padding = new Thickness(8, 4, 8, 4);
            button.Margin = new Thickness(8, 1, 0, 0);
            button.FontSize = 11;
            button.SetResourceReference(Control.ForegroundProperty, IslandTheme.Ink);
            button.SetResourceReference(Control.BackgroundProperty, "ReleaseRow");
            button.SetResourceReference(Control.BorderBrushProperty, Edge);
        }
        allVersions.Click += (_, _) => SelectTab(0);
        if (plans.Length > 0) footer.Children.Add(allVersions);
        JiraTaskRow[] visible = [];
        var export = Command("导出工时报表", () => ExportReport(visible, info));
        allVersions.Padding = export.Padding = new Thickness(8, 4, 8, 4);
        allVersions.FontSize = export.FontSize = 11;
        export.SetResourceReference(StyleProperty, "JiraFormAction");
        footer.Children.Add(export);
        if (published)
        {
            type.Visibility = status.Visibility = filter.Visibility = Visibility.Collapsed;
            search.Tag = search.ToolTip = "搜索项目、客户或版本";
            version.ItemsSource = plans.Where(p => p.Released == true).Select(p => p.Version).Distinct().Order().Prepend("全部版本").ToArray();
            ((StackPanel)version.Parent).Children.Remove(version);
            version.Width = 145;
            version.Margin = new Thickness(0, 0, 8, 0);
            tools.Children.Insert(tools.Children.IndexOf(confirm), version);
        }
        var updated = _releaseSnapshots.GetValueOrDefault(tab)?.Updated ?? DateTime.Now;
        string Stamp() => idle ? "" : releaseQuery.Length == 0 ? "仅本机排期" : $"Jira 数据    {updated:M 月 d 日}    更新于 {updated:HH:mm}";
        var stamp = ReleaseText(Stamp(), Muted, 11);
        actions.Children.Insert(0, stamp);
        var add = ReleaseAction("新增版本", "M2 9 H16 M9 2 V16", () => Edit(null), true);
        var glow = new Border { Margin = add.Margin, CornerRadius = new CornerRadius(8),
            IsHitTestVisible = false, Effect = new System.Windows.Media.Effects.DropShadowEffect { ShadowDepth = 5,
                Direction = 270, BlurRadius = 20, Opacity = .2, Color = Color.FromRgb(128, 209, 237) } };
        glow.SetResourceReference(Border.BackgroundProperty, Blue);
        actions.Children.Insert(1, new Grid { Children = { glow, add } });

        void Edit(Plan? current)
        {
            var editor = new ReleaseEditor(this, current, plans, rows, project.SelectedIndex > 0 ? (string)project.SelectedItem : null,
                current == null ? null : source.GetValueOrDefault((current.Project, current.Version))?.Data.Publish);
            if (editor.ShowEditor()) Save(editor.Result, editor.RemovePlan);
        }

        void Save(Plan[] changes, bool remove)
        {
            try
            {
                var all = LocalDataStore.ReadProtected<Dictionary<string, Plan[]>>(PlanFile) ?? new();
                var keys = changes.Select(p => (p.Project, p.Version)).ToHashSet();
                var next = (all.GetValueOrDefault(account) ?? []).Where(p => !keys.Contains((p.Project, p.Version))).ToList();
                if (!remove) next.AddRange(changes);
                all[account] = next.ToArray();
                LocalDataStore.WriteProtected(PlanFile, all);
                _releaseSnapshots.Clear();
                var keysBefore = plans.Select(p => (p.Project, p.Version)).ToHashSet();
                plans = all[account];
                if (remove && plans.Length == 0) tab = _releaseTab = myTasks;
                bool added = !remove && changes.Any(p => !keysBefore.Contains((p.Project, p.Version)));
                if (added)
                {
                    if (changes.All(p => p.Released == true)) tab = _releaseTab = 3;
                    else if (tab is 0 or 3) tab = _releaseTab = myTasks;
                }
                if (added || remove)
                {
                    _releaseTab = tab;
                    SwitchSection(2);
                    return;
                }
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "保存本机排期失败"); }
            Restore(Criteria(tab));
            Render();
        }

        bool Mine(JiraTaskRow t) => t.IsDeveloperOrTester(currentUser);
        static bool PersonMatches(string term, string displayName, string login)
        {
            int start = term.LastIndexOf(" (", StringComparison.Ordinal);
            if (start > 0 && term.EndsWith(')'))
                return string.Equals(login, term[(start + 2)..^1], StringComparison.OrdinalIgnoreCase);
            return displayName.Contains(term, StringComparison.OrdinalIgnoreCase) || login.Contains(term, StringComparison.OrdinalIgnoreCase);
        }
        static bool Assigned(JiraTaskRow t) => !string.IsNullOrWhiteSpace(t.Developer) || !string.IsNullOrWhiteSpace(t.Tester)
            || !string.IsNullOrWhiteSpace(t.DeveloperLogin) || !string.IsNullOrWhiteSpace(t.TesterLogin);
        static JiraTaskRow[] Tasks(IEnumerable<Batch> batches) => batches.SelectMany(b => b.Tasks).DistinctBy(t => t.Key).ToArray();
        void Render()
        {
            if (resetting) return;
            var localPlans = plans.ToDictionary(p => (p.Project, p.Version));
            var batches = new List<Batch>();
            foreach (var p in plans)
            {
                var key = (p.Project, p.Version);
                var original = source.GetValueOrDefault(key);
                batches.Add(new Batch(p with { Customer = p.Customer.Length == 0 ? original?.Data.Customer ?? "" : p.Customer,
                    Released = p.Released ?? original?.Data.Released,
                    Publish = p.Publish ?? original?.Data.Publish }, original?.Tasks ?? []));
            }
            // Claim tasks before filtering so hidden and published releases never leak into the unassigned list.
            var assignedKeys = batches.SelectMany(b => b.Tasks).Select(t => t.Key).ToHashSet();
            var unassigned = rows.Where(t => !assignedKeys.Contains(t.Key)).DistinctBy(t => t.Key).ToArray();
            var ordered = batches.OrderBy(b => b.Data.Publish ?? DateTime.MaxValue).ToArray();
            (Batch[] Versions, JiraTaskRow[] Other, JiraTaskRow[] All) Group(int index)
            {
                var criteria = Criteria(index);
                if (index != tab && index != 3 || idle && index == 2) return ([], [], []);
                var devs = ReleasePeople(criteria.Developer);
                var tests = ReleasePeople(criteria.Tester);
                bool Contains(string text) => text.Contains(criteria.Search, StringComparison.OrdinalIgnoreCase);
                bool Matches(JiraTaskRow t) =>
                    (index != myTasks || Mine(t)) && (index != 2 || !Mine(t) && Assigned(t))
                    && (criteria.Types.Length == 0 || criteria.Types.Contains(ReleaseType(t.Type)))
                    && (devs.Length == 0 || devs.Any(d => PersonMatches(d, t.Developer, t.DeveloperLogin)))
                    && (tests.Length == 0 || tests.Any(d => PersonMatches(d, t.Tester, t.TesterLogin)));
                var result = new List<Batch>();
                foreach (var batch in ordered)
                {
                    if ((batch.Data.Released == true) != (index == 3) || !criteria.Includes(batch)) continue;
                    bool hit = Contains(batch.Data.Version);
                    if (index == 3)
                    {
                        if (hit || Contains(batch.Data.Project) || Contains(batch.Data.ProjectName) || Contains(batch.Data.Customer))
                            result.Add(batch with { Tasks = [] });
                        continue;
                    }
                    var tasks = batch.Tasks.Where(t => Matches(t) && (hit || Contains(t.Key) || Contains(t.Summary))).ToArray();
                    if (tasks.Length > 0 || hit) result.Add(batch with { Tasks = tasks });
                }
                bool allowUnassigned = index != 3 && criteria.State.Length == 0 && criteria.States.Length == 0
                    && criteria.From == null && criteria.To == null && !criteria.Soon;
                var other = allowUnassigned ? unassigned.Where(t => Matches(t)
                    && (criteria.Project.Length == 0 || t.Project == criteria.Project)
                    && (criteria.Projects.Length == 0 || criteria.Projects.Contains(t.Project))
                    && (criteria.Version.Length == 0 || t.Releases.Any(v => v.Name == criteria.Version))
                    && (Contains(t.Key) || Contains(t.Summary) || t.Releases.Any(v => Contains(v.Name)))).ToArray() : [];
                return (result.ToArray(), other, Tasks(result).Concat(other).ToArray());
            }
            var group = Group(tab);
            if (_releaseSnapshots.TryGetValue(tab, out var snapshot))
                snapshot.Count = published ? group.Versions.Length : group.All.Length;
            tabs.Children.Clear();
            allVersions.Content = $"全部待发  {plans.Count(p => p.Released != true)}";
            foreach (var (i, title) in new[] { (myTasks, "我的任务"), (2, "其他人"), (3, "已发布") })
            {
                var button = Command(title, () => SelectTab(i));
                button.Height = 37;
                button.FontSize = 12;
                button.Padding = new Thickness(15, 0, 15, 0);
                button.SetResourceReference(Control.BackgroundProperty, tab == i ? "ReleaseSelected" : "ReleaseRail");
                button.SetResourceReference(Control.BorderBrushProperty, tab == i ? AccentBlue : Edge);
                button.SetResourceReference(Control.ForegroundProperty, tab == i ? IslandTheme.Ink : IslandTheme.Muted);
                int? total = i == tab && !idle ? (published ? group.Versions.Length : group.All.Length)
                    : _releaseSnapshots.GetValueOrDefault(i)?.Count;
                if (i == 3 && total == null) total = Group(3).Versions.Length;
                var number = ReleaseText(total?.ToString() ?? "", tab == i ? IslandTheme.Ink : AccentBlue, 10, true);
                number.Margin = new Thickness(6, 0, 6, 0);
                var pill = Tint(number, AccentBlue, 9, .21);
                if (total == null) pill.Visibility = Visibility.Collapsed;
                pill.Height = 17;
                pill.Margin = new Thickness(10, 0, 0, 0);
                button.Content = new StackPanel { Orientation = Orientation.Horizontal, Children = {
                    new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center }, pill } };
                tabs.Children.Add(button);
            }
            var selected = group.Versions;
            bulk.Children[0].Visibility = bulk.Children[1].Visibility = published || selected.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            var remaining = group.Other;
            visible = group.All;
            var completion = visible.Length == 0 ? 0 : 100d * visible.Count(t => Stage(t) == 3) / visible.Length;
            info.Text = "";
            info.Inlines.Clear();
            void Strong(string value)
            {
                var run = new System.Windows.Documents.Run(value) { FontWeight = FontWeights.Bold };
                run.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, IslandTheme.Ink);
                info.Inlines.Add(run);
            }
            if (idle)
            {
                metrics.Visibility = count.Visibility = Visibility.Collapsed;
                list.Children.Clear();
                info.Text = "尚未查询任务";
                list.Children.Add(Card(ReleaseNotice("在「筛选」中选择开发人或测试人并确认，或点击「刷新数据」查看其他人的全部匹配任务。"), 0));
                return;
            }
            if (published)
            {
                info.Text = $"共找到 {selected.Length} 个已发布版本";
                metrics.Visibility = Visibility.Collapsed;
            }
            else
            {
                if (plans.Length > 0)
                {
                    Strong(selected.Length.ToString());
                    info.Inlines.Add(" 个发布批次    ·    ");
                }
                metrics.Visibility = plans.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
                Strong(visible.Length.ToString());
                info.Inlines.Add(" 个任务    ·    完成率 ");
                Strong($"{completion:0}%");
                info.ToolTip = (tab == 0 ? "当前显示全部待发版本 · " : "") + releaseQuery;
                metrics.Children.Clear();
                void Metric(string icon, string title, string tone, Func<Batch, bool> predicate)
                {
                    var line = new StackPanel { Orientation = Orientation.Horizontal };
                    var symbol = Glyph(icon);
                    symbol.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, tone);
                    var tile = Tint(symbol, tone, 9);
                    tile.Width = tile.Height = 31;
                    line.Children.Add(tile);
                    int total = Tasks(selected.Where(predicate)).Length;
                    if (title is "在跟任务" or "未排期") total += remaining.Length;
                    var value = ReleaseText(total.ToString(), tone, 22, true);
                    value.Margin = new Thickness(10, 0, 10, 0);
                    line.Children.Add(value);
                    line.Children.Add(DashboardText(title, 12));
                    var card = Card(line, 0);
                    card.Height = 63;
                    card.Padding = new Thickness(15, 0, 0, 0);
                    card.SetResourceReference(Border.BorderBrushProperty, Edge);
                    card.SetResourceReference(Border.BackgroundProperty, "ReleaseRail");
                    card.Margin = new Thickness(5.5, 0, 5.5, 0);
                    metrics.Children.Add(card);
                }
                const string circle = "M17 9 A8 8 0 1 1 1 9 A8 8 0 1 1 17 9 ";
                const string calendar = "M2 4 H16 V16 H2 Z M2 8 H16 M5 2 V6 M13 2 V6";
                Metric("M1 3 H2 M1 9 H2 M1 15 H2 M5 3 H17 M5 9 H17 M5 15 H17", "在跟任务", AccentBlue, _ => true);
                Metric(circle + "M9 5 V10 M9 13 V13.5", "已过发版日", Red, b => b.State == "已过期");
                Metric(circle + "M9 4 V9 L12 11", "3 天内发版", "ReleaseOrange", b => b.State == "未发布" && b.Days is >= 0 and <= 3);
                Metric(calendar, "7 天内发版", Amber, b => b.State == "未发布" && b.Days is >= 0 and <= 7);
                Metric(calendar, "未排期", IslandTheme.Muted, b => b.State == "未发布" && b.Days == null);
            }
            count.Visibility = published || plans.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            count.Text = $"共找到 {selected.Length} 个版本" + (remaining.Length > 0 ? $"    ·    未划分 {remaining.Length} 单" : "");
            list.Children.Clear();
            expanders.Clear();
            if (selected.Length == 0 && remaining.Length == 0 && (plans.Length > 0 || tab == 3))
            {
                string message = tab == 3 ? "没有符合当前条件的已发布版本。" : "没有符合当前条件的版本或工单，请调整筛选条件。";
                list.Children.Add(Card(ReleaseNotice(message), 0));
            }
            foreach (var b in selected)
            {
                var key = (b.Data.Project, b.Data.Version);
                if (first) expanded.Add(key);
                first = false;
                var record = localPlans[key];
                list.Children.Add(ReleaseCard(b, expanded.Contains(key), open =>
                {
                    if (open) expanded.Add(key); else expanded.Remove(key);
                }, expanders, () => Edit(record), state => Save([record with { Released = state == "已发布", Expired = state == "已过期" }], false)));
            }
            if (remaining.Length > 0 || (plans.Length == 0 && tab != 3))
            {
                var section = new StackPanel();
                var heading = ReleaseText($"未划分版本    {remaining.Length} 单", IslandTheme.Ink, 13, true);
                heading.Margin = new Thickness(16, 13, 16, 13);
                section.Children.Add(heading);
                if (remaining.Length == 0) section.Children.Add(ReleaseNotice("没有匹配的工单，请调整筛选条件。"));
                else section.Children.Add(ReleaseTaskTable(remaining));
                list.Children.Add(Card(section, 0));
            }
        }
        advanced.Changed += MarkDraft;
        advanced.Mine += () => SelectTab(myTasks);
        foreach (var box in new[] { project, status, version }) box.SelectionChanged += (_, _) => MarkDraft();
        foreach (var input in new[] { search, developer, tester })
        {
            input.TextChanged += (_, _) => MarkDraft();
            ConfirmOnEnter(input, Apply);
        }
        foreach (var box in new[] { project, status, type, version }) ConfirmOnEnter(box, Apply);
        advanced.BindConfirmation(Apply);
        Restore(Criteria(tab));
        _releaseTab = tab;
        _releaseRefresh = new ReleaseRefresh(listLoading, snapshot =>
        {
            rows = snapshot.Rows;
            plans = snapshot.Plans;
            currentUser = snapshot.User;
            releaseQuery = snapshot.Query;
            updated = snapshot.Updated;
            source = BuildSource();
            idle = false;
            stamp.Text = Stamp();
            stamp.ToolTip = stamp.Text;
            resetting = true;
            try
            {
                void UpdateOptions(ComboBox box, IEnumerable<string> values)
                {
                    string selected = Selected(box);
                    box.ItemsSource = values.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct().Order()
                        .Prepend((string)box.Items[0]).ToArray();
                    Select(box, selected);
                }
                UpdateOptions(project, rows.Select(t => t.Project).Concat(plans.Select(p => p.Project)));
                advanced.AddProjects(project.Items.Cast<string>().Skip(1));
                UpdateOptions(version, published ? plans.Where(p => p.Released == true).Select(p => p.Version)
                    : source.Keys.Select(k => k.Name).Concat(plans.Select(p => p.Version)));
            }
            finally { resetting = false; }
            Render();
        });
        layout.SizeChanged += (_, e) =>
        {
            double width = e.NewSize.Width;
            metrics.Columns = width < 850 ? 3 : 5;
            stamp.Visibility = width < 680 ? Visibility.Collapsed : Visibility.Visible;
            search.Width = Math.Clamp(width - 740, 200, 275);
            SetDock(bulk, width < 945 ? Dock.Bottom : Dock.Right);
            bulk.Margin = width < 945 ? new Thickness(0, 6, 0, 0) : new Thickness(0);
        };
        Render();
    }

    private static Grid ReleaseLine(int height, params (double Width, FrameworkElement Element)[] fields)
    {
        var line = new Grid { Height = height, Margin = new Thickness(13, 0, 12, 0) };
        foreach (var (width, element) in fields)
        {
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = width > 0 ? new GridLength(width) : new GridLength(-width, GridUnitType.Star) });
            Grid.SetColumn(element, line.Children.Count);
            element.Margin = new Thickness(0, 0, 5, 0);
            line.Children.Add(element);
        }
        return line;
    }

    private static Button ReleaseStatusButton(Batch batch, Action edit, Action<string> update)
    {
        var badge = ReleaseState(batch);
        var action = Button("");
        action.SetResourceReference(StyleProperty, "ReleasePillButton");
        action.Content = badge;
        action.Margin = new Thickness(0);
        action.ToolTip = "切换本机发版状态，不修改 Jira";
        var options = new StackPanel();
        var menu = ReleasePopup(action, options, 166);
        void Option(string title, string path, string tone, bool selected, Action click)
        {
            var icon = Glyph(path);
            icon.Width = icon.Height = 14;
            icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, tone);
            var line = new DockPanel();
            icon.Margin = new Thickness(0, 0, 10, 0);
            line.Children.Add(icon);
            if (selected)
            {
                var mark = ReleaseText("✓", AccentBlue, 13, true);
                SetDock(mark, Dock.Right);
                line.Children.Add(mark);
            }
            line.Children.Add(ReleaseText(title, selected ? AccentBlue : IslandTheme.Ink, 12, selected));
            var item = Command(title, () => { menu.IsOpen = false; click(); });
            item.SetResourceReference(StyleProperty, "ReleaseMenuRow");
            item.Margin = new Thickness(0);
            item.Content = line;
            options.Children.Add(item);
        }
        const string circle = "M17 9 A8 8 0 1 1 1 9 A8 8 0 1 1 17 9 ";
        Option("未发布", circle + "M9 4 V9 L12 11", AccentBlue, batch.State == "未发布", () => update("未发布"));
        Option("已发布", circle + "M5 9 L8 12 L13 6", Green, batch.State == "已发布", () => update("已发布"));
        Option("已过期", circle + "M9 5 V10 M9 13 V13.5", Red, batch.State == "已过期", () => update("已过期"));
        var divider = new Border { Height = 1, Margin = new Thickness(6, 4, 6, 4) };
        divider.SetResourceReference(Border.BackgroundProperty, "ReleaseOutline");
        options.Children.Add(divider);
        Option("编辑版本", "M2 13 L12 3 L16 7 L6 17 L1 18 Z M10 5 L14 9", Muted, false, edit);
        action.Click += (_, _) => menu.IsOpen = true;
        menu.Opened += (_, _) => ((Button)options.Children[0]).Focus();
        return action;
    }

    private Border ReleaseCard(Batch batch, bool open, Action<bool> changed, List<Action<bool>> expanders, Action edit, Action<string> update)
    {
        var p = batch.Data;
        int done = batch.Tasks.Count(t => Stage(t) == 3), total = batch.Tasks.Length;
        var arrow = (System.Windows.Shapes.Path)Glyph("M1 1 L5 5 L1 9");
        arrow.Width = arrow.Height = 10;
        var bar = Meter(total == 0 ? 0 : 100d * done / total, AccentBlue);
        bar.Height = 5;
        bar.SetResourceReference(Border.BackgroundProperty, Edge);
        static TextBlock Date(string label, DateTime? date)
        {
            var text = ReleaseText("", Muted, 11);
            text.Inlines.Add(label + "  ");
            var value = new System.Windows.Documents.Run(date?.ToString("yyyy-MM-dd") ?? "未定") { FontWeight = FontWeights.Bold, FontSize = 12 };
            value.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, IslandTheme.Ink);
            text.Inlines.Add(value);
            text.ToolTip = text.Text;
            return text;
        }
        string display = !string.IsNullOrWhiteSpace(p.ProjectName) ? p.ProjectName
            : !string.IsNullOrWhiteSpace(p.Customer) ? p.Customer : p.Project;
        var name = ReleaseText(display, IslandTheme.Ink, 13, true);
        name.ToolTip = string.Join("\n", new[] { display, p.Customer, p.Description }.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct());
        var releaseStatus = ReleaseStatusButton(batch, edit, update);
        releaseStatus.HorizontalAlignment = HorizontalAlignment.Left;
        var version = ReleaseText(p.Version, IslandTheme.Ink, 12, true);
        version.TextTrimming = TextTrimming.None;
        version.TextWrapping = TextWrapping.Wrap;
        version.MaxWidth = 240;
        version.HorizontalAlignment = HorizontalAlignment.Left;
        version.Padding = new Thickness(0, 7, 10, 7);
        var quantity = DashboardText($"{total} 单", 11);
        quantity.TextAlignment = TextAlignment.Right;
        var editButton = Command("编辑版本", edit);
        editButton.SetResourceReference(StyleProperty, "ReleasePillButton");
        editButton.HorizontalAlignment = HorizontalAlignment.Center;
        editButton.Width = 26;
        editButton.Content = Glyph("M2 13 L12 3 L16 7 L6 17 L1 18 Z M10 5 L14 9 M12 3 L14 1 L18 5 L16 7");
        editButton.ToolTip = "编辑版本信息和发版日期";
        System.Windows.Automation.AutomationProperties.SetName(editButton, "编辑版本 " + p.Version);
        editButton.Background = editButton.BorderBrush = Brushes.Transparent;
        editButton.Padding = new Thickness(0);
        editButton.MinHeight = 0;
        editButton.Height = 28;
        var header = p.Released == true
            ? ReleaseLine(53, (4, new Border()), (52, TagLabel(p.Project, AccentBlue)), (-1.32, name), (132, version),
                (-.66, Date("验收", p.Acceptance)), (-.66, Date("发布", p.Publish)), (110, releaseStatus), (32, editButton))
            : ReleaseLine(53, (32, arrow), (52, TagLabel(p.Project, AccentBlue)),
            (-1.32, name),
            (132, version),
            (-.66, Date("验收", p.Acceptance)), (-.66, Date("发布", p.Publish)), (110, releaseStatus),
            (-1, bar), (76, ReleaseText($"{done} / {total}", IslandTheme.Ink, 11, true)), (52, quantity), (32, editButton));
        header.Height = double.NaN;
        header.MinHeight = 53;
        var versionColumn = header.ColumnDefinitions[3];
        versionColumn.Width = GridLength.Auto;
        versionColumn.MinWidth = 132;
        versionColumn.SharedSizeGroup = "ReleaseVersion";
        header.ColumnDefinitions[4].MinWidth = header.ColumnDefinitions[5].MinWidth = 112;
        header.ColumnDefinitions[2].MinWidth = 92;
        if (p.Released != true) header.ColumnDefinitions[7].MinWidth = 55;
        quantity.Margin = new Thickness(0, 0, 4, 0);
        header.Margin = new Thickness(0);
        arrow.Margin = new Thickness(0, 0, 6, 0);
        bar.Margin = new Thickness(0, 0, 10, 0);
        var headerFrame = new Border { Child = header, Padding = new Thickness(12, 0, 9, 0), CornerRadius = new CornerRadius(8) };
        headerFrame.SetResourceReference(Border.BackgroundProperty, "ReleaseRow");
        var body = new StackPanel { Children = { headerFrame } };
        var stripe = new Border { BorderThickness = new Thickness(4, 0, 0, 0), CornerRadius = new CornerRadius(8), Child = body };
        stripe.SetResourceReference(Border.BorderBrushProperty, p.Publish == null ? IslandTheme.Muted : batch.Days is >= 0 and <= 3 && p.Released != true ? Amber : batch.Tone == Green ? AccentBlue : batch.Tone);
        var card = Card(stripe, 0);
        card.Margin = new Thickness(0, 0, 0, 10);
        header.Background = Brushes.Transparent;
        if (p.Released == true)
        {
            var details = string.Join("    ·    ", new[] { p.Customer == display ? "" : p.Customer, p.Description }
                .Where(value => !string.IsNullOrWhiteSpace(value)));
            if (details.Length > 0)
            {
                var notes = ReleaseText(details, Muted);
                notes.TextWrapping = TextWrapping.Wrap;
                notes.Margin = new Thickness(18, 10, 16, 11);
                body.Children.Add(notes);
            }
            return card;
        }
        header.Cursor = Cursors.Hand;
        header.Focusable = true;
        void Set(bool value)
        {
            open = value;
            arrow.Data = Geometry.Parse(open ? "M1 2 L5 6 L9 2" : "M1 1 L5 5 L1 9");
            headerFrame.CornerRadius = open ? new CornerRadius(8, 8, 0, 0) : new CornerRadius(8);
            card.SetResourceReference(Border.BorderBrushProperty, open ? "JiraPrimaryBlue" : Edge);
            if (open && body.Children.Count == 1) body.Children.Add(ReleaseDetails(batch, edit, update));
            if (body.Children.Count > 1) body.Children[1].Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            changed(open);
        }
        header.MouseLeftButtonUp += (_, _) => { if (!releaseStatus.IsMouseOver && !editButton.IsMouseOver) Set(!open); };
        header.KeyDown += (_, e) => { if (header.IsKeyboardFocused && e.Key is Key.Space or Key.Enter) { Set(!open); e.Handled = true; } };
        expanders.Add(Set);
        Set(open);
        return card;
    }

    private static FrameworkElement ReleaseNotice(string message)
    {
        var icon = Glyph("M17 9 A8 8 0 1 1 1 9 A8 8 0 1 1 17 9 M9 8 V13 M9 5 V5.5");
        icon.Width = icon.Height = 13;
        icon.Margin = new Thickness(0, 0, 10, 0);
        return new StackPanel { Height = 58, Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
            Children = { icon, ReleaseText(message, Muted, 11) } };
    }

    private StackPanel ReleaseDetails(Batch batch, Action edit, Action<string> update)
    {
        var panel = new StackPanel();
        if (!string.IsNullOrWhiteSpace(batch.Data.Description))
        {
            var notes = ReleaseText("版本说明    " + batch.Data.Description, IslandTheme.Muted);
            notes.Margin = new Thickness(13, 10, 13, 10);
            notes.TextWrapping = TextWrapping.Wrap;
            notes.TextTrimming = TextTrimming.None;
            panel.Children.Add(ReleaseRow(notes));
        }
        if (batch.Tasks.Length == 0)
        {
            panel.Children.Add(ReleaseRow(ReleaseNotice("当前版本暂无任务明细，刷新后将自动同步匹配的 Jira 工单。")));
            return panel;
        }
        panel.Children.Add(ReleaseTaskTable(batch.Tasks));
        string HoursText(int i) => $"{batch.Tasks.Sum(t => Hours(t, i + 3)):0.##} / {batch.Tasks.Sum(t => Hours(t, i)):0.##} h";
        var footer = new DockPanel { Height = 42, Margin = new Thickness(13, 0, 16, 0) };
        var action = ReleaseStatusButton(batch, edit, update);
        var state = new StackPanel { Orientation = Orientation.Horizontal, Children = { ReleaseText("状态  ", Muted, 11), action } };
        SetDock(state, Dock.Right);
        footer.Children.Add(state);
        var hours = new StackPanel { Orientation = Orientation.Horizontal };
        hours.Children.Add(DashboardText("工时（实际 / 计划）", 11));
        foreach (var (name, index) in new[] { ("设计", 1), ("开发", 0), ("测试", 2) })
        {
            var label = DashboardText(name + " ", 11, true);
            label.Margin = new Thickness(23, 0, 0, 0);
            hours.Children.Add(label);
            hours.Children.Add(ReleaseText(HoursText(index), IslandTheme.Ink, 11, true));
        }
        footer.Children.Add(hours);
        panel.Children.Add(ReleaseRow(footer));
        return panel;
    }

    private static Border ReleaseRow(UIElement line, bool head = false)
    {
        var border = new Border { Child = line, BorderThickness = new Thickness(0, 1, 0, 0) };
        border.SetResourceReference(Border.BorderBrushProperty, Edge);
        if (head) border.SetResourceReference(Border.BackgroundProperty, "ReleaseInput");
        return border;
    }

    private StackPanel ReleaseTaskTable(JiraTaskRow[] tasks)
    {
        var panel = new StackPanel();
        void Row(UIElement line, bool head = false) => panel.Children.Add(ReleaseRow(line, head));
        Grid Line(params FrameworkElement[] fields)
        {
            double[] widths = [-1.06, -4.9, -.62, -.78, -.72, -.72, -.72, -.48];
            var line = ReleaseLine(35, fields.Select((f, i) => (widths[i], f)).ToArray());
            double[] minimum = [92, 128, 58, 70, 57, 57, 57, 43];
            for (int i = 0; i < fields.Length; i++) line.ColumnDefinitions[i].MinWidth = minimum[i];
            return line;
        }
        string[] labels = ["工单号", "标题", "类型", "状态", "开发", "经办人", "测试人", "项目"];
        var titles = Line(labels.Select(s => ReleaseText(s, Muted, 10)).ToArray());
        titles.Height = 33;
        Row(titles, true);
        foreach (var t in tasks)
        {
            var key = ReleaseText(t.Key, AccentBlue, 11);
            key.Cursor = Cursors.Hand;
            key.Focusable = true;
            key.MouseLeftButtonUp += (_, _) => OpenTask(t);
            key.KeyDown += (_, e) => { if (e.Key == Key.Enter) OpenTask(t); };
            Row(Line(key, ReleaseText(t.Summary, IslandTheme.Ink, 11), TagLabel(t.Type, IslandTheme.Muted),
                TagLabel(t.Status, Stage(t) switch { 3 => Green, 2 => Amber, _ => Blue }),
                ReleaseText(t.Developer, IslandTheme.Ink, 11), ReleaseText(t.Assignee, IslandTheme.Ink, 11), ReleaseText(t.Tester, IslandTheme.Ink, 11), ReleaseText(t.Project, IslandTheme.Ink, 11)));
        }
        return panel;
    }
}
