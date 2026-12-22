using System;
using System.Collections.Generic;

namespace Island.App.Persistence;

internal sealed record JiraLastEntry(DateTimeOffset SavedAt, string Project, string[] Versions,
    string Developer, string Tester, string Designer, DateTime? DesignDate = null, DateTime? DevelopmentDate = null);

internal sealed record JiraCreateHistory(int Days = 0, JiraLastEntry? Last = null)
{
    private const string FileName = "jira-create-history.dat";
    internal static event Action<string>? Cleared;

    internal bool Expired(DateTimeOffset now) =>
        Days > 0 && Last is not null && (now - Last.SavedAt).TotalDays >= Days;

    private static Dictionary<string, JiraCreateHistory> Read() =>
        new(LocalDataStore.ReadProtected<Dictionary<string, JiraCreateHistory>>(FileName) ?? new(),
            StringComparer.OrdinalIgnoreCase);

    internal static JiraCreateHistory Load(string account)
    {
        var records = Read();
        bool changed = false;
        foreach (var (user, record) in records)
        {
            if (!record.Expired(DateTimeOffset.UtcNow)) continue;
            records[user] = record with { Last = null };
            changed = true;
        }
        if (changed) LocalDataStore.WriteProtected(FileName, records);
        return records.GetValueOrDefault(account) ?? new();
    }

    internal void Save(string account)
    {
        var records = Read();
        var next = Expired(DateTimeOffset.UtcNow) ? this with { Last = null } : this;
        records[account] = next;
        LocalDataStore.WriteProtected(FileName, records);
        if (next.Last is null) Cleared?.Invoke(account);
    }
}
