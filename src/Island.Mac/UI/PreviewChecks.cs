using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Island.App.Persistence;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    // Run only with --ui-smoke <output>; Program redirects all persistence to that output directory.
    internal async Task CapturePreviews(string directory)
    {
        Directory.CreateDirectory(directory);
        _agents=_agents with{Compact=false};
        _settlement=new(Enabled:false);
#if DEBUG
        await CheckWindowGestures();
#endif
        var now=DateTimeOffset.Now;
        var task=new TodoItem(Guid.NewGuid(),"核对 Jira 月工时",null,0,PlannedDay:DateOnly.FromDateTime(now.LocalDateTime),Priority:"高优先级",Color:"蓝色");
        _todo.Save([task.Begin(now.AddMinutes(-10)).Pause(now.AddMinutes(-3)),
            new TodoItem(Guid.NewGuid(),"完善灵动岛跨平台功能",null,0,PlannedDay:DateOnly.FromDateTime(now.LocalDateTime))]);
        _batteryStatus=BatteryStatus.Parse("Now drawing from 'AC Power'\n -InternalBattery-0 80%; AC attached; not charging present: true");
        _memorySnapshot=MemorySnapshot.Calculate(48UL<<30,16384,65536,950000,38000,280000,220000,0,1,DateTimeOffset.Now);
        _sessions[("Claude","preview")]=new AgentSession("preview","Claude","修复跨平台灵动岛会话展示，验证较长标题完整换行","已完成",DateTimeOffset.UtcNow,"claude-example","/Example/Projects/Island",false,LastEvent:"Stop");
        _sessions[("Codex","preview")]=new AgentSession("preview","Codex","验证系统内存统计","运行中",DateTimeOffset.UtcNow.AddMinutes(-1),"codex-example","/Example/Projects/Island",false,LastEvent:"PostToolUse");
        await CheckJiraCompact(directory);
        _neteaseSelected = true;
        _neteaseTrackLyrics = Island.App.Providers.LocalLyrics.Parse("[00:00.00]示例歌词\n[00:05.00]下一行");
        _lyricClock.Start();
        UpdateSummary();
        if (_summary.Text != "示例歌词") throw new Exception("Netease lyric missing in compact view");
        _lyricClock.Reset();
        UpdateSummary();
        if (_summary.Text == "示例歌词") throw new Exception("Compact lyric remained after stopping");
        _neteaseSelected = false;
        _neteaseTrackLyrics = [];
        Console.WriteLine("PASS compact NetEase lyrics and fallback after stopping");
        Reveal();
        await CheckMessageClicks();
        _processSnapshot = [new(1,"qemu-system-x86_64",7.4,1085L*1024*1024),new(2,"idea",5.4,8843L*1024*1024),
            ..Enumerable.Range(3,12).Select(index=>new ProcessUsage(index,"worker-"+index,index/10d,index*64L*1024*1024))];
        _processSort = new();
        CheckProcessSorting();
        _cpuValue.Text="11%";_networkValue.Text="↓ 91.9 KB/s    ↑ 26.7 KB/s";
        foreach(var speed in new[]{90d,30,40,110,160,65,65,65,65,110,110})_homeRates.Enqueue(speed);
        var oldMemory = _memorySnapshot;
        _memorySnapshot = oldMemory! with { Used = oldMemory.Used - 1024, SampledAt = oldMemory.SampledAt.AddSeconds(1) };
        ApplyMemorySnapshot();
        if (!_memoryDetails.Text!.Contains("已用估算") || !_memoryHealth.Text!.Contains(_memorySnapshot.SampledAt.ToString("HH:mm:ss"))) throw new Exception("Memory sample did not update the view");
        _memorySnapshot = oldMemory;
        Console.WriteLine("PASS memory labels and live sample timestamp update");
        double? expandedWidth = null;
        foreach(var (page,file) in new[]{("首页","home"),("工具","tools"),("待办","todo"),("日历","calendar"),("消息","messages"),("Jira 任务","jira"),("AI 额度","quota"),("系统","system"),("设备","devices"),("剪贴板","clipboard"),("文件","files"),("音乐","music"),("AI 会话","agents"),("Jira","jira-create")})
        {
            var savedAccount = _jiraCredentials;
            if (page == "Jira") _jiraCredentials = new("preview", "preview");
            SelectPage(page);
            await Task.Delay(120);
            UpdateLayout();
            if (page == "Jira")
            {
                if (!_body.GetVisualDescendants().OfType<TextBox>().Any(box => box.Watermark as string == "填写任务主题"))
                    throw new Exception("Jira create must show a subject before fetching metadata");
                var subject = _body.GetVisualDescendants().OfType<TextBox>().First(box => box.Watermark as string == "填写任务主题");
                subject.Text = "未提交的草稿";
                OpenJiraCreateWindow();
                var popup = _jiraCreateWindow ?? throw new Exception("Jira create window missing");
                OpenJiraCreateWindow();
                popup.UpdateLayout();
                if (_jiraCreateWindow != popup || !popup.GetVisualDescendants().Contains(subject))
                    throw new Exception("Jira create window lost draft or duplicated");
                popup.Close();
                UpdateLayout();
                if (_jiraCreateWindow != null || !_body.GetVisualDescendants().Contains(subject) || subject.Text != "未提交的草稿")
                    throw new Exception("Jira create draft lost on return");
                subject.Text = "";
                Console.WriteLine("PASS Jira create pop-out and draft return");
                ShowMonthlyHours();
                UpdateLayout();
                var dates = _body.GetVisualDescendants().OfType<CalendarDatePicker>().ToArray();
                var period = Island.App.Providers.JiraSettlementPeriod.At(DateTime.Today);
                if (dates.Length != 2 || dates[0].SelectedDate != period.Start.ToDateTime(TimeOnly.MinValue)
                    || dates[1].SelectedDate != period.End.ToDateTime(TimeOnly.MinValue))
                    throw new Exception("Monthly Jira report did not use the current settlement period");
                var pickers = _body.GetVisualDescendants().OfType<JiraPicker>().ToArray();
                var statuses = pickers.Single(p => p.Values.Contains("设计已审核"));
                statuses.Set([]);
                ShowMonthlyHours();
                UpdateLayout();
                if (_body.GetVisualDescendants().OfType<JiraPicker>().Any(p=>p.Values.Contains("设计已审核")))
                    throw new Exception("Unrestricted monthly statuses were lost");
                _body.GetVisualDescendants().OfType<Button>().First(b=>Equals(b.Content,"重置全部"))
                    .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                UpdateLayout();
                if (!_body.GetVisualDescendants().OfType<JiraPicker>().Any(p=>p.Values.Length==6))
                    throw new Exception("Monthly Jira status reset failed");
                using (var screenshot=new RenderTargetBitmap(new PixelSize((int)Width,(int)Height),new Vector(96,96)))
                {
                    screenshot.Render(_root);
                    screenshot.Save(Path.Combine(directory,"jira-monthly.png"));
                }
                Console.WriteLine("PASS Jira monthly period, status persistence and reset");
                ShowJiraCreate();
                UpdateLayout();
                _jiraCredentials = savedAccount;
            }
            expandedWidth ??= Width;
            if (Math.Abs(Width - expandedWidth.Value) > .01) throw new Exception($"Expanded width changed on {page}");
            if(_navigation.Bounds.Width>Width-150)throw new Exception("Navigation overflows the window");
            foreach(var button in _navButtons.Values)
                if(button.Bounds.Width<20 || button.Bounds.Height<20)throw new Exception("Navigation button has no usable bounds");
            using var bitmap=new RenderTargetBitmap(new PixelSize((int)Width,(int)Height),new Vector(96,96));
            bitmap.Render(_root);bitmap.Save(Path.Combine(directory,file+".png"));
            Console.WriteLine($"PASS UI {page}: {Width}×{Height}, {_navButtons.Count} navigation buttons");
        }
        SelectPage("系统");
        _processMemorySort!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        await Task.Delay(120);UpdateLayout();
        _scroll.Offset = new Vector(0,190);
        await Task.Delay(120);UpdateLayout();
        using(var sorted = new RenderTargetBitmap(new PixelSize((int)Width,(int)Height),new Vector(96,96)))
        {sorted.Render(_root);sorted.Save(Path.Combine(directory,"system-memory-desc.png"));}
        SelectPage("待办");
        SelectPage("AI 会话");
        _agentSource="Claude";ShowAgents();
        if (_body.GetVisualDescendants().OfType<TextBlock>().Any(text=>text.Text=="验证系统内存统计"))throw new Exception("Agent source filter failed");
        _agentSource="全部来源";_onlyActiveAgents=true;ShowAgents();
        if (_body.GetVisualDescendants().OfType<TextBlock>().Any(text=>text.Text=="修复跨平台灵动岛会话展示，验证较长标题完整换行"))throw new Exception("Agent status filter failed");
        _onlyActiveAgents=false;
        SelectPage("待办");
        EditTodo(_todo.Items[0]);UpdateLayout();
        if(_body.GetVisualDescendants().OfType<TextBox>().Count()<3)throw new Exception("Todo editor is incomplete");
        ShowNote();ShowTodo();ShowHome();ShowHome();
        SelectPage("日历");
        _calendarView = 2;
        ShowCalendar();
        UpdateLayout();
        if (!_body.GetVisualDescendants().OfType<Button>().Any(button => Equals(button.Content, "下周 ›")))
            throw new Exception("Calendar week navigation missing");
        SelectPage("待办");
        TaskDetails(_todo.Items[0].Id);
        UpdateLayout();
        if (!_body.GetVisualDescendants().OfType<TextBox>().Any(box => box.Watermark == "备注"))
            throw new Exception("Task detail editor missing");
        SelectPage("工具");
        UpdateLayout();
        var user = _body.GetVisualDescendants().OfType<TextBox>().Single(box => box.Watermark == "用户名");
        user.Text = "test";
        await Task.Delay(50);
        if (!_body.GetVisualDescendants().OfType<TextBox>().Any(box => box.Text == "Basic dGVzdDo="))
            throw new Exception("Basic result missing");
        _body.GetVisualDescendants().OfType<Button>().First(button => Equals(button.Content, "JSON 格式化"))
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        UpdateLayout();
        var input = _body.GetVisualDescendants().OfType<TextBox>().First(box => box.Watermark == "输入 JSON");
        input.Text = """{"items":[1,2]}""";
        await Task.Delay(50);
        UpdateLayout();
        if (!_body.GetVisualDescendants().OfType<Expander>().Any()) throw new Exception("JSON tree missing");
        Console.WriteLine("PASS calendar week, subtask panel, Basic encoding and JSON tree");
        Console.WriteLine("PASS repeated navigation, note, and todo editor");
        _prefs=_prefs with{Skin="奶油",Light=false};ApplyTheme();SelectPage("消息");await Task.Delay(120);
        using(var bitmap=new RenderTargetBitmap(new PixelSize((int)Width,(int)Height),new Vector(96,96)))
        {bitmap.Render(_root);bitmap.Save(Path.Combine(directory,"messages-cream.png"));}
        OpenSettings("常规");await Task.Delay(120);_settingsWindow!.UpdateLayout();
        using(var bitmap=new RenderTargetBitmap(new PixelSize((int)_settingsWindow.Width,(int)_settingsWindow.Height),new Vector(96,96)))
        {bitmap.Render((Visual)_settingsWindow.Content!);bitmap.Save(Path.Combine(directory,"settings.png"));}
        for(_themeSection=0;_themeSection<Island.Core.DesignEditor.Look.Length;_themeSection++)
        {RenderSettings("主题与配色");_settingsWindow.UpdateLayout();}
        _themeSection=0;
        for(_actionSection=0;_actionSection<Island.Core.DesignEditor.Behavior.Length;_actionSection++)
        {RenderSettings("展开与贴边");_settingsWindow.UpdateLayout();}
        _actionSection=0;
        Console.WriteLine("PASS appearance and interaction settings");
        foreach(var section in new[]{"展开外观","待办与工时","日历","Jira","消息提醒","AI 会话","剪贴板与文件","版本与平台"})
        {RenderSettings(section);_settingsWindow.UpdateLayout();Console.WriteLine($"PASS settings {section}");}
        _settingsWindow.Close();OpenSettings("常规");_settingsWindow!.Close();
        Console.WriteLine("PASS reopen settings");
        await CheckSettingsParity(directory);
        await CheckCustomJiraQueries(directory);
        await CheckJiraFilterImport(directory);
        await CheckCompactDisplay(directory);
        await CheckSettlementDisplay(directory);
#if DEBUG
        await CheckAgentParity(directory);
#endif
        Console.WriteLine("UI smoke checks passed; no third-party requests or user data used.");
    }
#if DEBUG
    private async Task CheckWindowGestures()
    {
        void Click(Point at)
        {
            Avalonia.Headless.HeadlessWindowExtensions.MouseDown(this,at,Avalonia.Input.MouseButton.Left);
            Avalonia.Headless.HeadlessWindowExtensions.MouseUp(this,at,Avalonia.Input.MouseButton.Left);
        }
        ShowCompact();UpdateLayout();
        Avalonia.Headless.HeadlessWindowExtensions.MouseMove(this,new Point(-50,-50));
        Avalonia.Headless.HeadlessWindowExtensions.MouseMove(this,new Point(15,15));await Task.Delay(900);
        if(_expanded)throw new Exception("Hover expanded before two seconds");
        Avalonia.Headless.HeadlessWindowExtensions.MouseMove(this,new Point(-50,-50));await Task.Delay(1400);
        if(_expanded)throw new Exception("Leaving did not cancel hover expansion");
        Avalonia.Headless.HeadlessWindowExtensions.MouseMove(this,new Point(15,15));await Task.Delay(2200);
        if(!_expanded)throw new Exception("Continuous two-second hover did not expand");
        ShowCompact();Avalonia.Headless.HeadlessWindowExtensions.MouseMove(this,new Point(-50,-50));
        Avalonia.Headless.HeadlessWindowExtensions.MouseMove(this,new Point(15,15));
        if(_expanded)throw new Exception("Hover still expands island");
        Click(new Point(25,15));if(_expanded)throw new Exception("Single click expanded island");
        await Task.Delay(600);
        Click(new Point(25,15));Click(new Point(25,15));await Task.Delay(40);UpdateLayout();
        if(!_expanded)throw new Exception("Double click did not expand island");
        Avalonia.Headless.HeadlessWindowExtensions.MouseMove(this,new Point(-50,-50));await Task.Delay(300);
        if(!_expanded)throw new Exception("Mouse exit still collapses island");
        Click(new Point(Width-5,Height-5));Click(new Point(Width-5,Height-5));await Task.Delay(40);
        if(_expanded)throw new Exception("Double click on background did not collapse island");
        await Task.Delay(600);UpdateLayout();
        var original=Position;
        Avalonia.Headless.HeadlessWindowExtensions.MouseDown(this,new Point(20,15),Avalonia.Input.MouseButton.Left);
        Avalonia.Headless.HeadlessWindowExtensions.MouseMove(this,new Point(60,35),Avalonia.Input.RawInputModifiers.LeftMouseButton);
        Avalonia.Headless.HeadlessWindowExtensions.MouseUp(this,new Point(20,15),Avalonia.Input.MouseButton.Left);
        if(Position==original||_expanded||_placement is null)throw new Exception("Compact drag did not move and save position");
        var moved=Position;UpdateSummary();
        if(Position!=moved)throw new Exception("Refresh moved island back to dock");
        Expand();await Task.Delay(40);UpdateLayout();
        var expandedPosition=Position;
        var background=new Point(Width-5,Height-5);
        Avalonia.Headless.HeadlessWindowExtensions.MouseDown(this,background,Avalonia.Input.MouseButton.Left);
        Avalonia.Headless.HeadlessWindowExtensions.MouseMove(this,background+new Vector(25,10),Avalonia.Input.RawInputModifiers.LeftMouseButton);
        Avalonia.Headless.HeadlessWindowExtensions.MouseUp(this,background,Avalonia.Input.MouseButton.Left);
        if(Position==expandedPosition||!_expanded)throw new Exception("Expanded background drag failed");
        _body.Children.Clear();
        var editor=new TextBox{Text="keep draft",Width=250};int clicks=0;
        var button=Button("gesture check",()=>clicks++);
        var toggle=new ToggleSwitch{IsChecked=false};
        _body.Children.Add(editor);_body.Children.Add(button);_body.Children.Add(toggle);await Task.Delay(60);UpdateLayout();
        if(IsWindowBackground(editor)||IsWindowBackground(button)||IsWindowBackground(toggle))throw new Exception("Interactive controls were treated as background");
        var point=button.TranslatePoint(new Point(8,8),this)!.Value;
        Click(point);Click(point);
        if(!_expanded||clicks!=2)throw new Exception($"Button double click collapsed or failed: expanded={_expanded}, clicks={clicks}, point={point}, hit={this.InputHitTest(point)?.GetType().Name}");
        ShowCompact();Expand();
        if(!_body.Children.Contains(editor)||editor.Text!="keep draft")throw new Exception("Collapse lost page draft");
        _dialogOpen=true;CollapseAfterFocusLoss(false);
        if(!_expanded)throw new Exception("Native picker collapsed island");
        _dialogOpen=false;CollapseAfterFocusLoss(true);
        if(!_expanded)throw new Exception("Active island collapsed");
        CollapseAfterFocusLoss(false);
        if(_expanded)throw new Exception("Outside focus did not collapse island");
        ClearWindowPlacement();SelectPage("首页");ShowCompact();
        Console.WriteLine("PASS two-second hover, exit cancellation, single/double clicks, compact/expanded drag, saved position, controls, drafts and outside focus collapse");
    }
#endif
    private async Task CheckMessageClicks()
    {
        var originalLauncher = _chatLauncher;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int launches = 0;
        _chatLauncher = new ChatClientLauncher((_, _) => { launches++; return release.Task; });
        try
        {
            SelectPage("消息");
            var pageHeader = _body.Children[0];
            for (int i = 0; i < 300; i++)
                _navButtons["消息"].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            if (!ReferenceEquals(pageHeader, _body.Children[0])) throw new Exception("Repeated navigation rebuilt the current message page");
            var buttons = _body.GetVisualDescendants().OfType<Button>().Where(button => Equals(button.Content, "打开客户端")).ToArray();
            for (int i = 0; i < 100; i++)
                foreach (var button in buttons) button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            if (launches != 1 || _pendingActions != 1 || buttons[0].IsEnabled) throw new Exception("Message launch was not serialized");
            // Rebuild the page while an OS launch is pending, then click the replacement controls.
            SelectPage("消息");
            foreach (var button in _body.GetVisualDescendants().OfType<Button>().Where(button => Equals(button.Content, "打开客户端")))
                button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            if (launches != 1) throw new Exception("Page refresh bypassed the launch guard");
            release.SetResult();
            for (int i = 0; i < 20 && _pendingActions > 0; i++) await Task.Delay(10);
            if (_pendingActions != 0 || !buttons[0].IsEnabled) throw new Exception("Message action did not recover after completion");
            var failure = ActionButton("test", () => Task.FromException(new IOException("Test launch failure")));
            for (int i = 0; i < 20; i++) failure.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            if (!failure.IsEnabled || _pendingActions != 0) throw new Exception("Failed message action did not recover");
            for (int i = 0; i < 40; i++) { ShowCompact(); Reveal("消息"); }
            Console.WriteLine("PASS message navigation ×300, card clicks ×300, refresh during launch, launch failures, collapse/reopen ×40");
        }
        finally { release.TrySetResult(); _chatLauncher = originalLauncher; }
    }

    private void CheckProcessSorting()
    {
        SelectPage("系统");
        string? FirstName() => ((Grid)((Border)_processRows.Children[0]).Child!).Children.OfType<TextBlock>().First().Text;
        void Click(Button button) => button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        if (FirstName() != "qemu-system-x86_64") throw new Exception("Default CPU descending order is incorrect");
        Click(_processMemorySort!);
        if (FirstName() != "idea" || !_processSort.Descending) throw new Exception("Memory column did not select descending order");
        Click(_processMemorySort!);
        if (FirstName() != "worker-3" || _processSort.Descending) throw new Exception("Memory column did not toggle ascending order");
        Click(_processCpuSort!);
        if (FirstName() != "qemu-system-x86_64" || !_processSort.Descending) throw new Exception("CPU column did not select descending order");
        Click(_processCpuSort!);
        if (FirstName() != "worker-3" || _processSort.Descending) throw new Exception("CPU column did not toggle ascending order");
        ShowSystem(false);
        if (FirstName() != "worker-3" || _processSort.Descending) throw new Exception("Refresh lost process sort preference");
        if (LocalDataStore.ReadProtected<ProcessSortPreferences>("process-sort.json") != _processSort) throw new Exception("Process sort preference was not saved");
        _processSort = new();RenderProcesses();
        Console.WriteLine("PASS process CPU/memory column clicks, ascending/descending, all-process ranking, refresh and saved preference");
    }

    private void CheckCompactSettings()
    {
        var original = _prefs;
        _prefs = _prefs with { Shape = "刘海", CompactWidth = 0, Minimal = false, Scale = 100 };
        RenderSettings("收起样式");
        IEnumerable<T> Controls<T>() where T : Control => _settingsBody.GetVisualDescendants().OfType<T>();
        void Click(string text) => Controls<Button>().First(b => Equals(b.Content, text))
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        bool Has(string title) => Controls<TextBlock>().Any(t => t.Text?.StartsWith(title) == true);
        if (!Has("显示内容") || !Has("音乐预览") || !Has("尺寸与位置")) throw new Exception("Compact sections missing");
        var auto = Controls<ToggleSwitch>().Single(t => Avalonia.Automation.AutomationProperties.GetName(t) == "自适应宽度");
        var width = Controls<Slider>().Single(s => s.Maximum == 720);
        if (width.IsEnabled) throw new Exception("Automatic width not applied");
        auto.IsChecked = false;
        width.Value = 315;
        auto.IsChecked = true;
        auto.IsChecked = false;
        if (_prefs.CompactWidth != 315) throw new Exception("Fixed width lost");
        var first = WidgetOrder().First();
        Click("↓");
        if (WidgetOrder().ElementAt(1) != first) throw new Exception("Reordering failed");
        Click("右侧");
        Controls<Slider>().Single(s => s.Maximum == 100).Value = 80;
        ShowCompact();
        if (_prefs.EdgePosition != 80 || Height != 315 || Width != _prefs.CompactHeight || _root.Child != _sideContent)
            throw new Exception("Vertical dock failed");
        Click("指示条");
        if (Has("显示内容") || Has("音乐预览") || Height != 72) throw new Exception("Strip settings failed");
        Click("胶囊");
        Click("顶部");
        if (!Has("显示内容 · 胶囊") || Width != 315) throw new Exception("Capsule settings failed");
        _prefs = original;
        SavePreferences();
        Console.WriteLine("PASS compact settings");
    }

    private async Task CheckSettingsParity(string directory)
    {
        _prefs=_prefs with{Skin="经典黑",Light=false};ApplyTheme();OpenSettings("待办");
        if (_settingsNav.Count != SettingsPages.Length) throw new Exception("Missing Windows-aligned settings categories");
        foreach (var page in SettingsPages) { RenderSettings(page.Name); _settingsWindow!.UpdateLayout(); }
        CheckCompactSettings();
        foreach (var (section, file, required) in new[]
        {
            ("版本与更新", "settings-update.png", new[] { "检查更新", "下载并校验 ZIP", "打开 GitLab 发布页", "验证并保存" }),
            ("问题反馈", "settings-feedback.png", new[] { "在 GitHub 新建 Issue", "在 GitLab 新建 Issue" })
        })
        {
            RenderSettings(section); _settingsWindow!.UpdateLayout(); await Task.Delay(30);
            var buttons = _settingsBody.GetVisualDescendants().OfType<Button>().Select(button => button.Content).OfType<string>().ToArray();
            if (required.Except(buttons).Any()) throw new Exception($"Missing required settings controls: {section}");
            using var bitmap = new RenderTargetBitmap(new PixelSize((int)_settingsWindow.Width, (int)_settingsWindow.Height), new Vector(96,96));
            bitmap.Render((Visual)_settingsWindow.Content!);
            bitmap.Save(Path.Combine(directory, file));
        }
        _settingsSearch!.Text="番茄钟";await Task.Delay(30);
        if (!_settingsNav["待办"].IsVisible || _settingsNav["主题与配色"].IsVisible) throw new Exception("Settings search failed");
        _settingsSearch.Text="";await Task.Delay(30);RenderSettings("待办");_settingsWindow!.UpdateLayout();
        var toggles=_settingsBody.GetVisualDescendants().OfType<ToggleSwitch>().ToArray();
        if(toggles.Length!=3)throw new Exception("Todo switches are incomplete");
        var carry= toggles.First(toggle=>Avalonia.Automation.AutomationProperties.GetName(toggle)=="未完成任务顺延至今天");
        bool before=_prefs.CarryTodo;carry.IsChecked=!before;
        if(_prefs.CarryTodo==before || Island.App.Persistence.LocalDataStore.ReadProtected<MacPreferences>("preferences.json")!.CarryTodo==before)throw new Exception("Todo carry setting was not saved immediately");
        carry.IsChecked=before;
        var enabled=toggles.First(toggle=>Avalonia.Automation.AutomationProperties.GetName(toggle)=="启用待办");
        SelectPage("待办");
        enabled.IsChecked=false;
        if(_prefs.TodoEnabled || _navButtons.ContainsKey("待办") || TodosOn(DateTime.Today).Length!=0 || !_body.GetVisualDescendants().OfType<TextBlock>().Any(text=>text.Text=="待办已关闭"))throw new Exception("Disabling todo did not affect the module");
        enabled.IsChecked=true;
        if(!_prefs.TodoEnabled || !_navButtons.ContainsKey("待办"))throw new Exception("Todo could not be re-enabled");
        _settingsWindow!.UpdateLayout();await Task.Delay(100);
        using(var bitmap=new RenderTargetBitmap(new PixelSize((int)_settingsWindow.Width,(int)_settingsWindow.Height),new Vector(96,96)))
        {bitmap.Render((Visual)_settingsWindow.Content!);bitmap.Save(Path.Combine(directory,"settings-todo.png"));}
        RenderSettings("概览");_settingsWindow.UpdateLayout();await Task.Delay(100);
        using(var bitmap=new RenderTargetBitmap(new PixelSize((int)_settingsWindow.Width,(int)_settingsWindow.Height),new Vector(96,96)))
        {bitmap.Render((Visual)_settingsWindow.Content!);bitmap.Save(Path.Combine(directory,"settings-overview.png"));}
        _settingsWindow.Close();
        Console.WriteLine("PASS Windows-aligned settings groups, search, instant save, real todo enable/disable, all category rendering");
    }

    private async Task CheckJiraCompact(string directory)
    {
        _jiraCredentials=null;ShowCompact();
        if(!_summary.Text!.Contains(DateTime.Now.ToString("HH:mm")))throw new Exception("Signed-out compact view is not the clock");
        _jiraCredentials=new Island.App.Providers.JiraCredentials("preview-user","test-only");
        _jiraCompact=new Island.App.Providers.JiraCompactHours("preview-user",new DateOnly(DateTime.Now.Year,DateTime.Now.Month,1),24,18,80,10,3,DateTimeOffset.Now,_jiraHoursQuery.Key);
        _completedBasis=Island.App.Providers.CompletedHoursBasis.PlannedDevelopment;UpdateSummary();
        if(!_summary.Text!.Contains("已完成 24h")||!_summary.Text.Contains("当月计划 80h"))throw new Exception("Jira compact totals are missing");
        await Task.Delay(100);UpdateLayout();
        using(var bitmap=new RenderTargetBitmap(new PixelSize((int)Width,(int)Height),new Vector(96,96)))
        {bitmap.Render(_root);bitmap.Save(Path.Combine(directory,"compact-jira.png"));}
        _jiraSyncError="offline";UpdateSummary();if(!_summary.Text.Contains("旧数据"))throw new Exception("Stale Jira totals are not marked");
        _jiraSyncError=null;_jiraCredentials=_jiraCredentials with{Username="other"};UpdateSummary();
        if(_summary.Text.Contains("24h"))throw new Exception("Account switch exposed another user's totals");
        _jiraCredentials=null;_jiraCompact=null;UpdateSummary();
        if(_summary.Text.Contains("已完成"))throw new Exception("Logout did not restore the clock");
        Console.WriteLine("PASS Jira compact login/clock, month totals, stale data and account isolation");
    }

    private async Task CheckCustomJiraQueries(string directory)
    {
        _jiraCredentials=new Island.App.Providers.JiraCredentials("query-preview","test-only");
        var profile=new JiraQueryProfile(true,"project = TEST ORDER BY updated DESC",[new JiraSavedQuery("我的开发任务","assignee = currentUser() ORDER BY updated DESC")]);
        JiraQueryStore.SaveList(_jiraCredentials.Username,profile);
        SelectPage("Jira 任务");await Task.Delay(100);UpdateLayout();
        var editor=_body.GetVisualDescendants().OfType<TextBox>().First(box=>box.Watermark=="输入或粘贴完整 JQL 查询");
        if(editor.Text!=profile.Jql)throw new Exception("Saved custom JQL was not restored");
        var favorite=_body.GetVisualDescendants().OfType<ComboBox>().First(box=>Equals(box.PlaceholderText,"常用查询"));
        favorite.SelectedIndex=0;await Task.Delay(30);
        if(editor.Text!=profile.Saved![0].Jql)throw new Exception("Saved query selection did not update JQL");
        UpdateLayout();using(var bitmap=new RenderTargetBitmap(new PixelSize((int)Width,(int)Height),new Vector(96,96)))
        {bitmap.Render(_root);bitmap.Save(Path.Combine(directory,"jira-custom-query.png"));}
        _body.GetVisualDescendants().OfType<Button>().First(button=>Equals(button.Content,"重置筛选"))
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        var reset=JiraQueryStore.List(_jiraCredentials.Username);
        if(reset.Advanced||reset.Jql!=""||reset.Saved?.Length!=1||_jiraOffset!=0)
            throw new Exception("Reset did not clear advanced query/paging while preserving favorites");
        OpenSettings("基础配置");await Task.Delay(100);_settingsWindow!.UpdateLayout();
        if(_settingsBody.GetVisualDescendants().OfType<TextBox>().Count(box=>box.AcceptsReturn)<2)throw new Exception("Separate planned/completed JQL editors are missing");
        using(var bitmap=new RenderTargetBitmap(new PixelSize((int)_settingsWindow.Width,(int)_settingsWindow.Height),new Vector(96,96)))
        {bitmap.Render((Visual)_settingsWindow.Content!);bitmap.Save(Path.Combine(directory,"jira-hours-query.png"));}
        _settingsWindow.Close();_jiraCredentials=null;
        Console.WriteLine("PASS custom Jira query restore, preset selection, reset preserving favorites, task JQL and separate compact-hour JQL editors");
    }

    private async Task CheckJiraFilterImport(string directory)
    {
        var credentials=new Island.App.Providers.JiraCredentials("filter-preview","test-only");
        _jiraCredentials=credentials;
        // The last assertion saves an empty configuration. Seed this isolated account on every run.
        _jiraHoursQuery=Island.App.Providers.JiraHoursQuery.Default;
        JiraQueryStore.SaveHours(credentials.Username,_jiraHoursQuery);
        const string jql="project in (TEST) AND 开发人 in (currentUser()) AND cf[10205] >= 2026-11-26 ORDER BY cf[10108] ASC";
        HttpResponseMessage Json(string text,System.Net.HttpStatusCode status=System.Net.HttpStatusCode.OK)=>new(status)
            {Content=new StringContent(text,System.Text.Encoding.UTF8,"application/json")};
        HttpResponseMessage Detail()=>Json(System.Text.Json.JsonSerializer.Serialize(new{id="96003",name="按月统计开发工时",jql}));
        int detailRequests=0;bool emptyFavorites=false;
        TaskCompletionSource<HttpResponseMessage>? pending=null;
        using var http=new HttpClient(new FilterPreviewHandler(request=>
        {
            var path=request.RequestUri!.AbsolutePath;
            if(path.EndsWith("/search"))return Task.FromResult(Json("{\"total\":0,\"issues\":[]}"));
            if(path.EndsWith("/filter/favourite"))return Task.FromResult(Json(emptyFavorites?"[]":"""[{"id":"96003","name":"按月统计开发工时"}]"""));
            if(path.EndsWith("/filter/96004"))return Task.FromResult(Json("{}",System.Net.HttpStatusCode.NotFound));
            if(!path.EndsWith("/filter/96003"))throw new Exception("Unexpected filter test request");
            detailRequests++;return pending?.Task??Task.FromResult(Detail());
        })){BaseAddress=new Uri(Island.App.Providers.JiraClient.Site+"/")};
        var client=new Island.App.Providers.JiraClient(credentials,http);
        void Click(Control root,string caption)=>root.GetVisualDescendants().OfType<Button>().First(button=>Equals(button.Content,caption))
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        ShowJiraTasks(()=>client);await Task.Delay(40);UpdateLayout();
        Click(_body,"读取收藏过滤器");await Task.Delay(40);
        var favorites=_body.GetVisualDescendants().OfType<ComboBox>().First(box=>Equals(box.PlaceholderText,"选择 Jira 收藏过滤器"));
        if(favorites.SelectedItem is not Island.App.Providers.JiraSavedFilter)throw new Exception("Favorite Jira filters were not shown");
        pending=new(TaskCreationOptions.RunContinuationsAsynchronously);
        for(int i=0;i<30;i++)Click(_body,"导入选中项");
        if(detailRequests!=1)throw new Exception("Repeated filter import was not blocked");
        pending.SetResult(Detail());await Task.Delay(80);pending=null;
        var editor=_body.GetVisualDescendants().OfType<TextBox>().First(box=>box.Watermark=="输入或粘贴完整 JQL 查询");
        if(editor.Text!=jql||!editor.IsEffectivelyVisible)throw new Exception("Import did not select custom mode and fill the original JQL");
        if(_body.GetVisualDescendants().OfType<TextBox>().First(box=>box.Watermark=="常用查询名称").Text!="按月统计开发工时")throw new Exception("Imported filter name was not filled");
        UpdateLayout();using(var bitmap=new RenderTargetBitmap(new PixelSize((int)Width,(int)Height),new Vector(96,96)))
        {bitmap.Render(_root);bitmap.Save(Path.Combine(directory,"jira-filter-import.png"));}
        var reference=_body.GetVisualDescendants().OfType<TextBox>().First(box=>box.Watermark=="过滤器链接或 ID，例如 96003");
        reference.Text=Island.App.Providers.JiraClient.Site+"/issues/?filter=96003";
        Click(_body,"从链接 / ID 导入");await Task.Delay(40);
        if(detailRequests!=2||editor.Text!=jql)throw new Exception("Filter URL import failed");
        reference.Text="96004";Click(_body,"从链接 / ID 导入");await Task.Delay(40);
        if(editor.Text!=jql||!_body.GetVisualDescendants().OfType<TextBlock>().Any(block=>block.Text?.Contains("没有查看权限")==true))throw new Exception("Missing filter overwrote query or lacked a local error message");
        emptyFavorites=true;Click(_body,"读取收藏过滤器");await Task.Delay(40);
        if(! _body.GetVisualDescendants().OfType<TextBlock>().Any(block=>block.Text?.Contains("没有收藏过滤器")==true))throw new Exception("Empty favorites had no helpful fallback");

        OpenSettings("基础配置");await Task.Delay(40);_settingsBody.Children.Clear();RenderHoursQueryEditor(()=>client);_settingsWindow!.UpdateLayout();
        var target=_settingsBody.GetVisualDescendants().OfType<ComboBox>().First(box=>box.ItemsSource is Island.App.Providers.JiraHourMetric[]);
        var editors=_settingsBody.GetVisualDescendants().OfType<TextBox>().Where(box=>box.AcceptsReturn).ToArray();
        string? originalPlanned=editors[0].Text;
        target.SelectedIndex=1;
        var settingsReference=_settingsBody.GetVisualDescendants().OfType<TextBox>().First(box=>box.Watermark=="过滤器链接或 ID，例如 96003");
        settingsReference.Text="96003";Click(_settingsBody,"从链接 / ID 导入");await Task.Delay(40);
        editors=_settingsBody.GetVisualDescendants().OfType<TextBox>().Where(box=>box.AcceptsReturn).ToArray();
        if(editors[0].Text!=originalPlanned||editors[1].Text!=jql)throw new Exception("Completed filter import changed the planned query");
        target.SelectedIndex=0;Click(_settingsBody,"从链接 / ID 导入");await Task.Delay(40);
        editors=_settingsBody.GetVisualDescendants().OfType<TextBox>().Where(box=>box.AcceptsReturn).ToArray();
        if(editors[0].Text!=jql)throw new Exception("Planned filter import failed");
        pending=new(TaskCreationOptions.RunContinuationsAsynchronously);
        editors[1].Text="keep completed draft";
        Click(_settingsBody,"从链接 / ID 导入");target.SelectedIndex=1;
        pending.SetResult(Detail());await Task.Delay(80);pending=null;
        editors=_settingsBody.GetVisualDescendants().OfType<TextBox>().Where(box=>box.AcceptsReturn).ToArray();
        if(editors[0].Text!=jql||editors[1].Text!="keep completed draft")throw new Exception("Import destination changed while loading");
        target.SelectedIndex=0;
        if(Island.Mac.JiraQueryStore.Hours(credentials.Username).Key!=Island.App.Providers.JiraHoursQuery.Default.Key)throw new Exception("Import saved hours without confirmation");
        _settingsWindow.UpdateLayout();using(var bitmap=new RenderTargetBitmap(new PixelSize((int)_settingsWindow.Width,(int)_settingsWindow.Height),new Vector(96,96)))
        {bitmap.Render((Visual)_settingsWindow.Content!);bitmap.Save(Path.Combine(directory,"jira-hours-filter-import.png"));}

        pending=new(TaskCreationOptions.RunContinuationsAsynchronously);
        settingsReference.Text="96003";Click(_settingsBody,"从链接 / ID 导入");
        editors[0].Text="keep this draft";_jiraCredentials=credentials with{Username="another-user"};
        pending.SetResult(Detail());await Task.Delay(80);pending=null;
        if(editors[0].Text!="keep this draft"||!_settingsBody.GetVisualDescendants().OfType<TextBlock>().Any(block=>block.Text?.Contains("账号已切换")==true))throw new Exception("Filter response crossed Jira accounts");
        _jiraCredentials=credentials;
        Click(_settingsBody,"新增统计项");await Task.Delay(40);
        editors=_settingsBody.GetVisualDescendants().OfType<TextBox>().Where(box=>box.AcceptsReturn).ToArray();
        if(editors.Length!=5)throw new Exception("Metric add failed");
        editors[4].Text=jql;
        var names=_settingsBody.GetVisualDescendants().OfType<TextBox>().Where(box=>box.Watermark=="统计名称").ToArray();
        names[4].Text="本月任务数";
        var fields=_settingsBody.GetVisualDescendants().OfType<ComboBox>().Where(box=>ReferenceEquals(box.ItemsSource,Island.App.Providers.JiraHourMetric.FieldNames)).ToArray();
        fields[4].SelectedIndex=3;
        _settingsBody.GetVisualDescendants().OfType<Button>().First(button=>Equals(button.Content,"上移")&&button.IsEnabled).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));await Task.Delay(40);
        // The first enabled up button moves row two above row one; keep all drafts intact.
        editors=_settingsBody.GetVisualDescendants().OfType<TextBox>().Where(box=>box.AcceptsReturn).ToArray();
        editors[0].Text=jql;editors[1].Text=jql;
        Click(_settingsBody,"验证并保存查询");await Task.Delay(80);
        var saved=Island.Mac.JiraQueryStore.Hours(credentials.Username);
        if(saved.Items?.Length!=5||saved.Items[4].Name!="本月任务数"||saved.Items[4].Field!="count")throw new Exception("Custom metric save failed");
        _settingsWindow.UpdateLayout();using(var bitmap=new RenderTargetBitmap(new PixelSize((int)_settingsWindow.Width,(int)_settingsWindow.Height),new Vector(96,96)))
        {bitmap.Render((Visual)_settingsWindow.Content!);bitmap.Save(Path.Combine(directory,"jira-custom-metrics.png"));}
        for(int i=0;i<5;i++){Click(_settingsBody,"删除统计项");await Task.Delay(20);}
        Click(_settingsBody,"验证并保存查询");await Task.Delay(40);
        if(Island.Mac.JiraQueryStore.Hours(credentials.Username).Items?.Length!=0||CompactPresentation(DateTime.Now).Caption.Contains("同步"))throw new Exception("Deleting all metrics did not persist or restore clock");
        _settingsWindow.Close();_jiraCredentials=null;
        Console.WriteLine("PASS Jira favorites, link/ID import, repeated clicks, errors preserving drafts, stable hour targets, no automatic save, account isolation");
    }

    private sealed class FilterPreviewHandler(Func<HttpRequestMessage,Task<HttpResponseMessage>> respond):HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken)=>respond(request);
    }

    private async Task CheckCompactDisplay(string directory)
    {
        _jiraCredentials=new Island.App.Providers.JiraCredentials("display-preview","test-only");
        _jiraHoursQuery=Island.App.Providers.JiraHoursQuery.Default with{Items=Island.App.Providers.JiraHoursQuery.Default.Items!
            .Select(item=>item with{Name=item.Name+"（本月项目统计结果）"}).ToArray()};
        _jiraDisplay=new();JiraQueryStore.SaveDisplay(_jiraCredentials.Username,_jiraDisplay);
        JiraQueryStore.SaveHours(_jiraCredentials.Username,_jiraHoursQuery);
        var key=_jiraHoursQuery.Key;
        var totals=_jiraHoursQuery.Items!.Select((item,index)=>new Island.App.Providers.JiraMetricTotal(item.Id,item.Name,index+1,3,"h",true)).ToArray();
        _jiraCompact=new(_jiraCredentials.Username,new DateOnly(DateTime.Now.Year,DateTime.Now.Month,1),0,0,0,0,0,DateTimeOffset.Now,key,totals);
        ShowCompact();await Task.Delay(60);UpdateLayout();
        if (_root.Child != _metricStrip || _metricStrip.Children.Count != 4 || _metricStrip.DesiredSize.Height > Height || Width > 340)
            throw new Exception("Four icon metrics must fit in the compact strip without the long names");
        MetricIcon[] expected = [new(MetricSymbol.Design,MetricBadge.Completed),new(MetricSymbol.Design,MetricBadge.Planned),
            new(MetricSymbol.Development,MetricBadge.Completed),new(MetricSymbol.Development,MetricBadge.Planned)];
        if (!_renderedChips.Select(c => c.Icon).SequenceEqual(expected)
            || _metricStrip.Children.Where((c,i) => !Equals(ToolTip.GetTip(c),_renderedChips[i].Caption)
                || Avalonia.Automation.AutomationProperties.GetName(c) != _renderedChips[i].Caption).Any())
            throw new Exception("Metric glyph, tooltip or accessibility label mismatch");
        if (IconFor(_jiraHoursQuery.Items![0] with {Jql="project = OTHER"}).Badge!=MetricBadge.Completed ||
            IconFor(new("custom-id","已完成设计工时","project = OTHER","customfield_10300")).Badge!=MetricBadge.Completed ||
            IconFor(new("custom-id","自定义","project = OTHER","customfield_10110"),"completed").Badge!=MetricBadge.Completed)
            throw new Exception("Completed icon changed after editing JQL or a manual icon choice was ignored");
        var originalChip = _metricStrip.Children[0];UpdateSummary();
        if (_metricStrip.Children[0] != originalChip) throw new Exception("Unchanged refresh replaced hovered metrics");
        using(var bitmap=new RenderTargetBitmap(new PixelSize((int)Width,(int)Height),new Vector(96,96)))
        {bitmap.Render(_root);bitmap.Save(Path.Combine(directory,"compact-all-four.png"));}
        OpenSettings("基础配置");await Task.Delay(50);_settingsBody.Children.Clear();
        int queries=0;RenderHoursQueryEditor(()=>{queries++;throw new Exception("Display settings must not query Jira");});_settingsWindow!.UpdateLayout();
        var badgePicker=_settingsBody.GetVisualDescendants().OfType<ComboBox>().First(box=>ReferenceEquals(box.ItemsSource,JiraCompactDisplay.BadgeNames));
        badgePicker.SelectedIndex=1;
        if(_renderedChips[0].Icon.Badge!=MetricBadge.Planned || JiraQueryStore.Display(_jiraCredentials.Username).Badge(totals[0].Id)!="planned" || queries!=0 || _jiraHoursQuery.Key!=key)
            throw new Exception("Manual icon choice was not saved independently of the query");
        badgePicker.SelectedIndex=0;
        var checks=_settingsBody.GetVisualDescendants().OfType<CheckBox>().Where(box=>Equals(box.Content,"收起时展示")).ToArray();
        var draft=_settingsBody.GetVisualDescendants().OfType<TextBox>().First(box=>box.AcceptsReturn);draft.Text="unsaved query draft";
        checks[1].IsChecked=false;
        if(_metricStrip.Children.Count!=3||_summary.Text!.Contains(totals[1].Name)||!_summary.Text.Contains(totals[0].Name)||queries!=0||_jiraHoursQuery.Key!=key||_jiraCompact.QueryKey!=key)
            throw new Exception("Visibility switch did not update immediately or invalidated query/cache");
        if(draft.Text!="unsaved query draft"||JiraQueryStore.Hours(_jiraCredentials.Username).Key!=key||JiraQueryStore.Display(_jiraCredentials.Username).IsVisible(totals[1].Id,true))
            throw new Exception("Visibility changed query drafts or was not persisted");
        foreach(var check in checks)check.IsChecked=false;
        if(_root.Child!=_summary||_summary.Text!.Contains("工时")||_summary.Text.Contains("同步"))throw new Exception("Hiding all metrics did not restore clock");
        foreach(var check in checks)check.IsChecked=true;
        var mode=_settingsBody.GetVisualDescendants().OfType<ComboBox>().First(box=>box.ItemsSource is string[] labels&&labels.Contains("同时展示所有勾选项"));
        mode.SelectedIndex=1;
        if(_metricStrip.Children.Count!=2||_summary.Text!.Split(" · ").Length!=2||!JiraQueryStore.Display(_jiraCredentials.Username).Rotate||queries!=0)throw new Exception("Optional two-item rotation did not apply immediately");
        mode.SelectedIndex=0;
        if(_metricStrip.Children.Count!=4||totals.Any(item=>!_summary.Text!.Contains(item.Name)))throw new Exception("All-item mode did not restore four metrics");
        _settingsWindow.Close();_jiraCredentials=null;_jiraCompact=null;_jiraHoursQuery=Island.App.Providers.JiraHoursQuery.Default;_jiraDisplay=new();ShowCompact();
        Console.WriteLine("PASS all-four compact display, wrapping, instant per-item visibility, no query/draft/cache changes, persistence, optional rotation and clock fallback");
    }

}
