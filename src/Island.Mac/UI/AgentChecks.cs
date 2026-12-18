#if DEBUG
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Island.Core.Events;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private async Task CheckAgentParity(string directory)
    {
        OpenSettings("AI 报销");
        foreach(var section in new[]{"邮箱与提醒","报销平台","环境检测"})
        {
            _claimSection=section;RenderSettings("AI 报销");_settingsWindow!.UpdateLayout();
            if(_settingsBody.Children.Count<3)throw new Exception("报销设置缺失");
        }
        var data=Island.App.UI.Reimbursement.D;
        var month=Island.App.UI.Reimbursement.Key(DateTime.Today);
        data.Agents.Add(new(){Agent="DeepSeek"});
        data.Files.Add(new(){Agent="DeepSeek",Month=month,File="demo.pdf",Kind="发票",Amount=70,Description="测试服务费"});
        data.Files.Add(new(){Agent="DeepSeek",Month=month,File="demo.png",Kind="付款凭证",Amount=12,Description="测试付款"});
        _expandedClaim="DeepSeek";OpenClaims();_claimWindow!.UpdateLayout();
        var mail=Island.App.UI.Reimbursement.Describe(month,data.Files);
        if(!mail.Body.Contains("82.00")||mail.Names.Length!=2||!mail.Names[1].EndsWith(".jpg"))throw new Exception("报销预览异常");
        _claimWindow.Close();data.Files.Clear();data.Agents.Clear();
        Console.WriteLine("PASS Mac claim settings, mixed attachments and mail preview");
        OpenSettings("AI 会话");
        foreach(var tab in new[]{"钩子与代理","连接与扩展","审批","显示与提醒"})
        {
            _agentSettingsTab=tab;RenderSettings("AI 会话");await Task.Delay(40);_settingsWindow!.UpdateLayout();
            using var bitmap=new RenderTargetBitmap(new PixelSize((int)_settingsWindow.Width,(int)_settingsWindow.Height),new Vector(96,96));
            bitmap.Render((Visual)_settingsWindow.Content!);bitmap.Save(Path.Combine(directory,"agent-settings-"+Array.IndexOf(new[]{"钩子与代理","连接与扩展","审批","显示与提醒"},tab)+".png"));
        }
        foreach(var tab in new[]{"事件总表","通知样式","声音"})
        {
            _agentReminderTab=tab;RenderSettings("AI 提醒");await Task.Delay(40);_settingsWindow!.UpdateLayout();
            if(!_settingsBody.GetVisualDescendants().OfType<Control>().Any())throw new Exception("Empty reminder tab");
            using var bitmap=new RenderTargetBitmap(new PixelSize((int)_settingsWindow.Width,(int)_settingsWindow.Height),new Vector(96,96));
            bitmap.Render((Visual)_settingsWindow.Content!);bitmap.Save(Path.Combine(directory,"agent-reminders-"+Array.IndexOf(new[]{"事件总表","通知样式","声音"},tab)+".png"));
        }
        _settingsWindow!.Close();
        _agents=new(Compact:true);
        _sessions.Clear();
        _sessions[("Qwen","preview")]=new("preview","Qwen","测试 Qwen 状态开关","运行中",DateTimeOffset.Now,"qwen-model","/Test",false);
        ShowCompact();
        if(!_summary.Text!.Contains("Qwen"))throw new Exception("Active agent did not appear in compact view");
        _agents=_agents.WithSource("Qwen",false);UpdateSummary();
        if(_summary.Text!.Contains("Qwen"))throw new Exception("Disabled agent still visible");
        _agents=_agents.WithSource("Qwen",true);ShowAgents();
        if(!_body.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="测试 Qwen 状态开关"))throw new Exception("Qwen missing from session page");
        _agents=_agents with{ReplyMarkers=true};
        var marker=new AgentSession("marker","Claude","状态标记","已完成",DateTimeOffset.Now,null,null,false,LastEvent:"Stop",ReplyMarker:"↩");
        if(InterpretAgent(marker).State!="等你回复"||InterpretAgent(marker with{ReplyMarker="…"}).State!="运行中")throw new Exception("Reply markers failed");
        ShowAgentNotice(marker,AgentNoticeKind.Done,true);
        await Task.Delay(60);_agentNoticeWindow!.UpdateLayout();
        using(var bitmap=new RenderTargetBitmap(new PixelSize((int)_agentNoticeWindow.Width,(int)_agentNoticeWindow.Height),new Vector(96,96)))
        {bitmap.Render((Visual)_agentNoticeWindow.Content!);bitmap.Save(Path.Combine(directory,"agent-notification.png"));}
        CloseAgentNotices();
        var quotaOld=AgentReminders.Options;
        AgentReminders.Save(quotaOld with{QuotaPercent=80});
        ObserveAgentQuota("Codex",[new("test",85,DateTimeOffset.UtcNow.AddSeconds(-1).ToUnixTimeSeconds())]);
        ObserveAgentQuota("Codex",[new("test",2,DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds())]);
        if(_agentQuotaSlots["Codex/test"].Used!=2)throw new Exception("Quota observations did not advance");
        AgentReminders.Save(quotaOld);
        Console.WriteLine("PASS AI settings tabs, agent visibility, Qwen, reply markers, reminders and notification rendering");
    }
}
#endif
