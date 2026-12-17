using System.Text.Json;
using Avalonia.Controls;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private bool _maximizedStrip;
    private bool _desktopBusy;
    private DateTimeOffset _nextDesktop;
    private DateTimeOffset _nextBattery;
    private readonly Dictionary<string, string> _badges = [];
    private static readonly (string Name, string Bundle)[] ChatApps =
    [
        ("微信","com.tencent.xinWeChat"), ("企业微信","com.tencent.WeWorkMac"), ("QQ","com.tencent.qq"),
        ("飞书","com.electron.lark"), ("钉钉","com.alibaba.DingTalkMac"), ("Telegram","ru.keepcoder.Telegram"),
        ("Discord","com.hnc.Discord"), ("WhatsApp","net.whatsapp.WhatsApp")
    ];

    private void CheckBattery(BatteryStatus battery)
    {
        bool low = _prefs.BatteryAlerts && battery is { State: "使用电池", Percent: int level } && level <= _prefs.LowBattery;
        if (low && !_batteryWarned) { _compactAlert = "电量低 · " + battery.Level; _alertEnd = DateTimeOffset.Now.AddSeconds(10); }
        _batteryWarned = low;
    }

    private async void PollDesktop(DateTimeOffset now)
    {
        if (!OperatingSystem.IsMacOS() || _desktopBusy || _nextDesktop > now) return;
        _nextDesktop = now.AddSeconds(3);
        _desktopBusy = true;
        try
        {
            if (_prefs.BatteryAlerts && now >= _nextBattery)
            {
                _nextBattery = now.AddMinutes(1);
                CheckBattery(BatteryStatus.Parse(await MacServices.Run("/usr/bin/pmset", "-g", "batt")));
            }
            bool hide = false;
            _maximizedStrip = false;_macGame=false;_macForce=false;
            if (!_expanded && (Interaction.GameQuiet||Interaction.GameTuck||Interaction.BrowserTuck||Interaction.MaxTuck||_prefs.HideFullscreen || _prefs.MinimizeMaximized || _prefs.AvoidApps.Length > 0))
            {
                var result = await MacServices.Run("/usr/bin/osascript", "-l", "JavaScript", "-e", """
                    const app = Application('System Events').applicationProcesses.whose({frontmost:true})()[0];
                    let data = {name:app.name(), full:false, size:[0,0], pos:[0,0]};
                    try {
                        const win = app.windows[0];
                        data.size = win.size(); data.pos = win.position();
                        data.full = win.attributes.byName('AXFullScreen').value();
                    } catch (_) {}
                    JSON.stringify(data)
                    """);
                using var json = JsonDocument.Parse(result);
                var info = json.RootElement;
                var excluded = _prefs.AvoidApps.Split([',','，'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                hide = excluded.Contains(info.GetProperty("name").GetString(), StringComparer.OrdinalIgnoreCase);
                if (Screens.ScreenFromWindow(this) is { } screen)
                {
                    var pos = info.GetProperty("pos");
                    var size = info.GetProperty("size");
                    var area = screen.WorkingArea;
                    bool covers = pos[0].GetDouble() <= area.X + 4 && pos[1].GetDouble() <= area.Y + 4 &&
                        pos[0].GetDouble() + size[0].GetDouble() >= area.Right - 4 && pos[1].GetDouble() + size[1].GetDouble() >= area.Bottom - 4;
                    hide |= covers && _prefs.HideFullscreen && info.TryGetProperty("full", out var full) && full.ValueKind == JsonValueKind.True;
                    var process=info.GetProperty("name").GetString();
                    _macGame=Interaction.Game(process)||info.TryGetProperty("full",out var gameFull)&&gameFull.ValueKind==JsonValueKind.True;
                    _macForce=Interaction.GameTuck&&_macGame || Interaction.MaxTuck&&covers ||
                        Interaction.BrowserTuck && Island.Core.IslandInteraction.Browser(process);
                    if(_macForce)hide=false;
                    _maximizedStrip = covers && _prefs.MinimizeMaximized;
                }
            }
            Opacity = hide && !_expanded ? 0 : 1;
            IsHitTestVisible = Opacity > 0;
            if (_prefs.ChatAlerts is not { Length: > 0 } names) return;
            var script = """
                const items = Application('System Events').applicationProcesses.byName('Dock').lists[0].uiElements();
                const badges = {};
                for (const item of items) {
                    try {
                        const name = item.name();
                        if (NAMES.includes(name)) badges[name] = String(item.attributes.byName('AXStatusLabel').value() || '');
                    } catch (_) {}
                }
                JSON.stringify(badges)
                """.Replace("NAMES", JsonSerializer.Serialize(names));
            var badges = await MacServices.Run("/usr/bin/osascript", "-l", "JavaScript", "-e", script);
            var current = JsonSerializer.Deserialize<Dictionary<string,string>>(badges) ?? [];
            foreach (var name in names)
            {
                string value = current.GetValueOrDefault(name, "");
                if (_badges.TryGetValue(name, out var old) && old != value && value.Length > 0 &&
                    !(int.TryParse(old, out int before) && int.TryParse(value, out int after) && after <= before))
                {
                    _compactAlert = $"{name} · {value}";
                    _alertEnd = now.AddSeconds(8);
                }
                _badges[name] = value;
            }
        }
        catch (Exception error)
        {
            Opacity = 1;
            IsHitTestVisible = true;
            _nextDesktop = now.AddMinutes(1);
            if (_settingsWindow?.IsVisible == true) SettingsFeedback("请检查 macOS 辅助功能与自动化权限。" + FriendlyError(error));
        }
        finally { _desktopBusy = false; }
    }
}
