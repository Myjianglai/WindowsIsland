using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using System.Text.RegularExpressions;
using Island.Core.Events;
using System.Text.Json;
using Island.App.Persistence;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private readonly Dictionary<string,AgentSession> _agentApprovals=[];
    private readonly List<(AgentSession Session,AgentNoticeKind Kind)> _agentNotices=[];
    private readonly DateTimeOffset _agentStartedAt=DateTimeOffset.UtcNow;
    private readonly Dictionary<(string,string),DateTimeOffset> _idleNotices=[];
    private Window? _agentNoticeWindow;
    private DateTimeOffset _noticeExpires,_lastApprovalRepeat;
    private DateTimeOffset _nextWorkBuddyRead;
    private bool _loadedWorkBuddy;
    private MacAgentHotKeys? _agentHotKeys;

    private void ConfigureAgentShortcuts()
    {
        KeyDown+=AgentKeyDown;
        RefreshAgentHotKeys();
    }
    private void RefreshAgentHotKeys()
    {
        _agentHotKeys?.Dispose();_agentHotKeys=null;
        bool approvals = _agents.Enabled && _agents.Approval;
        bool clipboard = (_prefs.Clipboard || _richClipboard) && _prefs.ClipboardShortcut;
        if (!_previewMode)
            _agentHotKeys = new MacAgentHotKeys(DecideSingleAgent, approvals, clipboard ? OpenClipboardHistory : null,
                _prefs.PasteKey, JoinMeeting, _prefs.JoinKey, ToggleFocusMode);
    }
    private bool _watchCodexQuota=Load<bool?>("agent-quota-watch.json")??false;
    private DateTimeOffset _nextQuotaRead;
    private Task<MacQuotaSnapshot>? _quotaRead;
    private readonly Dictionary<string,MacQuotaSlot> _agentQuotaSlots=[];
    private void ObserveAgentQuota(string source,IEnumerable<MacQuotaSlot> slots)
    {
        int threshold=AgentReminders.Options.QuotaPercent;
        foreach(var slot in slots)
        {
            if(!double.IsFinite(slot.Used)||slot.Used<0||slot.Used>100)continue;
            string key=source+"/"+slot.Key;
            _agentQuotaSlots.TryGetValue(key,out var old);_agentQuotaSlots[key]=slot;
            RecordQuota(key,slot.Used);RenderQuotaOverview();
            if(!_agents.SourceEnabled(source)||threshold<=0)continue;
            AgentNoticeKind? kind=slot.Used>=threshold&&(old is null||old.Used<threshold)?AgentNoticeKind.QuotaLow:
                old is not null&&old.Used>=threshold&&slot.Used<old.Used&&
                (old.Reset is {}reset&&DateTimeOffset.UtcNow.ToUnixTimeSeconds()>=reset||
                 old.Reset is {}before&&slot.Reset is {}after&&after>before)?AgentNoticeKind.QuotaReset:null;
            if(kind is not {}notice)continue;
            var item=new AgentSession("quota-"+slot.Key,source,$"{slot.Key} · 已用 {slot.Used:0.#}%","额度",DateTimeOffset.Now,null,null,false);
            if(!_previewMode&&!Quiet)AgentReminderAudio.Play(notice);
            if(AgentReminders.ShowOnIsland(notice))ShowAgentNotice(item,notice);
        }
    }
    private void PollAgentQuota(DateTimeOffset now)
    {
        if(_previewMode)return;
        if(_quotaRead is {IsCompleted:true} done)
        {
            _quotaRead=null;
            if(done.IsCompletedSuccessfully)ObserveAgentQuota("Codex",done.Result.Slots);
            else _=done.Exception;
        }
        if (_prefs.WatchExtraQuota && now >= _nextQuotaRead && _agents.Enabled && AgentReminders.Options.QuotaPercent > 0 &&
            _extraQuotaRead is not { IsCompleted: false }) _extraQuotaRead = ReadExtraQuotas();
        if (now < _nextQuotaRead || ((!_agents.Enabled || AgentReminders.Options.QuotaPercent <= 0) &&
            _prefs.CompactWidgets?.Contains("配额环") != true)) return;
        _nextQuotaRead=now.AddMinutes(1);
        if(_watchCodexQuota&&_agents.SourceEnabled("Codex")&&_quotaRead is null)_quotaRead=MacServices.ReadCodexQuotaSnapshot();
        if(_agents.SourceEnabled("Claude")&&!string.IsNullOrWhiteSpace(_claudeQuotaFile))
            try
            {
                using var doc=JsonDocument.Parse(File.ReadAllText(_claudeQuotaFile));
                if(doc.RootElement.TryGetProperty("rate_limits",out var limits))
                    foreach(var key in new[]{"five_hour","seven_day"})
                        if(limits.TryGetProperty(key,out var value)&&value.TryGetProperty("used_percentage",out var usage)&&usage.TryGetDouble(out var used))
                        {
                            long? reset=value.TryGetProperty("resets_at",out var stamp)&&DateTimeOffset.TryParse(stamp.ToString(),out var time)?time.ToUnixTimeSeconds():null;
                            ObserveAgentQuota("Claude",[new(key,used,reset)]);
                        }
            }catch(Exception error)when(error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException){}
    }

    private Task? _extraQuotaRead;
    private async Task ReadExtraQuotas()
    {
        foreach (var profile in _quotaProfiles.Where(item => item.Service is "Codex" or "Claude"))
        {
            if (!_agents.SourceEnabled(profile.Service) || !_prefs.WatchExtraQuota) continue;
            try
            {
                var slots = profile.Service == "Codex" ? (await MacServices.ReadCodexQuotaSnapshot(profile.Path)).Slots :
                    await ReadClaudeProfile(profile.Path);
                if (_quotaProfiles.Contains(profile) && _prefs.WatchExtraQuota)
                    ObserveAgentQuota(profile.Service, slots.Select(slot => slot with { Key = profile.Name + " · " + slot.Key }));
            }
            catch (Exception) { /* An unavailable profile must not block the other accounts. */ }
        }
    }

    private readonly Island.App.Providers.CodexTurnLog _turnLog = new();
    private DateTimeOffset _nextTurnRead;
    private async Task<bool> RecoverTurns(DateTimeOffset now)
    {
        if (_previewMode || now < _nextTurnRead || !_agents.SourceEnabled("Codex")) return false;
        _nextTurnRead = now.AddSeconds(3);
        var active = _sessions.Values.Where(item => item.Source == "Codex" && item.Request == null &&
            item.State is "运行中" or "等待回答" or "请查看终端" && item.ReplyMarker != "…").ToArray();
        var ended = await Task.Run(() =>
        {
            var paths = new HashSet<string>();
            var result = new List<AgentSession>();
            foreach (var item in active)
            {
                var path = Island.App.Providers.CodexTurnLog.FindTranscript(AgentHooks.CodexHome, item.Id, null, item.Time);
                if (path == null || new FileInfo(path).LinkTarget != null) continue;
                paths.Add(path);
                if (_turnLog.Read(path) is { } end && end.Time >= item.Time)
                    result.Add(item with { State = end.State, Time = end.Time, LastEvent = "Stop",
                        Answer = end.Answer, ReplyMarker = end.ReplyMarker });
            }
            _turnLog.Retain(paths);
            return result;
        });
        foreach (var item in ended)
        {
            if (!_sessions.TryGetValue((item.Source, item.Id), out var current) || current.Time > item.Time || current.Request != null) continue;
            _sessions[(item.Source, item.Id)] = InterpretAgent(item);
            ReceiveAgentEvent(item);
        }
        return ended.Count > 0;
    }

    private AgentSession InterpretAgent(AgentSession item)=>_agents.ReplyMarkers&&item.LastEvent=="Stop"
        ? item with{State=item.ReplyMarker switch{"↩"=>"等你回复","…"=>"运行中",_=>item.State}}:item;

    private async Task<bool> PollAgents()
    {
        if(!_previewMode)AgentApprovals.Heartbeat();
        bool changed=AgentHooks.ReadEvents(_sessions,ReceiveAgentEvent);
        foreach(var (key,value) in _sessions.ToArray())_sessions[key]=InterpretAgent(value);
        var now=DateTimeOffset.UtcNow;
        changed |= await RecoverTurns(now);
        PollAgentQuota(now);
        if(_agents.SourceEnabled("WorkBuddy")&&now>=_nextWorkBuddyRead&&!_previewMode)
        {
            _nextWorkBuddyRead=now.AddSeconds(2);
            var rows=await Task.Run(()=>MacWorkBuddySessions.Read(now.AddHours(-24)));
            foreach(var row in rows??[])
            {
                var key=(row.Source,row.Id);
                if(!_sessions.TryGetValue(key,out var old)||old!=row)
                {
                    _sessions[key]=row;changed=true;
                    if(_loadedWorkBuddy&&row.Time>_agentStartedAt&&old?.State!=row.State)ReceiveAgentEvent(row);
                }
            }
            _loadedWorkBuddy=true;
        }
        foreach(var (request,item) in _agentApprovals.ToArray())
            if(!AgentApprovals.EnabledFor(_agents,item.Source)||!AgentApprovals.Valid(item,now))
            {
                _agentApprovals.Remove(request);_agentNotices.RemoveAll(n=>n.Session.Request==request);changed=true;
                if(_agentNotices.Count==0)CloseAgentNotices();else RenderAgentNotices();
                if(_sessions.TryGetValue((item.Source,item.Id),out var current)&&current.Request==request)
                    _sessions[(item.Source,item.Id)]=current with{Request=null,Detail=null,State="请查看终端"};
            }
        if(_agentApprovals.Count>0&&AgentReminders.Options.Appearance.RepeatSeconds>0&&
            now-_lastApprovalRepeat>=TimeSpan.FromSeconds(AgentReminders.Options.Appearance.RepeatSeconds))
        {
            _lastApprovalRepeat=now;
            foreach(var item in _agentApprovals.Values)ShowAgentNotice(item,AgentNoticeKind.Approval);
        }
        foreach(var item in _sessions.Values.Where(s=>_agents.SourceEnabled(s.Source)&&s.State=="已完成"&&now-s.Time>=TimeSpan.FromMinutes(5)))
        {
            if(_idleNotices.GetValueOrDefault((item.Source,item.Id))==item.Time)continue;
            _idleNotices[(item.Source,item.Id)]=item.Time;
            if(!Quiet)AgentReminderAudio.Play(AgentNoticeKind.Idle,foreground:InAgentForeground(item));
        }
        if(_agentNoticeWindow is not null&&now>=_noticeExpires)
        {
            if(AgentReminders.Options.Appearance.HoverHold&&_agentNoticeWindow.IsPointerOver)_noticeExpires=now.AddSeconds(1);
            else
            {
                _agentNotices.RemoveAll(entry => entry.Kind is not (AgentNoticeKind.Approval or AgentNoticeKind.Question));
                if (_agentNotices.Count == 0) CloseAgentNotices();
                else { _noticeExpires = DateTimeOffset.MaxValue; RenderAgentNotices(); }
            }
        }
        return changed;
    }
    private bool InAgentForeground(AgentSession item)=>!_previewMode&&item.HostPid>0&&item.HostPid==MacAgentPlatform.ForegroundPid();

    private void ReceiveAgentEvent(AgentSession incoming)
    {
        if(!_agents.SourceEnabled(incoming.Source)||incoming.Time<_agentStartedAt.AddSeconds(-1))return;
        var item=InterpretAgent(incoming);
        if (item.State != "等待回答" && _agentNotices.RemoveAll(notice => notice.Kind == AgentNoticeKind.Question &&
            notice.Session.Source == item.Source && notice.Session.Id == item.Id) > 0)
        {
            if (_agentNotices.Count == 0) CloseAgentNotices(); else RenderAgentNotices();
        }
        if(item.Request is {}request&&AgentApprovals.EnabledFor(_agents,item.Source)&&AgentApprovals.Valid(item,DateTimeOffset.UtcNow))
        {
            if(Quiet||!_agents.ApprovalInForeground&&InAgentForeground(item)){AgentApprovals.Reply(item,"terminal");return;}
            _agentApprovals[request]=item;
        }
        var kind=item.LastEvent switch
        {
            "PreCompact"=>AgentNoticeKind.Compact,
            "SessionStart"=>AgentNoticeKind.Started,
            "UserPromptSubmit"=>_sessions.ContainsKey((item.Source,item.Id))?AgentNoticeKind.Ack:AgentNoticeKind.Started,
            _=>item.State switch{"待确认"=>AgentNoticeKind.Approval,"等待回答"=>AgentNoticeKind.Question,
                "等你回复"=>AgentNoticeKind.YourTurn,"已完成"=>AgentNoticeKind.Done,"出错"=>AgentNoticeKind.Error,_=>(AgentNoticeKind?)null}
        };
        if(Quiet||kind is not {}notice)return;
        AgentReminderAudio.Play(notice,foreground:InAgentForeground(item));
        if(AgentReminders.ShowOnIsland(notice))ShowAgentNotice(item,notice);
    }

    private string? AgentCompactCaption()
    {
        if(!_agents.Enabled||!_agents.Compact)return null;
        var active=_sessions.Values.Where(s=>_agents.SourceEnabled(s.Source)&&s.Time>=DateTimeOffset.UtcNow.AddHours(-24)&&
            s.State is "运行中" or "待确认" or "等待回答" or "等你回复").OrderByDescending(s=>s.Time).ToArray();
        return active.Length==0?null:$"● {active[0].Source} · {active[0].Title}"+(active.Length>1?$" · {active.Length} 个会话":"");
    }

    private void DecideAgent(AgentSession item,string decision)
    {
        if(item.Request is null||!_agentApprovals.TryGetValue(item.Request,out var currentApproval)||currentApproval!=item||
            !AgentApprovals.Reply(item,decision)){_status.Text="请求已失效，请在原工具处理。";return;}
        _agentApprovals.Remove(item.Request!);
        var key=(item.Source,item.Id);
        if(_sessions.TryGetValue(key,out var current)&&current.Request==item.Request)
            _sessions[key]=current with{Request=null,Detail=null,State=decision=="terminal"?"请查看终端":"运行中"};
        _agentNotices.RemoveAll(x=>x.Session.Request==item.Request);
        if(_agentNotices.Count==0)CloseAgentNotices();else RenderAgentNotices();
        if(_expanded&&_page=="AI 会话")ShowAgents();
        if(decision=="terminal")_ = OpenAgentSafely(item);
    }
    private async Task OpenAgentSafely(AgentSession item)
    {try{await MacAgentPlatform.Open(item);}catch(Exception error){ReportError(error);}}
    private void DecideSingleAgent(string decision)
    {
        var valid=_agentApprovals.Values.Where(x=>AgentApprovals.Valid(x,DateTimeOffset.UtcNow)).ToArray();
        if(valid.Length==1)DecideAgent(valid[0],decision);
    }
    private void AgentKeyDown(object? sender,KeyEventArgs e)
    {
        if(!e.KeyModifiers.HasFlag(KeyModifiers.Control)||!e.KeyModifiers.HasFlag(KeyModifiers.Alt))return;
        var decision=e.Key switch{Key.Y=>"allow",Key.N=>"deny",Key.T=>"terminal",_=>null};
        if(decision is null)return;
        DecideSingleAgent(decision);e.Handled=true;
    }
    private void ShowAgentNotice(AgentSession item,AgentNoticeKind kind,bool preview=false)
    {
        if((_previewMode||Quiet)&&!preview)return;
        _agentNotices.RemoveAll(x=>x.Session.Id==item.Id&&x.Session.Source==item.Source&&
            (x.Session.Request==item.Request||x.Session.Request is null&&item.Request is null));
        _agentNotices.Add((item,kind));
        if(_agentNotices.Count>8)_agentNotices.RemoveAt(0);
        var look=AgentReminders.Options.Appearance;
        int seconds=preview?5:kind switch{AgentNoticeKind.Done=>look.DoneSeconds,AgentNoticeKind.Error=>look.ErrorSeconds,
            AgentNoticeKind.YourTurn=>look.YourTurnSeconds,AgentNoticeKind.Question or AgentNoticeKind.Approval=>0,_=>5};
        _noticeExpires=seconds==0?DateTimeOffset.MaxValue:DateTimeOffset.UtcNow.AddSeconds(seconds);
        RenderAgentNotices();
    }
    private static TextBlock AgentNoticeText(string text,bool markdown,int lines)
    {
        var block=Text("",13);block.MaxLines=lines;block.TextTrimming=TextTrimming.CharacterEllipsis;
        if(!markdown){block.Text=text;return block;}
        foreach(var part in Regex.Split(text,@"(\*\*[^*]+\*\*|`[^`]+`)"))
        {
            bool bold=part.StartsWith("**")&&part.EndsWith("**")&&part.Length>4;
            bool code=part.StartsWith('`')&&part.EndsWith('`')&&part.Length>2;
            block.Inlines!.Add(new Run(bold?part[2..^2]:code?part[1..^1]:part){FontWeight=bold?FontWeight.SemiBold:FontWeight.Normal,
                FontFamily=code?FontFamily.Parse("monospace"):FontFamily.Default});
        }
        return block;
    }
    private Control AgentApprovalButtons(AgentSession item)
    {
        var look=AgentReminders.Options.Appearance;
        var actions=new StackPanel{Orientation=Orientation.Horizontal,Spacing=4};
        var allow=Flat("允许"+(look.ShowShortcuts?" ⌃⌥Y":""),()=>DecideAgent(item,"allow"));
        allow.IsEnabled=!item.DetailOmitted;
        var deny=Flat("拒绝"+(look.ShowShortcuts?" ⌃⌥N":""),()=>DecideAgent(item,"deny"));
        if(look.AllowOnLeft){actions.Children.Add(allow);actions.Children.Add(deny);}else{actions.Children.Add(deny);actions.Children.Add(allow);}
        actions.Children.Add(Flat("到原会话"+(look.ShowShortcuts?" ⌃⌥T":""),()=>DecideAgent(item,"terminal")));
        return actions;
    }
    private void RenderAgentNotices()
    {
        if(_agentNotices.Count==0)return;
        var look=AgentReminders.Options.Appearance;
        var body=new StackPanel{Spacing=6};
        body.Children.Add(Row(Text(_agentNotices.Count>1?$"{_agentNotices.Count} 个会话有更新":"AI Agent",12),Flat("关闭",CloseAgentNotices)));
        var visible=look.Stack==AgentNoticeStack.Count&&_agentNotices.Count>1?[]:_agentNotices.TakeLast(look.Style==AgentNoticeStyle.Compact?1:4).ToArray();
        bool doubleColumn=look.Stack==AgentNoticeStack.Wings&&visible.Length>1;
        Panel cards=doubleColumn?new Grid{ColumnDefinitions=new ColumnDefinitions("*,8,*"),RowDefinitions=new RowDefinitions("Auto,Auto")}:new StackPanel{Spacing=6};
        body.Children.Add(cards);
        if(visible.Length==0)body.Children.Add(Flat("查看全部会话",()=>{Reveal("AI 会话");CloseAgentNotices();}));
        int cardIndex=0;
        foreach(var (session,kind) in visible)
        {
            var details=new StackPanel{Spacing=5};
            var source=Row(AgentBrand(session.Source),Text(session.Source+" · "+AgentReminders.Title(kind),13));
            if(look.Style!=AgentNoticeStyle.Wings||doubleColumn)details.Children.Add(source);
            details.Children.Add(new ScrollViewer { MaxHeight = Math.Max(80, look.MessageLines * 22),
                Content = AgentNoticeText(session.Title, look.Markdown, 0) });
            if (kind == AgentNoticeKind.Question && !string.IsNullOrWhiteSpace(session.Detail))
                details.Children.Add(new ScrollViewer { MaxHeight = 160, Content = Text(session.Detail) });
            if (!string.IsNullOrWhiteSpace(session.Answer) && session.Answer != session.Title)
                details.Children.Add(new ScrollViewer { MaxHeight = 190, Content = AgentNoticeText(session.Answer, look.Markdown, 0) });
            if(look.InlineMetadata)details.Children.Add(Muted($"{session.Model??"模型未报告"} · {session.Time.ToLocalTime():HH:mm:ss}",11));
            if(session.Request is not null&&AgentApprovals.Valid(session,DateTimeOffset.UtcNow))
            {
                details.Children.Add(new TextBox{Text=session.Detail,IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,MaxHeight=look.CommandLines*21+16});
                details.Children.Add(AgentApprovalButtons(session));
            }
            else if(look.OpenSession)details.Children.Add(ActionButton("打开原会话",async()=>{await MacAgentPlatform.Open(session);CloseAgentNotices();}));
            Control content=details;
            if(look.Style==AgentNoticeStyle.Wings&&!doubleColumn)
            {
                var wings=new Grid{ColumnDefinitions=new ColumnDefinitions("130,10,*")};
                wings.Children.Add(source);Grid.SetColumn(details,2);wings.Children.Add(details);content=wings;
            }
            var card=Card(content,true);card.Padding=new Thickness(look.Style==AgentNoticeStyle.Compact?6:10);
            if(doubleColumn){Grid.SetColumn(card,cardIndex%2*2);Grid.SetRow(card,cardIndex/2);}
            cardIndex++;
            card.PointerReleased+=async(_,e)=>
            {
                if(!look.OpenSession||!IsWindowBackground(e.Source))return;
                if(session.Request is not null&&_agentApprovals.ContainsKey(session.Request))DecideAgent(session,"terminal");
                else{await OpenAgentSafely(session);CloseAgentNotices();}
                e.Handled=true;
            };
            cards.Children.Add(card);
        }
        var scroll=new ScrollViewer{Content=body,MaxHeight=420,VerticalScrollBarVisibility=look.AlwaysScrollbar?Avalonia.Controls.Primitives.ScrollBarVisibility.Visible:Avalonia.Controls.Primitives.ScrollBarVisibility.Auto};
        if(_agentNoticeWindow is null)
        {
            _agentNoticeWindow=new Window{Title="AI Agent 提醒",SystemDecorations=SystemDecorations.None,CanResize=false,Topmost=true,ShowInTaskbar=false,ShowActivated=false};
            _agentNoticeWindow.KeyDown+=AgentKeyDown;
        }
        var root=new Border{Child=scroll,Padding=new Thickness(10),CornerRadius=new CornerRadius(look.Style==AgentNoticeStyle.Wings?18:10)};
        Resource(root,Border.BackgroundProperty,"IslandSurface");Resource(root,Border.BorderBrushProperty,"IslandEdge");root.BorderThickness=new Thickness(1);
        _agentNoticeWindow.Content=root;
        _agentNoticeWindow.SizeToContent=SizeToContent.Height;
        var screen=Screens.ScreenFromWindow(this)??Screens.Primary;
        var area=screen?.WorkingArea??new PixelRect(0,0,1000,800);
        double width=doubleColumn?620:look.Style==AgentNoticeStyle.Compact?340:look.Style==AgentNoticeStyle.Wings?520:390;
        _agentNoticeWindow.Width=Math.Min(width,area.Width/DesktopScaling-12);
        int pixels=(int)(_agentNoticeWindow.Width*DesktopScaling);
        int top=look.BelowNotch?Position.Y+(int)(Height*DesktopScaling)+8:Position.Y;
        _agentNoticeWindow.Position=new PixelPoint(Math.Clamp(Position.X+(int)(Width*DesktopScaling)/2-pixels/2,area.X,Math.Max(area.X,area.Right-pixels)),
            Math.Clamp(top,area.Y,Math.Max(area.Y,area.Bottom-(int)(440*DesktopScaling))));
        if(!_agentNoticeWindow.IsVisible)_agentNoticeWindow.Show();
    }
    private void CloseAgentNotices()
    {_agentNotices.Clear();_agentNoticeWindow?.Close();_agentNoticeWindow=null;}
}
