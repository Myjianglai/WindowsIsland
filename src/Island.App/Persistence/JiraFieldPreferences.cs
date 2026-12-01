using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Island.App.Providers;

namespace Island.App.Persistence;

internal sealed record JiraFieldRule(string Id, string Name, string Type, string Clause, bool Visible, bool Filter,
    bool Required, string DefaultValue, string? ColumnDefaultValue = null, bool? HasFilterDefault = null);

internal static class JiraFieldPreferences
{
    public static event Action<bool>? Changed;

    public static Dictionary<string, JiraFieldRule> Load(bool creation)
    {
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, JiraFieldRule>>(File.ReadAllText(PathFor(creation))) ?? [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    public static void Save(bool creation, Dictionary<string, JiraFieldRule> rules)
    {
        LocalDataStore.WriteAtomic(PathFor(creation), JsonSerializer.SerializeToUtf8Bytes(rules));
        Changed?.Invoke(creation);
    }

    private static string PathFor(bool creation) =>
        Path.Combine(LocalDataStore.DirectoryPath, creation ? "jira-create-fields.json" : "jira-list-fields.json");

    private sealed record SavedFilter(string Username, JiraTaskFilter Filter);

    public static JiraTaskFilter? ReadFilter(string username)
    {
        try
        {
            var saved = LocalDataStore.ReadProtected<SavedFilter>("jira-task-filter.dat");
            return saved is not null && string.Equals(username, saved.Username, StringComparison.OrdinalIgnoreCase) ? saved.Filter : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or System.Security.Cryptography.CryptographicException)
        {
            return null;
        }
    }

    public static void WriteFilter(string username, JiraTaskFilter filter) =>
        LocalDataStore.WriteProtected("jira-task-filter.dat", new SavedFilter(username, filter));
}
