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
    public static readonly string[] Fields={"customfield_10110","customfield_10106","customfield_10300","count","customfield_10301"};
    public static readonly string[] FieldNames={"计划开发工时","实际开发工时","计划设计工时","任务数量","实际设计工时"};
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
