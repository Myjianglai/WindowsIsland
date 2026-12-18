using Avalonia.Controls;
using Island.App.Persistence;
using R=Island.App.UI.Reimbursement;
namespace Island.Mac;
internal sealed partial class IslandWindow
{
    private sealed record QuietOptions(bool Manual=false,bool Calendar=false,bool Clients=false);
    private QuietOptions _quiet=Load<QuietOptions>("quiet.json")??new();
    private Window? _dueAlert;
    private bool _meetingClient,_meetingCalendar,_detecting;
    private DateTime _nextDetection;
    private bool Quiet=>_quiet.Manual||(_quiet.Clients&&_meetingClient)||(_quiet.Calendar&&_meetingCalendar);
    private void SetQuiet(QuietOptions options)
    {
        _quiet=options;LocalDataStore.WriteProtected("quiet.json",options);
        _nextDetection=default;PollQuietAndClaims();UpdateSummary();
    }
    private void ToggleFocusMode()
    {
        SetQuiet(_quiet with{Manual=!_quiet.Manual});
        if(_settingsWindow!=null&&_settingsSection=="消息")RenderSettings("消息");
    }
    private void WorkSettings()
    {
        SettingsSection("工作模式");
        AddSettingsToggle("暂停灵动岛提醒"+(_agentHotKeys?.WorkRegistered==true?" · ⌃⌥F":""),_quiet.Manual,v=>SetQuiet(_quiet with{Manual=v}));
        AddSettingsToggle("日历会议期间自动静音",_quiet.Calendar,v=>SetQuiet(_quiet with{Calendar=v}));
        AddSettingsToggle("识别正在进行的会议窗口",_quiet.Clients,v=>SetQuiet(_quiet with{Clients=v}));
        AddSettingsNote("支持腾讯会议、企业微信、钉钉、飞书、Zoom 和 Teams。系统限制窗口标题时可能无法识别。结束后不补发。");
    }
    private async void PollQuietAndClaims()
    {
        if(_previewMode||_detecting)return;
        _detecting=true;
        try
        {
            var now=DateTime.Now;
            if(now>=_nextDetection)
            {
                _nextDetection=now.AddSeconds(8);
                _meetingCalendar=_quiet.Calendar&&Schedule(now.Date,2).Any(x=>!x.Declined&&!x.Free&&!x.AllDay&&x.Start<=now&&x.End>now);
                if(_quiet.Clients)
                {
                    try{_meetingClient=await MacServices.Run("/usr/bin/osascript","-l","JavaScript","-e",WindowCheck)=="true";}
                    catch{_meetingClient=false;}
                }
                if(Quiet)
                {
                    _dueAlert?.Close();
                    foreach(var item in _agentApprovals.Values)AgentApprovals.Reply(item,"terminal");
                    _agentApprovals.Clear();_agentNotices.Clear();CloseAgentNotices();
                }
                UpdateClaimEntry();
            }
            await R.Tick(message=>{if(!Quiet)ShowClaimAlert(message);},_claimWindow==null);
        }
        catch(Exception e){R.D.Status=e.Message;}
        finally{_detecting=false;}
    }
    private void ShowClaimAlert(string message)
    {
        _dueAlert?.Close();
        var alert=_dueAlert=new Window{Title="AI 报销",Topmost=true,Width=420,Height=155};
        alert.Content=new StackPanel{Margin=new Avalonia.Thickness(18),Spacing=14,Children={
            Text(message,17),Button(DateTime.Today.Day==3?"手动上传凭证":"查看报销与扫描邮箱",()=>{alert.Close();OpenClaims(true);})}};
        alert.Closed+=(_,_)=>_dueAlert=null;
        alert.Show();
    }
    const string WindowCheck="""
ObjC.import('CoreGraphics')
const list=ObjC.deepUnwrap($.CGWindowListCopyWindowInfo(17,0));
list.some(w=>/腾讯会议|TencentMeeting|WeMeet|企业微信|WeCom|钉钉|DingTalk|飞书|Feishu|Lark|zoom.us|Teams/i.test(w.kCGWindowOwnerName) &&
 /会议中|会议号|正在共享|视频会议|语音通话|meeting id|zoom meeting|in a meeting|腾讯会议\s*[-–—]|^.{2,}的会议/i.test(w.kCGWindowName||''))
""";
}
