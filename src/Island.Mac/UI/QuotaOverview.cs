using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Island.App.Providers;
using Island.App.Persistence;
using Island.Core.Events;

namespace Island.Mac;
internal sealed partial class IslandWindow
{
    private static readonly Lazy<Dictionary<string,XElement>> Brands=new(()=>
    {
        using var stream=typeof(IslandWindow).Assembly.GetManifestResourceStream("Island.Brands")!;
        return XDocument.Load(stream).Root!.Elements().Where(x=>x.Name.LocalName=="DrawingImage")
            .ToDictionary(x=>x.Attributes().First(a=>a.Name.LocalName=="Key").Value);
    });
    private static readonly Dictionary<string,DrawingImage> BrandCache=[];
    private static Control? VectorBrand(string id)
    {
        if(id=="TraeCN")id="Trae";
        if(!Brands.Value.TryGetValue(id,out var source)||id=="WorkBuddy")return null;
        try
        {
            if(!BrandCache.TryGetValue(id,out var image))
            {
                var group=new DrawingGroup();
                foreach(var layer in source.Descendants().Where(x=>x.Attribute("Geometry")!=null))
                {
                    string color=layer.Attribute("Brush")!.Value;
                    if(color.StartsWith('{'))color=color.Contains("CodeBuddy")?"#20B795":"#7696FC";
                    group.Children.Add(new GeometryDrawing{Brush=Brush.Parse(color),Geometry=Geometry.Parse(layer.Attribute("Geometry")!.Value)});
                }
                if(group.Children.Count==0)return null;
                BrandCache[id]=image=new DrawingImage{Drawing=group};
            }
            return new Border{Width=26,Height=26,Background=Brushes.White,CornerRadius=new CornerRadius(6),Padding=new Thickness(3),Child=new Image{Source=image}};
        }
        catch(FormatException){return null;}
    }
    private record Sample(string Key,DateTimeOffset Time,double Value);
    private List<Sample> _samples=Load<List<Sample>>("quota-samples.json")??[];
    private readonly ClaudeModelUsage _usage=new();
    private ModelTokens[] _tokens=[];
    private QuotaPoint[] _credits=[];
    private StackPanel? _quotaList;
    private string? _openQuota;
    private string _quotaFilter="";
    private int _period=7;
    private bool _readingTokens;
    private void RecordQuota(string key,double value)
    {
        var now=DateTimeOffset.Now;
        if(_previewMode||!double.IsFinite(value))return;
        if(_samples.LastOrDefault(s=>s.Key==key) is {} last&&last.Value==value&&now-last.Time<TimeSpan.FromMinutes(30))return;
        _samples.RemoveAll(s=>s.Time<now.AddDays(-30));
        _samples.Add(new(key,now,value));
        try{LocalDataStore.WriteProtected("quota-samples.json",_samples);}catch(IOException){}
    }
    private IEnumerable<(string Source,string Name,string Value,string Key)> ManualBalances()
    {
        foreach(var p in _quotaProfiles.Where(p=>p.Service is not ("Codex" or "Claude")))
            yield return (p.Service,p.Name,$"{p.Credits:0.##} 积分",p.Id.ToString());
        foreach(var g in _samples.Where(x=>x.Key.StartsWith("DeepSeek/")).GroupBy(x=>x.Key))
            yield return ("DeepSeek","DeepSeek",$"{g.Last().Value:0.##} {g.Key.Split('/')[1]}",g.Key);
    }
    private async Task RefreshTokens()
    {
        if(_previewMode||_readingTokens)return;
        _readingTokens=true;
        try
        {
            var buckets=new Dictionary<long,QuotaPoint>();
            await Task.Run(()=>WorkBuddyUsage.ReadCredits(MacWorkBuddySessions.Roots,DateTimeOffset.Now,_lifetime.Token,buckets));
            _credits=buckets.Values.ToArray();
            RenderQuotaOverview();
            if(!ClaudeModelUsage.Enabled)return;
            var rows=await Task.Run(()=>_usage.Read(ClaudeModelUsage.Root,DateTimeOffset.Now,_lifetime.Token));
            if(ClaudeModelUsage.Enabled)_tokens=rows;
            RenderQuotaOverview();
        }
        catch(Exception e){if(!_lifetime.IsCancellationRequested)_status.Text=FriendlyError(e);}
        finally{_readingTokens=false;}
    }
    private void AddQuotaOverview()
    {
        var search=new TextBox{Watermark="搜索 Agent",Width=185,Text=_quotaFilter};
        search.TextChanged+=(_,_)=>{_quotaFilter=search.Text??"";RenderQuotaOverview();};
        _body.Children.Add(Row(search,AgentTabs(["24小时","7天","30天"],_period==1?"24小时":_period+"天",s=>{_period=s=="24小时"?1:s=="7天"?7:30;RenderQuotaOverview();}),ActionButton("同步模型用量",RefreshTokens)));
        _quotaList=new StackPanel{Spacing=7};_body.Children.Add(_quotaList);
        RenderQuotaOverview();_=RefreshTokens();
    }
    private void RenderQuotaOverview()
    {
        if(_page!="AI 额度"||_quotaList==null)return;
        var panel=_quotaList;panel.Children.Clear();
        var since=DateTimeOffset.Now.AddDays(-_period);
        var tokens=_tokens.Where(x=>x.At>=since).ToArray();
        var rates=_agentQuotaSlots.Values.ToArray();
        var balances=ManualBalances().ToList();
        var summary=new Avalonia.Controls.Primitives.UniformGrid{Columns=4};
        void Stat(string label,string value)=>summary.Children.Add(Card(new StackPanel{Spacing=8,Children={Muted(label),Text(value,19)}}));
        Stat("额度项",(balances.Count+rates.Length).ToString("00"));
        Stat("平均使用率",rates.Length==0?"—":$"{rates.Average(s=>s.Used):0.#}%");
        Stat("本机输入 / 输出",tokens.Length==0?"—":$"{tokens.Sum(x=>x.Input+x.Output):N0}");
        Stat("额度紧张",rates.Count(s=>s.Used>=80).ToString("00"));
        panel.Children.Add(summary);
        void Entry(string id,string source,string title,string status,IEnumerable<Sample> history,string detail)
        {
            if(!(source+" "+title).Contains(_quotaFilter,StringComparison.OrdinalIgnoreCase))return;
            bool open=_openQuota==id;
            var button=Flat("",()=>{_openQuota=open?null:id;RenderQuotaOverview();});
            button.Content=Row(AgentBrand(source),Text(title,15),Text(status,14),Muted(open?"收起  ⌃":"详情  ⌄"));
            var box=new StackPanel{Spacing=8,Children={button}};
            if(open)
            {
                var h=history.Where(x=>x.Time>=since).OrderBy(x=>x.Time).ToArray();
                box.Children.Add(Muted(detail));
                if(h.Length>=2)
                {
                    var min=h.Min(x=>x.Value);var span=Math.Max(.001,h.Max(x=>x.Value)-min);
                    var points=h.Select(x=>new Point((x.Time-since).TotalSeconds/(_period*86400)*520,75-70*(x.Value-min)/span)).ToList();
                    box.Children.Add(new Avalonia.Controls.Shapes.Polyline{Points=points,Stroke=Brushes.CornflowerBlue,StrokeThickness=2,Height=80,Width=520});
                    box.Children.Add(Muted($"{h.First().Time:MM-dd HH:mm} — {h.Last().Time:MM-dd HH:mm}    ·    {min:N2} ~ {h.Max(x=>x.Value):N2}"));
                }
                else box.Children.Add(Muted("至少需要两个时间点才能展示趋势"));
            }
            panel.Children.Add(Card(box,true));
        }
        foreach(var (key,slot) in _agentQuotaSlots)
            Entry(key,key.Split('/')[0],key,$"剩余 {100-slot.Used:0.#}%",_samples.Where(s=>s.Key==key),
                $"已用 {slot.Used:0.#}%"+(slot.Reset is >0 and <253402300800?$" · 重置 {DateTimeOffset.FromUnixTimeSeconds(slot.Reset.Value).LocalDateTime:g}":""));
        foreach(var b in balances)
        {
            var history = _samples.Where(x=>x.Key==b.Key).ToArray();
            var status = b.Value;
            if (b.Key.StartsWith("DeepSeek/"))
            {
                var spent = DeepSeekUsage.Spending(history.Select(x=>new QuotaPoint(x.Time.ToUnixTimeSeconds(),x.Value)),since,DateTimeOffset.Now);
                status = $"余额 {b.Value} · 消费估算 {DeepSeekUsage.Money(spent,b.Key.Split('/')[1])}";
            }
            Entry(b.Key,b.Source,b.Name,status,history,b.Source == "DeepSeek" ? "消费仅累计本机记录的余额下降" : "剩余额度 · 按本机记录展示");
        }
        var credits=_credits.Where(p=>p.Time>=since.ToUnixTimeSeconds()).ToArray();
        if(credits.Length>0)Entry("workbuddy-local","WorkBuddy","WorkBuddy 本机用量",$"{credits.Sum(p=>p.Value):0.##} 积分",
            credits.Select(p=>new Sample("credit",DateTimeOffset.FromUnixTimeSeconds(p.Time),p.Value)),
            $"{credits.Sum(p=>p.Count)} 次 · 输入 {credits.Sum(p=>p.Input):N0} · 输出 {credits.Sum(p=>p.Output):N0}");
        foreach(var model in tokens.GroupBy(x=>x.Model))
        {
            var samples=model.GroupBy(x=>x.At.ToUnixTimeSeconds()/(_period==1?3600:86400)).Select(g=>new Sample(model.Key,g.Max(x=>x.At),g.Sum(x=>x.Input+x.Output)));
            var estimate = DeepSeekUsage.IsDeepSeek(model.First()) ? " · 预估 " + DeepSeekUsage.Money(DeepSeekUsage.Estimate(model)) + "（不另计）" : "";
            Entry("model/"+model.Key,model.Key.Contains("deepseek")?"DeepSeek":"Claude","Claude Code · "+model.Key,
                $"{model.Sum(x=>x.Input+x.Output):N0} Tokens" + estimate,samples,
                $"{model.Count()} 次 · 输入 {model.Sum(x=>x.Input):N0} · 输出 {model.Sum(x=>x.Output):N0} · 缓存读取 {model.Sum(x=>x.CacheRead):N0} · 写入 {model.Sum(x=>x.CacheWrite):N0}");
        }
    }
}
