using System;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Island.App.Persistence;

internal static class NotesStore
{
    private const string FileName = "notes.bin";

    public static string Load()
    {
        if (LocalDataStore.ReadProtected<string>(FileName) is { } saved) return saved;

        var directory = Path.Combine(LocalDataStore.DirectoryPath, "notes");
        if (!Directory.Exists(directory)) return "";

        var entries = Directory.EnumerateFiles(directory, "*.bin").OrderBy(path => path, StringComparer.Ordinal)
            .Select(path => Path.GetFileNameWithoutExtension(path))
            .Where(name => DateOnly.TryParseExact(name, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            .Select(name => (Date: name, Text: LocalDataStore.ReadProtected<string>($"notes/{name}.bin")))
            .Where(entry => !string.IsNullOrEmpty(entry.Text))
            .ToArray();
        if (entries.Length == 0) return "";

        var text = entries.Length == 1 ? entries[0].Text! : string.Join(Environment.NewLine + Environment.NewLine,
            entries.Select(entry => entry.Date + Environment.NewLine + entry.Text));
        Save(text);
        return text;
    }

    public static void Save(string text) => LocalDataStore.WriteProtected(FileName, text);
}
