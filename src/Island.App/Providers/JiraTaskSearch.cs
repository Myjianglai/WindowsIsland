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
    public string ToJql(bool includeTesting = false)
    {
        (string Field, string[] Values)[] filters =
        [
            ("project", Project), ("issuetype", Type), ("status", Status),
            ("fixVersion", Version), ("cf[10108]", Developer), ("assignee", Assignee)
        ];
        var conditions = filters.Where(filter => filter.Values.Length > 0)
            .Select(filter =>
            {
                var clause = $"{filter.Field} in ({string.Join(", ", filter.Values.Select(Quote))})";
                return includeTesting && filter.Field == "cf[10108]"
                    ? $"({clause} OR cf[10109] = currentUser())" : clause;
            }).ToList();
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

    internal const string MyReleaseTasks = "cf[10108] = currentUser() OR cf[10109] = currentUser()";

    // The Others tab supplies its own people constraints, independent of the task list's default developer.
    internal JiraTaskFilter ForOtherReleaseTasks() => this with
    {
        Developer = [],
        Assignee = [],
        ExtraFilters = ExtraFilters?.Where(f => f.Id is not ("customfield_10108" or "customfield_10109" or "assignee")).ToArray()
    };

    internal static string OtherReleaseTasks(string[] developers, string[] testers)
    {
        // Jira's != operator excludes empty fields, including issues with only one role assigned.
        var clauses = new List<string>
        {
            "(cf[10108] IS NOT EMPTY OR cf[10109] IS NOT EMPTY)",
            "(cf[10108] IS EMPTY OR cf[10108] != currentUser())",
            "(cf[10109] IS EMPTY OR cf[10109] != currentUser())"
        };
        void AddUsers(string field, string[] people)
        {
            if (people.Length == 0) return;
            var logins = new List<string>();
            foreach (var label in people)
            {
                int start = label.LastIndexOf(" (", StringComparison.Ordinal);
                // Manually entered fragments need the local substring match for this role.
                if (start <= 0 || !label.EndsWith(')')) return;
                logins.Add(Quote(label[(start + 2)..^1]));
            }
            clauses.Add($"{field} in ({string.Join(", ", logins)})");
        }
        AddUsers("cf[10108]", developers);
        AddUsers("cf[10109]", testers);
        return string.Join(" AND ", clauses);
    }

    private static void AddDateRange(List<string> conditions, string field, DateTime? from, DateTime? to)
    {
        if (from is DateTime start) conditions.Add($"{field} >= {Quote(start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))}");
        if (to is DateTime end) conditions.Add($"{field} <= {Quote(end.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))}");
    }

    internal static string Quote(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
}

internal sealed record JiraTaskPage(JiraTaskRow[] Tasks, int Total);

internal sealed record MonthlyHoursSelection(bool Design = true, bool Development = true, bool Test = true)
{
    public bool Any => Design || Development || Test;
    public string Description => string.Join(" + ", new[] { Design ? "设计" : null, Development ? "开发" : null, Test ? "测试" : null }.Where(x => x != null));
}

internal sealed record JiraMonthlyHoursRow(string Key, string Summary, string Type, string Status, JiraStatusTone StatusTone,
    decimal? PlannedDevelopment, decimal? PlannedDesign, decimal? PlannedTest = null)
{
    private int CompletedStage => Status.Trim().ToUpperInvariant() switch
    {
        "设计完成" or "设计已审核" or "开发中" => 1,
        "开发完成" or "测试中" => 2,
        "测试完成" or "已解决" or "关闭" or "已关闭" or "RESOLVED" or "CLOSED" => 3,
        _ => 0
    };
    public decimal? Design => CompletedStage >= 1 ? PlannedDesign : null;
    public decimal? Development => CompletedStage >= 2 ? PlannedDevelopment : null;
    public decimal? Test => CompletedStage >= 3 ? PlannedTest : null;
    public MonthlyHoursSelection Included { get; init; } = new();
    public decimal Total => (Included.Design ? Design ?? 0 : 0) + (Included.Development ? Development ?? 0 : 0)
        + (Included.Test ? Test ?? 0 : 0);

    public static JiraMonthlyHoursRow[] Recalculate(JiraMonthlyHoursRow[] rows, MonthlyHoursSelection included)
    {
        var result = rows.Select(row => row with { Included = included }).ToArray();
        var total = result.Sum(row => row.Total);
        for (int i = 0; i < result.Length; i++)
            result[i] = result[i] with { Share = total > 0 ? result[i].Total / total : 0 };
        return result;
    }

    public decimal Share { get; init; }
}

internal readonly record struct MonthlyWorkStandard(decimal Days, decimal DailyHours)
{
    public static readonly string[] DefaultStatuses = ["设计完成", "设计已审核", "开发中", "开发完成", "测试中", "测试完成", "已解决", "关闭"];
    public decimal Target => Days * DailyHours;
    public decimal? Completion(decimal hours) => Target > 0 ? hours / Target : null;

    public static int Weekdays(DateTime start, DateTime end)
    {
        int count = (end.Date - start.Date).Days + 1;
        if (count <= 0) return 0;
        int weekdays = count / 7 * 5;
        for (int i = 0; i < count % 7; i++)
            if (start.AddDays(i).DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) weekdays++;
        return weekdays;
    }
}

internal sealed record MonthlyTotalSettings(MonthlyHoursSelection Included, MonthlyTotalRule[] Rules);

internal sealed record MonthlyTotalRule(string Name, string Types, string Statuses, string[] Fields)
{
    public static readonly string[] Labels = ["单据数", "计划开发", "计划设计", "计划测试", "合计工时"];
    public static MonthlyTotalRule Default => new("", "", "", Labels);

    public JiraTotalValue[] Calculate(IEnumerable<JiraMonthlyHoursRow> source)
    {
        static HashSet<string> Options(string text) => new(text.Split([',','，','、'],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.OrdinalIgnoreCase);
        var types = Options(Types);
        var statuses = Options(Statuses);
        var rows = source.Where(row => (types.Count == 0 || types.Contains(row.Type)) &&
            (statuses.Count == 0 || statuses.Contains(row.Status))).ToArray();
        decimal[] values = [rows.Length, rows.Sum(r => r.Development ?? 0), rows.Sum(r => r.Design ?? 0),
            rows.Sum(r => r.Test ?? 0), rows.Sum(r => r.Total)];
        return Labels.Select((label, i) => new JiraTotalValue(label, values[i], i == 0 ? "张" : "h"))
            .Where(value => Fields.Contains(value.Label)).ToArray();
    }
}

internal enum JiraStatusTone { Neutral, InProgress, Complete }

internal static class JiraStatusColors
{
    public static JiraStatusTone Resolve(string name, string category)
    {
        name = name.Trim();
        // Jira marks several completed phases as in progress, and 等待验收 as done.
        if (name is "开始" or "开启" or "无法重现" or "任务搁置" or "暂缓设计"
            || name.StartsWith("待", StringComparison.Ordinal) || name.StartsWith("等待", StringComparison.Ordinal)
            || name.Contains("搁置", StringComparison.Ordinal) || name.Contains("暂缓", StringComparison.Ordinal)
            || name.Contains("驳回", StringComparison.Ordinal) || name.EndsWith("不通过", StringComparison.Ordinal)
            || name == "重新打开" || name.Equals("To Do", StringComparison.OrdinalIgnoreCase))
            return JiraStatusTone.Neutral;

        if (name is "关闭" or "已解决" or "已验收" or "无需发版" or "完成发版"
            || name.EndsWith("完成", StringComparison.Ordinal) || name.EndsWith("通过", StringComparison.Ordinal)
            || name.EndsWith("已审核", StringComparison.Ordinal) || name.EndsWith("已审批", StringComparison.Ordinal)
            || name.Equals("Done", StringComparison.OrdinalIgnoreCase))
            return JiraStatusTone.Complete;

        if (name is "产品分析" or "代码审查" || name.EndsWith("中", StringComparison.Ordinal)
            || name.Equals("In Review", StringComparison.OrdinalIgnoreCase))
            return JiraStatusTone.InProgress;

        return category switch
        {
            "done" => JiraStatusTone.Complete,
            "indeterminate" => JiraStatusTone.InProgress,
            _ => JiraStatusTone.Neutral
        };
    }
}

internal sealed record JiraTaskRow(string Key, string Summary, string Status, string Project, string Type,
    string PlannedDesign, string ActualDesign, string PlannedDevelopment, string ActualDevelopment,
    string Assignee, string Developer, string Tester, string Versions, string DesignDate, string DevelopmentDate,
    string Designer, string PlannedTest, string ActualTest)
{
    public sealed record Release(string Name, string Date, bool? Released);
    internal static Release ReadRelease(JsonNode v) => new(JiraClient.Text(v["name"]), JiraClient.Text(v["releaseDate"]),
        bool.TryParse(JiraClient.Text(v["released"]), out var released) ? released : null);
    public string ProjectName { get; init; } = "";
    public string DeveloperLogin { get; init; } = "";
    public string TesterLogin { get; init; } = "";

    public bool IsDeveloperOrTester(string username)
    {
        bool Matches(string login, string displayName) =>
            string.Equals(string.IsNullOrWhiteSpace(login) ? displayName : login, username, StringComparison.OrdinalIgnoreCase);
        return !string.IsNullOrWhiteSpace(username) && (Matches(DeveloperLogin, Developer) || Matches(TesterLogin, Tester));
    }
    public Release[] Releases { get; init; } = [];
    public JiraStatusTone StatusTone { get; init; }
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
            ProjectName = Name("project"),
            DeveloperLogin = JiraClient.Text(f?["customfield_10108"]?["name"] ?? f?["customfield_10108"]?["accountId"]),
            TesterLogin = JiraClient.Text(f?["customfield_10109"]?["name"] ?? f?["customfield_10109"]?["accountId"]),
            Releases = JiraClient.Items(f?["fixVersions"]).Select(ReadRelease).ToArray(),
            StatusTone = JiraStatusColors.Resolve(Name("status"), JiraClient.Text(f?["status"]?["statusCategory"]?["key"])),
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
