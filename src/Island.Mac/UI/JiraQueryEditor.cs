using Avalonia.Controls;
using Avalonia.Layout;
using Island.App.Providers;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private void RenderHoursQueryEditor(Func<JiraClient>? importClientFactory=null)
    {
        SettingsSection("工时统计项");
        string? username=_jiraCredentials?.Username??_jiraRememberedUsername;
        var profile=username is null?JiraHoursQuery.Default:JiraQueryStore.Hours(username);
        var display=username is null?new JiraCompactDisplay():JiraQueryStore.Display(username);
        void SaveDisplay(JiraCompactDisplay value)
        {
            if(username is null)return;
            JiraQueryStore.SaveDisplay(username,value);display=value;
            if(_jiraCredentials?.Username==username){_jiraDisplay=value;UpdateSummary();}
        }
        var mode=new ComboBox{ItemsSource=new[]{"同时展示所有勾选项","每页2项轮换"},SelectedIndex=display.Rotate?1:0,Width=230,IsEnabled=username is not null};
        mode.SelectionChanged+=(_,_)=>{try{SaveDisplay(display with{Rotate=mode.SelectedIndex==1});}catch(Exception error){ReportError(error);}};
        _settingsBody.Children.Add(Row(Text("收起展示方式",13),mode));
        AddSettingsNote("铅笔表示设计，代码括号表示开发；对勾表示完成阶段，日历表示计划字段，时钟表示实际字段。可独立选择图标状态，立即保存；图标状态仅用于显示。悬停可看全称。默认同时展示所有勾选项，内容较多时自动换行。展示方式和每项的展示开关即时保存，无需重新验证查询；全部取消时显示时钟。");
        var drafts=profile.Metrics(_completedBasis).ToList();
        var rows=new StackPanel{Spacing=8};
        var importTarget=new ComboBox{Width=220};
        Action? collect=null;
        var feedback=Muted("新增、删除和排序后，请验证并保存。可全部删除，收起时恢复时钟。",12);
        void Render()
        {
            rows.Children.Clear();var readers=new List<Action>();
            importTarget.ItemsSource=drafts.ToArray();importTarget.SelectedIndex=drafts.Count>0?0:-1;
            for(int i=0;i<drafts.Count;i++)
            {
                int index=i;var item=drafts[i];
                var name=new TextBox{Text=item.Name,Watermark="统计名称",MaxLength=30,Width=200};
                var field=new ComboBox{ItemsSource=JiraHourMetric.FieldNames,SelectedIndex=Array.IndexOf(JiraHourMetric.Fields,item.Field),Width=180};
                var show=new CheckBox{Content="收起时展示",IsChecked=display.IsVisible(item.Id,item.ShowInCompact)};
                show.IsCheckedChanged+=(_,_)=>
                {
                    try{SaveDisplay(display.WithVisible(item.Id,show.IsChecked==true));}
                    catch(Exception error){ReportError(error);}
                };
                var jql=new TextBox{Text=item.Jql,Watermark="查询条件，可从 Jira 过滤器导入",AcceptsReturn=true,TextWrapping=Avalonia.Media.TextWrapping.Wrap,MinHeight=92,MaxLength=12000};
                var badge = new ComboBox { ItemsSource = JiraCompactDisplay.BadgeNames,
                    SelectedIndex = Array.IndexOf(JiraCompactDisplay.BadgeValues,display.Badge(item.Id)), Width = 115,
                    IsEnabled = username is not null };
                Avalonia.Automation.AutomationProperties.SetName(badge,"图标状态");
                var icon = new ContentControl { Content = MetricGlyph(IconFor(item,display.Badge(item.Id))) };
                void UpdateGlyph() => icon.Content = MetricGlyph(IconFor(item with
                {
                    Field = field.SelectedIndex >= 0 ? JiraHourMetric.Fields[field.SelectedIndex] : item.Field,
                    Jql = jql.Text ?? "", Name = name.Text ?? ""
                },display.Badge(item.Id)));
                badge.SelectionChanged += (_,_) =>
                {
                    if(badge.SelectedIndex<0)return;
                    try { SaveDisplay(display.WithBadge(item.Id,JiraCompactDisplay.BadgeValues[badge.SelectedIndex]));UpdateGlyph(); }
                    catch(Exception error){ReportError(error);}
                };
                name.TextChanged += (_,_) => UpdateGlyph();
                field.SelectionChanged += (_, _) => UpdateGlyph();
                jql.TextChanged += (_, _) => UpdateGlyph();
                readers.Add(()=>drafts[index]=drafts[index] with{Name=name.Text?.Trim()??"",Jql=jql.Text??"",Field=field.SelectedIndex>=0?JiraHourMetric.Fields[field.SelectedIndex]:"",ShowInCompact=show.IsChecked==true});
                var up=Flat("上移",()=>{collect!();(drafts[index-1],drafts[index])=(drafts[index],drafts[index-1]);Render();});up.IsEnabled=index>0;
                var down=Flat("下移",()=>{collect!();(drafts[index+1],drafts[index])=(drafts[index],drafts[index+1]);Render();});down.IsEnabled=index<drafts.Count-1;
                var header = new Grid { ColumnDefinitions = new ColumnDefinitions("36,*"), Children = { icon } };
                name.Width = double.NaN;
                var nameField = SettingsField("指标名称", name);
                Grid.SetColumn(nameField, 1);
                header.Children.Add(nameField);
                rows.Children.Add(SettingsCard(new StackPanel { Spacing = 8, Children =
                {
                    header, Row(SettingsField("统计字段", field), SettingsField("收起图标", badge)),
                    SettingsField("JQL 查询", jql), Row(show, up, down,
                        Flat("删除统计项",()=>{collect!();drafts.RemoveAt(index);Render();}))
                } }));
            }
            collect=()=>{foreach(var read in readers)read();};
            if(drafts.Count==0)rows.Children.Add(Muted("暂无统计项，点击“新增统计项”添加。",12));
        }
        _settingsBody.Children.Add(Row(Text("将过滤器导入到：",13),importTarget));
        _settingsBody.Children.Add(JiraFilterImporter(()=>
        {
            collect!();
            if(importTarget.SelectedIndex<0)throw new InvalidOperationException("请先新增统计项，再导入过滤器。");
            string id=drafts[importTarget.SelectedIndex].Id;
            return imported=>
            {
                collect!();int index=drafts.FindIndex(item=>item.Id==id);
                if(index<0)throw new InvalidOperationException("目标统计项已删除，请重新选择后导入。");
                drafts[index]=drafts[index] with{Jql=imported.Jql};Render();importTarget.SelectedIndex=index;
            };
        },importClientFactory));
        AddSettingsNote("默认完成项累计达到相应阶段任务的计划工时：设计完成及后续阶段算设计完成，开发完成及后续阶段算开发完成。默认日期为2026-11-26至2026-12-26，不会自动滚动。");
        _settingsBody.Children.Add(rows);
        _settingsBody.Children.Add(Row(Flat("新增统计项",()=>
        {
            collect!();drafts.Add(new(Guid.NewGuid().ToString("N"),"新统计项",""));Render();importTarget.SelectedIndex=drafts.Count-1;
        }),Flat("填入默认查询",()=>{drafts=JiraHoursQuery.Default.Metrics(_completedBasis).ToList();Render();feedback.Text="已填入默认四项，请验证并保存后生效。";})));
        AddSettingsNote("每项独立查询，可选计划开发工时、实际开发工时、计划设计工时、实际设计工时、计划测试工时或任务数量。按列表顺序展示；选择轮换模式时每5秒切换两项，悬停可查看全部。查询会保留原日期、人员和状态条件。");
        _settingsBody.Children.Add(ActionButton("验证并保存查询",async()=>
        {
            var credentials=_jiraCredentials??throw new InvalidOperationException("请先登录 Jira，再验证并保存。");
            collect!();var draft=new JiraHoursQuery(profile.PlannedJql,profile.CompletedJql,drafts.ToArray());draft.Validate();
            int generation=_jiraLoginGeneration;string account=credentials.Username;
            var client=importClientFactory?.Invoke()??new JiraClient(credentials);
            foreach(var item in draft.Items!)
            {
                feedback.Text=$"正在验证「{item.Name}」…";
                await client.ValidateQuery(item.Jql,_lifetime.Token);
            }
            if(_jiraCredentials?.Username!=account||generation!=_jiraLoginGeneration)throw new InvalidOperationException("账号已切换，请重新验证。");
            JiraQueryStore.SaveHours(account,draft);_jiraHoursQuery=draft;_jiraCompact=null;_jiraSyncError=null;_nextJiraRefresh=DateTimeOffset.MinValue;
            UpdateSummary();feedback.Text=$"已保存 {draft.Items!.Length} 个统计项";
            if(!_previewMode)await RefreshJiraCompact(force:true);
        }));
        _settingsBody.Children.Add(feedback);Render();
    }
}
