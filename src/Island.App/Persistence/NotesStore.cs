using System;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Island.App.Persistence;

internal sealed record TodoNote(Guid Id, string Title, string Text, DateTimeOffset Updated, bool Pinned = false);

internal static class NotesStore
{
    private const string FileName = "notes.bin";
    private const string CollectionFile = "todo-notes.bin";

    public static TodoNote[] LoadCollection()
    {
        if (LocalDataStore.ReadProtected<TodoNote[]>(CollectionFile) is { } saved) return saved;
        string text = Load();
        if (string.IsNullOrWhiteSpace(text)) return [];
        TodoNote[] migrated = [new(Guid.NewGuid(), "原有笔记", text, DateTimeOffset.Now)];
        SaveCollection(migrated);
        return migrated;
    }

    public static void SaveCollection(TodoNote[] notes) => LocalDataStore.WriteProtected(CollectionFile, notes);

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
