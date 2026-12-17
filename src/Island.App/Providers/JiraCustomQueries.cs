using System;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Island.App.Providers;

internal sealed record JiraSavedFilter(string Id,string Name,string Jql)
{
    public override string ToString()=>Name;
}

internal static class JiraFilterReference
{
    public static string Id(string? reference)
    {
        var value=reference?.Trim()??"";
        if(TryId(value,out var id))return id;
        if(!Uri.TryCreate(value,UriKind.Absolute,out var uri))
            throw new ArgumentException("请粘贴 Jira 过滤器链接或数字 ID，例如 96003。");
        var site=new Uri(JiraClient.Site);
        // Only extract an ID. All authenticated requests use the configured Jira API, never this URL.
        if(uri.Scheme!=site.Scheme||uri.Authority!=site.Authority||uri.UserInfo.Length>0||
            !(uri.AbsolutePath==site.AbsolutePath||uri.AbsolutePath.StartsWith(site.AbsolutePath+"/",StringComparison.Ordinal)))
            throw new ArgumentException("请使用当前 Jira 站点的过滤器链接。");
        foreach(var part in uri.Query.TrimStart('?').Split('&',StringSplitOptions.RemoveEmptyEntries))
        {
            var pair=part.Split('=',2);
            var key=Uri.UnescapeDataString(pair[0]);
            if((key.Equals("filter",StringComparison.OrdinalIgnoreCase)||key.Equals("requestId",StringComparison.OrdinalIgnoreCase))&&
                pair.Length==2&&TryId(Uri.UnescapeDataString(pair[1]),out id))return id;
        }
        var prefix=site.AbsolutePath+"/rest/api/2/filter/";
        if(uri.AbsolutePath.StartsWith(prefix,StringComparison.Ordinal)&&TryId(uri.AbsolutePath.Substring(prefix.Length).TrimEnd('/'),out id))return id;
        throw new ArgumentException("链接中没有过滤器 ID。请在 Jira 中打开已保存的过滤器后，复制地址栏链接。");
    }

    private static bool TryId(string value,out string id)
    {
        id="";
        if(!long.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out var number)||number<=0)return false;
        id=number.ToString(CultureInfo.InvariantCulture);return true;
    }
}

internal sealed record JiraHourMetric(string Id,string Name,string Jql,string Field="customfield_10110",bool ShowInCompact=true)
{
    public static readonly string[] Fields={"customfield_10110","customfield_10106","customfield_10300","count","customfield_10301","customfield_10200"};
    public static readonly string[] FieldNames={"计划开发工时","实际开发工时","计划设计工时","任务数量","实际设计工时","计划测试工时"};
    public override string ToString()=>Name;
}

internal sealed record JiraHoursQuery(string PlannedJql, string CompletedJql,JiraHourMetric[]? Items=null)
{
    public string Key => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Items is null?PlannedJql.Trim()+"\n"+CompletedJql.Trim():System.Text.Json.JsonSerializer.Serialize(Items))));
    public JiraHourMetric[] Metrics(CompletedHoursBasis basis)=>Items??new[]{
        new JiraHourMetric("planned","当月计划",PlannedJql),
        new JiraHourMetric("completed","已完成",CompletedJql,basis==CompletedHoursBasis.ActualDevelopment?"customfield_10106":"customfield_10110")};
    public const string DefaultScope = """project in (HDCS, HB, TM) AND issuetype in (Task, 开发, 技术支持, Improvement, 讨论, Sub-开发, Sub-task) AND status in (Open, "IN PROGRESS", Reopened, resolved, Closed, 设计中, 设计完成, 开发中, 开发完成, 测试中, 测试完成, 设计已审核) AND 计划开发完成时间 >= 2026-11-26 AND 计划开发完成时间 <= 2026-12-26 AND 开发人 in (currentUser())""";
    public const string DefaultSort = " ORDER BY cf[10108] ASC";
    public static JiraHoursQuery Default { get; } = new(DefaultScope+DefaultSort,DefaultScope+DefaultSort,new[]{
        new JiraHourMetric("design-completed","已完成设计工时",DefaultScope+" AND status in (设计完成, 设计已审核, 开发中, 开发完成, 测试中, 测试完成, resolved, Closed)"+DefaultSort,"customfield_10300"),
        new JiraHourMetric("design-planned","计划设计工时",DefaultScope+DefaultSort,"customfield_10300"),
        new JiraHourMetric("development-completed","已完成开发工时",DefaultScope+" AND status in (开发完成, 测试中, 测试完成, resolved, Closed)"+DefaultSort,"customfield_10110"),
        new JiraHourMetric("development-planned","计划开发工时",DefaultScope+DefaultSort,"customfield_10110")});
    public void Validate()
    {
        if(Items is null){JiraQueryText.Validate(PlannedJql);JiraQueryText.Validate(CompletedJql);return;}
        if(Items.Select(item=>item.Id).Distinct().Count()!=Items.Length)throw new ArgumentException("统计项标识重复，请重新新增。");
        foreach(var item in Items)
        {
            if(string.IsNullOrWhiteSpace(item.Id)||string.IsNullOrWhiteSpace(item.Name)||item.Name.Length>30)throw new ArgumentException("每项请填写1–30字的名称。");
            if(!JiraHourMetric.Fields.Contains(item.Field))throw new ArgumentException("请选择有效的统计字段。");
            JiraQueryText.Validate(item.Jql);
        }
    }
}
internal static class JiraQueryText
{
    public static string Validate(string? jql)
    {
        if(string.IsNullOrWhiteSpace(jql))throw new ArgumentException("请填写 JQL 查询条件。");
        if(jql.Length>12000)throw new ArgumentException("JQL 过长，请缩短查询条件。");
        return jql.Trim();
    }
}

internal sealed record JiraTotalValue(string Label, decimal Number, string Unit);
internal sealed record JiraTotalLine(string Title, JiraTotalValue[] Values, string? Error);

internal sealed record JiraTotalField(string Id, string Label, string Unit, bool Visible = true, bool CountFilled = false)
{
    public string Key => CountFilled ? "filled:" + Id : Id;
    public string DisplayName => CountFilled ? Label + " · 非空" : Label;

    public static JiraTotalField FromColumn(string id, string title, string? type, bool visible)
    {
        int index = Array.IndexOf(JiraTotalGroup.Keys, id);
        if (index >= 0) return new(id, JiraTotalGroup.Labels[index], id == "count" ? "条" : "h", visible);
        bool numeric = type?.ToLowerInvariant() is "number" or "integer" or "long" or "float" or "double"
            or "decimal" or "int" or "duration" or "numeric";
        string unit = id is "timespent" or "timeestimate" or "timeoriginalestimate" or "aggregatetimespent"
            or "aggregatetimeestimate" or "aggregatetimeoriginalestimate" ? "秒" : "";
        return new(id, title, numeric ? unit : "条", visible, !numeric);
    }

    public static JiraTotalField[] BuiltIn => JiraTotalGroup.Keys.Select(id => FromColumn(id, id, null, true)).ToArray();
}

internal sealed record JiraTotalGroup(string Name, string Condition, string[] Fields)
{
    public static readonly string[] Keys = ["customfield_10110", "customfield_10300", "customfield_10200",
        "customfield_10106", "customfield_10301", "customfield_10107", "count"];
    public static readonly string[] Labels = ["计划开发", "计划设计", "计划测试", "实际开发", "实际设计", "实际测试", "任务数"];
    public static JiraTotalGroup[] Defaults => [new("", "", Keys[..3])];

    private static string FileName(string account) => "jira-task-totals-" +
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(account.ToUpperInvariant()))) + ".json";

    public static JiraTotalGroup[] VisibleDefaults(System.Collections.Generic.IEnumerable<JiraTotalField> columns)
    {
        var keys = Defaults[0].Fields.Intersect(columns.Where(f => f.Visible).Select(f => f.Key)).ToArray();
        return [new("", "", keys.Length > 0 ? keys : ["count"])];
    }

    public static JiraTotalGroup[] Load(string account, JiraTotalGroup[]? fallback = null) =>
        Island.App.Persistence.LocalDataStore.ReadProtected<JiraTotalGroup[]>(FileName(account)) ?? fallback ?? Defaults;

    public static void Save(string account, JiraTotalGroup[] groups, JiraTotalField[]? columns = null)
    {
        Validate(groups, columns);
        Island.App.Persistence.LocalDataStore.WriteProtected(FileName(account), groups);
    }

    public static void Validate(JiraTotalGroup[] groups, JiraTotalField[]? columns = null)
    {
        var allowed = (columns ?? JiraTotalField.BuiltIn).Select(field => field.Key).ToHashSet();
        if (groups.Length == 0) throw new ArgumentException("请至少保留一组合计。");
        foreach (var group in groups)
        {
            if (group.Fields.Length == 0) throw new ArgumentException("每组至少选择一个合计字段。");
            if (group.Fields.Any(key => !allowed.Contains(key))) throw new ArgumentException("列表字段已变化，请重新选择合计字段。");
            if (group.Condition.Length > 0) Combine("project = X", group.Condition);
        }
    }

    // Keep ORDER BY outside the combined predicate, ignoring quoted text.
    private static int SortIndex(string query)
    {
        char quote = '\0';
        for (int i = 0; i < query.Length; i++)
        {
            char c = query[i];
            if (c == '\\') { i++; continue; }
            if (quote != '\0') { if (c == quote) quote = '\0'; continue; }
            if (c is '"' or '\'') { quote = c; continue; }
            if ((i == 0 || char.IsWhiteSpace(query[i-1]) || query[i-1] == ')') &&
                query.AsSpan(i).StartsWith("order", StringComparison.OrdinalIgnoreCase) &&
                System.Text.RegularExpressions.Regex.IsMatch(query[i..], @"^order\s+by\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                return i;
        }
        if (quote != '\0') throw new ArgumentException("请检查 JQL 引号是否成对。");
        return query.Length;
    }

    public static string Combine(string query, string condition)
    {
        query = JiraQueryText.Validate(query);
        if (string.IsNullOrWhiteSpace(condition)) return query;
        condition = condition.Trim();
        if (SortIndex(condition) < condition.Length) throw new ArgumentException("附加条件请去掉 ORDER BY 排序。");
        int sort = SortIndex(query);
        var filter = query[..sort].Trim();
        return JiraQueryText.Validate((filter.Length == 0 ? "" : $"({filter}) AND ") + $"({condition}) " + query[sort..]);
    }
}
