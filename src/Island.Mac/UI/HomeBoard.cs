using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Island.App.Persistence;
using Island.App.Providers;

namespace Island.Mac;

internal sealed record HomeHabits(DateTime Day,int Water,DateTime[] CheckIns,int FocusMinutes=0,int WaterGoal=8);

internal sealed partial class IslandWindow
{
    private HomeHabits _habits=Load<HomeHabits>("home-habits.bin")??new(DateTime.Today,0,[]);
    private DateTimeOffset? _focusEnd;
    private TimeSpan _focusLeft=TimeSpan.FromMinutes(25);
    private TextBlock _focusText=Text("25:00",24),_waterText=Text("0/8",20),_habitText=Muted("",11);
    private TextBlock _homeCpu=Text("—",17),_homeMemory=Text("—",17),_homeBattery=Text("—",20),_homeNetwork=Text("—",12);
    private TextBlock _homeBatteryState = Muted("未报告电池", 10);
    private Button? _focusButton;

    private void ShowHome()
    {
        _homeClock=Text("",52);_homeClock.FontWeight=FontWeight.SemiBold;_homeDate=Text("",14);_homeDate.FontWeight=FontWeight.SemiBold;_homeDate.Foreground=new SolidColorBrush(Color.Parse("#FFAB70"));
        _homeWork=Muted("",12);_homeTasks=Text("",13);_habitText=Muted("",11);
        _homeCpu=Text("—",15);_homeMemory=Text("—",15);_homeBattery=Text(_batteryStatus.Level,26);_homeBatteryState=Muted(_batteryStatus.State,12);
        _homeBattery.TextWrapping=TextWrapping.NoWrap;_homeBatteryState.TextWrapping=TextWrapping.NoWrap;
        _homeBatteryState.TextTrimming=TextTrimming.CharacterEllipsis;
        _homeNetwork=Text("↓ —",13);_homeUp=Text("↑ —",13);
        _homeNetwork.Foreground=new SolidColorBrush(Color.Parse("#60DCC9"));_homeUp.Foreground=new SolidColorBrush(Color.Parse("#BCA1FF"));
        _lastHomeNetwork=null;_focusText=Text("25:00",26);_waterText=Text("",12);
        _waterText.Foreground=new SolidColorBrush(Color.Parse("#63CBEE"));
        var board=new Grid{ColumnDefinitions=new ColumnDefinitions("2*,*,*,*,*"),RowDefinitions=new RowDefinitions("155,155"),Margin=new Thickness(4,30,4,0)};
        void Add(int row,int col,Control content,bool span=false)
        {
            var tile=Card(content);tile.Margin=new Thickness(4);tile.Padding=new Thickness(14);tile.ClipToBounds=true;
            Grid.SetRow(tile,row);Grid.SetColumn(tile,col);if(span)Grid.SetRowSpan(tile,2);board.Children.Add(tile);
        }
        var clock=new DockPanel();
        var todo=new StackPanel{Spacing=3,Children={ClaimEntry(),Flat("查看今天的待办",()=>SelectPage("待办")),_homeTasks,_homeWork,_habitText}};
        DockPanel.SetDock(todo,Dock.Bottom);clock.Children.Add(todo);
        clock.Children.Add(new StackPanel{Spacing=4,Children={_homeDate,_homeClock}});
        Add(0,0,clock,true);
        _cpuRing=new();_memoryRing=new();
        var meters=new Grid{ColumnDefinitions=new ColumnDefinitions("*,*")};
        var cpu=Meter("CPU",_homeCpu,_cpuRing,"#60DCC9");
        var memory=Meter("内存",_homeMemory,_memoryRing,"#BD92FF");Grid.SetColumn(memory,1);meters.Children.Add(cpu);meters.Children.Add(memory);
        var system=new StackPanel{Spacing=10,VerticalAlignment=VerticalAlignment.Center,Children={HomeHeading("dashboard","系统状态"),meters}};
        var systemButton=Flat("",()=>SelectPage("系统"));systemButton.Content=system;systemButton.Padding=new Thickness(0);
        Avalonia.Automation.AutomationProperties.SetName(systemButton,"查看系统状态");
        Add(0,1,systemButton);
        var countdown = NextCountdown();
        var heading=new DockPanel();
        var edit=Flat("",()=>{_body.Children.Clear();ShowCountdown();});edit.Content=LibraryIcon("edit",12);edit.Padding=new Thickness(0);
        ToolTip.SetTip(edit,"编辑倒计时");Avalonia.Automation.AutomationProperties.SetName(edit,"编辑倒计时");DockPanel.SetDock(edit,Dock.Right);heading.Children.Add(edit);
        heading.Children.Add(HomeHeading("calendar",countdown?.Title??"倒计时"));
        var daysLeft=Text(countdown is null?"—":$"{(countdown.Date.Date-DateTime.Today).Days} 天",32);
        daysLeft.FontWeight=FontWeight.SemiBold;daysLeft.Foreground=new SolidColorBrush(Color.Parse("#F879B2"));
        Add(0,2,new StackPanel{Spacing=16,Children={heading,daysLeft,Muted(countdown is null?"点击铅笔设置目标日期":countdown.Date.ToString("yyyy年M月d日"),11)}});
        _focusRing=new DashboardRing{Width=114,Height=114,Thickness=9,Tone="#FFA24E",TrackTone="#594027"};
        _focusButton=Flat(_focusEnd.HasValue?"Ⅱ":"▷",()=>
        {
            var now=DateTimeOffset.Now;if(_focusEnd is{}end){_focusLeft=end>now?end-now:TimeSpan.Zero;_focusEnd=null;}
            else{if(_focusLeft<=TimeSpan.Zero)_focusLeft=TimeSpan.FromMinutes(25);_focusEnd=now+_focusLeft;}
            UpdateHomeHabits(now);
        });
        _focusButton.Width=28;_focusButton.Height=28;_focusButton.Padding=new Thickness(0);
        _focusButton.Background=new SolidColorBrush(Color.Parse("#594027"));_focusButton.Foreground=new SolidColorBrush(Color.Parse("#FFA24E"));
        _focusButton.HorizontalContentAlignment=HorizontalAlignment.Center;_focusButton.VerticalContentAlignment=VerticalAlignment.Center;_focusButton.CornerRadius=new CornerRadius(14);_focusButton.HorizontalAlignment=HorizontalAlignment.Center;
        var focus=new Grid{Width=114,Height=114,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        focus.Children.Add(_focusRing);
        _focusText.HorizontalAlignment=HorizontalAlignment.Center;
        focus.Children.Add(new StackPanel{Spacing=3,VerticalAlignment=VerticalAlignment.Center,Children={_focusText,_focusButton}});
        Add(0,3,focus);
        int days=DateTime.IsLeapYear(DateTime.Today.Year)?366:365;
        var segments=new UniformGrid{Columns=12,Height=9};
        for(int i=0;i<12;i++)segments.Children.Add(new Border{Margin=new Thickness(1),CornerRadius=new CornerRadius(2),Background=new SolidColorBrush(Color.Parse(i==DateTime.Today.Month-1?"#FFE084":i<DateTime.Today.Month-1?"#9DA0A8":"#383B43"))});
        Add(0,4,new StackPanel{Spacing=5,Children={HomeHeading("hourglass",DateTime.Today.Year.ToString()),Text($"{100*(DateTime.Today.DayOfYear-1)/days}%",34),segments,Muted($"还剩 {days-DateTime.Today.DayOfYear+1} 天",11)}});
        _homeBatteryBar=new ProgressBar{Minimum=0,Maximum=100,Height=5,MinWidth=0,MaxWidth=140,HorizontalAlignment=HorizontalAlignment.Stretch,Foreground=new SolidColorBrush(Color.Parse("#54CF82"))};
        Add(1,1,new StackPanel{Spacing=9,Children={HomeHeading("thunderbolt","电池"),_homeBattery,_homeBatteryBar,_homeBatteryState}});
        _networkTrend=new Avalonia.Controls.Shapes.Polyline{Stroke=new SolidColorBrush(Color.Parse("#60DCC9")),StrokeThickness=2,Width=120,Height=30,Stretch=Stretch.Fill,HorizontalAlignment=HorizontalAlignment.Left};
        Add(1,2,new StackPanel{Spacing=5,Children={HomeHeading("wifi","网速"),_homeNetwork,_homeUp,_networkTrend}});
        _homeJira = new StackPanel { Spacing = 7 };
        var jira=Flat("",()=>SelectPage("Jira 任务"));jira.Content=_homeJira;jira.Padding=new Thickness(0);
        Avalonia.Automation.AutomationProperties.SetName(jira,"打开 Jira 任务列表");
        Add(1,3,jira);
        _lastHomeHours = null;
        UpdateHomeHours();
        _waterFill=new Border{Width=25,Height=0,VerticalAlignment=VerticalAlignment.Bottom,Background=new SolidColorBrush(Color.Parse("#408BA8")),CornerRadius=new CornerRadius(4)};
        var glass=new Border{Width=31,Height=51,CornerRadius=new CornerRadius(6),BorderThickness=new Thickness(1.5),BorderBrush=new SolidColorBrush(Color.Parse("#48A3C3")),Child=new Grid{Children={_waterFill}}};
        var plus=Flat("+",()=>ChangeWater(1));var minus=Flat("−",()=>ChangeWater(-1));
        foreach(var button in new[]{plus,minus}){button.Width=27;button.Height=27;button.Padding=new Thickness(0);button.HorizontalContentAlignment=HorizontalAlignment.Center;button.VerticalContentAlignment=VerticalAlignment.Center;button.CornerRadius=new CornerRadius(14);}
        plus.Background=new SolidColorBrush(Color.Parse("#234552"));plus.Foreground=new SolidColorBrush(Color.Parse("#63CBEE"));
        Add(1,4,new StackPanel{Spacing=16,Children={Row(HomeHeading("coffee","喝水"),_waterText),new StackPanel{Orientation=Orientation.Horizontal,Spacing=8,Children={glass,new StackPanel{Spacing=4,Children={plus,minus}}}}}});
        _body.Children.Add(board);UpdateLivePages(DateTimeOffset.Now);UpdateDashboardVisuals();
        if(!_previewMode){RefreshMemory();_=RefreshSystem();}
    }
    private StackPanel? _homeJira;
    private JiraHomeHours? _lastHomeHours;
    private bool _homeHoursFailed;

    private void UpdateHomeHours()
    {
        if (_homeJira is null || _page != "首页") return;
        var period = JiraSettlementPeriod.At(DateTime.Now);
        ReadSettlementRest(period);
        var hours = JiraHomeHours.Create(_jiraCredentials?.Username, _settlement, period,
            _settlementRest, _settlementSnapshot, _homeHoursFailed);
        if (hours == _lastHomeHours) return;
        _lastHomeHours = hours;
        _homeJira.Children.Clear();
        ToolTip.SetTip(_homeJira, hours.Hint);
        void Line(string title, string value, string? color = null)
        {
            var number = Text(value, title == "Jira 工时" ? 11 : 15);
            number.FontWeight = FontWeight.SemiBold;
            if (color != null) number.Foreground = new SolidColorBrush(Color.Parse(color));
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            row.Children.Add(Muted(title, 12));
            Grid.SetColumn(number, 1);
            row.Children.Add(number);
            _homeJira.Children.Add(row);
        }
        Line("Jira 工时", hours.Status);
        Line("已完成", hours.Completed, "#64DCA2");
        Line("已分配", hours.Planned, "#63CBEE");
        Line("应结算", hours.Due);
    }

    private void SaveHabits(HomeHabits state)
    {
        LocalDataStore.WriteProtected("home-habits.bin",state);_habits=state;
    }
    private void ChangeWater(int amount)
    {
        var today=DateTime.Today;SaveHabits(_habits with{Day=today,Water=Math.Max(0,(_habits.Day==today?_habits.Water:0)+amount),FocusMinutes=_habits.Day==today?_habits.FocusMinutes:0});UpdateHomeHabits(DateTimeOffset.Now);
    }
    private void UpdateHomeHabits(DateTimeOffset now)
    {
        UpdateHomeHours();
        if(_focusEnd is{}end)
        {
            _focusLeft=end-now;
            if(_focusLeft<=TimeSpan.Zero)
            {
                _focusLeft=TimeSpan.Zero;_focusEnd=null;
                SaveHabits(_habits with{Day=now.Date,Water=_habits.Day==now.Date?_habits.Water:0,FocusMinutes=(_habits.Day==now.Date?_habits.FocusMinutes:0)+25});
                _compactAlert="专注结束 · 休息一下";_alertEnd=now.AddSeconds(8);
            }
        }
        _focusText.Text=$"{(int)Math.Max(0,_focusLeft.TotalMinutes):00}:{Math.Max(0,_focusLeft.Seconds):00}";
        if(_focusButton is not null)_focusButton.Content=_focusEnd.HasValue?"Ⅱ":"▷";
        int water=_habits.Day==now.Date?_habits.Water:0;_waterText.Text=$"{water}/{_habits.WaterGoal}";
        UpdateDashboardVisuals();
        _habitText.Text=$"已专注 {(_habits.Day==now.Date?_habits.FocusMinutes:0)}m\n喝了 {water} 杯水";
    }
}
