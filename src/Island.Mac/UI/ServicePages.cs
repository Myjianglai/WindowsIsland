using Island.App.Persistence;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Globalization;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private ChatClientLauncher _chatLauncher = new(MacServices.OpenChat);
    private bool _batteryWarned;
    private BatteryStatus _batteryStatus = new(null, "未报告电池");
    private TextBlock _cpuValue=Text("—",26),_memoryValue=Text("—",26),_networkValue=Text("—",20),_batteryValue=Text("—",22);
    private readonly StackPanel _processRows=new(){Spacing=4};
    private DateTimeOffset _lastSystem;
    private bool _systemBusy;
    private long _totalNetworkIn, _totalNetworkOut;
    private TextBlock _networkTotals = Muted("等待采样");
    private (DateTimeOffset At,long In,long Out)? _networkSample;
    private readonly StackPanel _deviceRows=new(){Spacing=5};
    private string _claudeQuotaFile=Load<string>("claude-quota-path.json")??"";

    private void ShowMessages()
    {
        _body.Children.Clear();PageHeading("消息提醒","微信、企业微信、QQ 与邮箱");
        var sources=new Grid{ColumnDefinitions=new ColumnDefinitions("*,8,*,8,*")};
        var clients=new[]{("微信","com.tencent.xinWeChat","wechat.png"),("企业微信","com.tencent.WeWorkMac","wecom.png"),("QQ","com.tencent.qq","qq.png")};
        for(int i=0;i<clients.Length;i++)
        {
            var(name,bundle,asset)=clients[i];
            var open=ActionButton("打开客户端", () => OpenChatClient(bundle, name));
            var stack=new StackPanel{Spacing=9,Children={Brand(asset),Text(name,15),Muted("在客户端查看消息",11),open}};
            var card=Card(stack);Grid.SetColumn(card,i*2);sources.Children.Add(card);
        }
        _body.Children.Add(sources);
        foreach (var (name, bundle) in ChatApps.Where(app => _prefs.ChatAlerts?.Contains(app.Name) == true))
            _body.Children.Add(SettingRow(name + " · " + _badges.GetValueOrDefault(name, "无角标"), ActionButton("打开", () => OpenChatClient(bundle, name))));
        var heading=new DockPanel();var actions=Row(ActionButton("刷新",CheckMail),Flat("邮箱设置",()=>OpenSettings("消息提醒")));
        DockPanel.SetDock(actions,Dock.Right);heading.Children.Add(actions);heading.Children.Add(Text($"邮箱 · {_messages.Length} 封未读",16));_body.Children.Add(heading);
        if(_mail is null)_body.Children.Add(Card(Empty("尚未连接邮箱","在邮箱设置中配置 IMAP 数据源。")));
        else if(_messages.Length==0)_body.Children.Add(Empty("暂无未读邮件",_mail.Value.Address));
        foreach(var message in _messages)_body.Children.Add(Card(new StackPanel{Spacing=5,Children={Text(message.Subject,14),Muted($"{message.Sender} · {message.When.ToLocalTime():MM-dd HH:mm}")}},outline:true));
    }

    private async Task OpenChatClient(string bundle, string name)
    {
        if (await _chatLauncher.TryOpenAsync(bundle, name))
        {
            _status.Text = $"已打开{name}";
        }
    }

    private static readonly Dictionary<string, Bitmap> BrandImages = [];
    private static Bitmap BrandBitmap(string asset)
    {
        if (BrandImages.TryGetValue(asset, out var bitmap)) return bitmap;
        using var stream = AssetLoader.Open(new Uri("avares://IslandMac/Assets/MessageBrands/" + asset));
        return BrandImages[asset] = new Bitmap(stream);
    }

    private static Control Brand(string asset)
    {
        try{return new Image{Source=BrandBitmap(asset),Width=27,Height=27,HorizontalAlignment=HorizontalAlignment.Left};}
        catch{return DrawIcon("M3,3 H15 V15 H3 Z");}
    }

    private void ShowSystem(bool devices)
    {
        _cpuValue=Text("—",26); _memoryValue=Text("—",26); _networkValue=Text("—",20); _batteryValue=Text("—",22);
        _body.Children.Clear();
        if(devices)
        {
            PageHeading("设备电量","本机电池与系统报告的蓝牙设备");
            _body.Children.Add(ActionButton("刷新设备",RefreshDevices));_body.Children.Add(_deviceRows);if(!_previewMode)_=RefreshDevices();return;
        }
        PageHeading("系统监控","内存每秒更新 · CPU、网络与进程每 3 秒刷新");
        var metrics=new Grid{ColumnDefinitions=new ColumnDefinitions("*,8,*,8,*")};
        var cpu=Card(new StackPanel{Spacing=7,Children={Muted("CPU"),_cpuValue}});
        _memoryDetails=Muted("等待采样",10); _memoryHealth=Muted("",10);
        var memory=Card(new StackPanel{Spacing=6,Children={Muted("系统内存"),_memoryValue,_memoryDetails,_memoryHealth}});Grid.SetColumn(memory,2);
        var battery=Card(new StackPanel{Spacing=7,Children={Muted("电脑电池"),_batteryValue}});Grid.SetColumn(battery,4);
        metrics.Children.Add(cpu);metrics.Children.Add(memory);metrics.Children.Add(battery);_body.Children.Add(metrics);
        _networkTotals = Muted($"本次监控累计 · 下载 {DataSize(_totalNetworkIn)} / 上传 {DataSize(_totalNetworkOut)}");
        _body.Children.Add(Card(new StackPanel{Spacing=7,Children={Muted("网络速率"),_networkValue,_networkTotals}}));
        var processHeading = new DockPanel { Margin = new Thickness(0, 3, 0, 4) };
        _processSortCaption = Muted("", 11); DockPanel.SetDock(_processSortCaption, Dock.Right);
        processHeading.Children.Add(_processSortCaption); processHeading.Children.Add(Text("进程排行", 14));
        _body.Children.Add(processHeading);
        _body.Children.Add(Muted("CPU 按整机计算 · 最近采样间隔 · 内存为常驻物理内存", 11));
        _body.Children.Add(ProcessTableHeader());
        _body.Children.Add(_processRows); RenderProcesses(); ApplyMemorySnapshot(); if(!_previewMode){RefreshMemory();_=RefreshSystem();}
    }

    private async Task RefreshSystem()
    {
        if(_systemBusy)return;_systemBusy=true;_lastSystem=DateTimeOffset.Now;
        try
        {
            var processSample = Task.Run(() => _processMonitor.Sample());
            var commands = Task.WhenAll(MacServices.Run("/usr/bin/top","-l","2","-s","1","-n","0"),MacServices.Run("/usr/sbin/netstat","-ibn"),MacServices.Run("/usr/bin/pmset","-g","batt"));
            await Task.WhenAll(commands, processSample);
            var values = await commands;
            _processSnapshot = await processSample;
            var cpu=Regex.Matches(values[0],@"CPU usage:\s*([\d.]+)% user,\s*([\d.]+)% sys").LastOrDefault();
            if(cpu is not null)_cpuValue.Text=$"{double.Parse(cpu.Groups[1].Value,CultureInfo.InvariantCulture)+double.Parse(cpu.Groups[2].Value,CultureInfo.InvariantCulture):0.0}%";
            _batteryStatus=BatteryStatus.Parse(values[2]);
            _batteryValue.Text=_batteryStatus.Summary;
            CheckBattery(_batteryStatus);

            long incoming=0,outgoing=0;var rows=values[1].Split('\n');var header=Regex.Split(rows[0].Trim(),@"\s+");int input=Array.IndexOf(header,"Ibytes"),output=Array.IndexOf(header,"Obytes");
            var interfaces=new HashSet<string>();
            foreach(var line in rows.Skip(1))
            {
                var parts=Regex.Split(line.Trim(),@"\s+");if(input<0||output<0||parts.Length<=Math.Max(input,output)||parts[0].StartsWith("lo")||!parts[2].StartsWith("<Link#")||!interfaces.Add(parts[0]))continue;
                if(long.TryParse(parts[input],out var bytes))incoming+=bytes;if(long.TryParse(parts[output],out bytes))outgoing+=bytes;
            }
            var now=DateTimeOffset.Now;
            if(_networkSample is{}previous && (now-previous.At).TotalSeconds>0)
            {
                double seconds=(now-previous.At).TotalSeconds;
                long received = Math.Max(0, incoming - previous.In);
                long sent = Math.Max(0, outgoing - previous.Out);
                _totalNetworkIn += received;
                _totalNetworkOut += sent;
                _networkValue.Text = $"↓ {Rate(received / seconds)}    ↑ {Rate(sent / seconds)}";
                _networkTotals.Text = $"本次监控累计 · 下载 {DataSize(_totalNetworkIn)} / 上传 {DataSize(_totalNetworkOut)}";
            }
            _networkSample=(now,incoming,outgoing);
            _homeCpu.Text=_cpuValue.Text;
            _homeBattery.Text=_batteryStatus.Level;_homeBatteryState.Text=_batteryStatus.State;_homeNetwork.Text=_networkValue.Text;
            RenderProcesses();
        }
        catch(Exception ex){_status.Text=FriendlyError(ex);}
        finally{_systemBusy=false;}
    }
    private static string DataSize(long bytes) => bytes >= 1L << 30
        ? $"{bytes / (double)(1L << 30):0.0} GiB"
        : $"{bytes / (double)(1L << 20):0.0} MiB";
    private static string Rate(double bytes)=>bytes>=1024*1024?$"{bytes/1024/1024:0.0} MB/s":$"{bytes/1024:0.0} KB/s";

    private readonly List<(string Name, string Level)> _compactDevices = new();
    private DateTimeOffset _nextDeviceRead;
    private bool _readingDevices;

    private Task RefreshDevices() => RefreshDevices(true);

    private async Task RefreshDevices(bool showPage)
    {
        if (_readingDevices) return;
        _readingDevices = true;
        _nextDeviceRead = DateTimeOffset.Now.AddMinutes(1);
        var devices = new List<(string Name, string Level)>();
        var prefs = _prefs;
        try
        {
            if (showPage)
            {
                _deviceRows.Children.Clear();
                _deviceRows.Children.Add(Card(Text("正在读取设备…")));
            }
            var battery = BatteryStatus.Parse(await MacServices.Run("/usr/bin/pmset","-g","batt"));
            _batteryStatus = battery;
            string report = prefs.ShowBluetooth
                ? await MacServices.Run("/usr/sbin/system_profiler","SPBluetoothDataType","-json","-detailLevel","mini")
                : "{}";
            using var document=JsonDocument.Parse(report);
            void Find(JsonElement node)
            {
                if(node.ValueKind==JsonValueKind.Array){foreach(var item in node.EnumerateArray())Find(item);return;}
                if(node.ValueKind!=JsonValueKind.Object)return;
                foreach(var property in node.EnumerateObject())
                {
                    if(property.Value.ValueKind==JsonValueKind.Object && property.Value.TryGetProperty("device_address",out _))
                    {
                        var levels=property.Value.EnumerateObject().Where(item=>item.Name.Contains("battery",StringComparison.OrdinalIgnoreCase)).Select(item=>item.Value.ToString()).ToArray();
                        devices.Add((property.Name, levels.Length > 0 ? string.Join(" / ", levels) : "电量未知"));
                    }
                    else Find(property.Value);
                }
            }
            if (prefs.ShowBluetooth) Find(document.RootElement);
            if (prefs.ShowControllers) foreach (var controller in MacControllerBatteries.Read())
                devices.Add((controller.Name + " · 手柄", controller.Level));
            if (prefs.Logitech)
                foreach (var device in await Task.Run(MacLogitech.ReadAsync))
                    devices.Add((device.Name + " · " + device.Connection, device.Level));
            if (prefs.ShowBluetooth != _prefs.ShowBluetooth || prefs.ShowControllers != _prefs.ShowControllers || prefs.Logitech != _prefs.Logitech)
                return;
            _compactDevices.Clear();
            _compactDevices.AddRange(devices.Where(d => d.Level != "电量未知").Distinct());
            if (showPage || _page == "设备")
            {
                _deviceRows.Children.Clear();
                _deviceRows.Children.Add(Card(SettingRow("电脑", Text(battery.Summary, 18))));
                foreach (var device in devices)
                    _deviceRows.Children.Add(Card(SettingRow(device.Name, Text(device.Level)), outline: true));
                if (devices.Count == 0) _deviceRows.Children.Add(Muted("系统没有报告可读取电量的设备。"));
            }
        }
        catch (Exception ex)
        {
            if (showPage || _page == "设备")
            {
                _deviceRows.Children.Clear();
                _deviceRows.Children.Add(Muted(FriendlyError(ex)));
            }
        }
        finally { _readingDevices = false; }
    }

    private void ShowQuota()
    {
        _body.Children.Clear();PageHeading("Agent 额度总览","按平台展示独立额度、余额和模型用量");
        AddQuotaOverview();
        var codex = Text("尚未查询", 15);
        var charts = new StackPanel { Spacing = 6 };
        string Describe(MacQuotaSlot slot)
        {
            string reset = slot.Reset is > 0 and <= 253402300799 ? $" · {DateTimeOffset.FromUnixTimeSeconds(slot.Reset.Value).ToLocalTime():MM-dd HH:mm} 重置" : "";
            return (_prefs.RemainingQuota ? $"剩余 {100 - slot.Used:0.#}%" : $"已用 {slot.Used:0.#}%") + reset;
        }
        _body.Children.Add(Card(new StackPanel { Spacing = 10, Children = { Text("Codex", 17), codex, charts, ActionButton("刷新额度", async () =>
        {
            _ = RefreshJiraCompact(force: true);
            codex.Text = "正在查询…";
            try
            {
                var snapshot = await MacServices.ReadCodexQuotaSnapshot();
                _watchCodexQuota = true;
                LocalDataStore.WriteProtected("agent-quota-watch.json", true);
                ObserveAgentQuota("Codex", snapshot.Slots);
                charts.Children.Clear();
                codex.Text = snapshot.Slots.Length == 0 ? snapshot.Caption : "已更新";
                foreach (var slot in snapshot.Slots)
                {
                    charts.Children.Add(Text(Describe(slot)));
                    charts.Children.Add(QuotaRing(slot.Used));
                }
            }
            catch { codex.Text = "查询失败，可重试"; throw; }
        }) } }));
        var path=new TextBox{Text=_claudeQuotaFile,Watermark="Claude Code 官方状态栏 JSON 路径"};var claude=Text("尚未读取",15);
        _body.Children.Add(Card(new StackPanel{Spacing=9,Children={Text("Claude Code",17),path,claude,ActionButton("读取额度",async()=>
        {
            using var document=JsonDocument.Parse(await File.ReadAllTextAsync(path.Text?.Trim()??""));
            if(!document.RootElement.TryGetProperty("rate_limits",out var limits))throw new IOException("状态文件没有额度字段。");
            var values=new List<string>();foreach(var(key,label)in new[]{("five_hour","5 小时"),("seven_day","7 天")})
                if(limits.TryGetProperty(key,out var slot)&&slot.ValueKind==JsonValueKind.Object&&slot.TryGetProperty("used_percentage",out var value)&&value.TryGetDouble(out var used))
                {

                    long? reset=slot.TryGetProperty("resets_at",out var resetAt)&&DateTimeOffset.TryParse(resetAt.ToString(),out var resetTime)?resetTime.ToUnixTimeSeconds():null;
                    values.Add(label + " · " + Describe(new(key, used, reset)));
                    ObserveAgentQuota("Claude",[new(key,used,reset)]);
                }
            claude.Text=values.Count>0?string.Join(" · ",values):"未找到可用额度";_claudeQuotaFile=path.Text!.Trim();LocalDataStore.WriteProtected("claude-quota-path.json",_claudeQuotaFile);
        })}}));
        RenderQuotaProfiles();
    }
}
