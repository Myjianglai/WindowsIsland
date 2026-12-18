using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private string _agentSource = "全部来源";
    private bool _onlyActiveAgents;

    private void ShowAgents()
    {
        _body.Children.Clear();
        var recent = _sessions.Values.Where(item => _agents.SourceEnabled(item.Source)&&item.Time >= DateTimeOffset.UtcNow.AddHours(-24)).OrderByDescending(item => item.Time).ToArray();
        int active = recent.Count(item => item.State is "运行中" or "待确认");
        PageHeading("AI 会话", $"最近 24 小时收到 {recent.Length} 个会话 · {active} 条运行或待确认记录");
        var sources = new Grid { ColumnDefinitions = new ColumnDefinitions("*,8,*") };
        var agentSources=AgentInventory.Tools.Where(t=>t.HookFile!=null||t.Id=="WorkBuddy").Select(t=>t.Id).ToArray();
        sources.ColumnDefinitions=new ColumnDefinitions("*,8,*,8,*,8,*");
        sources.RowDefinitions=new RowDefinitions("Auto,Auto,Auto");
        for (int i = 0; i < agentSources.Length; i++)
        {
            string source = agentSources[i];
            var entries = recent.Where(item => item.Source == source).ToArray();
            var hooks = source=="WorkBuddy"?(Installed:MacWorkBuddySessions.Detected,ExecutableExists:true):_previewMode ? (Installed: true, ExecutableExists: true) : AgentHooks.HookStatus(source);
            var status = source=="WorkBuddy"?"只读本机会话":!hooks.Installed ? "未配置钩子" : !hooks.ExecutableExists ? "钩子路径已失效" : "钩子已配置";
            var latest = entries.FirstOrDefault();
            var card = Card(new StackPanel { Spacing = 5, Children = { Text(source == "Claude" ? "Claude Code" : source, 15),
                Muted($"{entries.Length} 个会话 · {status}", 11),
                Muted(latest is null ? "最近 24 小时尚未收到事件" : $"最近事件 {latest.Time.ToLocalTime():MM-dd HH:mm:ss}", 11) } });
            Grid.SetRow(card,i/4);Grid.SetColumn(card, i%4 * 2); sources.Children.Add(card);
        }
        _body.Children.Add(sources);
        var filters = new ComboBox { ItemsSource = agentSources.Prepend("全部来源").ToArray(), SelectedItem = _agentSource, MinWidth = 130 };
        filters.SelectionChanged += (_, _) => { var value = filters.SelectedItem as string ?? "全部来源"; if (value != _agentSource) { _agentSource = value; ShowAgents(); } };
        var running = new CheckBox { Content = "仅运行 / 待确认记录", IsChecked = _onlyActiveAgents };
        running.IsCheckedChanged += (_, _) => { if (_onlyActiveAgents != (running.IsChecked == true)) { _onlyActiveAgents = running.IsChecked == true; ShowAgents(); } };
        _body.Children.Add(Row(filters, running, ActionButton("刷新会话", async () =>
        {
            await PollAgents(); ShowAgents();
        }), Flat("接入设置", () => OpenSettings("AI 会话"))));
        _body.Children.Add(Muted("此处展示已接收的会话事件，不是所有历史聊天或当前打开窗口的列表。", 11));
        if (recent.All(item => item.Source != "Codex"))
            _body.Children.Add(Muted("Codex 暂无事件：请检查客户端是否启用并信任钩子；安装或修复后需重启对应工具。", 11));
        if(!_agents.Enabled)_body.Children.Add(Muted("AI Agent 状态灯已关闭，可在接入设置中开启。"));
        foreach(var item in _agentApprovals.Values.Where(s=>AgentApprovals.Valid(s,DateTimeOffset.UtcNow)))
            _body.Children.Add(Card(new StackPanel{Spacing=5,Children={Text(item.Source+" · 等待审批",14),
                new TextBox{Text=item.Detail,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,MaxHeight=160},AgentApprovalButtons(item)}},true));
        var visible = recent.Where(item => _agentSource == "全部来源" || item.Source == _agentSource)
            .Where(item => !_onlyActiveAgents || item.State is "运行中" or "待确认").ToArray();
        if (visible.Length == 0) _body.Children.Add(Empty("没有匹配的会话", "调整来源筛选，或在工具中开始一次新对话。"));
        foreach (var session in visible)
        {
            var details = new StackPanel { Spacing = 6 };
            var heading = new DockPanel();
            var state = Text(session.State, 12); state.Margin = new Thickness(10, 0, 0, 0);
            state.Foreground = new SolidColorBrush(Color.Parse(session.State switch { "运行中" => "#60C989", "待确认" => "#E9C858", "出错" => "#F36575", _ => "#A5A8B1" }));
            DockPanel.SetDock(state, Dock.Right); heading.Children.Add(state);
            var title = Text(session.Title, 15); title.TextWrapping = TextWrapping.Wrap; title.MaxLines = 2; title.TextTrimming = TextTrimming.CharacterEllipsis;
            ToolTip.SetTip(title, session.Title); heading.Children.Add(title); details.Children.Add(heading);
            details.Children.Add(Muted($"{session.Source} · {session.Model ?? "尚未收到模型信息"}", 12));
            var workspace = Muted(session.Workspace ?? "未提供项目路径", 11); workspace.TextWrapping = TextWrapping.NoWrap;
            workspace.TextTrimming = TextTrimming.CharacterEllipsis; ToolTip.SetTip(workspace, session.Workspace); details.Children.Add(workspace);
            details.Children.Add(Muted($"更新于 {session.Time.ToLocalTime():yyyy-MM-dd HH:mm:ss}" + (session.LastEvent is { } kind ? $" · {kind}" : ""), 11));
            if(session.Effort is {}effort)details.Children.Add(Muted("推理强度 · "+effort,11));
            if(session.Prompt is not null||session.Answer is not null)
                details.Children.Add(new Expander{Header="本轮问答",Content=new TextBox{Text=(session.Prompt is null?"":"用户 · "+session.Prompt+"\n\n")+(session.Answer is null?"":"助理 · "+session.Answer),
                    IsReadOnly=true,TextWrapping=TextWrapping.Wrap,AcceptsReturn=true,MaxHeight=200}});
            if (session.Permission is { } permission) details.Children.Add(Muted("权限模式 · " + permission, 11));
            string openLabel = session.Orca ? "打开 Orca" : session.Source is "Codex" or "WorkBuddy" ? "打开会话" : "打开项目";
            details.Children.Add(Row(ActionButton(openLabel, async () =>
            {
                await MacAgentPlatform.Open(session);
            }), ActionButton("复制会话 ID", async () => { if (Clipboard is { } clipboard) await clipboard.SetTextAsync(session.Id); })));
            _body.Children.Add(Card(details, outline: true));
        }
    }
}
