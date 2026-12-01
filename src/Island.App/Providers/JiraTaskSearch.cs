using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using Island.App.Persistence;

namespace Island.App.Providers;

internal sealed record JiraTaskFilter(string[] Project, string[] Type, string[] Status, string[] Version, string[] Developer,
    string[] Assignee, DateTime? DevelopmentFrom = null, DateTime? DevelopmentTo = null,
    DateTime? DesignFrom = null, DateTime? DesignTo = null, string[]? ExtraColumns = null,
    JiraFieldRule[]? ExtraFilters = null)
{
    public string ToJql()
    {
        (string Field, string[] Values)[] filters =
        [
            ("project", Project), ("issuetype", Type), ("status", Status),
            ("fixVersion", Version), ("cf[10108]", Developer), ("assignee", Assignee)
        ];
        var conditions = filters.Where(filter => filter.Values.Length > 0)
            .Select(filter => $"{filter.Field} in ({string.Join(", ", filter.Values.Select(Quote))})").ToList();
        AddDateRange(conditions, "cf[10205]", DevelopmentFrom, DevelopmentTo);
        AddDateRange(conditions, "cf[10302]", DesignFrom, DesignTo);
        foreach (var field in ExtraFilters ?? [])
        {
            if (field.Clause.Length == 0 || field.DefaultValue.Length == 0) continue;
            string name = System.Text.RegularExpressions.Regex.IsMatch(field.Clause, @"\Acf\[\d+\]\z") ? field.Clause : Quote(field.Clause);
            string[] values = field.DefaultValue.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (values.Length == 0) continue;
            if (field.Type == "string" && field.Id != "key") conditions.Add($"{name} ~ {Quote(values[0])}");
            else if (field.Type is "number" or "date" or "datetime") conditions.Add($"{name} = {Quote(values[0])}");
            else conditions.Add($"{name} in ({string.Join(", ", values.Select(Quote))})");
        }
        return (conditions.Count == 0 ? "" : string.Join(" AND ", conditions) + " ") + "ORDER BY updated DESC, key DESC";
    }

    private static void AddDateRange(List<string> conditions, string field, DateTime? from, DateTime? to)
    {
        if (from is DateTime start) conditions.Add($"{field} >= {Quote(start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))}");
        if (to is DateTime end) conditions.Add($"{field} <= {Quote(end.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))}");
    }

    private static string Quote(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
}

internal sealed record JiraTaskPage(JiraTaskRow[] Tasks, int Total);
internal sealed record JiraTaskTotals(decimal Development, decimal Design);

internal sealed record JiraTaskRow(string Key, string Summary, string Status, string Project, string Type,
    string PlannedDesign, string ActualDesign, string PlannedDevelopment, string ActualDevelopment,
    string Assignee, string Developer, string Tester, string Versions, string DesignDate, string DevelopmentDate,
    string Designer, string PlannedTest, string ActualTest)
{
    public Dictionary<string, string> Extra { get; init; } = [];
    public const string SearchFields = "summary,status,project,issuetype,assignee,fixVersions," +
        "customfield_10300,customfield_10301,customfield_10110,customfield_10106,customfield_10108,customfield_10109," +
        "customfield_10302,customfield_10205,customfield_10202,customfield_10200,customfield_10107";

    public static JiraTaskRow FromIssue(JsonNode issue)
    {
        var f = issue["fields"];
        string Value(string id) => JiraClient.Text(f?[id]);
        string Name(string id) => JiraClient.Text(f?[id]?["name"]);
        string User(string id) => JiraClient.Text(f?[id]?["displayName"] ?? f?[id]?["name"]);
        return new JiraTaskRow(JiraClient.Text(issue["key"]), Value("summary"), Name("status"),
            JiraClient.Text(f?["project"]?["key"]), Name("issuetype"),
            Value("customfield_10300"), Value("customfield_10301"), Value("customfield_10110"), Value("customfield_10106"),
            User("assignee"), User("customfield_10108"), User("customfield_10109"),
            string.Join("、", JiraClient.Items(f?["fixVersions"]).Select(version => JiraClient.Text(version["name"]))),
            Value("customfield_10302"), Value("customfield_10205"), User("customfield_10202"),
            Value("customfield_10200"), Value("customfield_10107"))
        {
            Extra = f is JsonObject fields ? fields.ToDictionary(x => x.Key, x => Format(x.Value)) : []
        };
    }

    private static string Format(JsonNode? value) => value switch
    {
        JsonArray array => string.Join("、", array.Select(Format).Where(x => x.Length > 0)),
        JsonObject obj => JiraClient.Text(obj["displayName"] ?? obj["value"] ?? obj["name"] ?? obj["key"] ?? obj["filename"] ?? obj),
        _ => JiraClient.Text(value)
    };
}
