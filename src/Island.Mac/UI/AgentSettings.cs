using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Island.App.Persistence;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private AgentOptions _agents=AgentOptions.Read();
    private string _agentSettingsTab="钩子与代理";
    private string _agentReminderTab="事件总表";
    private void SaveAgents(AgentOptions options)
    {
        try
        {
            options.Save();_agents=options;RefreshAgentHotKeys();
            if(!_agents.Enabled)CloseAgentNotices();
            if(!_previewMode)AgentApprovals.Heartbeat();
            if(_expanded&&_page=="AI 会话")ShowAgents();
            UpdateSummary();SettingsFeedback("已保存");
        }
        catch(Exception error)when(error is IOException or UnauthorizedAccessException){ReportError(error);}
    }
    private static Control AgentBrand(string source)
    {
        if(VectorBrand(source) is {} vector)return vector;
        var asset=source switch{"Claude"=>"claude-code","Qwen"=>"qwen","Copilot"=>"copilot","TraeCN"=>"trae",_=>source.ToLowerInvariant()};
        try
        {
            var uri=new Uri($"avares://IslandMac/Assets/AgentBrands/{asset}.png");
            using var stream=AssetLoader.Open(uri);
            return new Image{Source=new Bitmap(stream),Width=25,Height=25};
        }catch{return Text(source.Length>2?source[..2]:source,12);}
    }
    private static Control AgentTabs(string[] tabs,string selected,Action<string> change)
    {
        var grid=new Grid{ColumnDefinitions=new ColumnDefinitions(string.Join(",",tabs.Select(_=>"*")))};
        for(int i=0;i<tabs.Length;i++)
        {
            string tab=tabs[i];
            var button=Flat(tab,()=>change(tab));button.HorizontalAlignment=HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment=HorizontalAlignment.Center;
            Resource(button,Avalonia.Controls.Button.ForegroundProperty,"SettingsInk");
            Resource(button,Avalonia.Controls.Button.BackgroundProperty,tab==selected?"SettingsSelection":"SettingsSurface");
            Grid.SetColumn(button,i);grid.Children.Add(button);
        }
        var border=new Border{Child=grid,Padding=new Thickness(3),CornerRadius=new CornerRadius(8)};
        Resource(border,Border.BackgroundProperty,"SettingsSurface");return border;
    }
    private void RenderAgentSettings()
    {
        _settingsBody.Children.Add(AgentTabs(["钩子与代理","连接与扩展","审批","显示与提醒"],_agentSettingsTab,
            tab=>{_agentSettingsTab=tab;RenderSettings("AI 会话");}));
        SettingsSection(_agentSettingsTab);
        switch(_agentSettingsTab)
        {
            case "钩子与代理":RenderAgentHooks();break;
            case "连接与扩展":RenderAgentConnections();break;
            case "审批":
                AddSettingsToggle("在岛上允许或拒绝 Agent 的操作",_agents.Approval,v=>SaveAgents(_agents with{Approval=v}));
                AddSettingsToggle("原工具在前台时也在岛上弹出",_agents.ApprovalInForeground,v=>SaveAgents(_agents with{ApprovalInForeground=v}));
                foreach(var source in new[]{"Codex","Claude","Qwen"})
                    AddSettingsToggle("允许审批 · "+source,_agents.ApprovalAgents?.Contains(source)??true,v=>
                    {
                        var set=(_agents.ApprovalAgents??new[]{"Codex","Claude","Qwen"}).ToHashSet();
                        if(v)set.Add(source);else set.Remove(source);
                        SaveAgents(_agents with{ApprovalAgents=set.ToArray()});
                    });
                AddSettingsNote("审批只针对原工具发出的权限请求；问题交回原会话回答。详情不完整时不能允许。快捷键被其他应用占用时请用卡片按钮。55 秒未处理或灵动岛退出会交回原工具。只有一条待审批时，可按全局快捷键 ⌃⌥Y 允许、⌃⌥N 拒绝、⌃⌥T 交回原会话。");
                break;
            case "显示与提醒":
                AddSettingsToggle("运行时显示会话标题和数量",_agents.Compact,v=>SaveAgents(_agents with{Compact=v}));
                AddSettingsNote("活跃 AI 状态显示在收起条中，暂无活跃状态时恢复 Jira 工时或时钟。");
                _settingsBody.Children.Add(Flat("打开 AI 提醒设置",()=>RenderSettings("AI 提醒")));
                break;
        }
    }
    private void RenderAgentHooks()
    {
        AddSettingsToggle("启用 AI Agent 状态灯",_agents.Enabled,v=>SaveAgents(_agents with{Enabled=v}));
        var tools=AgentInventory.Tools;
        var detected=tools.Where(t=>_previewMode?t.Id is "Codex" or "Claude" or "Qwen" or "WorkBuddy":t.Detected).ToArray();
        _settingsBody.Children.Add(Muted($"{_sessions.Values.Count(s=>_agents.SourceEnabled(s.Source)&&s.State is "运行中" or "待确认")} 个活跃会话"));
        _settingsBody.Children.Add(Row(ActionButton("安装 / 修复",()=>
        {
            if(_previewMode){SettingsFeedback("界面预览不写入工具配置");return Task.CompletedTask;}
            var selected=detected.Where(t=>t.HookFile is not null).Select(t=>t.Id).ToArray();
            AgentHooks.Install(selected);RenderSettings("AI 会话");SettingsFeedback("已安装。请重启对应工具，并在 Codex 中信任钩子。");
            return Task.CompletedTask;
        }),Flat("重新检测",()=>RenderSettings("AI 会话"))));
        var installed=new WrapPanel();_settingsBody.Children.Add(installed);
        var missing=new WrapPanel();
        foreach(var tool in tools)
        {
            bool present=detected.Contains(tool);
            string status;
            if(!present)status="未检测到";
            else if(tool.Id=="WorkBuddy")status="读取本机会话状态";
            else if(tool.HookFile is null)status="仅检测安装与配置";
            else
            {
                var hooks=_previewMode?(true,true):AgentHooks.HookStatus(tool.Id);
                status=!hooks.Item1?"未安装或需要修复":!hooks.Item2?"钩子路径已失效":"已安装钩子";
            }
            var label=new StackPanel{Spacing=3,Children={Text(tool.Name,14),Muted(status,11)}};
            var contents=Row(AgentBrand(tool.Id),label);
            if(present&&(tool.HookFile is not null||tool.Id=="WorkBuddy"))
            {
                var toggle=new ToggleSwitch{OnContent=null,OffContent=null,IsChecked=_agents.Sources?.GetValueOrDefault(tool.Id,true)??true};
                Avalonia.Automation.AutomationProperties.SetName(toggle,tool.Name);
                toggle.IsCheckedChanged+=(_,_)=>SaveAgents(_agents.WithSource(tool.Id,toggle.IsChecked==true));
                contents.Children.Add(toggle);
                if(tool.HookFile!=null) label.Children.Add(ActionButton("安装 / 修复",()=>
                {
                    if(!_previewMode)AgentHooks.Install([tool.Id]);
                    RenderSettings("AI 会话");return Task.CompletedTask;
                }));
            }
            var card=Card(contents,true);ToolTip.SetTip(card,tool.Directory);
            card.Width=245;card.Padding=new Thickness(10);card.Margin=new Thickness(0,0,8,8);
            (present?installed:missing).Children.Add(card);
        }
        _settingsBody.Children.Add(new Expander{Header=$"更多 Agent（未检测到 {missing.Children.Count}）",Content=missing,HorizontalAlignment=HorizontalAlignment.Stretch});
    }
    private void RenderAgentConnections()
    {
        var detected=AgentInventory.Tools.Where(t=>t.PromptFile.Length>0&&(_previewMode?t.Id is "Codex" or "Claude":t.Detected)).ToArray();
        AddSettingsToggle("在 Agent 回复末尾添加状态标记",_agents.ReplyMarkers,enabled=>
        {
            if(_previewMode){SettingsFeedback("预览不修改全局提示词");return;}
            try
            {
                foreach(var tool in detected)AgentInventory.SetPrompt(tool.PromptPath,enabled);
                SaveAgents(_agents with{ReplyMarkers=enabled});
                SettingsFeedback("已更新全局提示词。重启 Agent 后生效。");
            }
            catch(Exception error)when(error is IOException or UnauthorizedAccessException){ReportError(error);}
        });
        AddSettingsNote("↩ 等你回复；… 等待后台任务；✓ 本轮完成。");
        _settingsBody.Children.Add(new Expander{Header="查看将写入的内容",Content=new TextBox{Text=AgentInventory.PromptPreview,IsReadOnly=true,AcceptsReturn=true,TextWrapping=Avalonia.Media.TextWrapping.Wrap}});
        SettingsSection("本机全局提示词文件");
        foreach(var tool in detected)_settingsBody.Children.Add(Card(new StackPanel{Children={Text(tool.Name),Muted(tool.PromptPath,11),Muted(_previewMode?"预览":AgentInventory.PromptInstalled(tool.PromptPath)?"已写入":"未写入",11)}},true));
        if(detected.Length==0)_settingsBody.Children.Add(Muted("未检测到可配置的全局提示词文件。"));
        SettingsSection("编辑器扩展");
        foreach(var editor in AgentInventory.Editors.Where(e=>!_previewMode&&Directory.Exists(e.Directory)))
        {
            var extensions=AgentInventory.ReadExtensions(editor.Directory);
            var content=new StackPanel{Spacing=3};
            var expander=new Expander{Header=editor.Name+$" · 已检测 {extensions.Length} 个扩展",Content=content};
            expander.Expanding+=(_,_)=>{
                if(content.Children.Count>0)return;
                var icons=AgentInventory.ReadExtensionIcons(editor.Directory);
                foreach(var name in extensions)
                {
                    var row=Row(Text(name,12));
                    if(icons.TryGetValue(name,out var image)&&new FileInfo(image).Length<2*1024*1024)
                        try{row.Children.Insert(0,new Image{Source=new Bitmap(image),Width=20,Height=20});}catch{}
                    content.Children.Add(row);
                }
            };
            _settingsBody.Children.Add(expander);
        }
        _settingsBody.Children.Add(Flat("重新检测",()=>RenderSettings("AI 会话")));
    }
}
