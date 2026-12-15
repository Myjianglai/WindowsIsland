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

    private void WidgetSettings()
    {
        var selected = (_prefs.CompactWidgets ?? []).ToList();
        void Save()
        {
            _prefs = _prefs with { CompactWidgets = selected.ToArray() };
            SavePreferences();
        }
        foreach (var name in selected.Concat(new[] { "配额环", "音乐", "系统监控", "设备电量", "待办提醒" }).Distinct().ToArray())
        {
            var toggle = new ToggleSwitch { IsChecked = selected.Contains(name), OnContent = null, OffContent = null };
            toggle.IsCheckedChanged += (_, _) =>
            {
                if (toggle.IsChecked == true) selected.Add(name); else selected.Remove(name);
                Save();
            };
            void Move(int delta)
            {
                int from = selected.IndexOf(name);
                int to = from + delta;
                if (from < 0 || to < 0 || to >= selected.Count) return;
                (selected[from], selected[to]) = (selected[to], selected[from]);
                Save();
                RenderSettings("收起样式");
            }
            AddSettingsRow(name, Row(toggle, Flat("↑", () => Move(-1)), Flat("↓", () => Move(1))));
        }
    }

    private void ComposeWidgets(Control main, bool metrics)
    {
        _widgets.Children.Clear();
        main.IsVisible = true;
        if (metrics || _prefs.Clock) _widgets.Children.Add(main);
        foreach (var widget in _prefs.CompactWidgets ?? [])
        {
            switch (widget)
            {
                case "配额环":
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
                        _widgets.Children.Add(ring);
                    }
                    break;
                case "音乐" when _track?.Playing == true || CurrentNeteaseLyric() != null:
                    if (_prefs.Cover && _widgetCover != null) _widgets.Children.Add(new Image { Source = _widgetCover, Width = 24, Height = 24 });
                    if (_prefs.Rhythm) _widgets.Children.Add(Text(DateTime.Now.Second % 2 == 0 ? "▃▆▂" : "▅▂▅"));
                    if (_prefs.MusicPreview != "不显示文字")
                        Caption(_prefs.MusicPreview == "歌名" ? _track?.Title ?? "网易云音乐" : CurrentNeteaseLyric() ?? _widgetLyric ?? _track?.Title);
                    break;
                case "设备电量": Caption(_batteryStatus.Level); break;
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
