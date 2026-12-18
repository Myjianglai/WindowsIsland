using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Island.App.Providers;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private readonly StackPanel _widgets = new() { Orientation = Orientation.Horizontal, Spacing = 9, VerticalAlignment = VerticalAlignment.Center };
    private string? _widgetArtwork;
    private Bitmap? _widgetCover;
    private string? _widgetLyric;

    private const string JiraWidget = "Jira 月度工时（三段式）";
    private static readonly string[] WidgetNames = ["配额环", "音乐", "系统监控", "设备电量", "时间", "待办提醒", JiraWidget];

    private IEnumerable<string> WidgetOrder() =>
        (_prefs.CompactOrder ?? _prefs.CompactWidgets ?? []).Concat(WidgetNames).Where(WidgetNames.Contains).Distinct();

    private void RenderCompactSettings()
    {
        void Options(string label, string[] choices, string current, Action<string> apply)
        {
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
            foreach (var choice in choices)
            {
                void Select()
                {
                    apply(choice);
                    SavePreferences();
                    RenderSettings("收起样式");
                }
                buttons.Children.Add(current == choice ? Primary(choice, Select) : Flat(choice, Select));
            }
            AddSettingsRow(label, buttons);
        }

        SettingsSection("收起样式");
        Options("收起形态", ["刘海", "胶囊", "指示条"], _prefs.Shape, shape => _prefs = _prefs with { Shape = shape });
        bool strip = _prefs.Shape == "指示条";
        if (!strip)
        {
            SettingsSection($"显示内容 · {_prefs.Shape}（可拖动排序）");
            WidgetSettings();
            AddSettingsRow("配置电量显示", Flat("显示与设备 ›", () => RenderSettings("显示与设备")));
            SettingsSection("音乐预览");
            AddSettingsChoice("预览文字", ["不显示文字", "歌名", "当前歌词"], _prefs.MusicPreview, value =>
            { _prefs = _prefs with { MusicPreview = value }; SavePreferences(); });
            AddSettingsToggle("显示专辑封面", _prefs.Cover, enabled => { _prefs = _prefs with { Cover = enabled }; SavePreferences(); });
            AddSettingsToggle("显示律动条", _prefs.Rhythm, enabled => { _prefs = _prefs with { Rhythm = enabled }; SavePreferences(); });
        }

        SettingsSection("尺寸与位置");
        Options("贴靠位置", ["顶部", "底部", "左侧", "右侧"], _prefs.Edge, edge =>
        {
            _prefs = _prefs with { Edge = edge };
            ClearWindowPlacement();
        });
        if (!strip)
        {
            int width = Math.Clamp(_prefs.CompactWidth == 0 ? _prefs.FixedWidth : _prefs.CompactWidth, 72, 720);
            Slider? manual = null;
            AddSettingsToggle("自适应宽度", _prefs.CompactWidth == 0, enabled =>
            {
                _prefs = _prefs with { CompactWidth = enabled ? 0 : width, FixedWidth = width };
                manual!.IsEnabled = !enabled;
                SavePreferences();
            });
            manual = AddSettingsSlider("宽度（沿停靠边）", 72, 720, width, value =>
            {
                width = value;
                _prefs = _prefs with { CompactWidth = value, FixedWidth = value };
                SavePreferences();
            });
            manual.IsEnabled = _prefs.CompactWidth != 0;
            AddSettingsSlider("高度（垂直停靠边）", 24, 64, _prefs.CompactHeight, value =>
            { _prefs = _prefs with { CompactHeight = value }; SavePreferences(); });
        }
        AddSettingsSlider("岛体大小（%）", 80, 140, _prefs.Scale, value => { _prefs = _prefs with { Scale = value }; SavePreferences(); });
        AddSettingsSlider("沿停靠边的位置（%）", 0, 100, _prefs.EdgePosition, value =>
        { _prefs = _prefs with { EdgePosition = value }; ClearWindowPlacement(); SavePreferences(); });
        AddSettingsToggle("OLED 像素偏移", _prefs.PixelShift, value => { _prefs = _prefs with { PixelShift = value }; SavePreferences(); });
        AddSettingsToggle("极简模式", _prefs.Minimal, value => { _prefs = _prefs with { Minimal = value }; SavePreferences(); });
    }

    private void WidgetSettings()
    {
        var order = WidgetOrder().ToList();
        foreach (var name in order.ToArray())
        {
            var label = name switch { "音乐" => "正在播放的音乐", "设备电量" => "设备与电脑电量", _ => name };
            bool enabled = name switch
            {
                "时间" => _prefs.Clock,
                JiraWidget => ShowJiraSettlement,
                _ => _prefs.CompactWidgets?.Contains(name) == true
            };
            var toggle = new ToggleSwitch { IsChecked = enabled, OnContent = null, OffContent = null };
            Avalonia.Automation.AutomationProperties.SetName(toggle, label);
            toggle.IsCheckedChanged += (_, _) =>
            {
                bool show = toggle.IsChecked == true;
                if (name == JiraWidget)
                {
                    _prefs = _prefs with { CompactJiraSettlement = show };
                    _jiraSyncError = null;
                    _nextJiraRefresh = DateTimeOffset.MinValue;
                }
                else if (name == "时间") _prefs = _prefs with { Clock = show };
                else
                {
                    var selected = (_prefs.CompactWidgets ?? []).ToHashSet();
                    if (show) selected.Add(name); else selected.Remove(name);
                    _prefs = _prefs with { CompactWidgets = order.Where(selected.Contains).ToArray(), CompactOrder = order.ToArray() };
                }
                SavePreferences();
                if (name == JiraWidget && !_previewMode) _ = RefreshJiraCompact(force: true);
            };
            int from = order.IndexOf(name);
            void Move(int delta)
            {
                int to = Math.Clamp(from + delta, 0, order.Count - 1);
                if (from == to) return;
                order.RemoveAt(from);
                order.Insert(to, name);
                _prefs = _prefs with { CompactOrder = order.ToArray() };
                SavePreferences();
                RenderSettings("收起样式");
            }
            var handle = Text("⠿", 18);
            handle.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.SizeAll);
            ToolTip.SetTip(handle, "拖动排序");
            double start = 0;
            handle.PointerPressed += (_, e) => { start = e.GetPosition(handle).Y; e.Pointer.Capture(handle); };
            handle.PointerReleased += (_, e) =>
            {
                if (e.Pointer.Captured != handle) return;
                e.Pointer.Capture(null);
                Move((int)Math.Round((e.GetPosition(handle).Y - start) / (46 + _settingsBody.Spacing)));
            };
            var up = Flat("↑", () => Move(-1));
            var down = Flat("↓", () => Move(1));
            up.IsEnabled = from > 0;
            down.IsEnabled = from < order.Count - 1;
            AddSettingsRow(label, Row(handle, up, down, toggle));
        }
    }

    private void ComposeWidgets(Control main, bool metrics)
    {
        _widgets.Children.Clear();
        main.IsVisible = true;
        foreach (var widget in WidgetOrder())
        {
            if (widget == JiraWidget)
            {
                if (metrics || (_jiraCredentials != null && _summary.Text != CompactClock(DateTime.Now) && _summary.Text != "Island"))
                    _widgets.Children.Add(main);
                continue;
            }
            if (widget == "时间")
            {
                if (_prefs.Clock) Caption(CompactClock(DateTime.Now));
                continue;
            }
            if (_prefs.CompactWidgets?.Contains(widget) != true) continue;
            switch (widget)
            {
                case "配额环":
                    foreach(var manual in ManualBalances().Take(_prefs.MultipleRings?4:1))
                    {
                        _widgets.Children.Add(AgentBrand(manual.Source));
                        _widgets.Children.Add(Text(manual.Name+" "+manual.Value,12));
                    }
                    foreach (var (key, slot) in _agentQuotaSlots.Take(_prefs.MultipleRings ? 4 : 1))
                    {
                        var ring = new Grid { Width = 24, Height = 24 };
                        ring.Children.Add(new DashboardRing { Value = _prefs.RemainingQuota ? 1 - slot.Used / 100 : slot.Used / 100, Thickness = 2 });
                        if (_prefs.RingInitial)
                        {
                            var initial = Text(key[..1], 10);
                            initial.HorizontalAlignment = HorizontalAlignment.Center;
                            ring.Children.Add(initial);
                        }
                        ToolTip.SetTip(ring, $"{key} · 已用 {slot.Used:0.#}%");
                        _widgets.Children.Add(AgentBrand(key.Split('/')[0]));
                        _widgets.Children.Add(Text($"{key.Split('/')[0]}  {100-slot.Used:0.#}%",12));
                        _widgets.Children.Add(ring);
                    }
                    break;
                case "音乐" when _track?.Playing == true || CurrentNeteaseLyric() != null:
                    if (_prefs.Cover && _widgetCover != null) _widgets.Children.Add(new Image { Source = _widgetCover, Width = 24, Height = 24 });
                    if (_prefs.Rhythm) _widgets.Children.Add(Text(DateTime.Now.Second % 2 == 0 ? "▃▆▂" : "▅▂▅"));
                    if (_prefs.MusicPreview != "不显示文字")
                        Caption(_prefs.MusicPreview == "歌名" ? _track?.Title ?? "网易云音乐" : CurrentNeteaseLyric() ?? _widgetLyric ?? _track?.Title);
                    break;
                case "设备电量":
                    Caption(_batteryStatus.Level);
                    foreach (var device in _compactDevices) Caption($"{device.Name} {device.Level}");
                    break;
                case "系统监控": Caption($"CPU {_cpuValue.Text} · 内存 {_memoryValue.Text}"); break;
                case "待办提醒" when _prefs.TodoEnabled: Caption(_todo.GetPreview(DateTimeOffset.Now, _prefs.CarryTodo)?.Text); break;
            }
        }
        if (_widgets.Children.Count == 0) _widgets.Children.Add(main);
        void Caption(string? value)
        {
            if (string.IsNullOrEmpty(value)) return;
            var text = Text(value, 12);
            text.MaxWidth = 210;
            text.TextWrapping = Avalonia.Media.TextWrapping.NoWrap;
            text.TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis;
            _widgets.Children.Add(text);
        }
    }

    private async Task RefreshWidgetTrack()
    {
        if (_musicBusy || _neteaseSelected) return;
        _musicBusy = true;
        _lastMusic = DateTimeOffset.Now;
        try
        {
            _track = await MacServices.ReadMusic();
            if (_track is not { Playing: true } track) return;
            _widgetLyric = LocalLyrics.Find(_prefs.Lyrics, track.Title, track.Artist, null, track.App)
                .LastOrDefault(line => line.At.TotalSeconds <= track.Position)?.Text;
            if (_prefs.Cover && _widgetArtwork != track.Artwork)
            {
                var image = await SpotifyCover(track.Artwork, _lifetime.Token);
                _widgetCover?.Dispose();
                _widgetCover = image;
                _widgetArtwork = track.Artwork;
            }
        }
        catch (Exception) { _track = null; }
        finally { _musicBusy = false; }
    }
}
