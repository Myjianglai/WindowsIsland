using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Island.Core.Events;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private static readonly (string Label,AgentNoticeKind[] Kinds)[] AgentEvents =
    [
        ("等待确认或回答",[AgentNoticeKind.Approval,AgentNoticeKind.Question,AgentNoticeKind.YourTurn]),
        ("完成",[AgentNoticeKind.Done]),("出错",[AgentNoticeKind.Error]),("开始新一轮",[AgentNoticeKind.Started]),
        ("发出消息",[AgentNoticeKind.Ack]),("上下文快满",[AgentNoticeKind.Compact]),("闲置等你",[AgentNoticeKind.Idle]),
        ("额度快用完",[AgentNoticeKind.QuotaLow]),("额度已刷新",[AgentNoticeKind.QuotaReset])
    ];
    private void SaveAgentReminder(AgentReminderOptions options)
    {
        try{AgentReminders.Save(options);SettingsFeedback("已保存");}
        catch(Exception error)when(error is IOException or UnauthorizedAccessException){ReportError(error);}
    }
    private void AgentChoice<T>(string label,IEnumerable<T> values,T selected,Func<T,string> caption,Action<T> changed)
    {
        var items=values.ToArray();
        var box=new ComboBox{ItemsSource=items.Select(caption).ToArray(),SelectedIndex=Array.IndexOf(items,selected),MinWidth=145};
        Avalonia.Automation.AutomationProperties.SetName(box,label);
        box.SelectionChanged+=(_,_)=>{if(box.SelectedIndex>=0)changed(items[box.SelectedIndex]);};
        AddSettingsRow(label,box);
    }
    private void ReminderLook(Func<AgentNoticeAppearance,AgentNoticeAppearance> update)=>SaveAgentReminder(AgentReminders.Options with{Appearance=update(AgentReminders.Options.Appearance)});
    private void ReminderAudio(Func<AgentReminderSound,AgentReminderSound> update)=>SaveAgentReminder(AgentReminders.Options with{Audio=update(AgentReminders.Options.Audio)});
    private void RenderAgentReminderSettings()
    {
        _settingsBody.Children.Add(AgentTabs(["事件总表","通知样式","声音"],_agentReminderTab,
            tab=>{_agentReminderTab=tab;RenderSettings("AI 提醒");}));
        SettingsSection(_agentReminderTab);
        var options=AgentReminders.Options;var look=options.Appearance;var audio=options.Audio;
        if(_agentReminderTab=="事件总表")
        {
            _settingsBody.Children.Add(Row(Flat("在岛上试一下",()=>ShowAgentNotice(new("preview","Codex","预览 · 本轮回复已完成","已完成",DateTimeOffset.Now,null,null,false),AgentNoticeKind.Done,true)),
                ActionButton("试听",()=>{AgentReminderAudio.Play(AgentNoticeKind.Done,true);return Task.CompletedTask;})));
            foreach(var (label,kinds) in AgentEvents)
            {
                var kind=kinds[0];
                var sound=new CheckBox{Content="声音",IsChecked=AgentReminders.Rule(kind).Sound};
                sound.IsCheckedChanged+=(_,_)=>UpdateRules(kinds,rule=>rule with{Sound=sound.IsChecked==true});
                var island=new CheckBox{Content="岛上",IsChecked=AgentReminders.Rule(kind).Island};
                island.IsEnabled=kind is AgentNoticeKind.Approval or AgentNoticeKind.Done or AgentNoticeKind.Error or AgentNoticeKind.QuotaLow;
                island.IsCheckedChanged+=(_,_)=>UpdateRules(kinds,rule=>rule with{Island=island.IsChecked==true});
                _settingsBody.Children.Add(SettingRow(label,Row(island,sound,Flat("试听",()=>AgentReminderAudio.Play(kind,true)))));
            }
            AgentChoice("开始新一轮",Enum.GetValues<AgentStartedNotice>(),options.Started,x=>x switch{AgentStartedNotice.Card=>"弹出卡片",AgentStartedNotice.Compact=>"仅收起时显示",_=>"关闭"},v=>SaveAgentReminder(AgentReminders.Options with{Started=v}));
            AgentChoice("额度提醒阈值",new[]{0,50,60,70,80,90,95},options.QuotaPercent,x=>x==0?"关闭":$"用到 {x}%",v=>SaveAgentReminder(AgentReminders.Options with{QuotaPercent=v}));
        }
        else if(_agentReminderTab=="通知样式")
        {
            AgentChoice("通知样式",Enum.GetValues<AgentNoticeStyle>(),look.Style,x=>x switch{AgentNoticeStyle.Status=>"状态卡",AgentNoticeStyle.Compact=>"紧凑",_=>"双翼"},v=>ReminderLook(x=>x with{Style=v}));
            AddSettingsToggle("通知显示在岛下方",look.BelowNotch,v=>ReminderLook(x=>x with{BelowNotch=v}));
            AgentChoice("消息行数",new[]{0,4,6,8,12},look.MessageLines,v=>v==0?"自动":v+" 行",v=>ReminderLook(x=>x with{MessageLines=v}));
            AgentChoice("审批命令行数",new[]{1,2,3,5},look.CommandLines,v=>v+" 行",v=>ReminderLook(x=>x with{CommandLines=v}));
            AddSettingsToggle("渲染 Markdown 文本",look.Markdown,v=>ReminderLook(x=>x with{Markdown=v}));
            AddSettingsToggle("在卡片内显示会话信息",look.InlineMetadata,v=>ReminderLook(x=>x with{InlineMetadata=v}));
            AddSettingsToggle("始终显示滚动条",look.AlwaysScrollbar,v=>ReminderLook(x=>x with{AlwaysScrollbar=v}));
            AgentChoice("待审批提醒间隔",new[]{0,30,60,120,300},look.RepeatSeconds,v=>v==0?"不重复":v+" 秒",v=>ReminderLook(x=>x with{RepeatSeconds=v}));
            AgentChoice("等待回复停留",new[]{0,10,15,30},look.YourTurnSeconds,NoticeSeconds,v=>ReminderLook(x=>x with{YourTurnSeconds=v}));
            AgentChoice("完成停留",new[]{3,5,8,10,15,30},look.DoneSeconds,NoticeSeconds,v=>ReminderLook(x=>x with{DoneSeconds=v}));
            AgentChoice("出错停留",new[]{0,10,30},look.ErrorSeconds,NoticeSeconds,v=>ReminderLook(x=>x with{ErrorSeconds=v}));
            AddSettingsToggle("鼠标悬停时暂停收起",look.HoverHold,v=>ReminderLook(x=>x with{HoverHold=v}));
            AddSettingsToggle("点击通知时打开原会话",look.OpenSession,v=>ReminderLook(x=>x with{OpenSession=v}));
            AgentChoice("多个会话",Enum.GetValues<AgentNoticeStack>(),look.Stack,x=>x switch{AgentNoticeStack.Count=>"仅显示数量",AgentNoticeStack.Wings=>"双翼概览",_=>"预览概览"},v=>ReminderLook(x=>x with{Stack=v}));
            AddSettingsToggle("允许按钮靠左",look.AllowOnLeft,v=>ReminderLook(x=>x with{AllowOnLeft=v}));
            AddSettingsToggle("显示审批快捷键提示",look.ShowShortcuts,v=>ReminderLook(x=>x with{ShowShortcuts=v}));
            _settingsBody.Children.Add(Flat("恢复通知样式默认值",()=>{ReminderLook(_=>new());RenderSettings("AI 提醒");}));
        }
        else
        {
            AddSettingsToggle("启用提示音",audio.Enabled,v=>ReminderAudio(x=>x with{Enabled=v}));
            AddSettingsSlider("音量",0,100,audio.Volume,v=>ReminderAudio(x=>x with{Volume=v}));
            AgentChoice("声音包",new[]{"内置"}.Concat(AgentReminderAudio.Packs()),audio.Pack.Length==0?"内置":audio.Pack,x=>x,v=>ReminderAudio(x=>x with{Pack=v=="内置"?"":v}));
            AddSettingsToggle("原工具在前台时静音",audio.QuietInForeground,v=>ReminderAudio(x=>x with{QuietInForeground=v}));
            AddSettingsToggle("启用静音时段",audio.QuietHours,v=>ReminderAudio(x=>x with{QuietHours=v}));
            foreach(var (label,current,start) in new[]{("开始时间",audio.QuietStart,true),("结束时间",audio.QuietEnd,false)})
            {
                var value=new TextBox{Text=current,Width=110};
                _settingsBody.Children.Add(SettingRow(label,Row(value,Flat("保存",()=>
                {
                    if(!TimeOnly.TryParseExact(value.Text,"HH:mm",out _)){SettingsFeedback("请输入 HH:mm 格式时间");return;}
                    ReminderAudio(x=>start?x with{QuietStart=value.Text!}:x with{QuietEnd=value.Text!});
                }))));
            }
            _settingsBody.Children.Add(Row(ActionButton("导入 ZIP",async()=>
            {
                var pick=await _settingsWindow!.StorageProvider.OpenFilePickerAsync(new(){FileTypeFilter=[new FilePickerFileType("声音包"){Patterns=["*.zip"]}]});
                if(pick.FirstOrDefault()?.TryGetLocalPath() is {}path){ReminderAudio(x=>x with{Pack=AgentReminderAudio.Import(path)});RenderSettings("AI 提醒");}
            }),ActionButton("导入文件夹",async()=>
            {
                var pick=await _settingsWindow!.StorageProvider.OpenFolderPickerAsync(new());
                if(pick.FirstOrDefault()?.TryGetLocalPath() is {}path){ReminderAudio(x=>x with{Pack=AgentReminderAudio.ImportFolder(path)});RenderSettings("AI 提醒");}
            }),Flat("打开声音包文件夹",()=>AgentReminderAudio.OpenPack(AgentReminders.Options.Audio.Pack)),
            Flat("移除当前声音包",()=>{AgentReminderAudio.RemovePack(AgentReminders.Options.Audio.Pack);ReminderAudio(x=>x with{Pack=""});RenderSettings("AI 提醒");})));
            AddSettingsNote("事件文件名为 approval、question、complete、error、start、ack、compact、idle、quotaLow、quotaReset，支持 WAV、MP3、M4A。");
        }
    }
    private static string NoticeSeconds(int v)=>v==0?"直到查看":v+" 秒";
    private void UpdateRules(AgentNoticeKind[] kinds,Func<AgentReminderRule,AgentReminderRule> update)
    {
        var rules=new Dictionary<AgentNoticeKind,AgentReminderRule>(AgentReminders.Options.Rules);
        foreach(var kind in kinds)rules[kind]=update(AgentReminders.Rule(kind));
        SaveAgentReminder(AgentReminders.Options with{Rules=rules});
    }
}
