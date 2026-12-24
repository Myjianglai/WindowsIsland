using Island.Mac;
using Island.Core.Events;
using Island.App.Persistence;
using Island.App.Providers;
using System.Text.Json.Nodes;

Environment.SetEnvironmentVariable("ISLAND_DATA_DIRECTORY",Path.Combine(Path.GetTempPath(),"island-shared-tests-"+Guid.NewGuid()));
Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR",Path.Combine(Environment.GetEnvironmentVariable("ISLAND_DATA_DIRECTORY")!,"claude"));
Environment.SetEnvironmentVariable("CODEX_HOME",Path.Combine(Environment.GetEnvironmentVariable("ISLAND_DATA_DIRECTORY")!,"codex"));
Environment.SetEnvironmentVariable("QWEN_CONFIG_DIR",Path.Combine(Environment.GetEnvironmentVariable("ISLAND_DATA_DIRECTORY")!,"qwen"));
Environment.SetEnvironmentVariable("WORKBUDDY_CONFIG_DIR",Path.Combine(Environment.GetEnvironmentVariable("ISLAND_DATA_DIRECTORY")!,"workbuddy"));
int checks=0;
void Check(bool value,string name){if(!value)throw new Exception(name);checks++;Console.WriteLine("PASS "+name);}
PaymentScreenshotTests.Run(Check);
{
    var at = new DateTimeOffset(2026,12,22,1,0,0,TimeSpan.Zero);
    var flash = new ModelTokens("deepseek-v4-flash",at,900000,1000000,1000000,100000);
    var pro = flash with { Model = "deepseek-v4-pro", At = at.AddHours(3) };
    var claude = flash with { Model = "claude" };
    Check(DeepSeekUsage.Estimate([flash,pro]) == 10.04m + 18.15m,"DeepSeek 北京高峰、午间及缓存分层计价");
    Check(DeepSeekUsage.Estimate([flash with { At = at.AddDays(4) }]) == 5.02m,"DeepSeek 周末空闲价");
    Check(DeepSeekUsage.Estimate([flash,flash with { Model = "deepseek-unknown" }]) == null,"未知价格不显示部分合计");
    var t = at.ToUnixTimeSeconds();
    QuotaPoint[] samples = [new(t-1,20),new(t,10),new(t+1,8),new(t+2,18),new(t+3,17.5),new(t+4,16)];
    Check(DeepSeekUsage.Spending(samples,at,at.AddSeconds(3)) == 2.5m,"仅累计区间内下降，剔除充值");
    Check(DeepSeekUsage.Spending(samples,at,at) == null,"单个采样无法推算消费");
    var ds = new QuotaAccountStatus("DeepSeek","DS","Blue",false,"未知",[]);
    var cc = ds with { Service = "Claude" };
    var other = flash with { Model = "custom-model" };
    var split = DeepSeekUsage.Attach([ds,cc],[flash,claude,pro,other]);
    Check(split[0].Tokens!.SequenceEqual([flash,pro]) && split[1].Tokens!.SequenceEqual([flash,claude,pro,other]),"Claude Code 包含全部模型，DeepSeek 仅显示对应调用");
    Check(DeepSeekUsage.Attach([cc,ds],[flash])[0].Tokens!.Single() == flash,"仅使用 DeepSeek 时也显示在 Claude Code");
    Check(DeepSeekUsage.Attach([cc,ds],[other])[1].Tokens == null,"其他模型不进入 DeepSeek");
    var multi = DeepSeekUsage.Attach([ds,ds,cc],[flash]);
    Check(multi.Length == 4 && multi.Take(2).All(x=>x.Tokens == null) && multi[2].Tokens!.Single() == flash && multi[3].Tokens!.Count == 1,"多账户只展示一次本机调用");
    Check(DeepSeekUsage.Attach([],[flash]).Single().Service == "DeepSeek","无账户仍显示本机 DeepSeek");
}
foreach(var preset in Island.Core.IslandDesign.Themes)
    Check(Island.Core.DesignEditor.Import(Island.Core.DesignEditor.Export(preset))==preset,"主题导入导出 "+preset.Name);
Island.Core.ReleaseReminderSettings? savedReminder=null;
Island.Core.ReleaseReminder MakeReminder()=>new(_=>savedReminder,(_,state)=>savedReminder=state);
var reminder=MakeReminder();
var currentRelease=new Version(1,0,0);
var nextRelease=new Version(1,1,0);
int alertsShown=0;
void ShowRelease(Version version)=>alertsShown++;
Check(!reminder.Notify(currentRelease,currentRelease,ShowRelease)&&!reminder.Notify(currentRelease,new Version(0,9,0),ShowRelease),"当前版本与旧版本不主动提醒");
Check(reminder.Notify(currentRelease,nextRelease,ShowRelease)&&!MakeReminder().Notify(currentRelease,nextRelease,ShowRelease)&&alertsShown==1,"同一新版重启后不重复提醒");
reminder.SetEnabled(false);
Check(!MakeReminder().Notify(currentRelease,new Version(1,2,0),ShowRelease),"关闭自动更新提醒后不推送");
reminder.SetEnabled(true);
Check(MakeReminder().Notify(currentRelease,new Version(1,2,0),ShowRelease)&&alertsShown==2,"再次发布新版本时恢复提醒");
var prompt = MakeReminder();
var now = DateTimeOffset.UtcNow;
Check(prompt.ShouldPrompt(currentRelease,nextRelease,now),"旧版气泡记录不能代替用户选择");
prompt.Decide(nextRelease,now.AddHours(6));
Check(!MakeReminder().ShouldPrompt(currentRelease,nextRelease,now) && MakeReminder().ShouldPrompt(currentRelease,nextRelease,now.AddHours(6)),"稍后提醒重启后保留并按期恢复");
prompt.Decide(nextRelease,null);
Check(!MakeReminder().ShouldPrompt(currentRelease,nextRelease,now.AddDays(1)) && MakeReminder().ShouldPrompt(currentRelease,new Version(1,2,0),now),"跳过仅对选中的版本有效");
prompt.SetEnabled(false);
Check(!MakeReminder().ShouldPrompt(currentRelease,new Version(1,3,0),now),"关闭自动检查时不显示更新卡片");
var previewShortcut=new Island.Core.IslandInteraction{Trigger="悬停预览"};
Check(previewShortcut.RequiresPreviewKey() && !previewShortcut.PreviewKeyDown(false,false,false) && previewShortcut.PreviewKeyDown(true,false,false),"旧版悬停预览迁移为 Shift 触发");
Check(!(previewShortcut with {PreviewKey="Ctrl"}).PreviewKeyDown(true,true,false) && (previewShortcut with {PreviewKey="Alt"}).PreviewKeyDown(false,false,true),"预览快捷键可选且不拦截组合键");
var pairedTheme=new Island.Core.IslandDesign{Mode="跟随系统",DarkCompact=true,WholeOpacity=80};
Check(!pairedTheme.IsLight(true,"compact") && pairedTheme.IsLight(true,"panel") && !pairedTheme.IsLight(false,"window"),"独立保持深色");
var invalidTheme=false;
try{(pairedTheme with {WholeOpacity=-1}).Validate();}catch(ArgumentException){invalidTheme=true;}
Check(invalidTheme,"拒绝非法透明度");
var interaction=new Island.Core.IslandInteraction{Collapse="鼠标离开",PageModes=new(){["待办"]="手动收起"},HoldTodo=true};
Check(interaction.CollapseFor("待办")=="手动收起"&&interaction.CollapseFor("主页")=="鼠标离开"&&interaction.Hold(true,false,false,false),"分页面收起与计时保持");
var filter=new JiraTaskFilter(["HB"],["开发"],["开发中"],[],["test-user"],[],new DateTime(2026,12,1),new DateTime(2026,12,7));
var query=filter.ToJql();
var releaseQuery=filter.ToJql(includeTesting:true);
Check(!query.Contains("cf[10109]") && releaseQuery.Contains("""(cf[10108] in ("test-user") OR cf[10109] = currentUser())""")
    && releaseQuery.Contains("cf[10205]"),"版本页保留日期筛选，纳入当前用户只负责测试的工单");
var roleIssue=JiraTaskRow.FromIssue(JsonNode.Parse("""{"key":"T-2","fields":{"customfield_10108":{"name":"dev","displayName":"开发"},"customfield_10109":{"name":"test","displayName":"测试"},"assignee":{"name":"owner","displayName":"经办"}}}""")!);
Check(roleIssue.IsDeveloperOrTester("DEV") && roleIssue.IsDeveloperOrTester("test")
    && !roleIssue.IsDeveloperOrTester("owner") && !roleIssue.IsDeveloperOrTester("经办")
    && !roleIssue.IsDeveloperOrTester(""),"版本页我的任务只匹配开发人或测试人");
Check(query.Contains("project in (\"HB\")")&&query.Contains("cf[10108] in (\"test-user\")"),"Windows/Mac Jira 使用相同筛选字段");
Check(query.Contains("cf[10205] >= \"2026-12-01\"")&&query.Contains("cf[10205] <= \"2026-12-07\""),"Jira 日期筛选一致");
Check(JiraTaskFilter.Quote("a\"b\\c")=="\"a\\\"b\\\\c\"","JQL 转义引号与反斜杠");
JiraMonthlyHoursRow[] monthlyExamples = [
    new("A-1","单一","开发","关闭",JiraStatusTone.Complete,1.25m,null,2m),
    new("A-2","单二","开发","测试完成",JiraStatusTone.Complete,2m,1.5m,null),
    new("A-3","单三","Bug","关闭",JiraStatusTone.Complete,8m,null,null)];
Check(MonthlyTotalRule.Default.Calculate(monthlyExamples).Select(v=>v.Number).SequenceEqual(new[]{3m,11.25m,1.5m,2m,14.75m}),"月度合计默认包含单据数和三项计划工时");
var monthlyGroup=new MonthlyTotalRule("开发组","开发，Sub-开发","关闭, 测试完成",["计划设计","合计工时"]);
Check(monthlyGroup.Calculate(monthlyExamples).Select(v=>v.Number).SequenceEqual(new[]{1.5m,6.75m}),"月度分组筛选和隐藏分项不改变总数");
Check(monthlyGroup.Calculate([]).All(v=>v.Number==0),"月度空分组合计为零");
Check(MonthlyWorkStandard.Weekdays(new(2026,11,26),new(2026,12,25))==22,"跨月工作日含首尾");
Check(MonthlyWorkStandard.Weekdays(new(2026,12,19),new(2026,12,20))==0,"纯周末无工作日");
Check(MonthlyWorkStandard.Weekdays(new(2026,12,21),new(2026,12,21))==1,"单个工作日");
Check(new MonthlyWorkStandard(21.5m,8.5m).Target==182.75m,"支持半天假和每日 8.5 小时");
Check(new MonthlyWorkStandard(23,7).Completion(161)==1,"加班一天且每日 7 小时");
Check(new MonthlyWorkStandard(0,8).Completion(2)==null,"工作日为零不计算达成率");
var releases=JiraTaskRow.FromIssue(JsonNode.Parse("""{"key":"T-1","fields":{"fixVersions":[{"name":"v1、补丁","released":true,"releaseDate":"2026-11-01"},{"name":"v2","released":false}]}}""")!);
Check(releases.Releases is [{Name:"v1、补丁",Date:"2026-11-01",Released:true},{Name:"v2",Released:false}],"发布看板保留多版本边界、日期和发布状态");
var row=JiraTaskRow.FromIssue(JsonNode.Parse("""{"key":"TEST-1","fields":{"summary":"示例","status":{"name":"开发中","statusCategory":{"key":"indeterminate"}},"project":{"key":"TEST"},"issuetype":{"name":"开发"},"customfield_10110":2.5,"customfield_10300":1.5}}""")!);
Check(row.Key=="TEST-1"&&row.Summary=="示例"&&row.PlannedDevelopment=="2.5"&&row.PlannedDesign=="1.5","共享 Jira 数据字段映射");
var phaseRow = new JiraMonthlyHoursRow("T-1","示例","开发","开发中",JiraStatusTone.InProgress,2.5m,1.5m,0.75m);
foreach (var (status,expected) in new[] { ("设计中",0m), ("设计完成",1.5m), ("设计已审核",1.5m), ("开发中",1.5m),
    ("开发完成",4m), ("测试中",4m), ("测试完成",4.75m), ("已解决",4.75m), ("关闭",4.75m), ("resolved",4.75m), ("Closed",4.75m) })
    Check((phaseRow with { Status=status }).Total==expected,"月工时按完成阶段累计："+status);
var monthlySettings = new MonthlyTotalSettings(new(true,false,true),[monthlyGroup]);
var savedMonthly = System.Text.Json.JsonSerializer.Deserialize<MonthlyTotalSettings>(System.Text.Json.JsonSerializer.Serialize(monthlySettings));
Check(savedMonthly?.Included==monthlySettings.Included && savedMonthly.Rules.Single().Fields.SequenceEqual(monthlyGroup.Fields),
    "月度合计同时保存阶段组合和分组显示字段");
var chosenRows = JiraMonthlyHoursRow.Recalculate([phaseRow,phaseRow with { Status="测试完成" }],new(true,false,true));
Check(chosenRows[0].Share==0.4m && chosenRows[1].Total==2.25m && chosenRows[1].Development==2.5m &&
    MonthlyTotalRule.Default.Calculate(chosenRows).Last().Number==3.75m,"设计加测试同步分组合计和占比，保留开发明细");
Check(JiraMonthlyHoursRow.Recalculate([phaseRow],new(false,true,false)).Single().Share==0,"未完成开发时占比为零");
var codexHome = Environment.GetEnvironmentVariable("CODEX_HOME")!;
var codexDate = DateTimeOffset.Now;
var codexThread = Guid.CreateVersion7(codexDate);
var codexLogFolder = Path.Combine(codexHome, "sessions", codexDate.ToString("yyyy"), codexDate.ToString("MM"), codexDate.ToString("dd"));
Directory.CreateDirectory(codexLogFolder);
var codexLogPath = Path.Combine(codexLogFolder, $"rollout-test-{codexThread}.jsonl");
var codexLog = new CodexTurnLog();
void WriteCodexEvent(string type, string turn, string? lastMessage = null, string? error = null)
{
    var entry = new { timestamp = codexDate, type = "event_msg",
        payload = new { type, turn_id = turn, root_turn_id = turn, last_agent_message = lastMessage, error } };
    File.AppendAllText(codexLogPath, System.Text.Json.JsonSerializer.Serialize(entry) + "\n");
}
WriteCodexEvent("task_started", "first");
Check(CodexTurnLog.FindTranscript(codexHome, codexThread.ToString(), null, codexDate) == codexLogPath &&
    codexLog.Read(codexLogPath) is null, "Windows Codex 查找会话日志并保留运行中的轮次");
WriteCodexEvent("task_complete", "first", "请确认选择。\n↩");
Check(codexLog.Read(codexLogPath) is { State: "已完成", ReplyMarker: "↩" }, "Windows Codex 从日志补读结束状态和回复标记");
WriteCodexEvent("task_started", "second");
WriteCodexEvent("task_complete", "first");
Check(codexLog.Read(codexLogPath) is null, "旧轮次迟到的结束记录不会结束新轮次");
WriteCodexEvent("task_complete", "second", error: "test");
Check(codexLog.Read(codexLogPath) is { State: "出错" }, "Windows Codex 识别带错误的结束记录");
WriteCodexEvent("task_started", "third");
WriteCodexEvent("turn_aborted", "third");
Check(codexLog.Read(codexLogPath) is { State: "已中断" }, "Windows Codex 识别中断的轮次");
var resumedPath = Path.Combine(codexLogFolder,$"rollout-test-{codexThread}_{Guid.NewGuid()}.jsonl");
File.Move(codexLogPath,resumedPath);
codexLogPath = resumedPath;
WriteCodexEvent("task_started","fourth");
Check(CodexTurnLog.FindTranscript(codexHome,codexThread.ToString(),null,codexDate)==resumedPath &&
    codexLog.Discover(codexHome,codexDate.AddSeconds(1),[]).Any(s=>s.Id==codexThread.ToString()),"未收到钩子时从双 ID 日志恢复运行中的主会话");
File.AppendAllText(resumedPath,new string(' ',2200000)+"\n");
Check(codexLog.Discover(codexHome,codexDate.AddSeconds(7),[]).Any(s=>s.Path==resumedPath),"长对话的开始事件超出读取窗口后仍保持运行状态");
Check(new CodexTurnLog().Discover(codexHome,codexDate.AddSeconds(7),[]).Any(s=>s.Path==resumedPath),"冷启动恢复大日志中的运行会话");
WriteCodexEvent("task_complete","fourth");
Check(!codexLog.Discover(codexHome,codexDate.AddSeconds(13),[]).Any(s=>s.Path==resumedPath),"已完成任务不被日志扫描重新激活");
WriteCodexEvent("task_started","fifth");
File.SetLastWriteTimeUtc(resumedPath,codexDate.UtcDateTime.AddDays(-3));
Check(codexLog.Discover(codexHome,codexDate.AddSeconds(19),[]).Any(s=>s.Path==resumedPath),"旧目录日志写入时间滞后时按长度变化恢复新轮次");
Check(CalendarStore.TryLocation("webcal://example.com/calendar.ics",out var url)&&url!.Scheme=="https","日历订阅统一为 HTTPS");
Check(!CalendarStore.TryLocation("http://example.com/calendar.ics",out _),"拒绝明文日历订阅地址");
var springBreak = new AgendaEvent("break", "春节（休）", new DateTime(2030, 1, 29), new DateTime(2030, 2, 5), true, true, false);
Check(CalendarStore.HolidayOn(new DateTime(2030, 2, 4), [springBreak]) is { Off: true, Days: 7, Name: "春节" }, "跨月放假逐日显示");
Check(CalendarStore.HolidayOn(springBreak.End, [springBreak]) is null, "放假结束日期为开区间");
Check(CalendarStore.HolidayOn(springBreak.Start, [springBreak with { Title = "春节（班）" }]) is { Off: false }, "识别订阅的调休上班日");
Check(CalendarStore.HolidayOn(new DateTime(2027, 2, 13), []) is { Off: true, Days: 9 } &&
    CalendarStore.HolidayOn(new DateTime(2027, 2, 14), []) is { Off: false }, "离线春节假期与补班日");
var events=CalendarStore.Parse("""
BEGIN:VCALENDAR
VERSION:2.0
PRODID:-//Island//UI tests//EN
BEGIN:VEVENT
UID:daily-demo
DTSTART:20261207T090000
DTEND:20261207T093000
RRULE:FREQ=DAILY;COUNT=3
SUMMARY:每日例会
END:VEVENT
END:VCALENDAR
""".Replace("\n","\r\n"),new DateTime(2026,12,7),new DateTime(2026,12,10));
Check(events.Length==3&&events.All(item=>item.Title=="每日例会"),"共享日历展开重复日程");
Check(events[0].End-events[0].Start==TimeSpan.FromMinutes(30),"日程时长一致");
var message=events[0];
Check(CalendarStore.ShouldRemind(message,message.Start.AddMinutes(-2)),"日程提前提醒");
Check(!CalendarStore.ShouldRemind(message,message.Start.AddMinutes(-1)),"同一日程不重复提醒");
LocalDataStore.WriteProtected("test.bin",new[]{"持久化","验证"});
Check(LocalDataStore.ReadProtected<string[]>("test.bin") is {Length:2},"macOS 原子保存可读回");
var lastCreate = new JiraLastEntry(DateTimeOffset.UtcNow.AddDays(-8), "HB", ["12","34"], "dev","qa","design",
    new DateTime(2026,12,22), new DateTime(2026,12,24));
new JiraCreateHistory(Last:lastCreate).Save("creator-a");
var retained = JiraCreateHistory.Load("creator-a");
Check(retained is {Days:0,Last:{Project:"HB",Versions:["12","34"],Developer:"dev",Tester:"qa",Designer:"design"}},
    "默认不自动清理，保留项目、多个版本和三位人员");
Check(retained.Last?.DesignDate == lastCreate.DesignDate && retained.Last?.DevelopmentDate == lastCreate.DevelopmentDate,
    "建单记录还原计划设计和开发完成日期");
Check(JiraCreateHistory.Load("creator-b").Last is null,"建单记录按账号隔离");
var weekly = retained with { Days = 7 };
Check(!weekly.Expired(lastCreate.SavedAt.AddDays(7).AddTicks(-1)) && weekly.Expired(lastCreate.SavedAt.AddDays(7)),
    "从成功建单时起满指定天数后过期");
weekly.Save("creator-a");
Check(JiraCreateHistory.Load("creator-a") is { Days:7, Last:null },"缩短保留期限立即清理过期记录");
new JiraCreateHistory(7,lastCreate with {SavedAt=DateTimeOffset.UtcNow}).Save("creator-a");
(JiraCreateHistory.Load("creator-a") with { Last = null }).Save("creator-a");
Check(JiraCreateHistory.Load("creator-a") is { Days:7, Last:null },"手动清理保留清理周期");
Check(BatteryStatus.Parse("80%; AC attached; not charging present: true").Summary=="80% · 已接电源","接电未充电只显示简短中文状态");
Check(BatteryStatus.Parse("50%; charging; 1:20 remaining").State=="充电中","识别充电状态");
Check(BatteryStatus.Parse("50%; discharging; 2:00 remaining").State=="使用电池","识别放电状态");
Check(BatteryStatus.Parse("100%; charged; AC attached").State=="已充满","识别已充满状态");
Check(BatteryStatus.Parse("No battery available").Percent is null,"无电池不显示伪造百分比");
var clock=TimeSpan.Zero;
var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
int launches=0;
var launcher=new ChatClientLauncher((_,_)=>{launches++;return release.Task;},()=>clock);
var first=launcher.TryOpenAsync("client1","客户端");
var repeated=await Task.WhenAll(Enumerable.Range(0,100).Select(i=>launcher.TryOpenAsync("client"+i,"客户端")));
Check(launches==1&&repeated.All(value=>!value),"跨客户端100次连点只执行一次启动");
release.SetResult();
Check(await first,"启动完成正常返回");
Check(!await launcher.TryOpenAsync("client1","客户端"),"启动刚完成时忽略双击");
clock=TimeSpan.FromMilliseconds(599);
Check(!await launcher.TryOpenAsync("client1","客户端"),"冷却时间内不重复启动");
clock=TimeSpan.FromMilliseconds(600);
Check(await launcher.TryOpenAsync("client1","客户端")&&launches==2,"冷却后可以再次打开");
bool fail=true;
var retry=new ChatClientLauncher((_,_)=>fail?Task.FromException(new IOException("test")):Task.CompletedTask,()=>clock);
bool caught=false;try{await retry.TryOpenAsync("client1","客户端");}catch(IOException){caught=true;}
Check(caught,"启动失败传给界面处理");
clock+=TimeSpan.FromSeconds(1);fail=false;
Check(await retry.TryOpenAsync("client1","客户端"),"启动失败后释放锁允许重试");
var started = new DateTime(2026,12,8,9,0,0);
var priorProcess = new ProcessReading(1,"worker",started,TimeSpan.FromSeconds(10),1000);
var currentProcess = priorProcess with { CpuTime = TimeSpan.FromSeconds(12) };
var oldProcesses = new Dictionary<int,ProcessReading> { [1] = priorProcess };
Check(ProcessMonitor.Calculate(oldProcesses,[currentProcess],TimeSpan.FromSeconds(1),4)[0].Cpu == 50,"进程 CPU 按采样差值和整机核心数计算");
Check(ProcessMonitor.Calculate(oldProcesses,[currentProcess],TimeSpan.FromSeconds(1),1)[0].Cpu == 100,"多核累计使用量不超过整机100%");
Check(ProcessMonitor.Calculate(new Dictionary<int,ProcessReading>(),[currentProcess],TimeSpan.FromSeconds(1),4)[0].Cpu is null,"首次采样不伪造CPU值");
Check(ProcessMonitor.Calculate(oldProcesses,[currentProcess with { StartedAt = started.AddMinutes(1) }],TimeSpan.FromSeconds(1),4)[0].Cpu is null,"PID复用不串用旧CPU采样");
Check(ProcessMonitor.Calculate(oldProcesses,[currentProcess with { CpuTime = TimeSpan.Zero }],TimeSpan.FromSeconds(1),4)[0].Cpu is null,"CPU计数回退显示未知");
Check(ProcessMonitor.Calculate(oldProcesses,[currentProcess],TimeSpan.Zero,4)[0].Cpu is null,"零采样间隔不除零");
ProcessUsage[] processes = [new(1,"Small",1,1024),new(2,"Medium",10,900L*1024*1024),new(3,"Big",2,10L*1024*1024*1024),new(4,"Unknown",null,2048)];
Check(ProcessMonitor.Rank(processes,ProcessSortField.Cpu,true).Select(item=>item.Id).SequenceEqual([2,3,1,4]),"CPU降序按数值排序且未知值置后");
Check(ProcessMonitor.Rank(processes,ProcessSortField.Cpu,false).Select(item=>item.Id).SequenceEqual([1,3,2,4]),"CPU升序按数值排序且未知值置后");
Check(ProcessMonitor.Rank(processes,ProcessSortField.Memory,true).Select(item=>item.Id).SequenceEqual([3,2,4,1]),"内存降序按字节排序");
Check(ProcessMonitor.Rank(processes,ProcessSortField.Memory,false).Select(item=>item.Id).SequenceEqual([1,4,2,3]),"内存升序按字节排序");
Check(ProcessMonitor.Rank(Enumerable.Range(1,12).Select(index=>new ProcessUsage(index,"p"+index,index,index)),ProcessSortField.Memory,true,3)[0].Id==12,"先对全部进程排序再截取前几项");
Check(ProcessMonitor.FormatMemory(8843L*1024*1024)=="8.64 GiB","大内存自动显示GiB");
var liveProcesses = new ProcessMonitor();
Check(liveProcesses.Sample().Any(item=>item.Id==Environment.ProcessId),"真实macOS采样包含当前进程");
await Task.Delay(100);
Check(liveProcesses.Sample().All(item=>item.Cpu is null or >=0 and <=100),"真实进程第二次采样CPU范围有效");
var memoryAt = DateTimeOffset.Now;
var memory = MemorySnapshot.Calculate(100000, 100, 10, 20, 5, 8, 4, 0, 1, memoryAt);
Check(memory.Free==1000 && memory.Cached==2500 && memory.Used==96500,"内存扣除空闲页和可回收缓存，不再显示非空闲总量");
Check(memory.Used+memory.Cached+memory.Free==memory.Total,"内存分项不重复累计且合计等于总量");
Check(memory.Compressed==400 && memory.PressureText=="正常" && memory.Swap==0,"压缩、压力和交换独立显示");
var bounded = MemorySnapshot.Calculate(100,16384,ulong.MaxValue,ulong.MaxValue,ulong.MaxValue,0,0,null,null,memoryAt);
Check(bounded.Used==0&&bounded.Cached==0&&bounded.PressureText=="未知","异常计数不溢出，缺失压力不伪装正常");
if (OperatingSystem.IsMacOS())
{
    var nativeMemory = MemoryMonitor.Sample();
    Check(nativeMemory.Total>0 && nativeMemory.Used<=nativeMemory.Total && nativeMemory.Cached<=nativeMemory.Total,"真实Mach接口返回有效容量与分类");
    Console.WriteLine($"Native memory: {MemorySnapshot.Size(nativeMemory.Used)} / {MemorySnapshot.Size(nativeMemory.Total)}, cache {MemorySnapshot.Size(nativeMemory.Cached)}, pressure {nativeMemory.PressureText}");
    await Task.Delay(1050);
    Check(MemoryMonitor.Sample().SampledAt>nativeMemory.SampledAt,"真实内存重复采样更新时间戳");
}
var claudeProject=Path.Combine(AgentHooks.ClaudeHome,"projects","-test");Directory.CreateDirectory(claudeProject);
var transcript=Path.Combine(claudeProject,"test.jsonl");
File.WriteAllText(transcript,"{bad line}\n{\"type\":\"assistant\",\"message\":{\"model\":\"claude-test\"}}\n");
Check(AgentHooks.ReadSessionModel(transcript,"Claude")=="claude-test","从Claude会话元数据补充模型，跳过残缺行");
var outside=Path.Combine(LocalDataStore.DirectoryPath,"outside.jsonl");File.Copy(transcript,outside);
Check(AgentHooks.ReadSessionModel(outside,"Claude") is null,"不从会话目录以外读取模型");
var records=new Dictionary<(string,string),AgentSession>();
var previousInput=Console.In;
void Emit(string kind,string? model=null)
{
    Console.SetIn(new StringReader(System.Text.Json.JsonSerializer.Serialize(new{session_id="test-session",hook_event_name=kind,cwd="/test",model,transcript_path=transcript})));
    try{AgentHooks.Receive("Claude");}finally{Console.SetIn(previousInput);}
}
Emit("SessionStart","claude-start");AgentHooks.ReadEvents(records);
Check(records[("Claude","test-session")].State=="已就绪" && records[("Claude","test-session")].Model=="claude-start","捕获SessionStart就绪状态");
Emit("UserPromptSubmit");AgentHooks.ReadEvents(records);
Check(records[("Claude","test-session")].State=="运行中"&&records[("Claude","test-session")].Model=="claude-start","新事件保留模型和元数据");
Emit("PermissionRequest");AgentHooks.ReadEvents(records);
Check(records[("Claude","test-session")].State=="待确认","审批事件可见");
Emit("Stop");AgentHooks.ReadEvents(records);
Check(records[("Claude","test-session")].State=="已完成","停止事件更新状态");
records[("Codex","recent")]=new("recent","Codex","test","已完成",DateTimeOffset.UtcNow.AddHours(-3),null,null,false);
records[("Codex","expired")]=new("expired","Codex","old","已完成",DateTimeOffset.UtcNow.AddHours(-25),null,null,false);
AgentHooks.ReadEvents(records);
Check(records.ContainsKey(("Codex","recent"))&&!records.ContainsKey(("Codex","expired")),"会话保留24小时，超期移除");
Check(LocalDataStore.ReadProtected<AgentSession[]>("agent-sessions.json")!.Length==records.Count,"合并和过期后的会话保存完整");
Check(!AgentHooks.HookStatus("Codex").Installed,"未配置钩子诊断明确");
var compactAccumulator=new JiraCompactAccumulator();
compactAccumulator.Add(JsonNode.Parse("""{"fields":{"customfield_10110":3.5,"customfield_10106":2,"status":{"statusCategory":{"key":"done"}}}}""")!);
compactAccumulator.Add(JsonNode.Parse("""{"fields":{"customfield_10110":2,"customfield_10106":1,"status":{"name":"设计完成","statusCategory":{"key":"indeterminate"}}}}""")!);
Check(compactAccumulator.Planned==5.5m&&compactAccumulator.CompletedPlanned==3.5m&&compactAccumulator.CompletedActual==2m,"计划分母包含未完成任务，完成分子区分计划与实际工时");
Check(compactAccumulator.CompletedTasks==1,"不把设计完成的展示颜色当作开发任务完成");
var compactSnapshot=new JiraCompactHours("test-user",new DateOnly(2026,12,1),3.5m,2,5.5m,2,1,DateTimeOffset.Now);
Check(compactSnapshot.Matches("TEST-USER",new DateTime(2026,12,9))&&!compactSnapshot.Matches("another",new DateTime(2026,12,9))&&!compactSnapshot.Matches("test-user",new DateTime(2027,1,1)),"缓存按账号和月份隔离，跨月不沿用旧总数");
Check(compactSnapshot.Caption(CompletedHoursBasis.PlannedDevelopment).Contains("3.5h")&&compactSnapshot.Caption(CompletedHoursBasis.ActualDevelopment).Contains("2h"),"收起态按选择的口径显示");
int compactPages=0;
using var compactHttp=new HttpClient(new JiraTestHandler(request=>
{
    if(request.RequestUri!.AbsolutePath.EndsWith("myself"))return "{\"name\":\"test-user\",\"active\":true}";
    string decoded=Uri.UnescapeDataString(request.RequestUri.Query);
    if(!decoded.Contains("2026-12-01")||!decoded.Contains("2027-01-01")||!decoded.Contains("cf[10108]"))throw new Exception("Compact JQL month boundary is incorrect");
    compactPages++;
    return compactPages==1 ? """{"total":2,"issues":[{"key":"T-1","fields":{"customfield_10110":3.5,"customfield_10106":2,"status":{"statusCategory":{"key":"done"}}}}]}"""
        : """{"total":2,"issues":[{"key":"T-2","fields":{"customfield_10110":2,"status":{"statusCategory":{"key":"indeterminate"}}}}]}""";
})){BaseAddress=new Uri(JiraClient.Site+"/")};
using var releaseHttp = new HttpClient(new JiraTestHandler(request => request.RequestUri!.AbsolutePath.Split('/').Last() switch
{
    "versions" => """[{"name":"2.8","releaseDate":"2026-12-31","released":false}]""",
    "createmeta" => """{"projects":[{"issuetypes":[{"fields":{"customfield_10204":{"allowedValues":[{"value":"客户甲"},{"name":"客户乙"},{"value":"客户甲"}]}}}]}]}""",
    "picker" => """{"users":[{"name":"dev01","displayName":"张三"}]}""",
    _ => throw new InvalidOperationException("Unexpected Jira route")
}));
releaseHttp.BaseAddress = new Uri("https://jira.example.test/");
var releaseClient = new JiraClient(new JiraCredentials("test-user","test-only"),releaseHttp);
Check(await releaseClient.ReleaseVersions("HDCS",default) is [{Name:"2.8", Date:"2026-12-31", Released:false}], "版本排期读取 Jira 版本、日期和状态");
Check((await releaseClient.ReleaseCustomers("HDCS",default)).ToHashSet().SetEquals(["客户甲","客户乙"]), "版本排期从 Jira 客户项目字段读取选项并去重");
Check(await releaseClient.TaskUsers("customfield_10109","张") is [{Id:"dev01",Label:"张三 (dev01)"}], "版本筛选读取 Jira 人员姓名和账号");
var releaseRequests = new List<string>();
using var batchHttp = new HttpClient(new JiraTestHandler(request =>
{
    releaseRequests.Add(Uri.UnescapeDataString(request.RequestUri!.Query));
    return releaseRequests.Count == 1
        ? """{"total":4,"issues":[{"key":"HDCS-1","fields":{"project":{"key":"HDCS"},"fixVersions":[{"name":"2.7"}]}},{"key":"HB-2","fields":{"project":{"key":"HB"},"fixVersions":[{"name":"2.7"}]}}]}"""
        : """{"total":4,"issues":[{"key":"HDCS-2","fields":{"project":{"key":"HDCS"},"fixVersions":[{"name":"2.70"}]}},{"key":"HDCS-3","fields":{"project":{"key":"HDCS"},"fixVersions":[{"name":"2.6"},{"name":"2.7"}]}}]}""";
})){ BaseAddress=new Uri("https://jira.example.test/") };
var batchClient=new JiraClient(new JiraCredentials("test-user","test-only"),batchHttp);
var matchedRows=await batchClient.ReleaseTasks("HDCS","2.7",()=>false);
Check(matchedRows.Select(t=>t.Key).SequenceEqual(["HDCS-1","HDCS-3"]), "版本补查按项目与解决版本精确匹配，兼容多版本任务");
Check(releaseRequests.Count==2 && releaseRequests[1].Contains("startAt=2")
    && releaseRequests.All(q=>q.Contains("""project = "HDCS" AND fixVersion = "2.7" ORDER BY key ASC""")), "版本补查独立于任务列表筛选并逐页读取");
await batchClient.ReleaseTasks("HDCS","2.7",()=>false,JiraTaskFilter.MyReleaseTasks);
Check(releaseRequests.Last().Contains("AND (cf[10108] = currentUser() OR cf[10109] = currentUser()) ORDER BY key ASC"),
    "我的任务刷新仅请求当前开发人或测试人的版本工单");
var othersScope = JiraTaskFilter.OtherReleaseTasks(["甲 (dev1)", "乙 (dev2)"], ["丙 (test1)"]);
var personalFilter = filter with { Assignee = ["test-user"], ExtraFilters =
    [new("customfield_10109", "测试人", "user", "cf[10109]", true, true, false, "test-user")] };
var otherQuery = JiraTotalGroup.Combine(personalFilter.ForOtherReleaseTasks().ToJql(), othersScope);
Check(!otherQuery.Contains("test-user") && !otherQuery.Contains("= currentUser() OR")
    && otherQuery.Contains(othersScope) && otherQuery.Contains("project in (\"HB\")")
    && otherQuery.Contains("开发中") && otherQuery.Contains("2026-12-07") && personalFilter.ToJql().Contains("test-user"),
    "其他人使用本页人员条件，保留项目、状态和日期，不改变原任务筛选");
var defaultOthers = new JiraTaskFilter([], [], [], [], ["test-user"], []).ForOtherReleaseTasks();
Check(JiraTotalGroup.Combine(defaultOthers.ToJql(), JiraTaskFilter.OtherReleaseTasks([], []))
    == $"({JiraTaskFilter.OtherReleaseTasks([], [])}) ORDER BY updated DESC, key DESC",
    "其他人无版本、未指定人员时刷新不叠加默认开发人");
await batchClient.ReleaseTasks("HDCS","2.7",()=>false,othersScope);
Check(releaseRequests.Last().Contains("""cf[10108] in ("dev1", "dev2") AND cf[10109] in ("test1")""")
    && othersScope.Contains("cf[10108] IS EMPTY OR cf[10108] != currentUser()")
    && othersScope.Contains("cf[10109] IS EMPTY OR cf[10109] != currentUser()"), "其他人独立刷新，按角色多选且排除当前人");
Check(JiraTaskFilter.OtherReleaseTasks([], []).Contains("cf[10108] IS NOT EMPTY OR cf[10109] IS NOT EMPTY")
    && !JiraTaskFilter.OtherReleaseTasks(["姓名片段"], []).Contains(" in ("), "其他人手动刷新保留单角色工单和本地模糊匹配");
var compactClient=new JiraClient(new JiraCredentials("test-user","test-only"),compactHttp);
Check(await compactClient.CurrentUsername()=="test-user","登录以myself验证，获取真实账号");
var compactResult=await compactClient.CompactMonthHours("test-user",new DateTime(2026,12,9));
Check(compactPages==2&&compactResult.Planned==5.5m&&compactResult.CompletedPlanned==3.5m,"跨分页统计全部月工时");
var customQuery=new JiraHoursQuery("project = TEST ORDER BY created DESC","status = 开发完成 ORDER BY updated DESC");
var sameQuery=customQuery with{PlannedJql="  "+customQuery.PlannedJql+"  "};
Check(customQuery.Key==sameQuery.Key&&customQuery.Key!=(customQuery with{CompletedJql="status = Closed"}).Key,"查询指纹忽略首尾空格且区分完成规则");
JiraQueryStore.SaveHours("user-a",customQuery);
Check(JiraQueryStore.Hours("user-a")==customQuery&&JiraQueryStore.Hours("user-b")==JiraHoursQuery.Default,"自定义工时条件按账号保存隔离");
var listProfile=new JiraQueryProfile(true,"project=TEST",[new JiraSavedQuery("开发任务","project=TEST")]);
JiraQueryStore.SaveList("user-a",listProfile);
Check(JiraQueryStore.List("user-a").Saved![0].Jql=="project=TEST"&&JiraQueryStore.List("user-b").Saved is null,"常用查询和高级模式按账号记忆");
int customRequests=0;
using var customHttp=new HttpClient(new JiraTestHandler(request=>
{
    customRequests++;
    var queryText=Uri.UnescapeDataString(request.RequestUri!.Query);
    if(queryText.Contains("project = TEST"))return """{"total":1,"issues":[{"key":"T-1","fields":{"customfield_10110":20,"customfield_10106":15,"status":{"statusCategory":{"key":"indeterminate"}}}}]}""";
    if(queryText.Contains("status = 开发完成"))return """{"total":1,"issues":[{"key":"T-2","fields":{"customfield_10110":7,"customfield_10106":5,"status":{"statusCategory":{"key":"indeterminate"}}}}]}""";
    throw new Exception("Custom JQL was altered");
})){BaseAddress=new Uri(JiraClient.Site+"/")};
var customClient=new JiraClient(new JiraCredentials("fixture","test-only"),customHttp);
var customTotals=await customClient.CompactQueryHours("fixture",new DateTime(2026,12,9),customQuery);
Check(customRequests==2&&customTotals.Planned==20&&customTotals.CompletedPlanned==7&&customTotals.CompletedActual==5,"计划与完成分别按完整自定义JQL汇总，不强制Done或相同任务集合");
var metricQuery=customQuery with{Items=new[]{new JiraHourMetric("a","开发计划",customQuery.PlannedJql),new JiraHourMetric("b","开发实际",customQuery.PlannedJql,"customfield_10106"),new JiraHourMetric("c","完成数量",customQuery.CompletedJql,"count"),new JiraHourMetric("d","隐藏项",customQuery.PlannedJql,"count",false)}};
var defaults=JiraHoursQuery.Default;
defaults.Validate();
var defaultItems=defaults.Items!;
Check(defaultItems.Select(item=>item.Name).SequenceEqual(new[]{"已完成设计工时","计划设计工时","已完成开发工时","计划开发工时"}),"默认四项名称和顺序符合设计/开发完成与计划工时");
Check(defaultItems.All(item=>item.Jql.StartsWith(JiraHoursQuery.DefaultScope)&&item.Jql.EndsWith(JiraHoursQuery.DefaultSort)),"四项保留用户提供的项目、类型、人员、固定日期及排序");
Check(defaultItems[0].Field=="customfield_10300"&&defaultItems[2].Field=="customfield_10110"&&defaultItems[0].Jql.Contains("AND status in (设计完成, 设计已审核, 开发中, 开发完成, 测试中, 测试完成, resolved, Closed)")&&defaultItems[2].Jql.Contains("AND status in (开发完成, 测试中, 测试完成, resolved, Closed)"),"完成项按阶段累计计划工时，后续开发测试及关闭状态不会丢失已完成工时");
Check(defaultItems[1].Jql==JiraHoursQuery.DefaultScope+JiraHoursQuery.DefaultSort&&defaultItems[3].Jql==defaultItems[1].Jql,"两个计划项不额外限制完成状态");
var metricTotals=await customClient.CompactQueryHours("fixture",new DateTime(2026,12,9),metricQuery);
Check(metricTotals.Metrics!.Select(item=>item.Value).SequenceEqual(new decimal[]{20,15,1,1}),"任意统计项按各自查询和所选字段汇总，任务数量不当工时");
Check(!metricTotals.MetricsCaption(true).Contains("隐藏项")&&metricTotals.MetricsCaption(true,1,true).Contains("完成数量")&&metricTotals.MetricsCaption().Contains("隐藏项"),"收起统计分页轮换并尊重展示开关，完整提示保留全部项");
Check(metricTotals.MetricsCaption(true).Split(" · ").Length==3&&metricTotals.MetricsCaption(true,0,true).Split(" · ").Length==2,"默认同时展示全部勾选项，仅开启轮换时限制每页两项");
var display=new JiraCompactDisplay().WithVisible("a",false).WithVisible("b",true);
JiraQueryStore.SaveDisplay("metrics-user",display);
Check(!JiraQueryStore.Display("metrics-user").IsVisible("a",true)&&JiraQueryStore.Display("metrics-user").IsVisible("b",false)&&!JiraQueryStore.Display("another-user").Rotate,"展示开关按账号持久化且默认全部展示模式");
Check(JiraQueryStore.Hours("user-a").Key==customQuery.Key,"展示配置独立于查询，不改变查询或使工时缓存失效");
JiraQueryStore.SaveHours("metrics-user",metricQuery);
Check(JiraQueryStore.Hours("metrics-user").Key==metricQuery.Key&&JiraQueryStore.Hours("metrics-user").Items!.Length==4,"自定义统计名称、字段、顺序和可见性可持久化");
Check(customQuery.Metrics(CompletedHoursBasis.ActualDevelopment)[1].Field=="customfield_10106","旧版两项条件及实际开发工时口径迁移不丢失");
var emptyMetrics=metricQuery with{Items=Array.Empty<JiraHourMetric>()};
Check((await customClient.CompactQueryHours("fixture",new DateTime(2026,12,9),emptyMetrics)).Metrics!.Length==0,"允许删除全部统计项且不发送查询");
Check(customTotals.Matches("fixture",new DateTime(2026,12,9),customQuery.Key)&&!customTotals.Matches("fixture",new DateTime(2026,12,9),JiraHoursQuery.Default.Key),"修改查询后旧缓存失效");
Check(await customClient.ValidateQuery(customQuery.PlannedJql)==1,"自定义JQL可以通过服务端校验");
bool emptyRejected=false;try{JiraQueryText.Validate(" ");}catch(ArgumentException){emptyRejected=true;}
Check(emptyRejected,"不允许空查询意外扩大查询范围");
Check(JiraFilterReference.Id(" 96003 ")=="96003"&&JiraFilterReference.Id(JiraClient.Site+"/issues/?filter=96003")=="96003","识别截图形式的过滤器链接及纯ID");
Check(JiraFilterReference.Id(JiraClient.Site+"/secure/IssueNavigator.jspa?requestId=96003")=="96003"&&
    JiraFilterReference.Id(JiraClient.Site+"/issues/?filter=%39%36%30%30%33")=="96003"&&
    JiraFilterReference.Id(JiraClient.Site+"/rest/api/2/filter/96003")=="96003","兼容旧版Jira、编码参数和API过滤器链接");
foreach(var invalid in new[]{"", "-1", "0", "96003&anything=1", "https://other.example/jira/issues/?filter=96003", JiraClient.Site+"/issues/?jql=project%3DTEST", "https://jira6.hd123.com/other/issues/?filter=96003"})
{
    bool rejected=false;try{JiraFilterReference.Id(invalid);}catch(ArgumentException){rejected=true;}
    Check(rejected,"拒绝无效或其他站点的过滤器引用："+(invalid.Length==0?"空值":invalid));
}
const string importedJql="project = TEST AND 开发人 in (currentUser()) AND cf[10205] >= 2026-11-26 AND status in (开发完成, Closed) ORDER BY cf[10108] ASC";
int filterReads=0;
using var filterHttp=new HttpClient(new JiraTestHandler(request=>
{
    filterReads++;
    if(request.RequestUri!.AbsolutePath.EndsWith("/filter/favourite"))return """[{"id":"96003","name":"按月统计开发工时","jql":"old query"},{"id":"96004","name":"已完成工时"}]""";
    if(request.RequestUri.AbsolutePath.EndsWith("/filter/96003"))return System.Text.Json.JsonSerializer.Serialize(new{id="96003",name="按月统计开发工时",jql=importedJql});
    throw new Exception("Unexpected filter endpoint");
})){BaseAddress=new Uri(JiraClient.Site+"/")};
var filterClient=new JiraClient(new JiraCredentials("fixture","test-only"),filterHttp);
var favorites=await filterClient.FavouriteFilters();
Check(favorites.Length==2&&favorites.Any(item=>item.Id=="96004"),"读取收藏过滤器，兼容列表未包含JQL");
var imported=await filterClient.SavedFilter(JiraClient.Site+"/issues/?filter=96003");
Check(imported.Id=="96003"&&imported.Name=="按月统计开发工时"&&imported.Jql==importedJql&&filterReads==2,"从过滤器详情读取最新完整条件，保留动态用户、固定日期、状态及排序");
bool externalRejected=false;try{await filterClient.SavedFilter("https://other.example/?filter=96003");}catch(ArgumentException){externalRejected=true;}
Check(externalRejected&&filterReads==2,"其他站点的链接不发起带凭据请求");
using var missingFilterHttp=new HttpClient(new JiraTestHandler(_=>"{}",System.Net.HttpStatusCode.NotFound)){BaseAddress=new Uri(JiraClient.Site+"/")};
bool missingFilterReported=false;
try{await new JiraClient(new JiraCredentials("fixture","test-only"),missingFilterHttp).SavedFilter("96003");}
catch(InvalidOperationException error){missingFilterReported=error.Message.Contains("不存在")&&error.Message.Contains("权限");}
Check(missingFilterReported,"过滤器被删除或无权限时给出可理解的提示");
using var forbiddenFilterHttp=new HttpClient(new JiraTestHandler(_=>"{}",System.Net.HttpStatusCode.Forbidden)){BaseAddress=new Uri(JiraClient.Site+"/")};
bool forbiddenFilterReported=false;
try{await new JiraClient(new JiraCredentials("fixture","test-only"),forbiddenFilterHttp).SavedFilter("96003");}
catch(InvalidOperationException error){forbiddenFilterReported=error.Message.Contains("过滤器共享设置");}
Check(forbiddenFilterReported,"服务端明确拒绝权限时提示检查过滤器共享设置");
using var emptyFilterHttp=new HttpClient(new JiraTestHandler(_=>"""{"id":"96003","name":"broken","jql":""}""")){BaseAddress=new Uri(JiraClient.Site+"/")};
bool brokenFilterReported=false;
try{await new JiraClient(new JiraCredentials("fixture","test-only"),emptyFilterHttp).SavedFilter("96003");}catch(InvalidOperationException){brokenFilterReported=true;}
Check(brokenFilterReported,"服务端未返回完整JQL时拒绝导入，不用空条件覆盖");
Directory.Delete(LocalDataStore.DirectoryPath,recursive:true);

// AI parity regressions use temporary config, event and approval folders.
var agentOptions=new AgentOptions(Approval:true);
agentOptions.Save();
AgentApprovals.Heartbeat();
foreach(var (source,payload) in new[]{
    ("Cursor","{\"conversation_id\":\"test\",\"hook_event_name\":\"beforeSubmitPrompt\"}"),
    ("Gemini","{\"session_id\":\"test\",\"hook_event_name\":\"BeforeAgent\"}"),
    ("Windsurf","{\"trajectory_id\":\"test\",\"agent_action_name\":\"pre_user_prompt\"}"),
    ("CopilotStart","{\"sessionId\":\"test\"}"),
    ("Droid","{\"session_id\":\"test\",\"hook_event_name\":\"UserPromptSubmit\"}")})
{
    using var json=System.Text.Json.JsonDocument.Parse(payload);
    Check(AgentHooks.FromPayload(source,json.RootElement)?.State=="运行中",source+" 会话开始事件");
}
Check(AgentInventory.Tools.Length==22&&AgentInventory.Tools.Count(x=>x.HookFile is not null)==8,"Agent 目录覆盖 22 个工具与八类钩子");
Check(!agentOptions.WithSource("Qwen",false).SourceEnabled("Qwen")&&agentOptions.SourceEnabled("Claude"),"Agent 来源开关相互独立");
using(var payload=System.Text.Json.JsonDocument.Parse("""{"session_id":"question-test","hook_event_name":"PreToolUse","tool_name":"AskUserQuestion","cwd":"/Test"}"""))
{
    var question=AgentHooks.FromPayload("Qwen",payload.RootElement)!;
    Check(question.State=="等待回答"&&question.Request is null,"问题事件留给原会话，不生成允许按钮");
}
using(var payload=System.Text.Json.JsonDocument.Parse("""{"session_id":"approval-test","hook_event_name":"PermissionRequest","tool_name":"Bash","tool_input":{"command":"echo example"},"cwd":"/Test"}"""))
{
    var approval=AgentHooks.FromPayload("Claude",payload.RootElement)!;
    Check(approval.Request is not null&&approval.Detail!.Contains("echo example"),"审批事件包含完整工具参数");
    LocalDataStore.WriteAtomic(Path.Combine(AgentApprovals.Folder,approval.Request+".pending"),[]);
    Check(!AgentApprovals.Reply(approval with{DetailOmitted=true},"allow"),"详情不完整时拒绝允许操作");
    Check(!AgentApprovals.Reply(approval with{Time=DateTimeOffset.UtcNow.AddMinutes(-2)},"allow"),"过期审批不能重放");
    Check(!AgentApprovals.Reply(approval with{Request="../outside"},"deny"),"审批令牌只接受随机 GUID");
    Check(AgentApprovals.Reply(approval,"deny"),"用户拒绝写入当前待审批回复");
    using var output=new StringWriter();
    AgentApprovals.Wait(approval,output);
    Check(output.ToString().Contains("\"behavior\":\"deny\"")&&!File.Exists(Path.Combine(AgentApprovals.Folder,approval.Request+".pending")),"拒绝协议输出正确且清理待审批文件");
    LocalDataStore.WriteAtomic(Path.Combine(AgentApprovals.Folder,approval.Request+".pending"),[]);
    Check(AgentApprovals.Reply(approval,"terminal"),"可以交回原工具");
    using var terminal=new StringWriter();AgentApprovals.Wait(approval,terminal);
    Check(terminal.ToString()=="","交回原工具不输出权限决定");
    (agentOptions with{Approval=false}).Save();
    Check(!AgentApprovals.Alive("Claude"),"关闭审批后钩子立即交回原工具");
    agentOptions.Save();
}
if(OperatingSystem.IsMacOS())
{
    foreach(var source in new[]{"Codex","Claude","Qwen"})
    {
        var file=AgentHooks.ConfigPath(source);
        LocalDataStore.WriteAtomic(file,System.Text.Encoding.UTF8.GetBytes("""{"hooks":{"Stop":[{"hooks":[{"type":"command","command":"echo keep-my-hook"},{"type":"command","command":"'/old/Island' --agent-hook SOURCE"}]}]},"custom":"preserved"}""".Replace("SOURCE",source)));
    }
    AgentHooks.Install();AgentHooks.Install();
    foreach(var source in new[]{"Codex","Claude","Qwen"})
    {
        var file=AgentHooks.ConfigPath(source);
        var config=JsonNode.Parse(File.ReadAllText(file))!;
        Check(config["custom"]!.ToString()=="preserved"&&File.ReadAllText(file).Contains("echo keep-my-hook")&&!File.ReadAllText(file).Contains("/old/Island"),"修复 "+source+" 钩子保留第三方配置且移除过期本应用路径");
        Check(AgentHooks.HookStatus(source).Installed,"完整检测 "+source+" 生命周期事件");
        var groups=config["hooks"]!.AsObject().SelectMany(kv=>kv.Value!.AsArray().OfType<JsonObject>()).SelectMany(g=>g["hooks"]!.AsArray()).ToArray();
        Check(groups.Count(g=>g?["command"]?.ToString().Contains(" --agent-hook "+source)==true)==AgentHooks.LifecycleEvents(source).Length,"重复安装 "+source+" 不产生重复钩子");
    }
}
var promptPath=Path.Combine(LocalDataStore.DirectoryPath,"prompt-test.md");
File.WriteAllText(promptPath,"original instructions");
AgentInventory.SetPrompt(promptPath,true);AgentInventory.SetPrompt(promptPath,true);AgentInventory.SetPrompt(promptPath,false);
Check(File.ReadAllText(promptPath)=="original instructions","全局状态提示词可重复安装与移除且保留原文");
var audioOptions=new AgentReminderSound(QuietHours:true,QuietStart:"22:00",QuietEnd:"08:00");
Check(AgentReminders.InQuietHours(audioOptions,new DateTimeOffset(DateTime.Today.AddHours(23)))&&!AgentReminders.InQuietHours(audioOptions,new DateTimeOffset(DateTime.Today.AddHours(12))),"静音时间跨午夜计算正确");
if(OperatingSystem.IsMacOS())
{
    var root=Environment.GetEnvironmentVariable("WORKBUDDY_CONFIG_DIR")!;
    Directory.CreateDirectory(root);
    var db=Path.Combine(root,"workbuddy.db");
    var sql="create table sessions(id text,custom_title text,title text,status text,last_activity_at integer,updated_at integer,cwd text,model text,thought_level text,permission_mode text,deleted_at integer);insert into sessions values('work-1',null,'Example','completed',"+DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()+",0,'/Test','model','high','default',null);";
    var startInfo=new System.Diagnostics.ProcessStartInfo("/usr/bin/sqlite3"){UseShellExecute=false};startInfo.ArgumentList.Add(db);startInfo.ArgumentList.Add(sql);
    using(var sqlite=System.Diagnostics.Process.Start(startInfo)!){sqlite.WaitForExit();if(sqlite.ExitCode!=0)throw new Exception("SQLite fixture");}
    var work=MacWorkBuddySessions.Read(DateTimeOffset.UtcNow.AddHours(-1),[root])!;
    Check(work.Any(x=>x.Id=="work-1"&&x.State=="已完成"&&x.Model=="model"),"Mac 原生 SQLite 只读 WorkBuddy 会话");
    var projects=Path.Combine(root,"projects","Example");Directory.CreateDirectory(projects);
    File.Delete(db);
    File.WriteAllText(Path.Combine(projects,"session.jsonl"),"""{"sessionId":"work-log","cwd":"/Test","type":"message","role":"assistant","status":"complete"}""");
    Check(MacWorkBuddySessions.Read(DateTimeOffset.UtcNow.AddHours(-1),[root])!.Any(x=>x.Id=="work-log"&&x.State=="已完成"),"WorkBuddy 数据库缺失时读取有界会话日志");
}

var december=JiraSettlementPeriod.At(new DateTime(2026,12,10));
Check(december.Start==new DateOnly(2026,11,26)&&december.End==new DateOnly(2026,12,25),"月度周期为上月26日至本月25日");
Check(JiraSettlementPeriod.At(new DateTime(2026,12,25))==december&&JiraSettlementPeriod.At(new DateTime(2026,12,26)).End==new DateOnly(2027,1,25),"25日包含在本周期，26日跨年切换");
var leap=JiraSettlementPeriod.At(new DateTime(2028,3,1));
Check(leap.Start==new DateOnly(2028,2,26)&&leap.End==new DateOnly(2028,3,25),"闰年周期日期有效");
var weekdays=Enumerable.Range(0,december.End.DayNumber-december.Start.DayNumber+1).Select(december.Start.AddDays).Count(d=>d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday));
Check(december.Weekdays==weekdays&&december.DueHours(.5m)==(weekdays-.5m)*8,"应结算排除双休并支持半天休息");
bool invalidRest=false;try{december.DueHours(weekdays+1);}catch(ArgumentException){invalidRest=true;}
Check(invalidRest,"休息天数不能超过本周期工作日");
var devOptions=new JiraSettlementOptions(Role:JiraSettlementRole.Development);
var devComponents=devOptions.Components(december);
Check(devComponents.Length==2&&devComponents[0].Field=="customfield_10300"&&devComponents[1].Field=="customfield_10110","开发岗位汇总设计与开发的计划工时");
Check(devComponents[0].PlannedJql.Contains("cf[10202] = currentUser()")&&devComponents[1].PlannedJql.Contains("cf[10108] = currentUser()"),"设计与开发分别按对应负责人分配");
Check(devComponents.All(c=>c.PlannedJql.Contains("< \"2026-12-26\"")),"查询使用半开日期区间，包含25日全天");
using (var productsHttp = new HttpClient(new JiraTestHandler(_ =>
    "validvaluescustomfield_19100<select><option>其他字段</option></select>" + new string(' ', 20000) +
    "<select id='validvaluescustomfield_19100'><option>A &amp; B</option>" + new string(' ', 20000) +
    "<option>h6</option></select><select><option>其他选项</option></select>")) { BaseAddress = new Uri(JiraClient.Site+"/") })
{
    var productsClient = new JiraClient(new JiraCredentials("u","fixture-only"), productsHttp);
    Check(await productsClient.StandardProducts("1","2") is ["A & B","h6"], "跨块读取完整标准产品列表，忽略其他字段");
}
using (var discussionHttp = new HttpClient(new JiraTestHandler(request =>
{
    if (request.RequestUri!.AbsolutePath.EndsWith("/issuetype"))
        return """[{"id":"1","name":"开发"},{"id":"98765","name":"讨论"}]""";
    var query = Uri.UnescapeDataString(request.RequestUri.Query);
    if (!query.Contains("98765")) return """{"total":0,"issues":[]}""";
    if (!query.Contains("cf[10108]")) throw new Exception("讨论不应纳入设计或测试查询");
    return """{"total":1,"issues":[{"key":"T-2","fields":{"issuetype":{"name":"讨论"},"customfield_10110":1,"status":{"name":"已解决"}}}]}""";
})) { BaseAddress = new Uri(JiraClient.Site+"/") })
{
    var client = new JiraClient(new JiraCredentials("u","fixture-only"),discussionHttp);
    var rows = await client.MonthlyTaskHours("u",new(2026,11,26),new(2026,12,25),[],[],[],default);
    Check(rows.Single() is { Development: 1m, Design: null, Test: null, Total: 1m },"已解决的讨论只统计计划开发工时");
}
using (var monthlyHttp = new HttpClient(new JiraTestHandler(request =>
{
    if (request.RequestUri!.AbsolutePath.EndsWith("/issuetype")) return """[{"id":"1","name":"开发"}]""";
    if (request.RequestUri.AbsolutePath.EndsWith("/status")) return """
        [{"id":"6","name":"关闭"},{"id":"10101","name":"关闭"},{"id":"5","name":"已解决"},
         {"id":"11600","name":"已解决"},{"id":"4","name":"重新打开"},{"id":"11300","name":"重新打开"},
         {"id":"10003","name":"开发完成"}]
        """;
    var query = Uri.UnescapeDataString(request.RequestUri.Query);
    if (query.Contains("issuetype in") && !query.Contains("status in (\"6\", \"10101\", \"5\", \"11600\")"))
        throw new Exception("月工时没有覆盖全部同名状态");
    if (query.Contains("cf[10109]") && !(query.Contains("cf[10201]") && query.Contains("2026-12-01") &&
        query.Contains("2027-01-01") && query.Contains("project in") && query.Contains("status in") && query.Contains("customfield_10200")))
        throw new Exception("测试工时筛选不完整");
    return """{"total":1,"issues":[{"key":"T-1","fields":{"customfield_10110":2,"customfield_10300":1,"customfield_10200":3.5,"customfield_10107":99,"status":{"name":"关闭"}}}]}""";
})) { BaseAddress = new Uri(JiraClient.Site+"/") })
{
    var monthlyClient = new JiraClient(new JiraCredentials("u","fixture-only"),monthlyHttp);
    var byStatus = new JiraTaskFilter([],[],["重新打开","关闭","开发完成","6","Resolved"],[],[],[]);
    Check((await monthlyClient.TaskJql(byStatus)).Contains("status in (\"4\", \"11300\", \"6\", \"10101\", \"10003\", \"Resolved\")"),
        "任务列表展开同名状态，去重并保留英文别名");
    Check(!(await monthlyClient.TaskJql(byStatus with { Status = [] })).Contains("status"),"清空状态后不限制任务列表");
    var items = await monthlyClient.MonthlyTaskHours("u",new DateTime(2026,12,1),new DateTime(2026,12,31),["T"],["1"],["关闭","已解决"],default);
    Check(items.Length == 1 && items[0].Test == 3.5m && items[0].Total == 6.5m,"同一单据合并三个岗位，测试只取计划工时");
    var totals = await monthlyClient.TaskTotals("project = T",JiraTotalGroup.Defaults,false,default);
    Check(totals.Single().Values.Last() == new JiraTotalValue("计划测试",3.5m,"h"),"全部筛选结果合计计划测试工时");
}
Check(JiraTotalGroup.Combine("project = A OR project = B ORDER BY updated DESC","status = Closed OR status = Done") ==
    "(project = A OR project = B) AND (status = Closed OR status = Done) ORDER BY updated DESC","追加条件保留原有 OR 分组和排序");
Check(JiraTotalGroup.Combine("ORDER BY key DESC","summary ~ \"order by\"") == "(summary ~ \"order by\") ORDER BY key DESC","仅排序的列表支持条件和引号");
JiraTotalGroup.Save("totals-a",[new("完成","status = Closed",["count"])]);
Check(JiraTotalGroup.Load("totals-a")[0].Name == "完成" && JiraTotalGroup.Load("totals-b")[0].Fields.Length == 3,"合计规则按账号保存");
var listFields = JiraTotalField.BuiltIn.Concat(new[] {
    JiraTotalField.FromColumn("customfield_99999","故事点","number",true),
    JiraTotalField.FromColumn("assignee","经办人","user",true),
    JiraTotalField.FromColumn("fixVersions","解决版本","array:version",true)
}).ToArray();
JiraTotalGroup.Save("dynamic-totals",[new("迭代","",["customfield_99999","filled:assignee","filled:fixVersions","count"])],listFields);
int dynamicRequests=0;
using (var dynamicHttp = new HttpClient(new JiraTestHandler(request =>
{
    dynamicRequests++;
    var url = Uri.UnescapeDataString(request.RequestUri!.Query);
    if (!url.Contains("fields=customfield_99999,assignee,fixVersions") || url.Contains("filled:")) throw new Exception("字段映射错误");
    return url.Contains("startAt=0&")
        ? """{"total":3,"issues":[{"key":"T-1","fields":{"customfield_99999":2.125,"assignee":{"name":"a"},"fixVersions":[{"id":"1"},{"id":"2"}]}},{"key":"T-2","fields":{"customfield_99999":null,"assignee":null,"fixVersions":[]}}]}"""
        : """{"total":3,"issues":[{"key":"T-3","fields":{"customfield_99999":"-0.25","assignee":{"name":"b"}}}]}""";
})) { BaseAddress = new Uri(JiraClient.Site+"/") })
{
    var client = new JiraClient(new JiraCredentials("u","fixture-only"),dynamicHttp);
    var line = (await client.TaskTotals("project = T",JiraTotalGroup.Load("dynamic-totals"),false,default,listFields)).Single();
    Check(dynamicRequests==2 && line.Values.First()==new JiraTotalValue("故事点",1.875m,""),"自定义数值列跨页求和，保留精度和负数，不附加工时单位");
    Check(line.Values.Select(v=>v.Number).SequenceEqual(new decimal[]{1.875m,2,1,3}),"人员、多选字段按非空任务计数，空值和空数组不计");
    Check(JiraTotalGroup.VisibleDefaults(listFields.Where(f=>f.Id=="count"))[0].Fields.SequenceEqual(new[]{"count"}),"隐藏全部计划工时列时默认仅计任务数");
    var missing = await client.TaskTotals("project = T",[new("已移除","",["missing"]),new("其他","",["count"])],true,default,listFields);
    Check(missing[0].Error!=null && missing[1].Values.Single().Number==0,"已删除字段仅影响所在合计分组");
}
int totalRequests = 0;
using (var totalsHttp = new HttpClient(new JiraTestHandler(request =>
{
    totalRequests++;
    var query = Uri.UnescapeDataString(request.RequestUri!.Query);
    if (query.Contains("invalid")) throw new InvalidOperationException();
    if (!query.Contains("(project = T) AND (status = Closed)") || !query.Contains("customfield_10107")) throw new Exception("缺少筛选或字段");
    return """{"total":2,"issues":[{"key":"T-1","fields":{"customfield_10107":1.25}},{"key":"T-2","fields":{"customfield_10107":2}}]}""";
})) { BaseAddress = new Uri(JiraClient.Site+"/") })
{
    var client = new JiraClient(new JiraCredentials("u","fixture-only"),totalsHttp);
    JiraTotalGroup[] groups = [new("错误组","invalid",["count"]),new("完成","status = Closed",["count"]),new("测试","status = Closed",["customfield_10107"])];
    var text = await client.TaskTotals("project = T",groups,false,default);
    Check(text[0].Error != null && text[1].Values.Single().Number == 2 && text[2].Values.Single().Number == 3.25m && totalRequests == 2,"相同条件共用查询，错误分组不影响其他统计");
    var empty = await client.TaskTotals("project = T",groups,true,default);
    Check(empty[1].Values.Single().Number == 0 && totalRequests == 2,"空列表无需额外查询");
}
var testingOptions=devOptions with{Role=JiraSettlementRole.Testing};
var testComponent=testingOptions.Components(december).Single();
Check(testComponent.Field=="customfield_10200"&&testComponent.PlannedJql.Contains("cf[10109]")&&testComponent.PlannedJql.Contains("cf[10201]")&&testComponent.CompletedJql.Contains("测试完成"),"测试岗位使用测试负责人、计划测试时间、计划测试工时");
using(var http=new HttpClient(new JiraTestHandler(request=>
{
    var url=Uri.UnescapeDataString(request.RequestUri!.Query);
    var field=url.Contains("fields=customfield_10300")?"customfield_10300":url.Contains("fields=customfield_10200")?"customfield_10200":"customfield_10110";
    bool completed=url.Contains("status in");
    decimal hours=field=="customfield_10300"?(completed?4:10):field=="customfield_10200"?(completed?6:12):(completed?8:20);
    return System.Text.Json.JsonSerializer.Serialize(new{total=1,issues=new[]{new{key="EXAMPLE",fields=new Dictionary<string,decimal>{{field,hours}}}}});
})){BaseAddress=new Uri(JiraClient.Site+"/")})
{
    var client=new JiraClient(new JiraCredentials("u","fixture-only"),http);
    var devSummary=await client.SettlementHours("u",devOptions,december);
    Check(devSummary.Completed==12&&devSummary.Planned==30,"设计和开发分别到达完成阶段后相加，计划包含全部已分配任务");
    var testSummary=await client.SettlementHours("u",testingOptions,december);
    Check(testSummary.Completed==6&&testSummary.Planned==12,"测试完成累计测试计划工时");
    var card = JiraHomeHours.Create("u",devOptions,december,0.5m,devSummary,false);
    Check(card.Completed == JiraSettlementSnapshot.Format(devSummary.Completed)+"h" && card.Due == JiraSettlementSnapshot.Format(december.DueHours(.5m))+"h","首页展示本周期完成及应结算工时");
    Check(JiraHomeHours.Create("u",testingOptions,december,0,devSummary,true).Completed == "—","首页不展示其他岗位的缓存");
    Check(!devSummary.Matches("other",devOptions,december)&&!devSummary.Matches("u",testingOptions,december),"月度缓存按账号和岗位隔离");
}
JiraQueryStore.SaveRestDays("settlement-test",december,.5m);
Check(JiraQueryStore.RestDays("settlement-test",december)==.5m&&JiraQueryStore.RestDays("settlement-test",JiraSettlementPeriod.At(new DateTime(2026,12,26)))==0,"休息天数按账号与结算周期记忆，下一周期不沿用");
Console.WriteLine($"{checks} shared checks passed; no network requests.");

internal sealed class JiraTestHandler(Func<HttpRequestMessage,string> respond,System.Net.HttpStatusCode status=System.Net.HttpStatusCode.OK):HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken) =>
        Task.FromResult(new HttpResponseMessage(status) { Content=new StringContent(respond(request),System.Text.Encoding.UTF8,"application/json") });
}


namespace Island.Mac
{
    internal static class MacAgentPlatform
    {
        public static (int Pid,string? App) Host()=>default;
        public static bool IsRunning(string name)=>false;
    }
}
