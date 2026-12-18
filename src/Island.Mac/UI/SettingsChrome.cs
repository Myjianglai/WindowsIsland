using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Island.Mac;

internal sealed record SettingsDestination(string Group,string Name,string Keywords,string Icon);

internal sealed partial class IslandWindow
{
    private static readonly SettingsDestination[] SettingsPages =
    [
        new("", "概览", "首页 功能 差异 支持", "首页"),
        new("基础", "常规", "开机 启动 退出", "系统"),
        new("基础", "主题与配色", "主题 配色 深色 浅色 奶油 透明度 材质 强调色", "音乐"),
        new("基础", "本地存储", "配置 迁移 清理 凭证", "设备"),
        new("基础", "收起样式", "刘海 胶囊 指示条 停靠 缩放 显示内容 时间 音乐预览 歌词 封面 律动条 尺寸与位置 宽度 高度 OLED 极简模式 Jira 配额环 电量 系统监控 待办提醒", "设备"),
        new("基础", "展开外观", "功能页 标签 顺序 工具 右键 滚轮", "首页"),
        new("基础", "显示器与时钟", "时间 24 歌词 屏幕", "系统"),
        new("基础", "展开与贴边", "展开 动效 贴边 游戏 节能 置顶 收起 延迟 保持 全屏 最大化 避让 悬停 OLED", "文件"),
        new("功能", "数据源", "音乐 系统 设备 剪贴板", "AI 额度"),
        new("功能", "待办", "任务 顺延 番茄钟 工时 提醒", "待办"),
        new("功能", "日历", "ICS 日程 订阅 提醒 快捷键 会议 节假日 调休 周视图", "日历"),
        new("功能", "消息", "微信 企业微信 QQ 邮箱 IMAP 飞书 钉钉 Telegram Discord WhatsApp Dock", "消息"),
        new("功能", "剪贴板与文件", "历史 固定 中转 收藏 快捷键 粘贴 图片 文件", "剪贴板"),
        new("功能", "显示与设备", "电池 电量 蓝牙 阈值 罗技 手柄 HID++", "设备"),
        new("AI Agent", "AI 报销", "发票 付款凭证 邮箱 扫描 存储", "AI 会话"),
        new("AI Agent", "AI 会话", "Codex Claude Agent 钩子 模型", "AI 会话"),
        new("AI Agent", "AI 提醒", "完成 等待 审批 声音", "消息"),
        new("AI Agent", "AI 额度", "配额 账户 DeepSeek WorkBuddy", "AI 额度"),
        new("Jira", "基础配置", "用户名 密码 登录 连接 工时 过滤器 导入 JQL Jira", "Jira"),
        new("Jira", "建单", "任务 创建 工单 字段 默认值 Jira", "Jira"),
        new("Jira", "任务列表", "查询 筛选 月工时 字段 Jira", "Jira 任务"),
        new("", "版本与更新", "版本 平台 支持 缺失 下载 更新", "系统"),
        new("", "问题反馈", "建议 Bug Issue GitHub GitLab", "消息")
    ];
    private readonly Dictionary<string,Button> _settingsNav = [];
    private readonly List<(StackPanel Group,StackPanel Items)> _settingsGroups = [];
    private TextBlock _settingsTitle = Text("",27),_settingsCrumb = Muted("",11);
    private TextBlock? _settingsEmpty;
    private TextBox? _settingsSearch;
    private ScrollViewer? _settingsScroll;

    private static string CanonicalSettingsSection(string section) => section switch
    {
        "外观"=>"主题与配色","窗口行为"=>"展开与贴边","收起外观"=>"收起样式", "待办与工时"=>"待办", "消息提醒"=>"消息", "版本与平台"=>"版本与更新", "Jira"=>"基础配置", _=>section
    };

    private void BuildSettingsWindow(string section)
    {
        _settingsBody=new StackPanel{Spacing=5};_settingsNav.Clear();_settingsGroups.Clear();
        var screen=Screens.Primary;
        var window=_settingsWindow=new Window{Title="灵动岛设置",Width=screen is null?1180:Math.Min(1180,screen.WorkingArea.Width/screen.Scaling-40),
            Height=screen is null?840:Math.Min(840,screen.WorkingArea.Height/screen.Scaling-40),MinWidth=800,MinHeight=560,WindowStartupLocation=WindowStartupLocation.CenterScreen};
        window.Classes.Add("settings");ApplySettingsPalette();
        Resource(window,Window.BackgroundProperty,"SettingsCanvas");
        var layout=new Grid{ColumnDefinitions=new ColumnDefinitions("224,*")};Resource(layout,Grid.BackgroundProperty,"SettingsCanvas");
        var sidebar=new DockPanel();Resource(sidebar,DockPanel.BackgroundProperty,"SettingsSidebar");
        var brand=Text("⚙  Island 设置",16);brand.FontWeight=FontWeight.SemiBold;brand.Margin=new Thickness(18,20,0,16);DockPanel.SetDock(brand,Dock.Top);sidebar.Children.Add(brand);
        _settingsSearch=new TextBox{Watermark="搜索设置",Margin=new Thickness(10,0,10,8),MinHeight=32,FontSize=12};
        Avalonia.Automation.AutomationProperties.SetName(_settingsSearch,"搜索设置");
        DockPanel.SetDock(_settingsSearch,Dock.Top);sidebar.Children.Add(_settingsSearch);
        var menu=new StackPanel{Spacing=4,Margin=new Thickness(9,0,10,10)};
        StackPanel target=menu;
        foreach(var groupName in new[]{"","基础","功能","AI Agent","Jira","footer"})
        {
            var pages = SettingsPages.Where(page => groupName == "footer" ? IsFooterPage(page.Name) :
                page.Group == groupName && !IsFooterPage(page.Name)).ToArray();
            if(pages.Length==0)continue;
            if(groupName.Length>0&&groupName!="footer")
            {
                target=new StackPanel{Spacing=2,Margin=new Thickness(14,4,0,8)};
                var items=target;
                var group=new StackPanel{Spacing=2,Margin=new Thickness(0,0,0,6)};
                var caption=new Grid{ColumnDefinitions=new ColumnDefinitions("*,Auto")};
                caption.Children.Add(Muted(groupName,12));
                var arrow=Muted("⌄",13);Grid.SetColumn(arrow,1);caption.Children.Add(arrow);
                var headingButton=Flat("",()=>{items.IsVisible=!items.IsVisible;arrow.Text=items.IsVisible?"⌄":"›";});
                headingButton.Content=caption;headingButton.HorizontalAlignment=HorizontalAlignment.Stretch;
                headingButton.HorizontalContentAlignment=HorizontalAlignment.Stretch;headingButton.Classes.Add("settingsNav");
                group.Children.Add(headingButton);group.Children.Add(items);
                menu.Children.Add(group);_settingsGroups.Add((group,items));
            }
            else target=menu;
            foreach(var page in pages)
            {
                var button=Flat("",()=>RenderSettings(page.Name));button.Classes.Add("settingsNav");
                button.HorizontalAlignment=HorizontalAlignment.Stretch;button.HorizontalContentAlignment=HorizontalAlignment.Left;
                var glyph=Modules.FirstOrDefault(module=>module.Name==page.Icon)?.Icon??Modules[0].Icon;
                button.Content=new StackPanel{Orientation=Orientation.Horizontal,Spacing=9,Children={DrawIcon(glyph),Text(page.Name,13)}};
                Avalonia.Automation.AutomationProperties.SetName(button,page.Name);
                target.Children.Add(button);_settingsNav[page.Name]=button;
            }
        }
        _settingsEmpty=Muted("没有匹配的设置",12);_settingsEmpty.Margin=new Thickness(8,15);_settingsEmpty.IsVisible=false;menu.Children.Add(_settingsEmpty);
        sidebar.Children.Add(new ScrollViewer{Content=menu});layout.Children.Add(sidebar);
        var main=new DockPanel();Grid.SetColumn(main,1);
        var heading=new StackPanel{Spacing=5,Margin=new Thickness(26,20,26,16)};
        _settingsCrumb=Muted("",11);_settingsTitle=Text("",27);_settingsTitle.FontWeight=FontWeight.SemiBold;
        heading.Children.Add(_settingsCrumb);heading.Children.Add(_settingsTitle);
        var headerBorder=new Border{Child=heading,BorderThickness=new Thickness(0,0,0,1)};Resource(headerBorder,Border.BorderBrushProperty,"SettingsRule");
        DockPanel.SetDock(headerBorder,Dock.Top);main.Children.Add(headerBorder);
        _settingsScroll=new ScrollViewer{Content=_settingsBody,Padding=new Thickness(26,22,26,24)};
        main.Children.Add(_settingsScroll);layout.Children.Add(main);window.Content=layout;
        var search=_settingsSearch;search.TextChanged+=(_,_)=>FilterSettings(search.Text??"");
        window.KeyDown+=(_,e)=>{if(e.Key==Key.F&&(e.KeyModifiers.HasFlag(KeyModifiers.Meta)||e.KeyModifiers.HasFlag(KeyModifiers.Control))){_settingsSearch.Focus();e.Handled=true;}};
        window.Closed+=(_,_)=>_settingsWindow=null;RenderSettings(section);window.Show();

        static bool IsFooterPage(string name) => name is "版本与更新" or "问题反馈";
    }

    private void FilterSettings(string query)
    {
        var words=query.Split(' ',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
        foreach(var page in SettingsPages)_settingsNav[page.Name].IsVisible=words.All(word=>($"{page.Group} {page.Name} {page.Keywords}").Contains(word,StringComparison.OrdinalIgnoreCase));
        if(_settingsEmpty is not null)_settingsEmpty.IsVisible=!_settingsNav.Values.Any(button=>button.IsVisible);
        foreach(var(group,items)in _settingsGroups){group.IsVisible=items.Children.Any(child=>child.IsVisible);if(words.Length>0)items.IsVisible=true;}
    }
    private void UpdateSettingsHeading(string section)
    {
        var page=SettingsPages.FirstOrDefault(item=>item.Name==section);
        _settingsTitle.Text=section;_settingsCrumb.Text="设置 / "+(string.IsNullOrEmpty(page?.Group)?section:page.Group);
        foreach(var(name,button)in _settingsNav)button.Classes.Set("selected",name==section);
        if(_settingsScroll is not null)_settingsScroll.Offset=default;
    }
    private void ApplySettingsPalette()
    {
        if(_settingsWindow is not{}window)return;
        bool light=_prefs.Light||_prefs.Skin is "浅色" or "奶油";
        string[] keys=["SettingsCanvas","SettingsSidebar","SettingsSurface","SettingsRule","SettingsInk","SettingsMuted","SettingsAccent","SettingsSelection"];
        string[] colors=light?["#F4F5F7","#EAEDF0","#FFFFFF","#CFD6DE","#202B36","#506373","#236A9C","#D6E8F5"]
            :["#111111","#202020","#1D1D1D","#333333","#E8EDF5","#A7B5C6","#83D6F5","#243B48"];
        for(int i=0;i<keys.Length;i++)window.Resources[keys[i]]=new SolidColorBrush(Color.Parse(colors[i]));
    }
    private void SettingsSection(string title)
    {
        var line=new Border{Child=new TextBlock{Text=title,FontSize=13,FontWeight=FontWeight.SemiBold},Padding=new Thickness(0,0,0,8),Margin=new Thickness(0,_settingsBody.Children.Count==0?0:24,0,0),BorderThickness=new Thickness(0,0,0,1)};
        Resource(line,Border.BorderBrushProperty,"SettingsRule");_settingsBody.Children.Add(line);
    }
    private void AddSettingsRow(string label,Control control)
    {
        var grid=new Grid{ColumnDefinitions=new ColumnDefinitions("*,Auto"),MinHeight=44};
        var name=Text(label,13);name.Margin=new Thickness(12,0);grid.Children.Add(name);control.VerticalAlignment=VerticalAlignment.Center;control.Margin=new Thickness(10,0,12,0);Grid.SetColumn(control,1);grid.Children.Add(control);
        var row=new Border{Child=grid,CornerRadius=new CornerRadius(7),BorderThickness=new Thickness(1)};Resource(row,Border.BackgroundProperty,"SettingsSurface");Resource(row,Border.BorderBrushProperty,"SettingsRule");_settingsBody.Children.Add(row);
    }
    private void AddSettingsToggle(string label,bool value,Action<bool> save)
    {
        var toggle=new ToggleSwitch{IsChecked=value,OnContent=null,OffContent=null};Avalonia.Automation.AutomationProperties.SetName(toggle,label);
        toggle.IsCheckedChanged+=(_,_)=>save(toggle.IsChecked==true);AddSettingsRow(label,toggle);
    }
    private void AddSettingsChoice(string label,string[] choices,string value,Action<string> save)
    {
        var select=new ComboBox{ItemsSource=choices,SelectedItem=value,MinWidth=170};select.SelectionChanged+=(_,_)=>{if(select.SelectedItem is string choice)save(choice);};AddSettingsRow(label,select);
    }
    private Slider AddSettingsSlider(string label,int minimum,int maximum,int value,Action<int> save,int step=1)
    {
        var slider=new Slider{Minimum=minimum,Maximum=maximum,Value=value,Width=210,TickFrequency=step,IsSnapToTickEnabled=true};
        var number=Muted(value.ToString(),11);number.Width=35;
        var control=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8,Children={number,slider}};
        slider.ValueChanged+=(_,_)=>{number.Text=((int)slider.Value).ToString();save((int)slider.Value);};AddSettingsRow(label,control);
        return slider;
    }
    private void AddSettingsNote(string message)=>_settingsBody.Children.Add(new TextBlock{Text=message,TextWrapping=TextWrapping.Wrap,FontSize=12,Classes={"muted"},Margin=new Thickness(0,8,0,2)});
    private void ApplySettingsRowStyles()
    {
        foreach(var card in _settingsBody.GetVisualDescendants().OfType<Border>().Where(item=>item.Classes.Contains("card")))card.Classes.Add("settingsCard");
    }
    private void RenderSettingsOverview()
    {
        SettingsSection("已接入功能");
        AddSettingsNote("已支持：待办与工时、日历订阅、Jira 基础查询/建单/月工时、文本剪贴板、音乐控制、系统统计和设备报告。选择左侧对应设置查看。 ");
        SettingsSection("与 Windows 的功能差异");
        foreach(var (name,detail)in new[]{("AI 会话 / 额度","22 类工具检测，8 种会话钩子、WorkBuddy 会话与审批提醒；支持多个 Codex / Claude 配置，支持额度环与后台提醒"),("消息","客户端启动、Dock 角标提醒和 IMAP"),("剪贴板 / 文件","文本、图片、文件及 HTML/RTF 历史和快捷键"),("Jira","建单字段、需求关联和高级筛选已接入"),("窗口 / 设备","基础停靠和系统报告；支持显示器选择与低电量提醒"),("版本与更新","检查 GitLab、下载并校验 ZIP；解压后手动替换应用")})
            AddSettingsRow(name,Muted(detail,11));
    }
    private void RenderSourceSettings()
    {
        SettingsSection("数据源入口");
        foreach(var(name,page)in new[]{("音乐","显示器与时钟"),("文本剪贴板","剪贴板与文件"),("邮箱 IMAP","消息"),("日历 ICS","日历"),("AI Agent","AI 会话")})
            AddSettingsRow(name,Button("配置",()=>RenderSettings(page)));
        AddSettingsNote("系统监控在首页和系统页打开时自动采样；设备报告在设备页刷新。聊天提醒读取已开启应用的 Dock 角标。");
    }
}
