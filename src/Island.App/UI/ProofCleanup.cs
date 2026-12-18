using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Island.App.Persistence;

namespace Island.App.UI;

internal sealed class ProofCleanup
{
    internal const string Loose = "未归档";
    internal record Entry(string Month, string File, long Bytes, long Modified, string Record);
    internal readonly Entry[] Entries;
    readonly string root;
    internal string Root => root;
    readonly ClaimData data;

    internal ProofCleanup(ClaimData data, string root)
    {
        this.data = data;
        this.root = root;
        var entries = new List<Entry>();
        foreach (var file in ProofStorage.Files(root))
        {
            var month = IslandStorage.Same(root, file.DirectoryName!) ? Loose : file.Directory!.Name;
            entries.Add(new(month, file.FullName, file.Length, file.LastWriteTimeUtc.Ticks, ""));
        }
        foreach (var item in data.Files)
        {
            var path = ProofStorage.Location(root, item.Month, item.File);
            if (!IslandStorage.Same(path, item.File)) throw new IOException("凭证路径已更改，请重新打开设置。");
            entries.Add(new("20" + item.Month, "", 0, 0, System.Text.Json.JsonSerializer.Serialize(item)));
        }
        foreach (var key in data.Sent.Keys.Union(data.Replies.Keys))
            entries.Add(new("20" + key, "", 0, 0, "提交记录"));
        Entries = entries.OrderBy(x => x.Month).ThenBy(x => x.File).ThenBy(x => x.Record).ToArray();
    }

    internal int Delete(HashSet<string> months, Action save)
    {
        var selected = Entries.Where(e => months.Contains(e.Month)).ToArray();
        if (!selected.SequenceEqual(new ProofCleanup(data, root).Entries.Where(e => months.Contains(e.Month))))
            throw new IOException("记录已变化，请重新选择。");
        var files = selected.Where(x => x.File != "").ToArray();
        foreach (var file in files) ProofStorage.Verify(file.File);
        var previous = (data.Files, data.Sent, data.Replies, data.Status);
        try
        {
            data.Files = data.Files.Where(f => !months.Contains("20" + f.Month)).ToList();
            data.Sent = data.Sent.Where(x => !months.Contains("20" + x.Key)).ToDictionary();
            data.Replies = data.Replies.Where(x => !months.Contains("20" + x.Key)).ToDictionary();
            data.Status = "";
            save();
        }
        catch
        {
            (data.Files, data.Sent, data.Replies, data.Status) = previous;
            throw;
        }
        int retained = 0;
        foreach (var file in files)
        {
            try { File.Delete(file.File); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { retained++; }
        }
        foreach (var folder in files.Select(x => Path.GetDirectoryName(x.File)!).Distinct())
        {
            if (IslandStorage.Same(folder, root)) continue;
            try { Directory.Delete(folder, false); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return retained;
    }
}
