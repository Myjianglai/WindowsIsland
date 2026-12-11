using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Island.App.Providers;
using Island.Core.Events;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private IReadOnlyList<LyricLine> _neteaseTrackLyrics = [];
    private readonly Stopwatch _lyricClock = new();
    private TimeSpan _lyricStart;

    private string? CurrentNeteaseLyric()
    {
        if (!_neteaseSelected || !_lyricClock.IsRunning) return null;
        var position = _lyricStart + _lyricClock.Elapsed;
        if (_neteaseTrackLyrics.Count == 0 || position > _neteaseTrackLyrics[^1].At.Add(TimeSpan.FromSeconds(15)))
            return null;
        return _neteaseTrackLyrics.LastOrDefault(line => line.At <= position)?.Text;
    }

    private void RenderNeteaseLyrics(StackPanel panel)
    {
        var link = new TextBox { Watermark = "网易云歌曲链接或歌曲 ID", MinWidth = 220 };
        var position = new TextBox { Watermark = "00:00", Width = 72 };
        var feedback = Muted(_neteaseTrackLyrics.Count > 0 ? "已载入歌词" : "请先载入对应歌曲的歌词");
        void LoadLyrics(IReadOnlyList<LyricLine> lines)
        {
            if (lines.Count == 0) throw new IOException("没有找到带时间轴的歌词。");
            _neteaseTrackLyrics = lines;
            _lyricClock.Reset();
            feedback.Text = $"已载入 {lines.Count} 行歌词";
            UpdateSummary();
        }

        panel.Children.Add(Row(link, ActionButton("获取歌词", async () =>
        {
            string input = link.Text?.Trim() ?? "";
            var id = input.Length is > 0 and <= 20 && input.All(char.IsAsciiDigit) ? input : LocalLyrics.GetNeteaseId(input);
            if (id is null) throw new ArgumentException("请输入网易云歌曲 ID 或带歌曲 ID 的分享链接。");
            feedback.Text = "正在获取歌词…";
            try
            {
                LoadLyrics(await _neteaseLyrics.FindAsync("", "", "orpheus://song/" + id, TimeSpan.Zero, _lifetime.Token));
            }
            catch
            {
                feedback.Text = "未取得歌词，可重试或导入本地 LRC";
                throw;
            }
        }), ActionButton("导入 LRC", async () =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                FileTypeFilter = [new FilePickerFileType("LRC 歌词") { Patterns = ["*.lrc"] }]
            });
            if (files.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
            if (new FileInfo(path).Length > 2 * 1024 * 1024) throw new IOException("歌词文件过大。");
            LoadLyrics(LocalLyrics.Parse(await File.ReadAllTextAsync(path, _lifetime.Token)));
        })));
        panel.Children.Add(Row(Muted("当前播放位置"), position, ActionButton("对齐并显示", () =>
        {
            if (_neteaseTrackLyrics.Count == 0) throw new InvalidOperationException("请先载入歌词。");
            string[] parts = (position.Text?.Trim() ?? "0:00").Split(':');
            if (parts.Length != 2 || !int.TryParse(parts[0], out int minutes) || minutes is < 0 or > 1440 ||
                !int.TryParse(parts[1], out int seconds) || seconds is < 0 or >= 60)
                throw new ArgumentException("请输入分:秒，例如 01:30。");
            _lyricStart = TimeSpan.FromSeconds(minutes * 60 + seconds);
            _lyricClock.Restart();
            feedback.Text = "歌词将在收起条显示，切歌或跳进度后请重新对齐";
            UpdateSummary();
            return Task.CompletedTask;
        }), Flat("停止显示", () =>
        {
            _lyricClock.Reset();
            feedback.Text = "已停止显示";
            UpdateSummary();
        })));
        panel.Children.Add(feedback);
    }
}
