using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Island.App.Providers;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private Window? _monthlyHoursWindow;
    private MonthlyHoursView? _monthlyHoursView;
    private sealed class MonthlyHoursView
    {
        internal readonly JiraPicker Person=new("统计人员","输入 Jira 用户名或姓名并选择一人",true);
        internal readonly JiraPicker Projects=new("项目","可多选，留空时不限项目");
        internal readonly JiraPicker Types=new("类型","可多选，留空时按工时规则匹配类型");
        internal readonly JiraPicker Statuses=new("状态","可多选，清空后不限状态");
        internal readonly CalendarDatePicker From=new(){Width=185,HorizontalAlignment=HorizontalAlignment.Stretch};
        internal readonly CalendarDatePicker To=new(){Width=185,HorizontalAlignment=HorizontalAlignment.Stretch};
        internal readonly StackPanel Rows=new(){Spacing=1};
        internal readonly StackPanel Totals=new(){Spacing=5};
        internal readonly TextBlock Message=Muted("");
        internal JiraMonthlyHoursRow[]? Results;
        internal MonthlyTotalRule[] Rules=[MonthlyTotalRule.Default];
        internal void RenderTotals()
        {
            Totals.Children.Clear();
            if(Results==null){Totals.Children.Add(Muted("计算后显示工时合计"));return;}
            foreach(var rule in Rules)
            {
                var line=new WrapPanel();
                if(rule.Name!=""||rule.Types!=""||rule.Statuses!="")line.Children.Add(Text(rule.Name==""?"分组合计":rule.Name,12));
                ToolTip.SetTip(line,$"类型：{rule.Types} · 状态：{rule.Statuses}（留空不限）");
                foreach(var value in rule.Calculate(Results))
                {
                    var badge=Card(Text($"{value.Label}  {value.Number:0.##} {value.Unit}",12));badge.Padding=new Thickness(8,5);badge.Margin=new Thickness(0,0,6,4);line.Children.Add(badge);
                }
                Totals.Children.Add(line);
            }
        }
        internal void Clear(){Results=null;Rows.Children.Clear();Message.Text="";RenderTotals();}
        internal void Show(JiraMonthlyHoursRow[] rows)
        {
            Results=rows;Rows.Children.Clear();
            foreach(var row in rows)
            {
                var line=MonthlyLine([row.Key,row.Type,row.Summary,row.Status,Hours(row.Development),Hours(row.Design),Hours(row.Test),Hours(row.Total)]);
                var state=(TextBlock)line.Children[3];
                state.Foreground=SolidColorBrush.Parse(row.StatusTone switch{JiraStatusTone.Complete=>"#60DCC9",JiraStatusTone.InProgress=>"#E4B96B",_=>"#BCA1FF"});
                var border=new Border{Child=line,BorderThickness=new Thickness(0,0,0,1)};Resource(border,Border.BorderBrushProperty,"IslandEdge");Rows.Children.Add(border);
            }
            Message.Text=rows.Length==0?"没有符合条件的单据。":"";RenderTotals();
        }
        private static string Hours(decimal? hours)=>hours is {} value?value.ToString("0.##",System.Globalization.CultureInfo.InvariantCulture):"—";
    }
    private static Grid MonthlyLine(string[] values)
    {
        var line=new Grid{ColumnDefinitions=new ColumnDefinitions("110,90,*,100,75,75,75,80"),MinWidth=900,MinHeight=31};
        for(int i=0;i<values.Length;i++)
        {
            var cell=Text(values[i],12);cell.Margin=new Thickness(6,5);cell.TextWrapping=TextWrapping.NoWrap;cell.TextTrimming=TextTrimming.CharacterEllipsis;
            ToolTip.SetTip(cell,values[i]);Grid.SetColumn(cell,i);line.Children.Add(cell);
        }
        return line;
    }
    private void ShowMonthlyHours()=>ShowMonthlyHours(null);
    private void ShowMonthlyHours(Func<JiraClient>? createClient)
    {
        if(_monthlyHoursWindow is {} existing){existing.Activate();return;}
        if(_jiraCredentials is not {} account){OpenSettings("Jira");return;}
        var generation=_jiraLoginGeneration;var service=createClient?.Invoke()??new JiraClient(account);
        bool allowService=!_previewMode||createClient!=null;
        var cts=new CancellationTokenSource();var token=cts.Token;bool closed=false,busy=false;
        var v=_monthlyHoursView=new MonthlyHoursView{Rules=JiraQueryStore.MonthlyTotals(account.Username)};
        var month=new DateTime(DateTime.Today.Year,DateTime.Today.Month,1);
        v.From.SelectedDate=month.AddMonths(-1).AddDays(25);v.To.SelectedDate=month.AddDays(24);
        v.Person.Add(new(account.Username,account.Username));
        foreach(var name in new[]{"设计已审核","设计完成","开发完成","测试完成","已解决","关闭"})v.Statuses.Add(new(name,name));
        var window=_monthlyHoursWindow=new Window{Title="计算本月工时",Width=1000,Height=700,MinWidth=640,MinHeight=380,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        Resource(window,Window.BackgroundProperty,"IslandSurface");
        var layout=new DockPanel();
        var inputs=new StackPanel{Spacing=8};
        var first=new Grid{ColumnDefinitions=new ColumnDefinitions("*,*")};first.Children.Add(v.Person);
        var dates=new StackPanel{Spacing=5,Children={Text("统计区间",12),Row(v.From,Text("至"),v.To)}};Grid.SetColumn(dates,1);first.Children.Add(dates);inputs.Children.Add(first);
        var filters=new Grid{ColumnDefinitions=new ColumnDefinitions("*,*,*")};filters.Children.Add(v.Projects);Grid.SetColumn(v.Types,1);filters.Children.Add(v.Types);Grid.SetColumn(v.Statuses,2);filters.Children.Add(v.Statuses);inputs.Children.Add(filters);
        var calculate=Primary("计算",()=>{});var close=Flat("关闭",window.Close);
        calculate.Click+=(_,_)=>_ =Calculate();
        var header=new StackPanel{Spacing=6,Children={inputs,Row(calculate,close)}};
        var inputScroll=new ScrollViewer{Content=header,MaxHeight=290,Margin=new Thickness(0,0,0,10)};
        window.SizeChanged+=(_,e)=>inputScroll.MaxHeight=Math.Max(110,e.NewSize.Height*.46);
        DockPanel.SetDock(inputScroll,Dock.Top);layout.Children.Add(inputScroll);
        var custom=Flat("自定义合计",()=>EditMonthlyTotals(window,account.Username,v));
        var summary=new DockPanel();DockPanel.SetDock(custom,Dock.Right);summary.Children.Add(custom);summary.Children.Add(v.Totals);
        var footer=new StackPanel{Spacing=5,Children={new ScrollViewer{Content=summary,MaxHeight=110},v.Message},Margin=new Thickness(0,10,0,0)};
        DockPanel.SetDock(footer,Dock.Bottom);layout.Children.Add(footer);
        var table=new DockPanel{MinWidth=900};
        var titles=MonthlyLine(["单号","类型","主题","状态","开发工时","设计工时","测试工时","合计工时"]);
        Resource(titles,Panel.BackgroundProperty,"IslandTile");
        foreach(var title in titles.Children.OfType<TextBlock>())title.FontWeight=FontWeight.SemiBold;
        DockPanel.SetDock(titles,Dock.Top);table.Children.Add(titles);table.Children.Add(new ScrollViewer{Content=v.Rows});
        layout.Children.Add(new ScrollViewer{Content=table,HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,VerticalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled});
        var frame=new Border{Padding=new Thickness(16),Child=layout};Resource(frame,Border.BackgroundProperty,"IslandSurface");
        window.Content=frame;v.Clear();
        bool Current()=>!closed&&_jiraCredentials==account&&_jiraLoginGeneration==generation;
        foreach(var picker in new[]{v.Person,v.Projects,v.Types,v.Statuses})picker.Changed+=v.Clear;
        v.From.SelectedDateChanged+=(_,_)=>v.Clear();v.To.SelectedDateChanged+=(_,_)=>v.Clear();
        int userRevision=0;
        v.Person.QueryChanged+=query=>_ =SearchUser(query,++userRevision);
        async Task SearchUser(string query,int revision)
        {
            if(!allowService||!Current()||query.Trim().Length==0)return;
            try
            {
                await Task.Delay(240,token);if(revision!=userRevision||!Current())return;
                var options=await service.TaskUsers("customfield_10108",query,token);
                if(revision==userRevision&&Current()){v.Person.Options(options);v.Person.Notice(options.Length==0?"没有匹配的 Jira 用户，请修改搜索词。":"");}
            }
            catch(OperationCanceledException)when(token.IsCancellationRequested){}
            catch(Exception error){if(Current()&&revision==userRevision)v.Person.Notice("人员加载失败："+FriendlyError(error));}
        }
        async Task Options(JiraPicker picker,string resource)
        {
            try{var values=await service.TaskFilterOptions(resource,token);if(Current()){picker.Options(values);picker.Notice("");}}
            catch(OperationCanceledException)when(token.IsCancellationRequested){}
            catch(Exception error){if(Current())picker.Notice("选项加载失败，请重试："+FriendlyError(error));}
        }
        var retry=Flat("重试加载选项",()=>{});retry.Click+=(_,_)=>_ =LoadOptions();header.Children.Add(retry);
        async Task LoadOptions()
        {
            if(!allowService||!Current())return;
            retry.IsEnabled=false;
            try{await Task.WhenAll(Options(v.Projects,"project"),Options(v.Types,"issuetype"),Options(v.Statuses,"status"));}
            finally{if(!closed)retry.IsEnabled=true;}
        }
        async Task Calculate()
        {
            if(busy)return;
            if(!Current()){v.Message.Text="Jira 账号已变化，请关闭后重新打开。";return;}
            if(v.Person.Values is not [var person]||v.From.SelectedDate is not {} start||v.To.SelectedDate is not {} end||start>end||end.Date==DateTime.MaxValue.Date)
            {v.Message.Text="请选择一位统计人员和有效的统计区间。";return;}
            if(!allowService){v.Message.Text="演示环境不连接 Jira。";return;}
            busy=true;inputs.IsEnabled=calculate.IsEnabled=false;v.Clear();v.Message.Text="正在从 Jira 计算工时…";
            try
            {
                var rows=await service.MonthlyTaskHours(person,start,end,v.Projects.Values,v.Types.Values,v.Statuses.Values,token);
                if(Current())v.Show(rows);
            }
            catch(OperationCanceledException)when(token.IsCancellationRequested){}
            catch(Exception error){if(Current())v.Message.Text="工时计算失败："+FriendlyError(error);}
            finally{busy=false;if(!closed)inputs.IsEnabled=calculate.IsEnabled=true;}
        }
        window.Closed+=(_,_)=>{closed=true;cts.Cancel();cts.Dispose();_monthlyHoursWindow=null;_monthlyHoursView=null;};
        Closed+=CloseMonthly;
        void CloseMonthly(object? sender,EventArgs e)=>window.Close();
        window.Closed+=(_,_)=>Closed-=CloseMonthly;
        window.Show(this);if(allowService)_=LoadOptions();
    }

    private void EditMonthlyTotals(Window owner,string account,MonthlyHoursView view)
    {
        var dialog=new Window{Title="本月工时 · 自定义合计",Width=660,Height=540,MinWidth=470,MinHeight=360,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var list=new StackPanel{Spacing=10};var error=Muted("");var readers=new List<Func<MonthlyTotalRule>>();
        void Add(MonthlyTotalRule rule)
        {
            var name=new TextBox{Watermark="分组名称（可选）",Text=rule.Name,MaxLength=40};
            var types=new TextBox{Watermark="类型，逗号分隔，留空不限",Text=rule.Types};
            var statuses=new TextBox{Watermark="状态，逗号分隔，留空不限",Text=rule.Statuses};
            var fields=MonthlyTotalRule.Labels.Select(label=>new CheckBox{Content=label,IsChecked=rule.Fields.Contains(label),Margin=new Thickness(0,0,10,0)}).ToArray();
            MonthlyTotalRule Read()=>new(name.Text?.Trim()??"",types.Text?.Trim()??"",statuses.Text?.Trim()??"",fields.Where(f=>f.IsChecked==true).Select(f=>(string)f.Content!).ToArray());
            readers.Add(Read);
            var box=new StackPanel{Spacing=7};var card=Card(box,true);
            box.Children.Add(Row(name,Flat("删除",()=>{if(readers.Count==1){error.Text="请至少保留一组。";return;}readers.Remove(Read);list.Children.Remove(card);})));
            box.Children.Add(types);box.Children.Add(statuses);box.Children.Add(Row(fields));list.Children.Add(card);
        }
        void Populate(IEnumerable<MonthlyTotalRule> rules){list.Children.Clear();readers.Clear();foreach(var rule in rules)Add(rule);}
        Populate(view.Rules);
        var layout=new DockPanel{Margin=new Thickness(18)};
        var footer=new StackPanel{Spacing=5,Children={error,Row(Flat("添加分组",()=>Add(MonthlyTotalRule.Default)),Flat("恢复默认",()=>Populate([MonthlyTotalRule.Default])),Flat("取消",dialog.Close),Primary("保存并应用",()=>
        {
            try
            {
                if(_jiraCredentials?.Username!=account)throw new IOException("Jira 账号已变化，请重新打开。");
                var rules=readers.Select(read=>read()).ToArray();JiraQueryStore.SaveMonthlyTotals(account,rules);view.Rules=rules;view.RenderTotals();dialog.Close();
            }
            catch(Exception ex){error.Text=FriendlyError(ex);}
        }))}};
        DockPanel.SetDock(footer,Dock.Bottom);layout.Children.Add(footer);layout.Children.Add(new ScrollViewer{Content=list});dialog.Content=layout;
        _=dialog.ShowDialog(owner);
    }
}
