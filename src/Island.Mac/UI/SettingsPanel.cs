using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Island.App.Persistence;
using Island.App.Providers;
using static Island.Core.SettingsIconPaths;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private StackPanel _settingsBody = new() { Spacing = 9 };
    private string _settingsSection = "常规";
    private JiraCredentials? _jiraCredentials;
    private TextBlock? _settingsFeedback;

    private void ShowSettings() { SelectPage("首页"); OpenSettings(); }
    private void OpenSettings() => OpenSettings("常规");
    private void OpenSettings(string section)
    {
        section = CanonicalSettingsSection(section);
        if (_settingsWindow is not null) { RenderSettings(section); _settingsWindow.Activate(); return; }
        BuildSettingsWindow(section);
    }

    private void SettingsFeedback(string message) { if(_settingsFeedback is not null) _settingsFeedback.Text=message; }
    private void SavePreferences()
    {
        LocalDataStore.WriteProtected("preferences.json",_prefs);ApplyTheme();ApplySettingsPalette();BuildNavigation();
        Topmost = _expanded ? _prefs.ExpandedTopmost : _prefs.CompactTopmost;
        if(_expanded)ResizeExpanded();else UpdateSummary();SettingsFeedback("已保存并应用");
    }
    private static Control SettingRow(string name,Control control)
    {
        var grid=new Grid { ColumnDefinitions=new ColumnDefinitions("*,Auto"),Margin=new Thickness(0,4) };
        grid.Children.Add(Text(name));Grid.SetColumn(control,1);grid.Children.Add(control);return grid;
    }
    private void RenderSettings(string section)
    {
        section = CanonicalSettingsSection(section);
        _settingsSection=section;_settingsBody.Children.Clear();
        UpdateSettingsHeading(section);
        _settingsFeedback=Muted("");
        switch(section)
        {
            case "概览": RenderSettingsOverview(); break;
            case "常规":
                SettingsSection("应用");
                AddSettingsRow("关闭程序", Button("退出灵动岛", () => (Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.Shutdown()));
                if (_previewMode || !MacLoginItem.Available)
                    AddSettingsNote("登录自启需从打包的 Island.app 设置。");
                else
                {
                    var loginStatus = Muted(MacLoginItem.Status());
                    AddSettingsRow("登录时启动", Row(loginStatus,
                        ActionButton("启用", () => { MacLoginItem.SetEnabled(true); loginStatus.Text = MacLoginItem.Status(); return Task.CompletedTask; }),
                        ActionButton("关闭", () => { MacLoginItem.SetEnabled(false); loginStatus.Text = MacLoginItem.Status(); return Task.CompletedTask; })));
                }
                break;
            case "外观":
                SettingsSection("主题");
                AddSettingsChoice("配色方案", new[]{"经典黑","奶油","浅色"}, _prefs.Light ? "浅色" : _prefs.Skin,
                    value => { _prefs = _prefs with { Skin = value, Light = false }; SavePreferences(); });
                AddSettingsChoice("背景材质", ["纯色", "磨砂", "透明"], _prefs.Material,
                    value => { _prefs = _prefs with { Material = value }; SavePreferences(); });
                AddSettingsSlider("不透明度（%）", 40, 100, _prefs.Transparency, value => { _prefs = _prefs with { Transparency = value }; SavePreferences(); });
                var accent = new TextBox { Watermark = "跟随主题，例如 #54BDEB", Text = _prefs.Accent, Width = 210 };
                AddSettingsRow("强调色", Row(accent, Button("应用", () =>
                {
                    string? code = accent.Text?.Trim();
                    if (!string.IsNullOrEmpty(code) && !Color.TryParse(code, out _)) { SettingsFeedback("颜色格式不正确"); return; }
                    _prefs = _prefs with { Accent = code };
                    SavePreferences();
                })));
                break;
            case "收起样式":
                SettingsSection("岛体外观");
                AddSettingsChoice("停靠边缘", new[]{"顶部","底部","左侧","右侧"}, _prefs.Edge, value => { _prefs=_prefs with{Edge=value};ClearWindowPlacement();SavePreferences(); });
                AddSettingsChoice("收起形态", new[]{"刘海","胶囊","指示条"}, _prefs.Shape, value => { _prefs=_prefs with{Shape=value};SavePreferences(); });
                AddSettingsSlider("大小（%）",80,140,_prefs.Scale,value=>{_prefs=_prefs with{Scale=value};SavePreferences();},10);
                AddSettingsToggle("极简模式", _prefs.Minimal, enabled => { _prefs = _prefs with { Minimal = enabled }; SavePreferences(); });
                AddSettingsSlider("固定宽度（0 自适应）", 0, 1000, _prefs.CompactWidth, value => { _prefs = _prefs with { CompactWidth = value }; SavePreferences(); }, 50);
                AddSettingsSlider("最小高度", 24, 90, _prefs.CompactHeight, value => { _prefs = _prefs with { CompactHeight = value }; SavePreferences(); });
                SettingsSection("显示内容");
                WidgetSettings();
                AddSettingsToggle("Jira 月度工时（三段式）", ShowJiraSettlement, enabled =>
                {
                    _prefs = _prefs with { CompactJiraSettlement = enabled };
                    _jiraSyncError = null;
                    _nextJiraRefresh = DateTimeOffset.MinValue;
                    SavePreferences();
                    if (!_previewMode) _ = RefreshJiraCompact(force: true);
                });
                break;
            case "显示器与时钟":
                SettingsSection("时钟");
                AddSettingsToggle("使用 24 小时制",_prefs.Use24Hour,value=>{_prefs=_prefs with{Use24Hour=value};SavePreferences();});
                SettingsSection("音乐");
                AddSettingsChoice("音乐预览文字", ["不显示文字", "歌名", "当前歌词"], _prefs.MusicPreview, value =>
                { _prefs = _prefs with { MusicPreview = value }; SavePreferences(); });
                AddSettingsToggle("显示专辑封面", _prefs.Cover, enabled => { _prefs = _prefs with { Cover = enabled }; SavePreferences(); });
                AddSettingsToggle("显示律动条", _prefs.Rhythm, enabled => { _prefs = _prefs with { Rhythm = enabled }; SavePreferences(); });
                AddSettingsChoice("播放器", MusicPlayers, MusicPlayers[_neteaseSelected ? 1 : 0], value =>
                {
                    SetMusicPlayer(value == MusicPlayers[1]);
                    if (_page == "音乐") ShowMusic();
                });
                AddSettingsRow("网易云音乐", ActionButton("打开客户端",
                    () => MacServices.OpenChat("com.netease.163music", "网易云音乐")));
                AddSettingsNote("在网易云设置中启用全局快捷键：⌘⌥P 播放或暂停，⌘⌥← / → 切歌。控制时需要 macOS 辅助功能及自动化授权。");
                AddSettingsToggle("联网匹配歌词（Apple Music / Spotify）", _onlineLyrics, value =>
                {
                    SetOnlineLyrics(value);
                    if (_page == "音乐") ShowMusic();
                });
                AddSettingsNote("本地歌词优先。启用后，未找到本地歌词时会把曲名和歌手发送给网易云，未匹配时再查询 LRCLIB。");
                SettingsSection("本地歌词");
                var lyricsFolder=new TextBox{Text=_prefs.Lyrics,Watermark="本地 LRC 歌词目录",Width=280};
                AddSettingsRow("本地歌词目录",lyricsFolder);
                _settingsBody.Children.Add(Button("保存歌词目录",()=>{_prefs=_prefs with{Lyrics=lyricsFolder.Text?.Trim()??""};SavePreferences();}));
                string[] monitors = ["自动", .. Screens.All.Select((screen, index) => $"{index + 1} · {screen.Bounds.Width} × {screen.Bounds.Height}")];
                AddSettingsChoice("指定显示器", monitors, monitors.ElementAtOrDefault(_prefs.ScreenIndex + 1) ?? monitors[0],
                    value => { _prefs = _prefs with { ScreenIndex = Array.IndexOf(monitors, value) - 1 }; ClearWindowPlacement(); SavePreferences(); });
                AddSettingsToggle("显示收起时钟", _prefs.Clock, value => { _prefs = _prefs with { Clock = value }; SavePreferences(); });
                break;
            case "窗口行为":
                SettingsSection("窗口");
                AddSettingsToggle("全屏应用覆盖时隐藏", _prefs.HideFullscreen, enabled => { _prefs = _prefs with { HideFullscreen = enabled }; SavePreferences(); });
                AddSettingsToggle("最大化时收成指示条", _prefs.MinimizeMaximized, enabled => { _prefs = _prefs with { MinimizeMaximized = enabled }; SavePreferences(); });
                var avoid = new TextBox { Text = _prefs.AvoidApps, Watermark = "应用进程名，用逗号分隔", Width = 220 };
                AddSettingsRow("自动避让应用", Row(avoid, Flat("保存", () => { _prefs = _prefs with { AvoidApps = avoid.Text ?? "" }; SavePreferences(); })));
                AddSettingsToggle("展开时置顶", _prefs.ExpandedTopmost, enabled => { _prefs = _prefs with { ExpandedTopmost = enabled }; SavePreferences(); });
                AddSettingsToggle("收起时置顶",_prefs.CompactTopmost,value=>{_prefs=_prefs with{CompactTopmost=value};SavePreferences();});
                AddSettingsToggle("失去焦点时收起", _prefs.CollapseOnBlur, value => { _prefs = _prefs with { CollapseOnBlur = value }; SavePreferences(); });
                AddSettingsSlider("悬停展开秒数（0 关闭）", 0, 10, _prefs.HoverSeconds, value => { _prefs = _prefs with { HoverSeconds = value }; SavePreferences(); });
                AddSettingsToggle("OLED 像素偏移", _prefs.PixelShift, value => { _prefs = _prefs with { PixelShift = value }; SavePreferences(); });
                break;
            case "数据源": RenderSourceSettings(); break;
            case "展开外观":
            {
                AddSettingsChoice("每次打开时显示", ["上次页面", .. Modules.Select(item => item.Name)], _prefs.StartPage ?? "上次页面",
                    value => { _prefs = _prefs with { StartPage = value == "上次页面" ? null : value }; SavePreferences(); });
                AddSettingsToggle("右键点击空白处打开设置", _prefs.RightClickSettings, enabled => { _prefs = _prefs with { RightClickSettings = enabled }; SavePreferences(); });
                AddSettingsToggle("滚轮切换页面", _prefs.WheelPages, enabled => { _prefs = _prefs with { WheelPages = enabled }; SavePreferences(); });
                _settingsBody.Children.Add(Muted("勾选功能页，使用上下箭头调整图标导航顺序。"));
                var selected=(_prefs.Pages ?? Modules.Where(module=>module.Name!="小红书").Select(module=>module.Name).ToArray()).ToList();
                foreach(var module in Modules.OrderBy(module=>{int i=selected.IndexOf(module.Name);return i<0?999:i;}))
                {
                    var check=new ToggleSwitch {IsChecked=selected.Contains(module.Name),OnContent=null,OffContent=null};
                    check.IsCheckedChanged+=(_,_)=>{if(check.IsChecked==true){if(!selected.Contains(module.Name))selected.Add(module.Name);}else selected.Remove(module.Name);_prefs=_prefs with{Pages=selected.ToArray()};SavePreferences();};
                    void Move(int delta){int index=selected.IndexOf(module.Name);int next=index+delta;if(index<0||next<0||next>=selected.Count)return;(selected[index],selected[next])=(selected[next],selected[index]);_prefs=_prefs with{Pages=selected.ToArray()};SavePreferences();RenderSettings(section);}
                    AddSettingsRow(module.Name,Row(check,Flat("↑",()=>Move(-1)),Flat("↓",()=>Move(1))));
                }
                break;
            }
            case "待办":
                SettingsSection("待办管理");
                AddSettingsToggle("启用待办",_prefs.TodoEnabled,value=>
                {
                    if(!value && !_todo.StopTimers(DateTimeOffset.Now)) { SettingsFeedback("无法保存工时，待办未关闭");RenderSettings("待办");return; }
                    _prefs=_prefs with{TodoEnabled=value};SavePreferences();
                    if(_page=="待办")ShowTodo();else if(_page=="日历")ShowCalendar();
                });
                SettingsSection("任务");
                AddSettingsToggle("未完成任务顺延至今天",_prefs.CarryTodo,value=>{_prefs=_prefs with{CarryTodo=value};SavePreferences();});
                AddSettingsToggle("番茄钟到点提醒",_prefs.Pomodoro,value=>{_prefs=_prefs with{Pomodoro=value};SavePreferences();});
                AddSettingsSlider("番茄钟时长（分钟）",1,180,_prefs.PomodoroMinutes,value=>{_prefs=_prefs with{PomodoroMinutes=value};SavePreferences();});
                break;
            case "日历": RenderCalendarSettings();break;
            case "基础配置": RenderJiraSettings();break;
            case "建单":
                SettingsSection("创建任务");AddSettingsRow("创建开发任务或子任务",Button("打开建单",()=>{Reveal("Jira");}));
                RenderJiraCreateSettings();break;
            case "任务列表":
                SettingsSection("查询任务");AddSettingsRow("查询、加入待办与计算本月工时",Button("打开任务列表",()=>{Reveal("Jira 任务");}));
                RenderJiraFilterSettings();break;
            case "消息": RenderMailSettings();break;
            case "AI 会话": RenderAgentSettings();break;
            case "剪贴板与文件":
            {
                SettingsSection("剪贴板历史");
                AddSettingsToggle("记录文本剪贴板历史",_prefs.Clipboard,value=>{_prefs=_prefs with{Clipboard=value};SavePreferences();RefreshAgentHotKeys();});
                AddSettingsSlider("未固定历史条数",5,100,_prefs.ClipboardLimit,value=>{_prefs=_prefs with{ClipboardLimit=value};SavePreferences();});
                AddSettingsToggle("记录图片、文件和富文本", _richClipboard, enabled =>
                {
                    LocalDataStore.WriteProtected("rich-clipboard.json", enabled);
                    _richClipboard = enabled;
                    _richClipboardChange = -1;
                    RefreshAgentHotKeys();
                    if (!enabled) { _richHistory.Clear(); SaveRich(); }
                    if (_page == "剪贴板") ShowClipboard();
                });
                ClipboardPreferences();
                break;
            }
            case "AI 提醒":RenderAgentReminderSettings();break;
            case "AI 额度":
                SettingsSection("额度显示");
                AddSettingsChoice("收起时配额环", ["单环", "多环"], _prefs.MultipleRings ? "多环" : "单环",
                    value => { _prefs = _prefs with { MultipleRings = value == "多环" }; SavePreferences(); });
                AddSettingsToggle("环内显示首字母", _prefs.RingInitial, enabled => { _prefs = _prefs with { RingInitial = enabled }; SavePreferences(); });
                AddSettingsChoice("展开页图表", ["进度条", "额度环"], _prefs.UseQuotaRing ? "额度环" : "进度条",
                    value => { _prefs = _prefs with { UseQuotaRing = value == "额度环" }; SavePreferences(); });
                AddSettingsChoice("显示已用或剩余", ["已用", "剩余"], _prefs.RemainingQuota ? "剩余" : "已用",
                    value => { _prefs = _prefs with { RemainingQuota = value == "剩余" }; SavePreferences(); });
                AddSettingsToggle("附加账号后台额度提醒", _prefs.WatchExtraQuota, enabled => { _prefs = _prefs with { WatchExtraQuota = enabled }; SavePreferences(); });
                SettingsSection("额度数据");AddSettingsRow("Codex / Claude 官方数据",Button("打开 AI 额度",()=>Reveal("AI 额度")));
                AddSettingsNote("当前可读取 Codex CLI 和 Claude 状态文件。阈值及重置提醒可在「AI 提醒」配置。额度页支持添加多个 Codex / Claude 账号及手动记录 WorkBuddy 积分。可单次查询 DeepSeek 余额。附加 Codex / Claude 账号刷新后显示额度环。");break;
            case "显示与设备":
                SettingsSection("设备电量");AddSettingsRow("本机与蓝牙设备电量",Button("查看设备",()=>Reveal("设备")));
                AddSettingsToggle("蓝牙设备", _prefs.ShowBluetooth, enabled => { _prefs = _prefs with { ShowBluetooth = enabled }; SavePreferences(); });
                AddSettingsToggle("读取罗技 Bolt / Unifying 接收器电量", _prefs.Logitech, enabled => { _prefs = _prefs with { Logitech = enabled }; SavePreferences(); });
                AddSettingsToggle("游戏手柄", _prefs.ShowControllers, enabled => { _prefs = _prefs with { ShowControllers = enabled }; SavePreferences(); });
                AddSettingsToggle("本机低电量提醒", _prefs.BatteryAlerts, enabled => { _prefs = _prefs with { BatteryAlerts = enabled }; SavePreferences(); });
                AddSettingsSlider("低电量阈值（%）", 5, 50, _prefs.LowBattery, value => { _prefs = _prefs with { LowBattery = value }; SavePreferences(); });
                break;
            case "版本与更新": RenderMacUpdateSettings(); break;
            case "问题反馈": RenderFeedbackSettings(); break;
        }
        _settingsBody.Children.Add(_settingsFeedback);
        ApplySettingsRowStyles();
    }

    private void RenderCalendarSettings()
    {
        SettingsSection("已添加的日历");
        AddSettingsRow("每 15 分钟自动同步", ActionButton("立即刷新", async () =>
        {
            await CalendarStore.RefreshAsync();
            RefreshCalendarPage();
            RenderSettings("日历");
        }));
        foreach (var source in CalendarStore.Sources)
        {
            void ChangeSource(bool remove)
            {
                CalendarStore.Save(CalendarStore.Options with { Sources = CalendarStore.Sources
                    .Where(item => !remove || item.Id != source.Id)
                    .Select(item => item.Id == source.Id ? item with { Hidden = !item.Hidden } : item).ToArray() });
                RenderSettings("日历");
                RefreshCalendarPage();
            }
            AddSettingsRow(source.Name + "\n" + CalendarStore.SyncStatus(source),
                Row(Flat(source.Hidden ? "显示" : "隐藏", () => ChangeSource(false)), Flat("移除", () => ChangeSource(true))));
        }
        SettingsSection("添加日历");
        var name=new TextBox {Watermark="日历名称"};var url=new TextBox {Watermark="https:// 或 webcal:// 日历订阅地址"};

        _settingsBody.Children.Add(Card(new StackPanel{Spacing=6,Children={name,url,ActionButton("添加订阅",async()=>{await CalendarStore.AddAsync(string.IsNullOrWhiteSpace(name.Text)?"订阅日历":name.Text.Trim(),url.Text?.Trim()??"");RenderSettings("日历");}),
            ActionButton("导入本地 ICS",async()=>{var files=await _settingsWindow!.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {FileTypeFilter=[new FilePickerFileType("日历"){Patterns=["*.ics"]}]});if(files.FirstOrDefault()?.TryGetLocalPath() is{}path){await CalendarStore.AddAsync(Path.GetFileNameWithoutExtension(path),path,local:true);RenderSettings("日历");}})}}));

        var regions = new (string Name, string Code)[]
        {
            ("中国", "cn_zh"), ("中国香港", "hk_zh"), ("中国台湾", "tw_zh"),
            ("美国", "us_en"), ("英国", "gb_en"), ("日本", "jp_ja"), ("韩国", "kr_ko"),
            ("新加坡", "sg_en"), ("加拿大", "ca_en"), ("澳大利亚", "au_en")
        };
        var region = new ComboBox { ItemsSource = regions.Select(item => item.Name).ToArray(), SelectedIndex = 0 };
        AddSettingsRow("国家／地区节假日", Row(region, ActionButton("订阅", async () =>
        {
            if (region.SelectedIndex < 0) return;
            var selected = regions[region.SelectedIndex];
            await CalendarStore.AddAsync(selected.Name + "节假日", $"https://calendars.icloud.com/holidays/{selected.Code}.ics");
            RenderSettings("日历");
            RefreshCalendarPage();
        })));

        void SaveCalendarOption(CalendarOptions options)
        {
            CalendarStore.Save(options);
            RefreshCalendarPage();
            SettingsFeedback("已保存");
        }
        var options = CalendarStore.Options;
        SettingsSection("日历显示");
        string[] views = ["近两日", "未来 7 天", "周视图"];
        AddSettingsChoice("默认日程视图", views, views[options.DefaultView], value =>
        {
            _calendarView = Array.IndexOf(views, value);
            _date = DateTime.Today;
            _calendarMonth = new(_date.Year, _date.Month, 1);
            SaveCalendarOption(CalendarStore.Options with { WeekView = _calendarView == 1, CalendarWeek = _calendarView == 2 });
        });
        string[] starts = ["默认", "周一", "周日"];
        AddSettingsChoice("每周起始日", starts, starts.ElementAtOrDefault(options.FirstDay) ?? starts[0],
            value => SaveCalendarOption(CalendarStore.Options with { FirstDay = Array.IndexOf(starts, value) }));
        AddSettingsToggle("中国大陆放假与调休标记", options.ChinaDays, value => SaveCalendarOption(CalendarStore.Options with { ChinaDays = value }));
        AddSettingsToggle("显示 ISO 周数", options.WeekNumbers,
            value => SaveCalendarOption(CalendarStore.Options with { WeekNumbers = value }));
        AddSettingsToggle("显示国际节日", options.International,
            value => SaveCalendarOption(CalendarStore.Options with { International = value }));
        AddSettingsToggle("折叠全天日程", options.FoldAllDay,
            value => SaveCalendarOption(CalendarStore.Options with { FoldAllDay = value }));
        AddSettingsToggle("隐藏已取消的日程", options.HideDeclined,
            value => SaveCalendarOption(CalendarStore.Options with { HideDeclined = value }));
        AddSettingsToggle("空闲日程不提醒", options.IgnoreFree,
            value => SaveCalendarOption(CalendarStore.Options with { IgnoreFree = value }));

        AddSettingsToggle("合并多来源重复日程", options.MergeDuplicates, value => SaveCalendarOption(CalendarStore.Options with { MergeDuplicates = value }));
        AddSettingsToggle("以时间开头的待办并入日程", options.IncludeTodos, value => SaveCalendarOption(CalendarStore.Options with { IncludeTodos = value }));
        SettingsSection("快捷键");
        AddShortcut(true);
        AddSettingsNote("加入正在进行或 15 分钟内开始的会议，推荐 ⌥⇧J。");
        SettingsSection("会前提醒");
        AddSettingsToggle("启用日程提醒", options.Reminders, value => SaveCalendarOption(CalendarStore.Options with { Reminders = value }));
        AddSettingsSlider("提前分钟数", 0, 60, options.LeadMinutes, value => SaveCalendarOption(CalendarStore.Options with { LeadMinutes = value }));
    }

    private void RenderJiraSettings()
    {
        var user=new TextBox{Text=_jiraCredentials?.Username??_jiraRememberedUsername};
        var password=new TextBox{PasswordChar='●'};
        var login = ActionButton("登录并记住账号",async()=>
        {
            if(string.IsNullOrWhiteSpace(user.Text)||string.IsNullOrEmpty(password.Text))throw new ArgumentException("请填写用户名和密码。");
            await SignInJira(new JiraCredentials(user.Text.Trim(),password.Text),remember:true);
            password.Text="";RenderSettings("基础配置");SettingsFeedback(_jiraCredentials is null ? "登录已失效，请重新登录。" : _jiraSyncError is null ? "账号已记住，工时每分钟自动同步。" : "账号已记住，工时暂未同步成功。");
        });
        var account = SettingsCard(new StackPanel { Spacing = 11, Children =
        {
            SettingsCardHeader("Jira 账号", JiraClient.Site, AccountIcon), SettingsField("用户名", user), SettingsField("密码", password),
            Row(login, ActionButton("刷新工时",()=>RefreshJiraCompact(force:true)), ActionButton("退出并忘记账号",SignOutJira)),
            Muted(_jiraCredentials is not null ? "账号已登录。凭据保存在 macOS 登录钥匙串。" : "登录后会在 macOS 登录钥匙串记住账号。",12)
        } });
        _settingsBody.Children.Add(SettingsCardPair(account, BuildSettlementSettings(), 720));
        int advancedStart=_settingsBody.Children.Count;
        AddSettingsNote("关闭三段式月度汇总后，收起态恢复这些自定义指标。");
        RenderHoursQueryEditor();
        var advanced=new StackPanel{Spacing=5};
        foreach(var child in _settingsBody.Children.Skip(advancedStart).ToArray())
        { _settingsBody.Children.Remove(child);advanced.Children.Add(child); }
        _settingsBody.Children.Add(SettingsCard(new Expander
        {
            Header = SettingsCardHeader("自定义收起指标", "关闭三段式月度工时后显示。", FilterIcon),
            Content = advanced, IsExpanded = !ShowJiraSettlement, HorizontalAlignment = HorizontalAlignment.Stretch
        }));
        if(_jiraCompact?.Matches(_jiraCredentials?.Username??"",DateTime.Now,_jiraHoursQuery.Key)==true)
            AddSettingsNote((_jiraCompact.Metrics is null?_jiraCompact.Caption(_completedBasis):_jiraCompact.MetricsCaption())+$" · 更新 {_jiraCompact.UpdatedAt:HH:mm:ss}");
        if(_jiraSyncError is { } error)AddSettingsNote(error);
    }

    private void RenderMailSettings()
    {
        SettingsSection("聊天提醒");
        AddSettingsNote("开启后读取所选应用的 Dock 角标变化，需要 macOS 辅助功能和自动化权限。");
        foreach (var (name, _) in ChatApps)
            AddSettingsToggle(name, _prefs.ChatAlerts?.Contains(name) == true, enabled =>
            {
                var selected = (_prefs.ChatAlerts ?? []).ToHashSet();
                if (enabled) selected.Add(name); else selected.Remove(name);
                _prefs = _prefs with { ChatAlerts = selected.ToArray() };
                _badges.Remove(name);
                SavePreferences();
            });
        SettingsSection("邮箱");
        var host=new TextBox{Watermark="IMAP 服务器（TLS 993）",Text=_mail?.Host};var address=new TextBox{Watermark="邮箱地址",Text=_mail?.Address};var password=new TextBox{Watermark="邮箱授权码",PasswordChar='●'};
        _settingsBody.Children.Add(Card(new StackPanel{Spacing=7,Children={Text("邮箱数据源",16),host,address,password,Muted("授权码只用于本次运行，不写入配置文件。"),
            ActionButton("连接邮箱",async()=>{if(host.Text?.Trim() is not{Length:>0}server||address.Text?.Trim() is not{Length:>0}email||password.Text is not{Length:>0}secret)throw new ArgumentException("请填写服务器、邮箱和授权码。");
                var previous=_mail;_mail=(server,email,secret);try{await CheckMail();password.Text="";SettingsFeedback("邮箱已连接");}catch{_mail=previous;throw;}}),
            Flat("断开邮箱",()=>{_mail=null;_messages=[];SettingsFeedback("已断开邮箱");})}}));
    }
}
