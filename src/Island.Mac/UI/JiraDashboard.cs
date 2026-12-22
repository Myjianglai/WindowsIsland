using System.Globalization;
using System.Text;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Island.App.Providers;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private int _jiraWorkspaceRevision;

    private void AttachJiraWorkspace(string account, Func<string> query, Func<JiraClient> client,
        Action<JiraSavedQuery> useSaved, int view, Action reloadSaved)
    {
        var list = new StackPanel { Spacing = 6 };
        foreach (var child in _body.Children.Skip(1).ToArray()) { _body.Children.Remove(child); list.Children.Add(child); }
        var host = new Border { Child = list };
        int revision = 0;
        async Task Select(string section)
        {
            int request = ++revision;
            if (section == "全部任务") { reloadSaved(); host.Child = list; return; }
            var body = new StackPanel { Spacing = 10 };
            host.Child = body;
            if (section == "收藏 JQL")
            {
                RenderWorkspaceFavorites(body,account,entry=>{useSaved(entry);host.Child=list;revision++;});
                return;
            }
            var info = Muted("正在读取全部匹配任务…");
            body.Children.Add(info);
            try
            {
                string jql = query();
                var rows = new List<JiraTaskRow>();
                var service = client();
                while (true)
                {
                    var page = await service.SearchTasks(jql,rows.Count,100);
                    if (request != revision || view != _jiraWorkspaceRevision || _jiraCredentials?.Username != account) return;
                    rows.AddRange(page.Tasks);
                    info.Text = $"正在读取 {rows.Count} / {page.Total} 项";
                    if (rows.Count >= page.Total) break;
                    if (page.Tasks.Length == 0) throw new IOException("查询结果已变化，请重新刷新。");
                }
                RenderJiraAnalysis(body,rows.DistinctBy(row=>row.Key).ToArray(),section,info,jql);
            }
            catch (Exception error) { if (request == revision && view == _jiraWorkspaceRevision) info.Text = FriendlyError(error); }
        }
        var tabs = new WrapPanel();
        foreach (string section in new[] { "全部任务", "工时看板", "版本发布", "收藏 JQL" })
        {
            var button = ActionButton(section,()=>Select(section));
            Avalonia.Automation.AutomationProperties.SetName(button,section);
            tabs.Children.Add(button);
        }
        _body.Children.Add(tabs); _body.Children.Add(host);
    }

    private static decimal DashboardHours(string value) => decimal.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out var hours) ? hours : 0;
    private static decimal DashboardPlanned(JiraTaskRow row) => DashboardHours(row.PlannedDesign)+DashboardHours(row.PlannedDevelopment)+DashboardHours(row.PlannedTest);
    private static decimal DashboardActual(JiraTaskRow row) => DashboardHours(row.ActualDesign)+DashboardHours(row.ActualDevelopment)+DashboardHours(row.ActualTest);
    private static int DashboardStage(JiraTaskRow row) => row.StatusTone == JiraStatusTone.Complete ? 3 :
        row.Status.Contains("测试") || row.Status.Contains("验证") || row.Status.Contains("验收") ? 2 :
        row.Status.Contains("设计") || row.Status.Contains("需求") || row.Status == "开始" ? 0 : 1;
    private static string[] DashboardVersions(JiraTaskRow row) => row.Releases.Length > 0 ? row.Releases.Select(r=>r.Name).Distinct().ToArray() :
        string.IsNullOrWhiteSpace(row.Versions) ? ["未指定版本"] : row.Versions.Split('、');

    private void RenderJiraAnalysis(StackPanel body,JiraTaskRow[] rows,string section,TextBlock info,string jql)
    {
        var filters = new WrapPanel(); body.Children.Add(filters);
        ComboBox Choice(string label,IEnumerable<string> values)
        {
            var box = new ComboBox { ItemsSource = values.Where(v=>!string.IsNullOrWhiteSpace(v)).Distinct().Order().Prepend(label).ToArray(),
                SelectedIndex = 0, MinWidth = 150, Margin = new Avalonia.Thickness(0,0,8,4) };
            Avalonia.Automation.AutomationProperties.SetName(box,label); filters.Children.Add(box);return box;
        }
        var project = Choice("全部项目",rows.Select(r=>r.Project));
        var version = Choice("全部版本",rows.SelectMany(DashboardVersions));
        var person = Choice("全部人员",rows.SelectMany(r=>new[]{r.Assignee,r.Developer,r.Designer,r.Tester}));
        var grouping = Choice("按阶段分组",["按经办人分组"]); grouping.IsVisible=section=="工时看板";
        var search = new TextBox { Watermark = "搜索任务单号或主题", MinWidth = 200 };filters.Children.Add(search);
        var result = new StackPanel { Spacing = 10 };body.Children.Add(result);
        JiraTaskRow[] visible = [];
        body.Children.Add(ActionButton("导出工时报表",async()=>
        {
            var file=await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { SuggestedFileName="Jira-工时-"+DateTime.Today.ToString("yyyyMMdd")+".csv" });
            if(file?.TryGetLocalPath() is not {}path)return;
            static string Quote(string text) { if(text.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@')text="'"+text;return "\""+text.Replace("\"","\"\"")+"\""; }
            var lines=visible.Select(r=>string.Join(",",new[]{r.Key,r.Summary,r.Status,r.Assignee,r.Versions,r.PlannedDesign,r.ActualDesign,r.PlannedDevelopment,r.ActualDevelopment,r.PlannedTest,r.ActualTest}.Select(Quote)));
            await File.WriteAllLinesAsync(path,lines.Prepend("任务单号,主题,状态,经办人,解决版本,计划设计,实际设计,计划开发,实际开发,计划测试,实际测试"),new UTF8Encoding(true));
        }));
        void Render()
        {
            visible=rows.Where(r=>(project.SelectedIndex==0||r.Project==(string?)project.SelectedItem)&&
                (version.SelectedIndex==0||DashboardVersions(r).Contains((string)version.SelectedItem!))&&
                (person.SelectedIndex==0||new[]{r.Assignee,r.Developer,r.Designer,r.Tester}.Contains((string?)person.SelectedItem))&&
                (r.Key+" "+r.Summary).Contains(search.Text?.Trim()??"",StringComparison.OrdinalIgnoreCase)).ToArray();
            info.Text=$"沿用任务查询 · {visible.Length} 个任务 · 计划 {visible.Sum(DashboardPlanned):0.##} h · 实际 {visible.Sum(DashboardActual):0.##} h";
            ToolTip.SetTip(info,jql);result.Children.Clear();
            if(visible.Length==0){result.Children.Add(Empty("没有匹配任务","调整筛选条件后重试。"));return;}
            if(section=="工时看板")
            {
                var lanes=new WrapPanel();result.Children.Add(lanes);
                var groups=grouping.SelectedIndex==1 ? visible.GroupBy(r=>string.IsNullOrWhiteSpace(r.Assignee)?"未分配":r.Assignee).Select(g=>(g.Key,g.ToArray())) :
                    new[]{"设计中","开发中","测试中","已完成"}.Select((label,i)=>(label,visible.Where(r=>DashboardStage(r)==i).ToArray()));
                foreach(var (label,tasks)in groups)
                {
                    var lane=new StackPanel { Width=206,Spacing=8,Children={Text(label,16),Muted($"{tasks.Length} 项 · 计划 {tasks.Sum(DashboardPlanned):0.##} h",11)} };
                    foreach(var task in tasks)
                        lane.Children.Add(Card(new StackPanel { Spacing=4,Children={Text(task.Key+" · "+task.Status,11),Text(task.Summary,13),
                            Muted($"计划 {DashboardPlanned(task):0.##} h / 实际 {DashboardActual(task):0.##} h",11),
                            Muted("开发 "+task.Developer+" · 经办 "+task.Assignee,11),
                            Row(ActionButton("打开",()=>MacServices.Open(JiraClient.Site+"/browse/"+Uri.EscapeDataString(task.Key))),Flat("加入待办",()=>AddJiraTodo(task)))} },true));
                    var card=Card(lane);card.Margin=new Avalonia.Thickness(0,0,8,8);lanes.Children.Add(card);
                }
                return;
            }
            foreach(var group in visible.SelectMany(r=>DashboardVersions(r).Select(v=>(Task:r,Version:v)))
                .Where(item=>version.SelectedIndex==0||item.Version==(string?)version.SelectedItem).GroupBy(item=>(item.Task.Project,item.Version)))
            {
                var tasks=group.Select(item=>item.Task).ToArray();int done=tasks.Count(r=>DashboardStage(r)==3);
                var release=tasks.SelectMany(r=>r.Releases).FirstOrDefault(r=>r.Name==group.Key.Version);
                string state=release?.Released switch{true=>"已发布",false=>"未发布",_=>"未提供发布状态"};
                var panel=new StackPanel { Spacing=7,Children={Text(group.Key.Project+" · "+group.Key.Version,17),Muted(state+" · 发布日期 "+(string.IsNullOrWhiteSpace(release?.Date)?"未提供":release.Date)),
                    Text($"已完成 {done} / {tasks.Length} · {100d*done/tasks.Length:0.#}%",14),
                    new ProgressBar { Minimum=0,Maximum=tasks.Length,Value=done,Height=6 },
                    Muted($"设计：计划 {tasks.Sum(r=>DashboardHours(r.PlannedDesign)):0.##} / 实际 {tasks.Sum(r=>DashboardHours(r.ActualDesign)):0.##} h"),
                    Muted($"开发：计划 {tasks.Sum(r=>DashboardHours(r.PlannedDevelopment)):0.##} / 实际 {tasks.Sum(r=>DashboardHours(r.ActualDevelopment)):0.##} h"),
                    Muted($"测试：计划 {tasks.Sum(r=>DashboardHours(r.PlannedTest)):0.##} / 实际 {tasks.Sum(r=>DashboardHours(r.ActualTest)):0.##} h") } };
                foreach(var task in tasks)panel.Children.Add(ActionButton(task.Key+" · "+task.Summary,()=>MacServices.Open(JiraClient.Site+"/browse/"+Uri.EscapeDataString(task.Key))));
                result.Children.Add(Card(panel,true));
            }
        }
        foreach(var box in new[]{project,version,person,grouping})box.SelectionChanged+=(_,_)=>Render();
        search.TextChanged+=(_,_)=>Render();Render();
    }
}
