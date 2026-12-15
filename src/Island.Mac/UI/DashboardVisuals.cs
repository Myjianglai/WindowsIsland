using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using System.Globalization;
using System.Xml.Linq;

namespace Island.Mac;

internal sealed class DashboardRing : Control
{
    public double Value {get;set;}
    public string Tone {get;set;}="#60DCC9";
    public string TrackTone {get;set;}="#353740";
    public double Thickness {get;set;}=5;
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var center=new Point(Bounds.Width/2,Bounds.Height/2);
        double radius=Math.Max(1,Math.Min(Bounds.Width,Bounds.Height)/2-Thickness);
        context.DrawEllipse(null,new Pen(new SolidColorBrush(Color.Parse(TrackTone)),Thickness),center,radius,radius);
        double amount=Math.Clamp(Value,0,1);
        if(amount<=0)return;
        var pen=new Pen(new SolidColorBrush(Color.Parse(Tone)),Thickness,lineCap:PenLineCap.Round);
        if(amount>=1){context.DrawEllipse(null,pen,center,radius,radius);return;}
        double radians=amount*2*Math.PI-Math.PI/2;
        var geometry=new StreamGeometry();
        using(var path=geometry.Open())
        {
            path.BeginFigure(new Point(center.X,center.Y-radius),false);
            path.ArcTo(new Point(center.X+Math.Cos(radians)*radius,center.Y+Math.Sin(radians)*radius),new Size(radius,radius),0,amount>.5,SweepDirection.Clockwise);
            path.EndFigure(false);
        }
        context.DrawGeometry(null,pen,geometry);
    }
}
internal sealed partial class IslandWindow
{
    private DashboardRing _cpuRing=new(),_memoryRing=new(),_focusRing=new();
    private readonly TextBlock _homeClockTop=Muted("",11);
    private Avalonia.Controls.Shapes.Polyline _networkTrend=new();
    private readonly Queue<double> _homeRates=[];
    private string? _lastHomeNetwork;
    private TextBlock _homeUp=Muted("",13);
    private ProgressBar _homeBatteryBar=new();
    private Border _waterFill=new();
    private static readonly Dictionary<string,string[]> IconPaths=[];
    private static Control LibraryIcon(string name,double size=16,string resource="IslandMuted")
    {
        if(!IconPaths.TryGetValue(name,out var data))
        {
            using var stream=AssetLoader.Open(new Uri($"avares://IslandMac/Assets/UiIcons/{name}.svg"));
            data=XDocument.Load(stream).Descendants().Where(x=>x.Name.LocalName=="path").Select(x=>x.Attribute("d")?.Value).OfType<string>().ToArray();
            IconPaths[name]=data;
        }
        var canvas=new Canvas{Width=1024,Height=1024};
        foreach(var d in data)
        {
            var path=new Avalonia.Controls.Shapes.Path{Data=Geometry.Parse(d)};
            Resource(path,Avalonia.Controls.Shapes.Shape.FillProperty,resource);canvas.Children.Add(path);
        }
        return new Viewbox{Width=size,Height=size,Child=canvas,Stretch=Stretch.Uniform,IsHitTestVisible=false};
    }
    private static string ModuleIcon(string name)=>name switch
    {
        "工具"=>"edit","首页"=>"home","系统"=>"dashboard","音乐"=>"customer-service","剪贴板"=>"copy","AI 额度"=>"bar-chart",
        "AI 会话"=>"robot","设备"=>"usb","文件"=>"folder","待办"=>"unordered-list","日历"=>"calendar",
        "Jira" or "Jira 任务"=>"profile","消息"=>"bell",_=>"global"
    };
    private static Control HomeHeading(string icon,string label)=>new StackPanel{Orientation=Orientation.Horizontal,Spacing=6,Children={LibraryIcon(icon,12),Muted(label,12)}};
    private Control Meter(string title,TextBlock value,DashboardRing ring,string tone)
    {
        ring.Width=50;ring.Height=50;ring.Tone=tone;
        var display=new Grid{Width=50,Height=50,Children={ring,value}};
        value.FontSize=15;value.HorizontalAlignment=HorizontalAlignment.Center;
        return new StackPanel{Spacing=3,Children={display,Muted(title,10)},HorizontalAlignment=HorizontalAlignment.Center};
    }
    private void UpdateDashboardVisuals()
    {
        double Percent(string? text)=>double.TryParse((text??"").Trim().TrimEnd('%'),NumberStyles.Float,CultureInfo.InvariantCulture,out var value)?Math.Clamp(value,0,100):0;
        var cpu=Percent(_cpuValue.Text);var memory=_memorySnapshot?.UsedPercent??0;
        _cpuRing.Value=cpu/100;_memoryRing.Value=memory/100;
        _cpuRing.InvalidateVisual();_memoryRing.InvalidateVisual();
        _homeCpu.Text=_cpuValue.Text=="—"?"—":cpu.ToString("0");_homeMemory.Text=_memorySnapshot is null?"—":memory.ToString("0");
        _focusRing.Value=_focusEnd is null&&_focusLeft.TotalSeconds>=1500?0:Math.Clamp(_focusLeft.TotalSeconds/1500,0,1);_focusRing.InvalidateVisual();
        _homeBatteryBar.Value=Percent(_batteryStatus.Level);
        _waterFill.Height=47*Math.Clamp((_habits.Day==DateTime.Today?_habits.Water:0)/(double)Math.Max(1,_habits.WaterGoal),0,1);
        var network=_networkValue.Text??"—";
        if(_lastHomeNetwork!=network)
        {
            _lastHomeNetwork=network;
            var parts=System.Text.RegularExpressions.Regex.Match(network,@"↓\s*([\d.]+)\s*([MK]?B/s).*↑\s*([\d.]+)\s*([MK]?B/s)");
            if(parts.Success)
            {
                _homeNetwork.Text="↓ "+parts.Groups[1].Value+" "+parts.Groups[2].Value;
                _homeUp.Text="↑ "+parts.Groups[3].Value+" "+parts.Groups[4].Value;
                double speed=double.Parse(parts.Groups[1].Value,CultureInfo.InvariantCulture)*(parts.Groups[2].Value.StartsWith('M')?1024:1);
                _homeRates.Enqueue(speed);while(_homeRates.Count>12)_homeRates.Dequeue();
                var values=_homeRates.ToArray();double max=Math.Max(1,values.Max());
                _networkTrend.Points=new Points(values.Select((v,i)=>new Point(i*120d/Math.Max(1,values.Length-1),30-v/max*27)));
            }
            else{_homeNetwork.Text="↓ —";_homeUp.Text="↑ —";}
        }
        _homeClockTop.Text=DateTime.Now.ToString(_prefs.Use24Hour?"HH:mm":"h:mm tt");
    }
}
