using Avalonia.Controls;
using Island.App.Persistence;
using Avalonia.Input;
using System.Runtime.InteropServices;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private bool _richClipboard = Load<bool>("rich-clipboard.json");
    private long _richClipboardChange = -1;
    private const string Objc = "/usr/lib/libobjc.A.dylib";
    [DllImport(Objc)] private static extern IntPtr objc_getClass(string name);
    [DllImport(Objc)] private static extern IntPtr sel_registerName(string name);
    [DllImport(Objc, EntryPoint = "objc_msgSend")] private static extern IntPtr PasteboardSend(IntPtr target, IntPtr selector);

    private static readonly DataFormat<byte[]> Html = DataFormat.CreateBytesPlatformFormat("public.html");
    private static readonly DataFormat<byte[]> Rtf = DataFormat.CreateBytesPlatformFormat("public.rtf");
    private sealed record RichText(byte[]? Html, byte[]? Rtf, string? Plain);

    private readonly List<(string Label, byte[]? Png, string[]? Paths, RichText? Rich)> _richHistory = [];

    private sealed record RichEntry(string Label, byte[]? Png, string[]? Paths, RichText? Rich);
    private void SaveRich()
    {
        var entries = _richHistory.Select(item => new RichEntry(item.Label, item.Png, item.Paths, item.Rich));
        LocalDataStore.WriteProtected("rich-history.json", _prefs.SessionOnly || !_richClipboard ? Array.Empty<RichEntry>() : entries.ToArray());
    }

    private async Task PollRichClipboard()
    {
        if (!_richClipboard || Clipboard is not { } clipboard) return;
        var pasteboard = PasteboardSend(objc_getClass("NSPasteboard"), sel_registerName("generalPasteboard"));
        long change = PasteboardSend(pasteboard, sel_registerName("changeCount")).ToInt64();
        if (change == _richClipboardChange) return;
        _richClipboardChange = change;
        var files = await clipboard.TryGetFilesAsync();
        if (files is { Length: > 0 })
        {
            try
            {
                var paths = files.Take(100).Select(item => item.TryGetLocalPath()).OfType<string>().ToArray();
                if (paths.Length > 0 && !_richHistory.Any(item => item.Paths?.SequenceEqual(paths) == true))
                    RememberRich($"{paths.Length} 个文件 · {Path.GetFileName(paths[0])}", null, paths);
            }
            finally { foreach (var file in files) file.Dispose(); }
            return;
        }
        byte[]? html = Bounded(await clipboard.TryGetValueAsync(Html));
        byte[]? rtf = Bounded(await clipboard.TryGetValueAsync(Rtf));
        if (html is not null || rtf is not null)
        {
            string? plain = await clipboard.TryGetTextAsync();
            if (plain?.Length > 16000) plain = plain[..16000];
            if (!_richHistory.Any(item => item.Rich is { } old && Same(old.Html, html) && Same(old.Rtf, rtf)))
                RememberRich(html is not null ? "富文本 · HTML" : "富文本 · RTF", null, null, new(html, rtf, plain));
            return;
        }
        if (!_prefs.RecordImages) return;
        using var bitmap = await clipboard.TryGetBitmapAsync();
        if (bitmap is null || (long)bitmap.PixelSize.Width * bitmap.PixelSize.Height > 8_000_000) return;
        using var buffer = new MemoryStream();
        bitmap.Save(buffer);
        if (buffer.Length > 4 * 1024 * 1024) return;
        var png = buffer.ToArray();
        if (!_richHistory.Any(item => item.Png?.AsSpan().SequenceEqual(png) == true))
            RememberRich($"图片 · {bitmap.PixelSize.Width} × {bitmap.PixelSize.Height}", png, null);
    }

    private static byte[]? Bounded(byte[]? bytes) => bytes is { Length: > 0 and <= 1_048_576 } ? bytes : null;
    private static bool Same(byte[]? a, byte[]? b) => a is null ? b is null : b is not null && a.AsSpan().SequenceEqual(b);

    private void RememberRich(string label, byte[]? png, string[]? paths, RichText? rich = null)
    {
        _richHistory.Insert(0, (label, png, paths, rich));
        if (_richHistory.Count > 10) _richHistory.RemoveAt(10);
        if (!_prefs.SessionOnly) SaveRich();
        if (_expanded && _page == "剪贴板") ShowClipboard();
    }

    private void RenderRichClipboard(StackPanel list, string filter, string query, Action refresh, Func<Task>? afterCopy = null)
    {
        if (!_richClipboard || filter is "收藏" or "文字") return;
        foreach (var entry in _richHistory)
        {
            if (filter == "图片" && entry.Png == null || filter == "文件" && entry.Paths == null) continue;
            if (!entry.Label.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                entry.Rich?.Plain?.Contains(query, StringComparison.OrdinalIgnoreCase) != true &&
                entry.Paths?.Any(path => path.Contains(query, StringComparison.OrdinalIgnoreCase)) != true) continue;
            list.Children.Add(Row(ActionButton(entry.Label, async () =>
            {
                if (Clipboard is not { } clipboard) return;
                if (entry.Rich is { } rich)
                {
                    var transfer = new DataTransfer();
                    var item = new DataTransferItem();
                    if (rich.Html is not null) item.Set(Html, rich.Html);
                    if (rich.Rtf is not null) item.Set(Rtf, rich.Rtf);
                    if (rich.Plain is not null) item.SetText(rich.Plain);
                    transfer.Add(item);
                    await clipboard.SetDataAsync(transfer);
                    if (afterCopy != null) await afterCopy();
                    return;
                }
                if (entry.Png is { } png)
                {
                    using var image = new Bitmap(new MemoryStream(png));
                    await clipboard.SetBitmapAsync(image);
                    if (afterCopy != null) await afterCopy();
                    return;
                }
                var files = new List<IStorageItem>();
                try
                {
                    foreach (var path in entry.Paths ?? [])
                    {
                        IStorageItem? item = Directory.Exists(path) ? await StorageProvider.TryGetFolderFromPathAsync(path)
                            : await StorageProvider.TryGetFileFromPathAsync(path);
                        if (item is not null) files.Add(item);
                    }
                    if (files.Count == 0) throw new IOException("原文件已移动或不可访问。");
                    await clipboard.SetFilesAsync(files);
                    if (afterCopy != null) await afterCopy();
                }
                finally { foreach (var item in files) item.Dispose(); }
            }), Flat("移除", () => { _richHistory.Remove(entry); SaveRich(); refresh(); })));
        }
    }
}
