#if DEBUG
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Island.App.Providers;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private async Task CheckWorkspaceAndControls(string directory)
    {
        Reveal("Jira 任务");
        var previous=_jiraCredentials;
        _jiraCredentials=new("workspace-check","test-only");
        int pages=0;
        using var http=new HttpClient(new FilterPreviewHandler(request=>
        {
            string query=request.RequestUri!.Query;
            bool second=query.Contains("startAt=2");pages++;
            string a="""{"key":"TEST-1","fields":{"summary":"设计样例","project":{"key":"TEST"},"status":{"name":"设计中"},"assignee":{"displayName":"Alice"},"customfield_10300":2.5,"customfield_10301":1,"fixVersions":[{"name":"v1","releaseDate":"2026-12-25","released":false},{"name":"v2","released":true}]}}""";
            string b="""{"key":"OTHER-2","fields":{"summary":"开发样例","project":{"key":"OTHER"},"status":{"name":"开发中"},"customfield_10110":3,"customfield_10106":2,"fixVersions":[{"name":"v1","released":true}]}}""";
            string c="""{"key":"TEST-3","fields":{"summary":"完成样例","project":{"key":"TEST"},"status":{"name":"关闭"},"customfield_10200":4,"customfield_10107":3}}""";
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new StringContent("{\"total\":3,\"issues\":["+(second?c:a+","+b)+"]}",System.Text.Encoding.UTF8,"application/json")});
        })){BaseAddress=new Uri(JiraClient.Site+"/")};
        JiraQueryStore.SaveList(_jiraCredentials.Username,new(true,"project in (TEST,OTHER)",[new("测试收藏","project = TEST")]));
        ShowJiraTasks(()=>new JiraClient(_jiraCredentials,http));
        async Task Click(string caption)
        {
            _body.GetVisualDescendants().OfType<Button>().First(b=>Equals(b.Content,caption)).RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            await Task.Delay(80);UpdateLayout();
        }
        string Texts()=>string.Join("\n",_body.GetVisualDescendants().OfType<TextBlock>().Select(t=>t.Text));
        await Click("工时看板");
        if(pages!=2||!Texts().Contains("3 个任务")||!Texts().Contains("9.5 h")||!Texts().Contains("TEST-3"))throw new Exception("Workspace did not load and aggregate all pages");
        var projects=_body.GetVisualDescendants().OfType<ComboBox>().First(b=>AutomationProperties.GetName(b)=="全部项目");
        projects.SelectedItem="TEST";UpdateLayout();
        if(!Texts().Contains("2 个任务")||Texts().Contains("OTHER-2"))throw new Exception("Board project filter failed");
        using(var image=new RenderTargetBitmap(new PixelSize((int)Width,(int)Height),new Vector(96,96))){image.Render(_root);image.Save(Path.Combine(directory,"jira-board.png"));}
        await Click("版本发布");
        if(!Texts().Contains("TEST · v1")||!Texts().Contains("OTHER · v1")||!Texts().Contains("2026-12-25")||!Texts().Contains("未指定版本"))throw new Exception("Release grouping lost project/version metadata");
        using(var image=new RenderTargetBitmap(new PixelSize((int)Width,(int)Height),new Vector(96,96))){image.Render(_root);image.Save(Path.Combine(directory,"jira-releases.png"));}
        await Click("收藏 JQL");if(!Texts().Contains("测试收藏"))throw new Exception("Workspace favorites missing");
        _body.GetVisualDescendants().OfType<TextBox>().First(b=>b.Watermark=="分类").Text="工作";
        await Click("保存分类");
        if(JiraQueryStore.List(_jiraCredentials.Username).Saved![0].Category!="工作")throw new Exception("Favorite category was not saved");
        await Click("全部任务");
        if(!_body.GetVisualDescendants().OfType<TextBox>().Any(b=>b.Text=="project in (TEST,OTHER)"))throw new Exception("Workspace navigation lost query draft");
        _jiraCredentials=previous;
        Console.WriteLine("PASS Jira board and releases: all pages, hours, project filter, multi-version/project boundaries, dates, favorites and query draft");

        OpenControlPanel();await Task.Delay(60);_trayPanel!.UpdateLayout();
        foreach(string label in new[]{"显示或隐藏灵动岛","日历","剪贴板","首页","待办","文件","AI 会话","消息","重置位置","重启","退出"})
            if(!_trayPanel.GetVisualDescendants().OfType<Button>().Any(b=>AutomationProperties.GetName(b)==label))throw new Exception("Tray action missing: "+label);
        var recording=_trayPanel.GetVisualDescendants().OfType<ToggleSwitch>().First(t=>AutomationProperties.GetName(t)=="记录剪贴板");
        bool old=_prefs.Clipboard;recording.IsChecked=!old;
        if(_prefs.Clipboard==old)throw new Exception("Tray clipboard toggle not applied");
        recording.IsChecked=old;
        using(var image=new RenderTargetBitmap(new PixelSize((int)_trayPanel.Width,(int)_trayPanel.Bounds.Height),new Vector(96,96)))
        {image.Render((Visual)_trayPanel.Content!);image.Save(Path.Combine(directory,"control-panel.png"));}
        _trayPanel.Close();
        _prefs=_prefs with{PublicFeedback=false};OpenSettings("问题反馈");_settingsWindow!.UpdateLayout();
        bool HasGithub()=>_settingsBody.GetVisualDescendants().OfType<Button>().Any(b=>Equals(b.Content,"在 GitHub 新建 Issue"));
        if(HasGithub())throw new Exception("GitHub should be hidden by default");
        _prefs=_prefs with{PublicFeedback=true};RenderSettings("问题反馈");if(!HasGithub())throw new Exception("GitHub opt-in did not work");
        _prefs=_prefs with{PublicFeedback=false};_settingsWindow.Close();
        Console.WriteLine("PASS control-panel actions, clipboard toggle and GitHub feedback opt-in");
        var release=new MacReleaseUpdates.Update(new Version(9,9,9),1,"fixture.zip","https://fixture.invalid/package","https://fixture.invalid/checksum") { Notes="新增看板和更新安装" };
        OfferMacUpdate(release);await Task.Delay(30);_macUpdateOffer!.UpdateLayout();
        if(!_macUpdateOffer.GetVisualDescendants().OfType<TextBox>().Any(t=>t.Text==release.Notes))throw new Exception("Update notes missing");
        using(var image=new RenderTargetBitmap(new PixelSize((int)_macUpdateOffer.Width,(int)_macUpdateOffer.Bounds.Height),new Vector(96,96)))
        {image.Render((Visual)_macUpdateOffer.Content!);image.Save(Path.Combine(directory,"update-offer.png"));}
        _macUpdateOffer.GetVisualDescendants().OfType<Button>().First(b=>Equals(b.Content,"稍后提醒")).RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        if(_updates.ShouldPrompt(MacReleaseUpdates.Current,release.Version,DateTimeOffset.UtcNow)||!_updates.ShouldPrompt(MacReleaseUpdates.Current,release.Version,DateTimeOffset.UtcNow.AddHours(7)))throw new Exception("Update snooze failed");
        _updates.Decide(release.Version,null);
        if(_updates.ShouldPrompt(MacReleaseUpdates.Current,release.Version,DateTimeOffset.UtcNow.AddDays(1)))throw new Exception("Update skip failed");
        await CheckUpdateDownload(release,directory);
        Console.WriteLine("PASS update offer, notes, snooze, skip, download cancellation, integrity rejection and preservation of existing files");
    }
    private static async Task CheckUpdateDownload(MacReleaseUpdates.Update release,string directory)
    {
        byte[] payload=System.Text.Encoding.UTF8.GetBytes("fixture update bytes");bool corrupt=false,cancel=false;
        string checksum=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload))+"  "+release.FileName;
        using var http=new HttpClient(new FilterPreviewHandler(request=>Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {Content=request.RequestUri!.AbsolutePath=="/checksum"?new StringContent(checksum):new ByteArrayContent(corrupt?[1,2,3]:payload)})));
        string file=Path.Combine(directory,"download-check.zip");
        await MacReleaseUpdates.Download(release,file,null,_=>{},CancellationToken.None,http);
        if(!File.ReadAllBytes(file).SequenceEqual(payload))throw new Exception("Download content mismatch");
        corrupt=true;bool rejected=false;
        try{await MacReleaseUpdates.Download(release,file,null,_=>{},CancellationToken.None,http);}catch(IOException){rejected=true;}
        if(!rejected||!File.ReadAllBytes(file).SequenceEqual(payload)||Directory.GetFiles(directory,"*.part").Length>0)throw new Exception("Corrupt download replaced existing file or left partial files");
        corrupt=false;using var cts=new CancellationTokenSource();
        try{await MacReleaseUpdates.Download(release,file,null,_=>cts.Cancel(),cts.Token,http);}catch(OperationCanceledException){cancel=true;}
        if(!cancel||!File.ReadAllBytes(file).SequenceEqual(payload))throw new Exception("Cancelled download changed existing file");
    }

}
#endif
