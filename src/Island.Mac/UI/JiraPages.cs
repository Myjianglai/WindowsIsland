using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Island.App.Persistence;
using Island.App.Providers;
using System.Text.Json.Nodes;
using System.Globalization;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private JiraTaskFilter? _jiraFilter;
    private int _jiraOffset;
    private bool _jiraBusy;
    private readonly CancellationTokenSource _lifetime = new();
    private JiraClient Jira() => _jiraCredentials is { } credentials ? new JiraClient(credentials)
        : throw new InvalidOperationException("请先在设置 → Jira 中连接账号。");
    private static string[] Values(TextBox box) => (box.Text??"").Split([',','，','\n'],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);

    private void ShowJiraTasks()=>ShowJiraTasks(null);

    private void ShowJiraTasks(Func<JiraClient>? importClientFactory)
    {
        _body.Children.Clear();PageHeading("Jira 任务", "查询任务、加入待办，以及汇总开发 / 设计 / 测试工时");
        if(_jiraCredentials is null){_body.Children.Add(Empty("尚未连接 Jira","在设置中连接工作账号后即可查询。"));_body.Children.Add(Primary("配置 Jira",()=>OpenSettings("Jira")));return;}
        var account=_jiraCredentials.Username;
        var queryProfile=JiraQueryStore.List(account);
        var filter=_jiraFilter ?? JiraFieldPreferences.ReadFilter(account);
        TextBox Field(string prompt,string[]? value=null)=>new(){Watermark=prompt,Text=string.Join(",",value??[]),MinWidth=140};
        var project=Field("项目，如 HB,HDCS",filter?.Project);var type=Field("类型，逗号分隔",filter?.Type);var status=Field("状态，逗号分隔",filter?.Status);
        var version=Field("解决版本",filter?.Version);var developer=Field("开发人用户名",filter?.Developer??[_jiraCredentials.Username]);var assignee=Field("经办人用户名",filter?.Assignee);
        var from=new CalendarDatePicker{SelectedDate=filter?.DevelopmentFrom,Watermark="开发日期从",Width=155};var until=new CalendarDatePicker{SelectedDate=filter?.DevelopmentTo,Watermark="到",Width=155};
        var designFrom=new CalendarDatePicker{SelectedDate=filter?.DesignFrom,Watermark="设计日期从",Width=155};var designTo=new CalendarDatePicker{SelectedDate=filter?.DesignTo,Watermark="到",Width=155};
        var simpleFields = new StackPanel{Spacing=6,Children={Row(project,type,status,version),Row(developer,assignee,from,until),Row(designFrom,designTo)}};
        var simpleForm = Card(simpleFields);
        var rules = JiraFieldPreferences.Load(false);
        var extras = rules.Values.Where(rule => rule.Visible).ToArray();
        var columns = JiraTotalField.BuiltIn.Concat(new[] {
            JiraTotalField.FromColumn("status","状态","status",true),
            JiraTotalField.FromColumn("assignee","经办人","user",true),
            JiraTotalField.FromColumn("issuetype","问题类型","issuetype",true),
            JiraTotalField.FromColumn("summary","主题","string",true)
        }).Concat(rules.Values.Select(r => JiraTotalField.FromColumn(r.Id,r.Name,r.Type,r.Visible)))
            .DistinctBy(f => f.Id).ToArray();
        var extraControls = rules.Values.Where(rule => rule.Filter && !BuiltInFilters.Contains(rule.Id))
            .Select(rule => (Rule: rule, Input: Field(rule.Name, (filter?.ExtraFilters?.FirstOrDefault(item => item.Id == rule.Id)?.DefaultValue
                ?? rule.DefaultValue).Split('\n', StringSplitOptions.RemoveEmptyEntries)))).ToArray();
        foreach (var (rule, input) in extraControls) simpleFields.Children.Add(Row(Muted(rule.Name), input));
        JiraTaskFilter BasicFilter() => new(Values(project), Values(type), Values(status), Values(version), Values(developer),
            Values(assignee), from.SelectedDate, until.SelectedDate, designFrom.SelectedDate, designTo.SelectedDate,
            ExtraFilters: extraControls.Select(pair => pair.Rule with { DefaultValue = string.Join("\n", Values(pair.Input)) }).ToArray());
        var advanced=new TextBox{Text=queryProfile.Jql,Watermark="输入或粘贴完整 JQL 查询",AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,MinHeight=95,MaxLength=12000};
        var mode=new ComboBox{ItemsSource=new[]{"基础筛选","自定义 JQL"},SelectedIndex=queryProfile.Advanced?1:0,MinWidth=140};
        var advancedPanel=new StackPanel{Spacing=5,Children={advanced,Muted("完整按 JQL 查询，可指定项目、人员、日期、状态、自定义字段及 ORDER BY。",11)}};
        simpleForm.IsVisible=!queryProfile.Advanced;advancedPanel.IsVisible=queryProfile.Advanced;
        mode.SelectionChanged+=(_,_)=>{bool custom=mode.SelectedIndex==1;if(custom&&string.IsNullOrWhiteSpace(advanced.Text))advanced.Text=BasicFilter().ToJql();simpleForm.IsVisible=!custom;advancedPanel.IsVisible=custom;};
        var presetName=new TextBox{Watermark="常用查询名称",Width=170};
        _body.Children.Add(JiraFilterImporter(()=>imported=>
        {
            advanced.Text=imported.Jql;mode.SelectedIndex=1;presetName.Text=imported.Name;
        },importClientFactory));
        _body.Children.Add(Row(mode,Flat("收起态工时查询",()=>OpenSettings("基础配置"))));
        _body.Children.Add(simpleForm);_body.Children.Add(advancedPanel);
        var presets=new ComboBox{ItemsSource=(queryProfile.Saved??[]).Select(item=>item.Name).ToArray(),PlaceholderText="常用查询",MinWidth=180};
        presets.SelectionChanged+=(_,_)=>{if(presets.SelectedItem is string name&&queryProfile.Saved?.FirstOrDefault(item=>item.Name==name) is{}saved){advanced.Text=saved.Jql;mode.SelectedIndex=1;presetName.Text=name;}};
        Task<string> Query(JiraTaskFilter filter)=>mode.SelectedIndex==1
            ?Task.FromResult(JiraQueryText.Validate(advanced.Text)):Jira().TaskJql(filter,_lifetime.Token);
        _body.Children.Add(Row(presets,presetName,ActionButton("保存为常用查询",async()=>
        {
            string name=presetName.Text?.Trim()??"";if(name.Length==0||name.Length>80)throw new ArgumentException("请输入1–80字的查询名称。");
            string jql=await Query(BasicFilter());await Jira().ValidateQuery(jql,_lifetime.Token);
            if(_jiraCredentials?.Username!=account)throw new InvalidOperationException("账号已切换，请重新保存查询。");
            var saved=(queryProfile.Saved??[]).Where(item=>item.Name!=name).Append(new JiraSavedQuery(name,jql)).ToArray();
            if(saved.Length>30)throw new ArgumentException("最多保存30条常用查询。");
            queryProfile=new(mode.SelectedIndex==1,jql,saved);JiraQueryStore.SaveList(account,queryProfile);presets.ItemsSource=saved.Select(item=>item.Name).ToArray();_status.Text="常用查询已保存";
        }),Flat("删除常用查询",()=>
        {
            if(presets.SelectedItem is not string name)return;
            queryProfile=queryProfile with{Saved=(queryProfile.Saved??[]).Where(item=>item.Name!=name).ToArray()};JiraQueryStore.SaveList(account,queryProfile);presets.ItemsSource=queryProfile.Saved.Select(item=>item.Name).ToArray();
        })));

        var result=new StackPanel{Spacing=4};var summary=Muted("");
        var totalLines = new StackPanel { Spacing = 6 };
        string? appliedJql=null;
        int appliedCount = 0;
        string pageLabel = "";
        int revision = 0;
        summary.TextWrapping = TextWrapping.Wrap;
        async Task RefreshTotals()
        {
            if (appliedJql is not { } query) return;
            int request = ++revision;
            summary.Text = pageLabel + "\n正在计算合计…";
            try
            {
                var totals = await Jira().TaskTotals(query, JiraTotalGroup.Load(account), appliedCount == 0, _lifetime.Token, columns);
                if (request != revision || _jiraCredentials?.Username != account) return;
                summary.Text = pageLabel;
                totalLines.Children.Clear();
                foreach (var line in totals)
                {
                    var row = Row(Text(line.Title, 13));
                    if (line.Error != null) row.Children.Add(Muted(line.Error));
                    foreach (var value in line.Values)
                    {
                        var number = Text($"{value.Number:G29} {value.Unit}".TrimEnd(), 14);
                        number.FontWeight = FontWeight.SemiBold;
                        Resource(number, TextBlock.ForegroundProperty, "IslandAccent");
                        row.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6,
                            Margin = new Thickness(14,0,0,0), Children = { Muted(value.Label,12), number } });
                    }
                    totalLines.Children.Add(row);
                }
            }
            catch (Exception ex) { if (request == revision) summary.Text = pageLabel + "\n" + FriendlyError(ex); }
        }
        var previous=Flat("上一页",()=>{});var next=Flat("下一页",()=>{});
        async Task Search(int offset)
        {
            if(_jiraBusy)return;
            using var busy = JiraBusy("正在查询 Jira 任务");
            ++revision;totalLines.Children.Clear();_jiraBusy=true;summary.Text="正在查询…";previous.IsEnabled=next.IsEnabled=false;
            try
            {
                if(mode.SelectedIndex==0 && (from.SelectedDate>until.SelectedDate || designFrom.SelectedDate>designTo.SelectedDate))throw new ArgumentException("开始日期不能晚于结束日期。");
                var requested=BasicFilter();bool useAdvanced=mode.SelectedIndex==1;string jql=await Query(requested);
                if(offset>0&&appliedJql!=jql)offset=0;
                var client=Jira();
                var rows=await client.SearchTasks(jql,offset,50,extras.Select(c=>c.Id).Except(JiraTaskRow.SearchFields.Split(',')).ToArray());
                if(_jiraCredentials?.Username!=account)return;
                appliedJql=jql;
                _jiraFilter=requested;_jiraOffset=offset;JiraFieldPreferences.WriteFilter(account,requested);
                queryProfile=queryProfile with{Advanced=useAdvanced,Jql=jql};JiraQueryStore.SaveList(account,queryProfile);
                result.Children.Clear();
                foreach(var item in rows.Tasks)
                {
                    var dock=new DockPanel();var actions=Row(ActionButton("打开",async()=>await MacServices.Open(JiraClient.Site+"/browse/"+Uri.EscapeDataString(item.Key))),
                        Flat("加入待办",()=>AddJiraTodo(item)));
                    DockPanel.SetDock(actions,Dock.Right);dock.Children.Add(actions);
                    var content=new StackPanel{Spacing=4,Children={Text($"{item.Key} · {item.Summary}",14),Muted($"{item.Status} · {item.Assignee} · {item.Type} · 开发 {item.ActualDevelopment} / 设计 {item.ActualDesign}")}};
                    foreach (var field in extras)
                        content.Children.Add(Muted($"{field.Name}   {item.Extra.GetValueOrDefault(field.Id,"—")}"));
                    dock.Children.Add(content);result.Children.Add(Card(dock,outline:true));
                }
                appliedCount = rows.Total;
                pageLabel = $"共 {rows.Total} 项 · {(rows.Total==0?0:offset+1)}–{offset+rows.Tasks.Length}";
                await RefreshTotals();
                previous.IsEnabled=offset>0;next.IsEnabled=offset+rows.Tasks.Length<rows.Total;
                if(rows.Tasks.Length==0)result.Children.Add(Empty("没有匹配任务","调整筛选条件后重新查询。"));
            }
            catch(Exception ex){summary.Text=FriendlyError(ex);}
            finally{_jiraBusy=false;}
        }
        previous.Click+=async(_,_)=>await Search(Math.Max(0,_jiraOffset-50));next.Click+=async(_,_)=>await Search(_jiraOffset+50);
        _body.Children.Add(Row(ActionButton("查询",()=>Search(0)),Flat("重置筛选",()=>
        {
            _jiraFilter=new([],[],[],[],[],[]);_jiraOffset=0;
            JiraFieldPreferences.WriteFilter(account,_jiraFilter);
            JiraQueryStore.SaveList(account,queryProfile with{Advanced=false,Jql=""});
            ShowJiraTasks();
        }),Flat("自定义合计",()=>EditTaskTotals(account, RefreshTotals, columns)),Flat("计算本月工时",ShowMonthlyHours),Flat("创建任务",()=>SelectPage("Jira")),Flat("配置",()=>OpenSettings("Jira"))));
        _body.Children.Add(summary);_body.Children.Add(totalLines);_body.Children.Add(Row(previous,next));_body.Children.Add(result);
        if(!_previewMode)_=Search(_jiraOffset);
    }

    private void AddJiraTodo(JiraTaskRow task)
    {
        if (!_prefs.TodoEnabled) { _status.Text = "请先在设置中启用待办"; return; }
        string url=JiraClient.Site+"/browse/"+Uri.EscapeDataString(task.Key);
        if(_todo.Items.Any(item=>string.Equals(item.Url,url,StringComparison.OrdinalIgnoreCase))){_status.Text="该任务已在待办中";return;}
        var row=new TodoItem(Guid.NewGuid(),$"{task.Key} · {task.Summary}",null,0,Url:url,PlannedDay:DateOnly.FromDateTime(_date));
        _status.Text=_todo.Save(_todo.Items.Append(row).ToArray())?$"已加入 {_date:MM-dd} 的待办":"无法保存待办";
    }

    private void EditTaskTotals(string account, Func<Task> refresh, JiraTotalField[] columns)
    {
        var list = new StackPanel { Spacing = 12 };
        var readers = new List<Func<JiraTotalGroup>>();
        var error = Muted("");
        void AddGroup(JiraTotalGroup group)
        {
            var name = new TextBox { Watermark = "分组名称（可选）", Text = group.Name, MaxLength = 30 };
            var condition = new TextBox { Watermark = "附加 JQL，例如 status = Closed", Text = group.Condition,
                TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MinHeight = 56, MaxHeight = 120 };
            var options = columns.Where(f => f.Visible || group.Fields.Contains(f.Key)).ToArray();
            var selected = group.Fields.Intersect(options.Select(f=>f.Key)).ToHashSet();
            var fields = new WrapPanel();
            var counter = Muted("");
            void DrawFields()
            {
                counter.Text = $"合计字段     已选 {selected.Count} / {options.Length}";
                fields.Children.Clear();
                foreach (var field in options)
                {
                    var key = field.Key;
                    var label = field.DisplayName + (field.Visible ? "" : "（已隐藏）");
                    void Toggle() { if (!selected.Add(key)) selected.Remove(key); DrawFields(); }
                    var chip = selected.Contains(key) ? Primary("✓  " + label, Toggle) : Flat("＋  " + label, Toggle);
                    chip.Margin = new Thickness(3);
                    chip.HorizontalAlignment = HorizontalAlignment.Stretch;
                    chip.HorizontalContentAlignment = HorizontalAlignment.Center;
                    chip.MinHeight = 36;
                    fields.Children.Add(chip);
                }
            }
            DrawFields();
            JiraTotalGroup Read() => new(name.Text?.Trim() ?? "", condition.Text?.Trim() ?? "",
                group.Fields.Concat(options.Select(f=>f.Key)).Distinct().Where(selected.Contains).ToArray());
            readers.Add(Read);
            var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            top.Children.Add(name);
            var panel = new StackPanel { Spacing = 10, Children = { top, Muted("附加条件 · JQL"), condition, counter, fields } };
            var card = Card(panel, outline:true);
            var remove = Flat("删除", () => { list.Children.Remove(card); readers.Remove(Read); if (readers.Count == 0) AddGroup(new("", "", [])); });
            Grid.SetColumn(remove,1);
            top.Children.Add(remove);
            list.Children.Add(card);
        }
        void Populate(JiraTotalGroup[] groups)
        {
            readers.Clear();
            list.Children.Clear();
            foreach (var group in groups) AddGroup(group);
        }
        var dialog = new Window { Title = "自定义合计", Width = 620, Height = 540, MinHeight = 350, MinWidth = 430,
            WindowStartupLocation = WindowStartupLocation.CenterOwner };
        try { Populate(JiraTotalGroup.Load(account)); }
        catch { Populate(JiraTotalGroup.Defaults); error.Text = "读取配置失败，已载入默认值。"; }
        var layout = new Grid { Margin = new Thickness(18), RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        layout.Children.Add(new StackPanel { Spacing = 5, Children = { Text("合计规则",20), Muted("统计当前筛选的全部页。附加 JQL 留空即统计全部。") } });
        var scroll = new ScrollViewer { Content = list, Margin = new Thickness(0,12) };
        Grid.SetRow(scroll,1);
        layout.Children.Add(scroll);
        var footer = new StackPanel { Children = { error, Row(
            Flat("＋ 添加分组", () => { AddGroup(new("", "", ["count"])); scroll.ScrollToEnd(); }),
            Flat("恢复默认", () => Populate(JiraTotalGroup.Defaults)),
            Flat("取消", dialog.Close), Primary("保存并计算", () =>
            {
                try
                {
                    JiraTotalGroup.Save(account, readers.Select(read => read()).ToArray(), columns);
                    dialog.Close(true);
                }
                catch (Exception ex) { error.Text = ex.Message; }
            })) } };
        Grid.SetRow(footer,2);
        layout.Children.Add(footer);
        dialog.Content = layout;
        _ = ShowEditor();
        async Task ShowEditor()
        {
            if (await dialog.ShowDialog<bool>(this) && _jiraCredentials?.Username == account && _page == "Jira 任务")
                await refresh();
        }
    }

    private Window? _jiraCreateWindow;
    private readonly Border _draftMask = NewMask();
    private Action? _clearDraftHistory;
    private StackPanel? _jiraDraft;
    private string? _draftAccount;

    private void OpenJiraCreateWindow()
    {
        if (_jiraCredentials is null) { OpenSettings("Jira"); return; }
        if (_jiraCreateWindow is { } current)
        {
            if (current.WindowState == WindowState.Minimized) current.WindowState = WindowState.Normal;
            current.Activate();
            return;
        }
        var draft = JiraDraft(_jiraCredentials.Username);
        _body.Children.Remove(draft);
        var scroll = new ScrollViewer { Content = draft, Margin = new Thickness(20) };
        var window = new Window { Title = "Jira 建单", Width = 840, Height = 690, MinWidth = 540, MinHeight = 380,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, Content = new Grid { Children={scroll,_draftMask} } };
        _jiraCreateWindow = window;
        window.Closed += (_, _) =>
        {
            ((Grid)window.Content!).Children.Remove(_draftMask);
            scroll.Content = null;
            _jiraCreateWindow = null;
            if (_page == "Jira" && _jiraDraft != null) ShowJiraCreate();
        };
        if (_page == "Jira") ShowJiraCreate();
        window.Show();
        window.Activate();
    }

    private void ShowJiraCreate()
    {
        _body.Children.Clear();
        PageHeading("创建 Jira 任务","从服务端读取可创建字段，提交前检查必填项。");
        if(_jiraCredentials is null){_body.Children.Add(Primary("连接 Jira",()=>OpenSettings("Jira")));return;}
        _body.Children.Add(Flat(_jiraCreateWindow == null ? "独立窗口 ↗" : "查看建单窗口 ↗", OpenJiraCreateWindow));
        if (_jiraCreateWindow == null) _body.Children.Add(JiraDraft(_jiraCredentials.Username));
    }

    private StackPanel JiraDraft(string accountName)
    {
        if (_jiraDraft != null && _draftAccount == accountName) return _jiraDraft;
        _draftAccount = accountName;
        var draft = new StackPanel { Spacing = 8 };
        var feedback = Muted("");
        feedback.TextWrapping = TextWrapping.Wrap;
        Button DraftAction(string title, Func<Task> action) => ActionButton(title, async () =>
        {
            using var busy = _jiraCreateWindow == null ? JiraBusy(title) : JiraBusy(title,_draftMask,draft);
            feedback.Text = "";
            try { await action(); }
            catch (Exception error) { feedback.Text = FriendlyError(error); }
        });
        var last = JiraCreateHistory.Load(accountName).Last;
        var project = new TextBox { Watermark = "项目代号，如 HB", Text = last?.Project ?? "HB" };
        bool changedProject = false;
        JiraPicker? versions = null;
        var type = new TextBox { Watermark = "任务类型", Text = "开发" };
        var parent = new TextBox { Watermark = "父任务单号（仅子任务）" };
        var demand = new TextBox { Watermark = "关联需求单号（PH / PRP，可留空）" };
        var subject = new TextBox { Watermark = "填写任务主题" };
        var form = new StackPanel { Spacing = 8 };
        project.TextChanged += (_,_) =>
        {
            if (string.Equals(project.Text?.Trim(),last?.Project??"HB",StringComparison.OrdinalIgnoreCase) && versions==null) return;
            changedProject = true;
            versions?.Set([]);
        };
        var retained = new Dictionary<string,TextBox>();
        _clearDraftHistory = () =>
        {
            last = null;
            versions?.Set([]);
            foreach (var (id,box) in retained)
                box.Text = id is "customfield_10108" or "customfield_10202" ? accountName : "";
            project.Text = "HB";
        };
        string? issueType = null;
        bool subtask = false;
        var readers = new Dictionary<string, Func<object?>>();

        StackPanel Field(string label, Control input) =>
            new() { Spacing = 5, Children = { Muted(label), input } };
        Grid Pair(Control left, Control right)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,12,*") };
            grid.Children.Add(left);
            Grid.SetColumn(right, 2);
            grid.Children.Add(right);
            return grid;
        }

        draft.Children.Add(Card(new StackPanel
        {
            Spacing = 8,
            Children = { Pair(Field("任务类型", type), Field("目标项目", project)),
                Pair(Field("父任务", parent), Field("关联需求", demand)) }
        }, outline: true));
        var taskInfo = new StackPanel { Spacing = 8, Children = {
            Text("任务信息", 16), Field("主题", subject),
            Muted("填写目标项目和任务类型后，读取 Jira 字段以加载当前项目支持的选项。")
        } };
        draft.Children.Add(Card(taskInfo, outline: true));
        draft.Children.Add(Flat("字段设置", () => OpenSettings("建单")));
        Button readFields = null!;
        readFields = DraftAction("读取 Jira",async()=>
        {
            string creationProject = project.Text?.Trim() ?? "";
            string creationType = type.Text?.Trim() ?? "";
            string parentKey = parent.Text?.Trim().ToUpperInvariant() ?? "";
            var account = _jiraCredentials ?? throw new InvalidOperationException("请先连接 Jira。");
            var client = new JiraClient(account);
            var meta = await client.Metadata(creationProject, creationType);
            var rules = JiraFieldPreferences.Load(true);
            JsonNode? parentFields = null;
            if (meta["subtask"]?.GetValue<bool>() == true && parentKey.Length > 0)
            {
                if (!System.Text.RegularExpressions.Regex.IsMatch(parentKey, @"^(HB|HDCS)-[0-9]+$"))
                    throw new ArgumentException("请输入 HB 或 HDCS 父任务单号。");
                parentFields = (await client.Issue(parentKey, allFields: true))["fields"];
                if (!creationProject.Equals(JiraClient.Text(parentFields?["project"]?["key"]), StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("子任务项目须与父任务相同。");
                if (string.IsNullOrWhiteSpace(demand.Text))
                {
                    var links = JiraClient.Items(parentFields?["issuelinks"])
                        .Where(link => JiraClient.Text(link["type"]?["id"]) == "10600")
                        .Select(link => JiraClient.Text(link["inwardIssue"]?["key"]))
                        .Where(key => System.Text.RegularExpressions.Regex.IsMatch(key, @"^(PH|PRP)-[0-9]+$"))
                        .Distinct().ToArray();
                    if (links.Length == 1) demand.Text = links[0];
                }
            }
            issueType=JiraClient.Text(meta["id"]);subtask=meta["subtask"]?.GetValue<bool>()==true;
            form.Children.Clear();readers.Clear();retained.Clear();
            var previousVersions = versions?.Values;
            versions = null;
            var saved = subtask ? null : JiraCreateHistory.Load(accountName).Last;
            foreach(var pair in (meta["fields"] as JsonObject)??new JsonObject())
            {
                if(pair.Key is "project" or "issuetype" or "parent" || pair.Value is null)continue;
                var field=pair.Value;string label=JiraClient.Text(field["name"]);bool required=field["required"]?.GetValue<bool>()==true;
                string schema=JiraClient.Text(field["schema"]?["type"]);
                rules.TryGetValue(pair.Key, out var rule);
                if (rule is { Visible: false } && !required) continue;
                required |= rule?.Required == true;
                string initial = rule?.DefaultValue ?? "";
                label = pair.Key switch { "customfield_10108"=>"开发人","customfield_10109"=>"测试人","customfield_10202"=>"设计人",_=>label };
                initial = pair.Key switch
                {
                    "customfield_10108" => saved?.Developer ?? (initial.Length>0?initial:accountName),
                    "customfield_10109" => saved?.Tester ?? initial,
                    "customfield_10202" => saved?.Designer ?? (initial.Length>0?initial:accountName),
                    "customfield_10302" => saved?.DesignDate?.ToString("yyyy-MM-dd") ?? initial,
                    "customfield_10205" => saved?.DevelopmentDate?.ToString("yyyy-MM-dd") ?? initial,
                    "customfield_16100" when initial.Length==0 => "否",
                    "customfield_19100" when initial.Length==0 => "h6-海鼎多业态商业自动化管理软件",
                    _ => initial
                };
                var inherited = parentFields?[pair.Key];
                if (initial.Length == 0 && pair.Key is "customfield_10204" or "customfield_12914" or "fixVersions")
                {
                    initial = inherited switch
                    {
                        JsonArray values => string.Join(",", values.OfType<JsonObject>().Select(value => JiraClient.Text(value["id"]))),
                        JsonObject value => JiraClient.Text(value["id"] ?? value["name"]),
                        _ => JiraClient.Text(inherited)
                    };
                }
                var options=JiraClient.Items(field["allowedValues"]).ToArray();Control editor;
                if (pair.Key == "summary")
                {
                    if (string.IsNullOrWhiteSpace(subject.Text)) subject.Text = initial;
                    readers[pair.Key] = () => string.IsNullOrWhiteSpace(subject.Text)
                        ? throw new InvalidOperationException("请填写任务主题。") : subject.Text.Trim();
                    continue;
                }
                if (pair.Key=="fixVersions")
                {
                    versions = new JiraPicker("输入解决版本，回车选择，可多选");
                    var list = options.Select(o => new JiraOption(JiraClient.Text(o["id"]),JiraClient.Text(o["name"]??o["value"]))).ToArray();
                    if (list.Length==0)
                        list = await client.CreateVersions(creationProject,_lifetime.Token);
                    versions.Options(list);
                    var defaults = previousVersions ?? (!changedProject && saved?.Project==creationProject ? saved.Versions : initial.Split(','));
                    versions.Set(list.Where(o=>defaults.Contains(o.Id)||defaults.Contains(o.Label)));
                    editor=versions;
                    readers[pair.Key]=()=>versions.Pending ? throw new ArgumentException("请从候选列表选择解决版本。") :
                        versions.Values.Length>0 ? versions.Values.Select(id=>new{id}).ToArray() : null;
                }
                else if(pair.Key=="customfield_19100")
                {
                    string projectId=JiraClient.Text(JiraClient.Items(meta["fields"]?["project"]?["allowedValues"]).FirstOrDefault()?["id"]);
                    var products = await client.StandardProducts(projectId,issueType,_lifetime.Token,useCache:true);
                    var select = new AutoCompleteBox { ItemsSource=products, MinimumPrefixLength=0, FilterMode=AutoCompleteFilterMode.Contains,
                        Text=initial,Watermark="搜索标准产品" };
                    editor=select;
                    readers[pair.Key]=()=>string.IsNullOrWhiteSpace(select.Text)?null:select.Text.Trim();
                }
                else if (options.Length > 0 && schema == "array")
                {
                    var choices = new ListBox { MaxHeight = 140, SelectionMode = SelectionMode.Multiple };
                    var values = options.Select(option => new JiraOption(JiraClient.Text(option["id"]),
                        JiraClient.Text(option["value"] ?? option["name"] ?? option["id"]))).Where(option => option.Id.Length > 0).ToArray();
                    choices.ItemsSource = values;
                    var defaults = initial.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    foreach (var option in values.Where(option => defaults.Contains(option.Id) || defaults.Contains(option.Label)))
                        choices.SelectedItems?.Add(option);
                    editor = choices;
                    readers[pair.Key] = () => choices.SelectedItems is { Count: > 0 } selected
                        ? selected.OfType<JiraOption>().Select(option => new { id = option.Id }).ToArray() : null;
                }
                else if(options.Length>0 && schema!="array")
                {
                    var select=new ComboBox{ItemsSource=options.Select(option=>new JiraOption(JiraClient.Text(option["id"]??option["value"]??option["name"]),JiraClient.Text(option["value"]??option["name"]??option["id"]))).ToArray(),HorizontalAlignment=HorizontalAlignment.Stretch};
                    select.SelectedItem = ((JiraOption[])select.ItemsSource!).FirstOrDefault(option =>
                        option.Id == initial || option.Label.Equals(initial, StringComparison.OrdinalIgnoreCase));
                    editor=select;readers[pair.Key]=()=>select.SelectedItem is JiraOption option?new{id=option.Id}:null;
                }
                else
                {
                    var input=new TextBox{Text=initial,Watermark=schema=="array"?"逗号分隔；选项填 ID":schema=="date"?"yyyy-MM-dd":label,AcceptsReturn=pair.Key=="description",MinHeight=pair.Key=="description"?90:32};editor=input;
                    if (pair.Key is "customfield_10108" or "customfield_10109" or "customfield_10202" or "customfield_10302" or "customfield_10205")
                        retained[pair.Key] = input;
                    readers[pair.Key]=()=>
                    {
                        if(string.IsNullOrWhiteSpace(input.Text))return null;
                        string text=input.Text.Trim();
                        if(schema=="number")return decimal.Parse(text,CultureInfo.InvariantCulture);
                        if(schema=="user")return new{name=text};
                        if(schema=="array")return text.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries).Select(value=>options.Length>0?(object)new{id=value}:value).ToArray();
                        return text;
                    };
                }
                var read=readers[pair.Key];readers[pair.Key]=()=>read()??(required?throw new InvalidOperationException($"请填写「{label}」。"):null);
                form.Children.Add(new StackPanel{Children={Text(label+(required?" *":""),12),editor}});
            }
            string? createdKey = null;
            Button? submit = null;
            submit = DraftAction("确认创建任务", async () =>
            {
                if (_jiraCredentials != account) throw new InvalidOperationException("Jira 账号已变化，请重新读取创建字段。");
                if (!string.Equals(project.Text?.Trim(), creationProject, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(type.Text?.Trim(), creationType, StringComparison.OrdinalIgnoreCase) ||
                    (subtask && !string.Equals(parent.Text?.Trim(), parentKey, StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException("项目、类型或父任务已改变，请重新读取创建字段。");
                string demandKey = demand.Text?.Trim().ToUpperInvariant() ?? "";
                if (demandKey.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(demandKey, @"^(PH|PRP)-[0-9]+$"))
                    throw new ArgumentException("请输入 PH 或 PRP 需求单号。");
                if (createdKey is null)
                {
                    if (demandKey.Length > 0) await client.Issue(demandKey);
                    var fields = new Dictionary<string,object>{["project"]=new{key=creationProject},["issuetype"]=new{id=issueType}};
                    if (subtask)
                    {
                        if (parentFields is null) throw new ArgumentException("请先填写父任务并重新读取创建字段。");
                        fields["parent"] = new { key = parentKey };
                    }
                    foreach (var (id, read) in readers) if (read() is { } value) fields[id] = value;
                    createdKey = await client.Create(fields);
                    submit!.Content = $"重试关联 {createdKey}";
                    string Value(string id)=>retained.GetValueOrDefault(id)?.Text?.Trim()??"";
                    DateTime? Date(string id)=>DateTime.TryParse(Value(id),out var value)?value:null;
                    if (!subtask)
                    {
                        last = new JiraLastEntry(DateTimeOffset.UtcNow,creationProject,versions?.Values??[],
                            Value("customfield_10108"),Value("customfield_10109"),Value("customfield_10202"),
                            Date("customfield_10302"),Date("customfield_10205"));
                        try { (JiraCreateHistory.Load(accountName) with {Last=last}).Save(accountName); }
                        catch(Exception ex) { feedback.Text = $"已建单，记录保存失败。{FriendlyError(ex)}"; }
                    }
                }
                if (demandKey.Length > 0)
                {
                    try
                    {
                        if (!await client.HasDemandLink(createdKey, demandKey)) await client.Link(createdKey, demandKey);
                    }
                    catch (Exception error)
                    {
                        throw new IOException($"已创建 {createdKey}，需求关联未确认，可在当前表单重试。{FriendlyError(error)}");
                    }
                }
                form.Children.Clear();
                form.Children.Add(Text($"已创建 {createdKey}",16));
                form.Children.Add(Row(Primary("新建下一单",()=>
                {
                    createdKey=null;subject.Text=demand.Text=parent.Text="";
                    form.Children.Clear();feedback.Text="";changedProject=false;
                    versions=null;
                    readFields.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                }),Flat("返回任务列表",()=>
                {
                    _jiraDraft=null;_jiraCreateWindow?.Close();SelectPage("Jira 任务");
                })));
            });form.Children.Add(submit);
        });
        draft.Children.Add(readFields);
        taskInfo.Children.Add(form);
        draft.Children.Add(feedback);
        return _jiraDraft = draft;
    }
}
