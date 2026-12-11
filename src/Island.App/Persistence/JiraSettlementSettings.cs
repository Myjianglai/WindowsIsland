using System;
using System.Collections.Generic;
using Island.App.Providers;

namespace Island.App.Persistence;

internal sealed record JiraSettlementSettings(JiraSettlementOptions Options, Dictionary<string, decimal> RestDays)
{
    private const string FileName = "jira-settlement.bin";
    public static event Action? Changed;

    public static JiraSettlementSettings Load(string user)
    {
        var accounts = LocalDataStore.ReadProtected<Dictionary<string, JiraSettlementSettings>>(FileName);
        return accounts is not null && accounts.TryGetValue(user.ToUpperInvariant(), out var settings)
            ? settings : new(new(Enabled: false), new());
    }

    public void Save(string user)
    {
        var accounts = LocalDataStore.ReadProtected<Dictionary<string, JiraSettlementSettings>>(FileName) ?? new();
        accounts[user.ToUpperInvariant()] = this;
        LocalDataStore.WriteProtected(FileName, accounts);
        NotifyChanged();
    }

    public static void NotifyChanged() => Changed?.Invoke();
}
