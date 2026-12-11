using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Island.App.Providers;
using Island.App.Persistence;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private Func<Task>? _refreshMusic;
    private DateTimeOffset _lastMusic;
    private bool _musicBusy;
    private bool _neteaseSelected = Load<bool>("netease-player.json");
    private bool _onlineLyrics = Load<bool>("online-lyrics.json");
    private readonly NeteaseLyrics _neteaseLyrics = new();
    private readonly LrcLibLyrics _lrcLib = new();
    private static readonly HttpClient ArtworkClient = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(5), MaxResponseContentBufferSize = 2 * 1024 * 1024
    };

    private static async Task<Avalonia.Media.Imaging.Bitmap?> SpotifyCover(string? url, CancellationToken cancellation)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            uri.Host != "i.scdn.co" || !uri.IsDefaultPort || uri.UserInfo.Length > 0) return null;
        try
        {
            byte[] bytes = await ArtworkClient.GetByteArrayAsync(uri, cancellation);
            using var stream = new MemoryStream(bytes);
            return Avalonia.Media.Imaging.Bitmap.DecodeToWidth(stream, 96);
        }
        catch (Exception error) when (error is HttpRequestException or IOException or ArgumentException or OperationCanceledException)
        {
            return null;
        }
    }
    private (string Title, string Artist, double Duration)? _lastLyricLookup;
    private IReadOnlyList<Island.Core.Events.LyricLine> _onlineLines = [];

    private static readonly string[] MusicPlayers = ["Apple Music / Spotify", "网易云音乐"];

    private void SetMusicPlayer(bool netease)
    {
        LocalDataStore.WriteProtected("netease-player.json", netease);
        _neteaseSelected = netease;
    }

    private void SetOnlineLyrics(bool enabled)
    {
        LocalDataStore.WriteProtected("online-lyrics.json", enabled);
        _onlineLyrics = enabled;
        _lastLyricLookup = null;
        if (!enabled) _onlineLines = [];
    }

    private async Task ControlMusic(string action)
    {
        if (!_neteaseSelected)
        {
            await MacServices.MusicCommand(_track, action);
            return;
        }

        string key = action switch
        {
            "previous track" => "key code 123",
            "next track" => "key code 124",
            "playpause" => "keystroke \"p\"",
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };
        await MacServices.AppleScript($$"""
            if application id "com.netease.163music" is not running then error "请先打开网易云音乐"
            tell application "System Events" to {{key}} using {command down, option down}
            """);
        _lyricClock.Reset();
        UpdateSummary();
    }
    private void ShowMusic()
    {
        _body.Children.Clear();
        var title=Text("暂无播放",24);var artist=Muted("Apple Music / Spotify",14);
        var lyric=Text("暂无同步歌词",18);lyric.HorizontalAlignment=HorizontalAlignment.Center;
        var position=new Slider{Minimum=0,Maximum=1,Value=0};var time=Muted("00:00 / 00:00",11);
        var volume=new Slider{Minimum=0,Maximum=100,Value=50,Width=170};
        var cover = new Image { Width = 64, Height = 64, IsVisible = false };
        string? artworkUrl = null;
        void ClearCover()
        {
            var previous = cover.Source as IDisposable;
            cover.Source = null;
            cover.IsVisible = false;
            artworkUrl = null;
            previous?.Dispose();
        }
        cover.DetachedFromVisualTree += (_, _) => ClearCover();
        _body.Children.Add(Card(Row(cover, new StackPanel{Spacing=8,Margin=new Thickness(4,10),Children={title,artist,position,time}})));
        var player = new ComboBox { ItemsSource = MusicPlayers, SelectedIndex = _neteaseSelected ? 1 : 0 };
        _body.Children.Add(Row(player));
        var neteaseHelp = Muted("在网易云开启全局快捷键，并设置 ⌘⌥P 播放/暂停、⌘⌥←/→ 切歌。首次控制需允许辅助功能及自动化。");
        var openNetease = ActionButton("打开网易云音乐", () => MacServices.OpenChat("com.netease.163music", "网易云音乐"));
        _body.Children.Add(openNetease);
        _body.Children.Add(neteaseHelp);
        var neteaseLyrics = new StackPanel { Spacing = 6 };
        RenderNeteaseLyrics(neteaseLyrics);
        _body.Children.Add(neteaseLyrics);
        var online = new CheckBox { Content = "允许向网易云和 LRCLIB 发送曲名、歌手以匹配歌词", IsChecked = _onlineLyrics };
        online.IsCheckedChanged += (_, _) => SetOnlineLyrics(online.IsChecked == true);
        _body.Children.Add(online);
        player.SelectionChanged += async (_, _) =>
        {
            if (player.SelectedIndex < 0) return;
            SetMusicPlayer(player.SelectedIndex == 1);
            await Refresh();
        };
        var controls=Row(ActionButton("◀◀",async()=>{await ControlMusic("previous track");await Refresh();}),
            ActionButton("播放 / 暂停",async()=>{await ControlMusic("playpause");await Refresh();}),
            ActionButton("▶▶",async()=>{await ControlMusic("next track");await Refresh();}),ActionButton("刷新",Refresh));
        controls.HorizontalAlignment=HorizontalAlignment.Center;_body.Children.Add(controls);
        _body.Children.Add(new Border{Child=lyric,Padding=new Thickness(12,25)});
        _body.Children.Add(Row(Muted("系统音量"),volume,ActionButton("应用",async()=>await MacServices.AppleScript($"set volume output volume {(int)volume.Value}"))));
        _body.Children.Add(Muted("首次控制播放器时，macOS 可能请求自动化权限。可在设置中指定本地 LRC 歌词目录。",11));
        position.PointerReleased+=async(_,_)=>{if(_track is{}track && track.Duration>0){try{await MacServices.SeekMusic(track,position.Value);await Refresh();}catch(Exception ex){_status.Text=FriendlyError(ex);}}};
        async Task Refresh()
        {
            openNetease.IsVisible = neteaseHelp.IsVisible = neteaseLyrics.IsVisible = _neteaseSelected;
            online.IsVisible = position.IsVisible = time.IsVisible = lyric.IsVisible = !_neteaseSelected;
            if (_neteaseSelected)
            {
                _track = null;
                ClearCover();
                title.Text = "网易云音乐";
                artist.Text = "播放控制";
                return;
            }
            if(_musicBusy)return;_musicBusy=true;_lastMusic=DateTimeOffset.Now;
            try
            {
                _track=await MacServices.ReadMusic();
                if (_neteaseSelected) return;
                if(_track is not{}track){ClearCover();title.Text="暂无播放";artist.Text="在 Apple Music 或 Spotify 中播放音乐";lyric.Text="暂无同步歌词";return;}
                if (artworkUrl != track.Artwork)
                {
                    ClearCover();
                    artworkUrl = track.Artwork;
                    var picture = await SpotifyCover(track.Artwork, _lifetime.Token);
                    if (artworkUrl == track.Artwork && !_neteaseSelected)
                    {
                        cover.Source = picture;
                        cover.IsVisible = picture is not null;
                    }
                    else picture?.Dispose();
                }
                title.Text=track.Title;artist.Text=$"{track.Artist} · {track.App}";
                if(!position.IsPointerOver){position.Maximum=Math.Max(1,track.Duration);position.Value=track.Position;}
                time.Text=$"{TimeSpan.FromSeconds(Math.Max(0,track.Position)):mm\\:ss} / {TimeSpan.FromSeconds(Math.Max(0,track.Duration)):mm\\:ss}";
                var lines = LocalLyrics.Find(_prefs.Lyrics, track.Title, track.Artist, null, track.App);
                if (lines.Count == 0 && _onlineLyrics)
                {
                    var lookup = (track.Title, track.Artist, track.Duration);
                    if (_lastLyricLookup != lookup)
                    {
                        _lastLyricLookup = lookup;
                        _onlineLines = await _neteaseLyrics.FindByTrackAsync(track.Title, track.Artist,
                            TimeSpan.FromSeconds(track.Duration), _lifetime.Token);
                        if (_onlineLyrics && _onlineLines.Count == 0)
                            _onlineLines = await _lrcLib.FindAsync(track.Title, track.Artist, "",
                                TimeSpan.FromSeconds(track.Duration), _lifetime.Token);
                    }
                    if (_onlineLyrics && !_neteaseSelected) lines = _onlineLines;
                }
                lyric.Text = lines.LastOrDefault(line => line.At.TotalSeconds <= track.Position)?.Text ?? "暂无同步歌词";
            }
            catch(Exception ex){_status.Text=FriendlyError(ex);}
            finally{_musicBusy=false;}
        }
        _refreshMusic=Refresh;
        if (!_previewMode || _neteaseSelected) _ = Refresh();
        else openNetease.IsVisible = neteaseHelp.IsVisible = neteaseLyrics.IsVisible = false;
    }
}
