#if DEBUG
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Island.App.Providers;
using System.Net;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private async Task CheckMonthlyHoursParity(string directory)
    {
        var previous=_jiraCredentials;var generation=_jiraLoginGeneration;
        _jiraCredentials=new("monthly-ui-fixture","test-only");
        var queries=new List<string>();
        bool failOptions=false,delayRows=false;
        using var http=new HttpClient(new FilterPreviewHandler(async request=>
        {
            var path=request.RequestUri!.AbsolutePath;string json;
            if(path.EndsWith("/status"))
            {
                if(failOptions)return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable){Content=new StringContent("fixture")};
                json="""[{"name":"开发中"},{"name":"测试完成"},{"name":"关闭"}]""";
            }
            else if(path.EndsWith("/project"))json="""[{"key":"TEST","name":"示例项目"}]""";
            else if(path.EndsWith("/issuetype"))json="""[{"id":"1","name":"开发"}]""";
            else if(path.Contains("users/picker"))json="""{"users":[{"name":"alice","displayName":"测试用户"}]}""";
            else
            {
                queries.Add(Uri.UnescapeDataString(request.RequestUri.Query));
                if(delayRows)await Task.Delay(150);
                json="""{"total":1,"issues":[{"key":"TEST-1","fields":{"summary":"工时示例任务","issuetype":{"id":"1","name":"开发"},"status":{"name":"关闭"},"customfield_10110":2.5,"customfield_10300":1.25,"customfield_10200":3}}]}""";
            }
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(json,System.Text.Encoding.UTF8,"application/json")};
        })){BaseAddress=new Uri(JiraClient.Site+"/")};
        async Task Settle(){await Task.Delay(120);_monthlyHoursWindow?.UpdateLayout();}
        void Click(Window owner,string label)=>owner.GetVisualDescendants().OfType<Button>().First(b=>Equals(b.Content,label)).RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        try
        {
            ShowMonthlyHours(()=>new JiraClient(_jiraCredentials!,http));await Settle();
            var window=_monthlyHoursWindow!;var view=_monthlyHoursView!;
            ShowMonthlyHours();if(_monthlyHoursWindow!=window||_monthlyHoursView!=view)throw new Exception("Monthly window duplicated");
            var month=new DateTime(DateTime.Today.Year,DateTime.Today.Month,1);
            if(view.From.SelectedDate!=month.AddMonths(-1).AddDays(25)||view.To.SelectedDate!=month.AddDays(24)||view.Statuses.Values.Length!=6)
                throw new Exception("Monthly defaults differ from Windows");
            var statusInput=view.Statuses.GetVisualDescendants().OfType<AutoCompleteBox>().Single();
            if(statusInput.ItemsSource?.Cast<JiraOption>().Any(o=>o.Id=="开发中")!=true)throw new Exception("Status options were not loaded");
            view.Statuses.GetVisualDescendants().OfType<Button>().Single(b=>Equals(b.Content,"⌄")).RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            await Settle();
            if(!statusInput.IsDropDownOpen)throw new Exception("Status candidate dropdown did not open");
            statusInput.IsDropDownOpen=false;
            statusInput.SelectedItem=statusInput.ItemsSource.Cast<JiraOption>().First(o=>o.Id=="开发中");await Settle();
            if(!view.Statuses.Values.Contains("开发中"))throw new Exception("Status dropdown did not select a value");
            Click(window,"开发中 ×");
            if(view.Statuses.Values.Contains("开发中"))throw new Exception("Selected status could not be removed");
            view.Statuses.Clear();view.Statuses.Add(new("关闭","关闭"));
            view.Projects.Add(new("TEST","TEST · 示例项目"));view.Types.Add(new("开发","开发"));
            var userInput=view.Person.GetVisualDescendants().OfType<AutoCompleteBox>().Single();userInput.Text="ali";
            await Task.Delay(450);window.UpdateLayout();
            var userOption=userInput.ItemsSource?.Cast<JiraOption>().FirstOrDefault(o=>o.Id=="alice")??throw new Exception("User search failed");
            userInput.SelectedItem=userOption;await Settle();
            if(!view.Person.Values.SequenceEqual(["alice"]))throw new Exception("Personnel picker did not enforce one selected user");
            Click(window,"计算");await Task.Delay(250);window.UpdateLayout();
            if(view.Results is not [var result]||result.Total!=6.75m||view.Rows.Children.Count!=1)
                throw new Exception("Monthly table or merged calculation is incorrect");
            if(queries.Count!=3||queries.Any(q=>!q.Contains("status in (\"关闭\")")||!q.Contains("project in (\"TEST\")")||!q.Contains("\"alice\"")))
                throw new Exception("Monthly selection values did not reach all three role queries");
            using(var image=new RenderTargetBitmap(new PixelSize(1000,700),new Vector(96,96)))
            {image.Render((Visual)window.Content!);image.Save(Path.Combine(directory,"monthly-hours-parity.png"));}
            Click(window,"自定义合计");await Settle();
            var editor=window.OwnedWindows.Single(w=>w.Title=="本月工时 · 自定义合计");
            editor.GetVisualDescendants().OfType<CheckBox>().Single(c=>Equals(c.Content,"计划测试")).IsChecked=false;
            Click(editor,"保存并应用");await Settle();
            if(view.Rules[0].Fields.Contains("计划测试")||JiraQueryStore.MonthlyTotals(_jiraCredentials.Username)[0].Fields.Contains("计划测试"))
                throw new Exception("Monthly total settings were not applied and persisted");
            if(!JiraQueryStore.MonthlyTotals("other-monthly-user")[0].Fields.Contains("计划测试"))throw new Exception("Monthly totals leaked between accounts");
            view.Statuses.Add(new("测试完成","测试完成"));
            if(view.Results!=null||view.Rows.Children.Count!=0)throw new Exception("Changing filters retained stale results");
            view.Person.Clear();Click(window,"计算");await Settle();
            if(view.Message.Text?.Contains("请选择一位")!=true)throw new Exception("Missing personnel validation failed");
            view.Person.Add(userOption);
            failOptions=true;Click(window,"重试加载选项");await Settle();
            if(!view.Statuses.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text?.Contains("选项加载失败")==true))throw new Exception("Option loading failure was hidden");
            failOptions=false;Click(window,"重试加载选项");await Settle();
            delayRows=true;Click(window,"计算");_jiraCredentials=new("switched-user","test-only");await Task.Delay(250);
            if(view.Results!=null)throw new Exception("Stale account results were displayed");
            _jiraCredentials=new("monthly-ui-fixture","test-only");
            Click(window,"计算");window.Close();await Task.Delay(250);
            if(_monthlyHoursWindow!=null||view.Results!=null)throw new Exception("Closing monthly calculation retained or published a request");
            Console.WriteLine("PASS monthly hours picker options, user search, removal, Windows defaults, table, grouped totals, account isolation, retries and closed/stale request protection");
        }
        finally
        {
            _monthlyHoursWindow?.Close();_jiraCredentials=previous;_jiraLoginGeneration=generation;
        }
    }
}
#endif
