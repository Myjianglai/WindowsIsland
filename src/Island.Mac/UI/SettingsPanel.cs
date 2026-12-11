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
        if (!_expanded) Topmost = _prefs.CompactTopmost;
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
                AddSettingsNote("自定义颜色、透明度和材质仍待移植。");
                break;
            case "收起样式":
                SettingsSection("岛体外观");
                AddSettingsChoice("停靠边缘", new[]{"顶部","底部","左侧","右侧"}, _prefs.Edge, value => { _prefs=_prefs with{Edge=value};ClearWindowPlacement();SavePreferences(); });
                AddSettingsChoice("收起形态", new[]{"刘海","胶囊","指示条"}, _prefs.Shape, value => { _prefs=_prefs with{Shape=value};SavePreferences(); });
                AddSettingsSlider("大小（%）",80,140,_prefs.Scale,value=>{_prefs=_prefs with{Scale=value};SavePreferences();},10);
                SettingsSection("显示内容");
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
                AddSettingsNote("指定显示器绑定尚未移植。");
                break;
            case "窗口行为":
                SettingsSection("窗口");
                AddSettingsToggle("收起时置顶",_prefs.CompactTopmost,value=>{_prefs=_prefs with{CompactTopmost=value};SavePreferences();});
                AddSettingsNote("收起态按住拖动，双击展开；展开态拖动空白区域移动，双击空白区域或点击窗口外收起。连续悬停收起态2秒也可展开，移开取消计时；移出展开窗口不会收起。");
                AddSettingsNote("全屏隐藏、最大化避让、OLED 像素偏移与任务栏覆盖仍待适配。");
                break;
            case "数据源": RenderSourceSettings(); break;
            case "展开外观":
            {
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
                AddSettingsToggle("记录图片、文件和富文本（本次运行）", _richClipboard, enabled =>
                {
                    LocalDataStore.WriteProtected("rich-clipboard.json", enabled);
                    _richClipboard = enabled;
                    _richClipboardChange = -1;
                    RefreshAgentHotKeys();
                    if (!enabled) _richHistory.Clear();
                    if (_page == "剪贴板") ShowClipboard();
                });
                AddSettingsNote("图片、文件和富文本最多保留 10 条，不写入磁盘。启用历史后可用 Control+Option+V 打开剪贴板。");break;
            }
            case "AI 提醒":RenderAgentReminderSettings();break;
            case "AI 额度":
                SettingsSection("额度数据");AddSettingsRow("Codex / Claude 官方数据",Button("打开 AI 额度",()=>Reveal("AI 额度")));
                AddSettingsNote("当前可读取 Codex CLI 和 Claude 状态文件。阈值及重置提醒可在「AI 提醒」配置。额度页支持添加多个 Codex / Claude 账号及手动记录 WorkBuddy 积分。可单次查询 DeepSeek 余额。附加 Codex / Claude 账号刷新后显示额度环。");break;
            case "显示与设备":
                SettingsSection("设备电量");AddSettingsRow("本机与蓝牙设备电量",Button("查看设备",()=>Reveal("设备")));
                AddSettingsNote("可读取 Game Controller 框架上报的手柄电量。设备勾选、低电量阈值和 HID++ 接收器仍待适配。");break;
            case "版本与更新": RenderMacUpdateSettings(); break;
            case "问题反馈": RenderFeedbackSettings(); break;
        }
        _settingsBody.Children.Add(_settingsFeedback);
        ApplySettingsRowStyles();
    }

    private void RenderCalendarSettings()
    {
        var name=new TextBox {Watermark="日历名称"};var url=new TextBox {Watermark="https:// 或 webcal:// 日历订阅地址"};
        var reminders=new CheckBox {Content="日程开始前提醒",IsChecked=CalendarStore.Options.Reminders};
        var lead=new NumericUpDown{Minimum=0,Maximum=120,Value=CalendarStore.Options.LeadMinutes,Width=100};
        _settingsBody.Children.Add(Card(new StackPanel{Spacing=6,Children={name,url,ActionButton("添加订阅",async()=>{await CalendarStore.AddAsync(string.IsNullOrWhiteSpace(name.Text)?"订阅日历":name.Text.Trim(),url.Text?.Trim()??"");RenderSettings("日历");}),
            ActionButton("导入本地 ICS",async()=>{var files=await _settingsWindow!.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {FileTypeFilter=[new FilePickerFileType("日历"){Patterns=["*.ics"]}]});if(files.FirstOrDefault()?.TryGetLocalPath() is{}path){await CalendarStore.AddAsync(Path.GetFileNameWithoutExtension(path),path,local:true);RenderSettings("日历");}})}}));
        _settingsBody.Children.Add(Card(new StackPanel{Spacing=7,Children={reminders,SettingRow("提前分钟数",lead),Primary("保存提醒设置",()=>{CalendarStore.Save(CalendarStore.Options with{Reminders=reminders.IsChecked==true,LeadMinutes=(int)(lead.Value??5)});SettingsFeedback("已保存");})}}));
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
        AddSettingsChoice("每周起始日", ["周一", "周日"], options.FirstDay == 2 ? "周日" : "周一",
            value => SaveCalendarOption(CalendarStore.Options with { FirstDay = value == "周日" ? 2 : 1 }));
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

        foreach(var source in CalendarStore.Sources)
            _settingsBody.Children.Add(Card(SettingRow(source.Name,Flat("移除",()=>{CalendarStore.Save(CalendarStore.Options with{Sources=CalendarStore.Sources.Where(item=>item.Id!=source.Id).ToArray()});RenderSettings("日历");})),outline:true));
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
        var host=new TextBox{Watermark="IMAP 服务器（TLS 993）",Text=_mail?.Host};var address=new TextBox{Watermark="邮箱地址",Text=_mail?.Address};var password=new TextBox{Watermark="邮箱授权码",PasswordChar='●'};
        _settingsBody.Children.Add(Card(new StackPanel{Spacing=7,Children={Text("邮箱数据源",16),host,address,password,Muted("授权码只用于本次运行，不写入配置文件。"),
            ActionButton("连接邮箱",async()=>{if(host.Text?.Trim() is not{Length:>0}server||address.Text?.Trim() is not{Length:>0}email||password.Text is not{Length:>0}secret)throw new ArgumentException("请填写服务器、邮箱和授权码。");
                var previous=_mail;_mail=(server,email,secret);try{await CheckMail();password.Text="";SettingsFeedback("邮箱已连接");}catch{_mail=previous;throw;}}),
            Flat("断开邮箱",()=>{_mail=null;_messages=[];SettingsFeedback("已断开邮箱");})}}));
    }
}
