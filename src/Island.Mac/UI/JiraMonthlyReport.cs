using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Island.App.Providers;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private void ShowMonthlyHours()
    {
        if (_jiraCredentials is not { } login) { OpenSettings("Jira"); return; }
        var client = Jira();
        string account = login.Username;
        string initial = _jiraFilter?.Developer is [var selected] ? selected : account;
        var person = new JiraPicker("姓名或账号", true, false) { Width = 166 };
        var project = new JiraPicker("全部项目", inline:false);
        var types = new JiraPicker("按统计规则");
        var status = new JiraPicker("全部状态", inline:false);
        var from = new CalendarDatePicker { Width = 146 };
        var to = new CalendarDatePicker { Width = 146 };
        var period = JiraSettlementPeriod.At(DateTime.Today);
        var tags = new WrapPanel();
        var editor = new StackPanel { IsVisible = false, Spacing = 5 };
        var standardEditor = new StackPanel { IsVisible = false };
        var days = new NumericUpDown { Minimum = 0, Increment = .5m, Width = 100 };
        var daily = new NumericUpDown { Minimum = .01m, Maximum = 24, Increment = .5m, Width = 100 };
        var cards = new Avalonia.Controls.Primitives.UniformGrid { Columns=4 };
        var table = new StackPanel { Spacing = 5 };
        var totals = new StackPanel();
        var message = Muted("");
        var (included,rules) = JiraQueryStore.MonthlyTotals(account);
        JiraMonthlyHoursRow[]? rows = null;
        MonthlyWorkStandard standard = new(0,8);
        bool descending = true;
        string User() => person.Values.FirstOrDefault() ?? "";
        int Weekdays() => from.SelectedDate is {} a && to.SelectedDate is {} b ? MonthlyWorkStandard.Weekdays(a,b) : 0;
        static JiraOption Option(string value) => new(value,value);
        var export = ActionButton("导出报表 ↗",async () =>
        {
            if (rows is not {Length:>0} || from.SelectedDate is not {} a || to.SelectedDate is not {} b) return;
            var data = rows;
            var user = User();
            var target = standard;
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                { SuggestedFileName = $"Jira-工时-{a:yyyyMMdd}-{b:yyyyMMdd}.xlsx", DefaultExtension = "xlsx" });
            if (file?.TryGetLocalPath() is {} path) JiraMonthlyWorkbook.Write(path,user,a,b,target,data);
        });
        var sort = Flat("合计工时 ↓",()=>{});
        sort.Click += (_,_) => { descending = !descending; Render(); };
        TextBlock Strong(string value, string? color = null, int size = 14)
        {
            var label = Text(value,size);
            label.FontWeight = FontWeight.Bold;
            if (color != null) label.Foreground = Brush.Parse(color);
            return label;
        }
        void Render()
        {
            export.IsEnabled = sort.IsEnabled = rows is {Length:>0};
            sort.Content = descending ? "合计工时 ↓" : "合计工时 ↑";
            cards.Children.Clear(); table.Children.Clear(); totals.Children.Clear();
            decimal total = rows?.Sum(x=>x.Total) ?? 0;
            var rate = rows == null ? null : standard.Completion(total);
            void Metric(string title, string value, Control note)
            {
                var item = Card(new StackPanel { Spacing=4, Children={Muted(title),Strong(value,null,21),note} });
                 item.Margin=new Thickness(0,0,6,6); cards.Children.Add(item);
            }
            Metric("本月总工时",rows==null?"—":$"{total:0.##} h",Muted(included.Description));
            Metric("参与任务",rows==null?"—":$"{rows.Length} 项",Muted("按单号去重"));
            var goal = Row(Strong($"目标 {standard.Target:0.##} h",_prefs.Light?"#4856C9":"#B3BBFF",12));
            if (rate != null)
            {
                var gap=standard.Target-total;
                goal.Children.Add(Strong(gap==0?" 已达标":$"  {(gap>0?"还差":"超出")} {Math.Abs(gap):0.##} h",
                    gap>0?(_prefs.Light?"#A8530A":"#FFBF70"):(_prefs.Light?"#187452":"#7BDBBC"),12));
            }
            Metric("投入达成率",rate?.ToString("0.0%")??"—",goal);
            Metric("工作日",$"{standard.Days:0.##} 天",Flat($"每天 {standard.DailyHours:0.##} h · 编辑",()=>
            {
                days.Value=standard.Days; daily.Value=standard.DailyHours;
                standardEditor.IsVisible=!standardEditor.IsVisible;
            }));
            if (rows == null) return;
            rows = (descending?rows.OrderByDescending(x=>x.Total):rows.OrderBy(x=>x.Total)).ThenBy(x=>x.Key).ToArray();
            static Grid Line(params Control[] cells)
            {
                var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("108,*,88,59,59,59,68,62"),MinWidth=645 };
                for (int i=0;i<cells.Length;i++) { Grid.SetColumn(cells[i],i);grid.Children.Add(cells[i]); }
                return grid;
            }
            table.Children.Add(Line(Text("任务"),Text("主题"),Text("状态"),Text("开发"),Text("设计"),Text("测试"),Text("合计"),Text("占比")));
            static string Hours(decimal? n)=>n is {} value?$"{value:0.##}h":"—";
            foreach (var row in rows)
            {
                var link=ActionButton(row.Key,()=>MacServices.Open(JiraClient.Site+"/browse/"+Uri.EscapeDataString(row.Key)));
                link.Classes.Add("flat");
                table.Children.Add(Line(new StackPanel{Children={link,Muted(row.Type)}}, Text(row.Summary),Muted(row.Status),
                    Muted(Hours(row.Development)),Muted(Hours(row.Design)),Muted(Hours(row.Test)),Strong(Hours(row.Total)),Muted($"{row.Share:0.0%}")));
            }
            foreach(var rule in rules)
                totals.Children.Add(Text(rule.Name+"  "+string.Join("   ",rule.Calculate(rows).Select(v=>$"{v.Label} {v.Number:0.##}{v.Unit}"))));
        }
        void Standard()
        {
            standardEditor.IsVisible=false;
            standard = new(Weekdays(),JiraQueryStore.DailyHours(account,User()));
        }
        void Changed()
        {
            rows=null; message.Text=""; tags.Children.Clear();
            tags.Children.Add(Muted("已启用  "));
            void Group(string label,JiraPicker filter)
            {
                var values=filter.Values;
                if (values.Length==0 && filter!=types) return;
                var summary=values.Length==0?"按统计规则":filter==status?$"{values.Length} 项":string.Join("、",values);
                var button=Button($"{label}：{summary}  ▾",()=>
                {
                    editor.Children.Clear(); editor.IsVisible=true;
                    if (filter==types) editor.Children.Add(types);
                    var selected=new WrapPanel();
                    foreach(var item in filter.Values)
                        selected.Children.Add(Flat(item+" ×",()=>{filter.Set(filter.Values.Where(x=>x!=item).Select(Option));editor.IsVisible=false;}));
                    editor.Children.Add(selected);
                    editor.Children.Add(Row(Flat("清空该组",()=>{filter.Set([]);editor.IsVisible=false;}),Flat("收起",()=>editor.IsVisible=false)));
                });
                ToolTip.SetTip(button,string.Join("、", values));
                tags.Children.Add(button);
            }
            Group("人员",person);Group("项目",project);Group("类型",types);Group("状态",status);
            Render();
        }
        void Dates(JiraSettlementPeriod next)
        {
            period=next;
            from.SelectedDate=next.Start.ToDateTime(TimeOnly.MinValue);
            to.SelectedDate=next.End.ToDateTime(TimeOnly.MinValue);
        }
        void RefreshDates()
        {
            var next=JiraSettlementPeriod.At(DateTime.Today);
            if (period!=next && from.SelectedDate==period.Start.ToDateTime(TimeOnly.MinValue) &&
                to.SelectedDate==period.End.ToDateTime(TimeOnly.MinValue)) Dates(next);
        }
        void Reset(bool saved)
        {
            editor.IsVisible=false;project.Set([]);types.Set([]);person.Set([Option(initial)]);
            status.Set((saved?JiraQueryStore.MonthlyStatuses(account):MonthlyWorkStandard.DefaultStatuses).Select(Option));
            if (!saved) JiraQueryStore.SaveMonthlyStatuses(account,null);
            Dates(JiraSettlementPeriod.At(DateTime.Today));Standard();Changed();
        }
        Reset(true);
        person.Changed+=()=>{Standard();Changed();};
        project.Changed+=Changed;types.Changed+=Changed;
        status.Changed+=()=>{Changed();JiraQueryStore.SaveMonthlyStatuses(account,status.Values);};
        from.SelectedDateChanged+=(_,_)=>{Standard();Changed();};
        to.SelectedDateChanged+=(_,_)=>{Standard();Changed();};
        var timer=new DispatcherTimer { Interval=TimeSpan.FromMinutes(1) };
        timer.Tick+=(_,_)=>{if(_scroll.IsEnabled&&!from.IsKeyboardFocusWithin&&!to.IsKeyboardFocusWithin)RefreshDates();};
        cards.DetachedFromVisualTree+=(_,_)=>timer.Stop();
        timer.Start();
        standardEditor.Children.Add(Row(Text("工作日"),days,Text("每日小时"),daily,
            Flat("恢复默认",()=>{days.Value=Weekdays();daily.Value=8;}),
            ActionButton("保存",()=>
            {
                if(User()==""||from.SelectedDate is not {} a||to.SelectedDate is not {} b||a>b||
                    days.Value is not {} d||daily.Value is not {} h||d<0||d>(b-a).Days+1||h<=0||h>24)
                    throw new ArgumentException("请检查人员、日期及工时。");
                JiraQueryStore.SaveDailyHours(account,User(),h);
                standard=new(d,h);standardEditor.IsVisible=false;Render();return Task.CompletedTask;
            })));
        var calculate = ActionButton("开始计算",async ()=>
        {
            RefreshDates();
            if (User()=="" || person.Pending || project.Pending || types.Pending || status.Pending ||
                from.SelectedDate is not {} start || to.SelectedDate is not {} end || start>end)
                throw new ArgumentException("请选中候选项并检查日期。");
            using var busy=JiraBusy("正在计算本月工时");
            editor.IsVisible=false;Changed();
            var data=await client.MonthlyTaskHours(User(),start,end,project.Values,types.Values,status.Values,_lifetime.Token);
            if (_jiraCredentials!=login) return;
            rows=JiraMonthlyHoursRow.Recalculate(data,included);
            message.Text=rows.Length==0?"没有符合条件的单据":$"{start:yyyy/MM/dd} 至 {end:yyyy/MM/dd} · 更新于 {DateTime.Now:HH:mm}";
            Render();
        });
        calculate.Classes.Add("primary");
        _body.Children.Clear();
        PageHeading("计算本月工时");
        _body.Children.Add(Row(export,calculate,Flat("返回任务列表",ShowJiraTasks)));
        _body.Children.Add(cards);_body.Children.Add(standardEditor);
        static StackPanel Field(string title,Control input)=>new(){Spacing=4,Margin=new Thickness(0,0,7,4),Children={Muted(title),input}};
        var avatar=Strong(Option(initial).Initials(),"#FFFFFF",10);
        person.Changed+=()=>avatar.Text=person.Initials;
        var icon=new Border{Background=Brush.Parse("#DB8C32"),CornerRadius=new CornerRadius(7),Padding=new Thickness(5),Child=avatar};
        _body.Children.Add(Card(new StackPanel{Spacing=6,Children={
            Row(Field("统计人员",Row(icon,person)),Field("日期范围",Row(from,Muted(" — "),to)),Field("项目",project),Field("状态",status)),
            Row(Flat("清空筛选 ×",()=>{project.Set([]);types.Set([]);status.Set([]);editor.IsVisible=false;}),Flat("重置全部",()=>Reset(false))),
            tags,editor}}));
        _body.Children.Add(message);
        _body.Children.Add(Row(Strong("任务明细"),sort,Flat("自定义合计",()=>EditMonthlyRules(new(included,rules),updated=>
        {
            JiraQueryStore.SaveMonthlyTotals(account,updated);
            (included,rules)=updated;
            if (rows != null) rows=JiraMonthlyHoursRow.Recalculate(rows,included);
            Render();
        }))));
        _body.Children.Add(new ScrollViewer{Content=table,HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled});
        _body.Children.Add(totals);
        if (!_previewMode)
        {
            person.Users(client);
            async Task LoadName()
            {
                try
                {
                    var users=await client.TaskUsers("customfield_10108",initial);
                    if (User()==initial && users.FirstOrDefault(x=>x.Id.Equals(initial,StringComparison.OrdinalIgnoreCase)) is {} match)
                    {
                        person.DisplayName(match);
                        avatar.Text=match.Initials();
                    }
                }
                catch (Exception) { /* Account ID remains usable. */ }
            }
            _=LoadName();
            async Task Load(JiraPicker picker,string resource)
            {
                try {picker.Options(await client.TaskFilterOptions(resource,_lifetime.Token));}
                catch(Exception ex){message.Text=FriendlyError(ex);}
            }
            _=Load(project,"project");_=Load(types,"issuetype");_=Load(status,"status");
        }
    }

    private void EditMonthlyRules(MonthlyTotalSettings current,Action<MonthlyTotalSettings> save)
    {
        var panel=new StackPanel { Spacing=8,Margin=new Thickness(14) };
        var groups=new StackPanel { Spacing=8 };
        var window=new Window { Title="自定义合计",Width=590,Height=440,Content=new ScrollViewer{Content=panel} };
        var design = new CheckBox { Content="设计工时", IsChecked=current.Included.Design };
        var development = new CheckBox { Content="开发工时", IsChecked=current.Included.Development };
        var test = new CheckBox { Content="测试工时", IsChecked=current.Included.Test };
        panel.Children.Add(Row(Text("计入合计"),design,development,test));
        panel.Children.Add(Muted("勾选项用于本月总工时、达成率、明细、所有分组的合计和导出。"));
        panel.Children.Add(Text("分组合计"));
        var readers=new List<Func<MonthlyTotalRule>>();
        void Add(MonthlyTotalRule rule)
        {
            var name=new TextBox{Text=rule.Name,Watermark="分组名称",Width=135};
            var type=new TextBox{Text=rule.Types,Watermark="类型（逗号分隔）",Width=160};
            var status=new TextBox{Text=rule.Statuses,Watermark="状态（逗号分隔）",Width=160};
            var fields=MonthlyTotalRule.Labels.Select(label=>new CheckBox{Content=label,IsChecked=rule.Fields.Contains(label)}).ToArray();
            Func<MonthlyTotalRule> read=()=>new(name.Text??"",type.Text??"",status.Text??"",fields.Where(c=>c.IsChecked==true).Select(c=>(string)c.Content!).ToArray());
            readers.Add(read);
            var group=new StackPanel();
            group.Children.Add(Row(name,type,status,Flat("移除",()=>{readers.Remove(read);groups.Children.Remove(group);})));
            group.Children.Add(Row(fields));groups.Children.Add(group);
        }
        foreach(var rule in current.Rules) Add(rule);
        panel.Children.Add(groups);
        var error=Muted("");
        panel.Children.Add(error);
        panel.Children.Add(Row(Flat("添加分组",()=>Add(MonthlyTotalRule.Default)),Flat("取消",()=>window.Close()),Primary("保存并应用",()=>
        {
            var selection=new MonthlyHoursSelection(design.IsChecked==true,development.IsChecked==true,test.IsChecked==true);
            if (!selection.Any) { error.Text="请至少选择一个计入合计的阶段。"; return; }
            MonthlyTotalRule[] rules=readers.Count==0?[MonthlyTotalRule.Default]:readers.Select(read=>read()).ToArray();
            if (rules.Any(rule=>rule.Fields.Length==0)) { error.Text="每组至少选择一个显示字段。"; return; }
            try { save(new(selection,rules)); }
            catch (Exception) { error.Text="保存失败，请检查本地存储权限。"; return; }
            window.Close();
        })));
        window.ShowDialog(this);
    }
}
