using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Island.App.Persistence;
using Island.Core.Providers;

namespace Island.App.Providers;

internal sealed record JiraCredentials(string Username, string Password)
{
    private const string FileName = "jira-account.dat";
    public static JiraCredentials? Load() => LocalDataStore.ReadProtected<JiraCredentials>(FileName);
    public void Save() => LocalDataStore.WriteProtected(FileName, this);
}

internal sealed record JiraOption(string Id, string Label)
{
    public string Initials()
    {
        var name = Label.Split(" (")[0].Trim();
        var parts = name.Split([' ', '.', '_', '-'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length > 1) return $"{parts[0][0]}{parts[^1][0]}".ToUpperInvariant();
        // GB2312 一级汉字按拼音排列，用各音节首字母的起始区位码生成头像。
        if (name.Length >= 2 && name[0] >= '\u4e00' && System.Text.CodePagesEncodingProvider.Instance.GetEncoding(936) is { } gb)
        {
            int[] starts = [1601,1637,1833,2078,2274,2302,2433,2594,2787,3106,3212,3472,3635,3722,3730,3858,4027,4086,4390,4558,4684,4925,5249];
            string result = "";
            foreach (char c in name[..2])
            {
                var bytes = gb.GetBytes(c.ToString());
                if (bytes.Length != 2 || bytes[1] < 161) break;
                int code = (bytes[0] - 160) * 100 + bytes[1] - 160;
                if (code < 1601 || code > 5589) break;
                result += "ABCDEFGHJKLMNOPQRSTWXYZ"[Array.FindLastIndex(starts, start => code >= start)];
            }
            if (result.Length == 2) return result;
        }
        return Id[..Math.Min(Id.Length,2)].ToUpperInvariant();
    }
    public override string ToString() => Label;
}

internal sealed record JiraCatalogField(string Id, string Name, string Type, string Clause)
{
    public override string ToString() => $"{Name} ({Id})";
}

internal sealed class JiraClient
{
    public const string Site = "https://jira6.hd123.com/jira";
    private const string Api = "rest/api/2/";
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        BaseAddress = new Uri(Site + "/"), Timeout = TimeSpan.FromSeconds(25)
    };
    // The database field is only available in Jira's full HTML creation page.
    private static readonly HttpClient ProductHttp = new(new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
    }) { BaseAddress = Http.BaseAddress, Timeout = TimeSpan.FromSeconds(90) };
    private readonly JiraCredentials _credentials;
    private readonly HttpClient _http;

    public JiraClient() : this(JiraCredentials.Load()
        ?? throw new InvalidOperationException("请先在「设置 → Jira → 基础配置」保存账号和密码。")) { }

    internal JiraClient(JiraCredentials credentials, HttpClient? http = null) { _credentials = credentials; _http = http ?? Http; }

    public async Task<string> CurrentUsername(CancellationToken cancellation = default)
    {
        var account = await Send(HttpMethod.Get, Api + "myself", cancellation: cancellation);
        string username = Text(account["name"]);
        if (string.IsNullOrWhiteSpace(username) || account["active"]?.GetValue<bool>() == false)
            throw new InvalidOperationException("Jira 未返回可用的登录账号。");
        return username;
    }

    public Task<JsonNode> Issue(string key, bool allFields = false) =>
        Send(HttpMethod.Get, Api + $"issue/{key}?fields=" + (allFields
            ? "*all"
            : "summary,project,issuetype,customfield_10204,customfield_12914,issuelinks"));

    public async Task<JiraTaskPage> SearchTasks(JiraTaskFilter filter, int startAt, int pageSize)
    {
        return await SearchTasks(await TaskJql(filter),startAt,pageSize,filter.ExtraColumns);
    }

    public async Task<string> TaskJql(JiraTaskFilter filter, CancellationToken cancellation = default, bool includeTesting = false)
    {
        var statuses = await ResolveStatuses(filter.Status, cancellation);
        return (filter with { Status = statuses }).ToJql(includeTesting);
    }

    private async Task<string[]> ResolveStatuses(string[] selected, CancellationToken cancellation)
    {
        if (selected.Length == 0) return [];
        // Jira can display several workflow statuses under one translated name.
        // Keep explicit IDs and JQL aliases (e.g. Closed) that aren't display names.
        var catalog = await Send(HttpMethod.Get, Api + "status", cancellation: cancellation);
        if (catalog is not JsonArray) throw new InvalidOperationException("Jira 未返回有效的状态列表。");
        var ids = Items(catalog).Where(item => Text(item["id"]).Length > 0)
            .ToLookup(item => Text(item["name"]), item => Text(item["id"]), StringComparer.OrdinalIgnoreCase);
        return selected.SelectMany(name => ids[name].DefaultIfEmpty(name))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public async Task<JiraTaskPage> SearchTasks(string jql,int startAt,int pageSize,string[]? extraColumns=null)
    {
        jql=JiraQueryText.Validate(jql);
        var result=await Send(HttpMethod.Get,Api+$"search?jql={Uri.EscapeDataString(jql)}&validateQuery=true&startAt={startAt}&maxResults={pageSize}&fields={Uri.EscapeDataString(JiraTaskRow.SearchFields+","+string.Join(",",extraColumns??[]))}");
        return new JiraTaskPage(Items(result["issues"]).Select(JiraTaskRow.FromIssue).ToArray(),result["total"]?.GetValue<int>()??0);
    }

    public async Task<int> ValidateQuery(string jql,CancellationToken cancellation=default)
    {
        var result=await Send(HttpMethod.Get,Api+$"search?jql={Uri.EscapeDataString(JiraQueryText.Validate(jql))}&validateQuery=true&maxResults=1&fields=key",cancellation:cancellation);
        return result["total"]?.GetValue<int>()??throw new InvalidOperationException("Jira 未返回查询校验结果。");
    }

    public async Task<JiraSavedFilter[]> FavouriteFilters(CancellationToken cancellation=default)
    {
        var result=await Send(HttpMethod.Get,Api+"filter/favourite",cancellation:cancellation);
        if(result is not JsonArray)throw new InvalidOperationException("Jira 未返回有效的收藏过滤器列表。");
        return Items(result).Select(item=>new JiraSavedFilter(JiraFilterReference.Id(Text(item["id"])),
                Text(item["name"]),Text(item["jql"])))
            .DistinctBy(item=>item.Id).OrderBy(item=>item.Name,StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public async Task<JiraSavedFilter> SavedFilter(string reference,CancellationToken cancellation=default)
    {
        string id=JiraFilterReference.Id(reference);
        JsonNode result;
        try{result=await Send(HttpMethod.Get,Api+"filter/"+id,cancellation:cancellation);}
        catch(HttpRequestException error)when(error.StatusCode==HttpStatusCode.NotFound)
        {throw new InvalidOperationException("该过滤器不存在，或当前 Jira 账号没有查看权限。",error);}
        catch(HttpRequestException error)when(error.StatusCode==HttpStatusCode.Forbidden)
        {throw new InvalidOperationException("当前 Jira 账号没有查看该过滤器的权限，请检查过滤器共享设置。",error);}
        if(Text(result["id"])!=id||string.IsNullOrWhiteSpace(Text(result["name"]))||string.IsNullOrWhiteSpace(Text(result["jql"])))
            throw new InvalidOperationException("Jira 未返回完整的过滤器条件，原查询未修改。");
        return new(id,Text(result["name"]),JiraQueryText.Validate(Text(result["jql"])));
    }

    public async Task<JiraTotalLine[]> TaskTotals(string jql, JiraTotalGroup[] groups, bool empty, CancellationToken cancellation,
        JiraTotalField[]? columns = null)
    {
        var catalog = (columns ?? JiraTotalField.BuiltIn).ToDictionary(field => field.Key);
        var valid = groups.Select((group,index) => (group,index))
            .Where(item => item.group.Fields.All(catalog.ContainsKey)).ToArray();
        if (valid.Length > 0) JiraTotalGroup.Validate(valid.Select(item => item.group).ToArray(), columns);
        static bool Filled(JsonNode? value) => value switch
        {
            null => false,
            JsonArray array => array.Count != 0,
            JsonObject obj => obj.Count != 0,
            _ => !string.IsNullOrWhiteSpace(Text(value))
        };
        var lines = new JiraTotalLine[groups.Length];
        for (int i = 0; i < groups.Length; i++)
            if (!groups[i].Fields.All(catalog.ContainsKey))
                lines[i] = new(groups[i].Name.Length > 0 ? groups[i].Name : $"合计 {i+1}", [],
                    "列配置已变化，请重新选择合计字段。");
        foreach (var batch in valid.GroupBy(item => item.group.Condition))
        {
            cancellation.ThrowIfCancellationRequested();
            var keys = batch.SelectMany(item => item.group.Fields).Distinct().ToArray();
            var fields = keys.Where(key => key != "count").Select(key => catalog[key]).ToArray();
            var totals = keys.ToDictionary(key => key, _ => 0m);
            string? error = null;
            try
            {
                var query = JiraTotalGroup.Combine(jql, batch.Key);
                if (!empty)
                {
                    await foreach (var issue in SearchHourIssues(query, fields.Length == 0 ? "key" : string.Join(",", fields.Select(field => field.Id).Distinct()), cancellation))
                    {
                        foreach (var field in fields)
                        {
                            var value = issue["fields"]?[field.Id];
                            totals[field.Key] += field.CountFilled ? (Filled(value) ? 1m : 0m) : ReadHours(value);
                        }
                        if (totals.ContainsKey("count")) totals["count"]++;
                    }
                }
            }
            catch (Exception) when (!cancellation.IsCancellationRequested)
            {
                error = "计算失败，请检查条件或重试";
            }
            foreach (var (group, index) in batch)
            {
                string title = group.Name.Length > 0 ? group.Name : group.Condition.Length == 0 ? "全部结果合计" : $"条件合计 {index + 1}";
                lines[index] = new(title, error == null ? group.Fields.Select(key => new JiraTotalValue(
                    catalog[key].DisplayName, totals[key], catalog[key].Unit)).ToArray() : [], error);
            }
        }
        return lines;
    }

    public async Task<JiraCompactHours> CompactQueryHours(string username,DateTime now,JiraHoursQuery query,CancellationToken cancellation=default)
    {
        query.Validate();
        if(query.Items is not null)
        {
            using var limit=new SemaphoreSlim(2);
            async Task<JiraMetricTotal> Metric(JiraHourMetric item)
            {
                await limit.WaitAsync(cancellation);
                try
                {
                    decimal value=0;int count=0;
                    await foreach(var issue in SearchHourIssues(item.Jql,item.Field=="count"?"key":item.Field,cancellation))
                    {
                        count++;
                        if(item.Field=="count"){value++;continue;}
                        var field=issue["fields"]?[item.Field];
                        if(field is null)continue;
                        if(!decimal.TryParse(Text(field),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var hours)||hours<0)
                            throw new InvalidOperationException($"「{item.Name}」返回了无效工时，保留上次统计。");
                        value+=hours;
                    }
                    return new(item.Id,item.Name,value,count,item.Field=="count"?"项":"h",item.ShowInCompact);
                }
                finally{limit.Release();}
            }
            var totals=await Task.WhenAll(query.Items.Select(Metric));
            return new(username,new DateOnly(now.Year,now.Month,1),0,0,0,0,0,DateTimeOffset.Now,query.Key,totals);
        }
        async Task<JiraCompactAccumulator> Sum(string jql,bool completed)
        {
            var sum=new JiraCompactAccumulator();
            await foreach(var issue in SearchHourIssues(jql,"status,customfield_10110,customfield_10106",cancellation))sum.Add(issue,forceCompleted:completed);
            return sum;
        }
        var batches=await Task.WhenAll(Sum(query.PlannedJql,false),Sum(query.CompletedJql,true));
        return new(username,new DateOnly(now.Year,now.Month,1),batches[1].CompletedPlanned,batches[1].CompletedActual,
            batches[0].Planned,batches[0].Tasks,batches[1].CompletedTasks,DateTimeOffset.Now,query.Key);
    }

    public async Task<JiraSettlementSnapshot> SettlementHours(string username,JiraSettlementOptions options,JiraSettlementPeriod period,CancellationToken cancellation=default)
    {
        var definitions=options.Components(period);
        using var limit=new SemaphoreSlim(2);
        async Task<decimal> Sum(string jql,string field)
        {
            await limit.WaitAsync(cancellation);
            try
            {
                decimal total=0;
                await foreach(var issue in SearchHourIssues(jql,field,cancellation))
                {
                    var value=issue["fields"]?[field];if(value is null)continue;
                    if(!decimal.TryParse(Text(value),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var hours)||hours<0)
                        throw new InvalidOperationException("Jira 返回了无效的计划工时，保留上次月度统计。");
                    total+=hours;
                }
                return total;
            }
            finally{limit.Release();}
        }
        var completed=Task.WhenAll(definitions.Select(d=>Sum(d.CompletedJql,d.Field)));
        var planned=Task.WhenAll(definitions.Select(d=>Sum(d.PlannedJql,d.Field)));
        await Task.WhenAll(completed,planned);
        return new(username,options.Key(period),completed.Result.Sum(),planned.Result.Sum(),DateTimeOffset.Now);
    }

    public async Task<JiraCatalogField[]> FieldCatalog(CancellationToken cancellation = default)
    {
        var result = await Send(HttpMethod.Get, Api + "field", cancellation: cancellation);
        return Items(result).Select(field =>
        {
            string id = Text(field["id"]);
            string clause = field["searchable"]?.GetValue<bool>() == true
                ? Items(field["clauseNames"]).Select(Text).FirstOrDefault(x => x.StartsWith("cf[", StringComparison.Ordinal))
                    ?? Items(field["clauseNames"]).Select(Text).FirstOrDefault() ?? ""
                : "";
            var schema = field["schema"];
            string type = Text(schema?["type"]);
            if (type == "array") type = "array:" + Text(schema?["items"]);
            string plugin = Text(schema?["custom"]);
            if (type == "string" && (plugin.EndsWith(":select", StringComparison.Ordinal)
                || plugin.EndsWith(":radiobuttons", StringComparison.Ordinal)
                || plugin.EndsWith(":databaseinput", StringComparison.Ordinal))) type = "option";
            return new JiraCatalogField(id, Text(field["name"]), type, clause);
        }).OrderBy(field => field.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public async Task<JiraCompactHours> CompactMonthHours(string username, DateTime now, CancellationToken cancellation = default)
    {
        var start = new DateTime(now.Year, now.Month, 1);
        var end = start.AddMonths(1);
        string query = $"cf[10108] = {JiraTaskFilter.Quote(username)} AND cf[10205] >= {JiraTaskFilter.Quote(start.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))} " +
            $"AND cf[10205] < {JiraTaskFilter.Quote(end.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))} ORDER BY key ASC";
        var totals = new JiraCompactAccumulator();
        await foreach (var issue in SearchHourIssues(query, "status,customfield_10110,customfield_10106", cancellation)) totals.Add(issue);
        return new(username, DateOnly.FromDateTime(start), totals.CompletedPlanned, totals.CompletedActual,
            totals.Planned, totals.Tasks, totals.CompletedTasks, DateTimeOffset.Now);
    }

    public async Task<JiraMonthlyHoursRow[]> MonthlyTaskHours(string username, DateTime from, DateTime to,
        string[] projects, string[] selectedTypes, string[] statuses, CancellationToken cancellation)
    {
        var catalog = await Send(HttpMethod.Get, Api + "issuetype", cancellation: cancellation);
        var types = Items(catalog).Select(item => (
            Id: Text(item["id"]),
            Name: Text(item["name"]).Replace("-", "").Replace(" ", "").ToUpperInvariant())).ToArray();
        var designTypes = types.Where(type => type.Name is "开发" or "SUB开发").Select(type => type.Id).ToArray();
        var bugTypes = types.Where(type => type.Name is "BUG" or "缺陷").Select(type => type.Id).ToHashSet();
        var sharedTypes = types.Where(type => type.Name is "子任务" or "技术支持" or "TM任务单"
            || designTypes.Contains(type.Id) || bugTypes.Contains(type.Id)).Select(type => type.Id).ToArray();
        var developmentTypes = sharedTypes.Union(types.Where(type => type.Name == "讨论").Select(type => type.Id)).ToArray();
        string? vulnerability = null;
        if (bugTypes.Count > 0)
        {
            var fields = (await FieldCatalog(cancellation)).Where(field => field.Name.Trim() == "是否系统漏洞").ToArray();
            if (fields.Length != 1)
                throw new InvalidOperationException("Jira 中无法唯一识别「是否系统漏洞」字段，工时未计算。");
            vulnerability = fields[0].Id;
        }

        statuses = await ResolveStatuses(statuses, cancellation);
        string person = JiraTaskFilter.Quote(username);
        string start = JiraTaskFilter.Quote(from.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        string end = JiraTaskFilter.Quote(to.AddDays(1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        string optional = string.Concat(new[] { ("project", projects), ("issuetype", selectedTypes), ("status", statuses) }
            .Where(filter => filter.Item2.Length > 0)
            .Select(filter => $" AND {filter.Item1} in ({string.Join(", ", filter.Item2.Select(JiraTaskFilter.Quote))})"));
        string Query(string[] ids, int userField, int dateField) =>
            $"issuetype in ({string.Join(", ", ids.Select(JiraTaskFilter.Quote))}) AND cf[{userField}] = {person} " +
            $"AND cf[{dateField}] >= {start} AND cf[{dateField}] < {end}{optional} ORDER BY key ASC";

        var development = ReadRows(developmentTypes, 10108, 10205, "customfield_10110");
        var design = ReadRows(designTypes, 10202, 10302, "customfield_10300");
        var testing = ReadRows(sharedTypes, 10109, 10201, "customfield_10200");
        var batches = await Task.WhenAll(development, design, testing);
        return batches.SelectMany(batch => batch).GroupBy(row => row.Key, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First() with
            {
                PlannedDevelopment = group.SingleOrDefault(row => row.PlannedDevelopment.HasValue)?.PlannedDevelopment,
                PlannedDesign = group.SingleOrDefault(row => row.PlannedDesign.HasValue)?.PlannedDesign,
                PlannedTest = group.SingleOrDefault(row => row.PlannedTest.HasValue)?.PlannedTest
            })
            .OrderBy(row => row.Key, StringComparer.OrdinalIgnoreCase).ToArray();

        async Task<List<JiraMonthlyHoursRow>> ReadRows(string[] ids, int userField, int dateField, string hoursField)
        {
            var rows = new List<JiraMonthlyHoursRow>();
            if (ids.Length == 0) return rows;
            string requested = $"summary,issuetype,status,{hoursField}";
            if (ids.Any(bugTypes.Contains) && vulnerability is not null) requested += "," + vulnerability;
            await foreach (var issue in SearchHourIssues(Query(ids, userField, dateField), requested, cancellation))
            {
                var fields = issue["fields"];
                var type = fields?["issuetype"];
                if (vulnerability is not null && bugTypes.Contains(Text(type?["id"])))
                {
                    var value = fields?[vulnerability];
                    if (Text(value is JsonObject option ? option["value"] : value) != "是") continue;
                }
                decimal hours = ReadHours(fields?[hoursField]);
                var status = fields?["status"];
                string statusName = Text(status?["name"]);
                rows.Add(new JiraMonthlyHoursRow(Text(issue["key"]), Text(fields?["summary"]), Text(type?["name"]),
                    statusName, JiraStatusColors.Resolve(statusName, Text(status?["statusCategory"]?["key"])),
                    hoursField == "customfield_10110" ? hours : null, hoursField == "customfield_10300" ? hours : null,
                    hoursField == "customfield_10200" ? hours : null));
            }
            return rows;
        }
    }

    private async IAsyncEnumerable<JsonNode> SearchHourIssues(string query, string fields,
        [EnumeratorCancellation] CancellationToken cancellation)
    {
        var seen = new HashSet<string>();
        string jql = Uri.EscapeDataString(query);
        for (int start = 0; ;)
        {
            var result = await Send(HttpMethod.Get, Api +
                $"search?jql={jql}&validateQuery=true&startAt={start}&maxResults=500&fields={Uri.EscapeDataString(fields)}",
                cancellation: cancellation);
            if (result["issues"] is not JsonArray || result["total"] is not JsonValue totalValue || !totalValue.TryGetValue<int>(out var reportedTotal) || reportedTotal < 0)
                throw new InvalidOperationException("Jira 未返回有效的工时分页数据。");
            var issues = Items(result["issues"]).ToArray();
            foreach (var issue in issues)
                if (seen.Add(Text(issue["key"]))) yield return issue;
            start += issues.Length;
            int total = result["total"]?.GetValue<int>() ?? 0;
            if (start >= total) break;
            if (issues.Length == 0) throw new InvalidOperationException("Jira 未返回完整的工时结果。");
        }
    }

    private static decimal ReadHours(JsonNode? number) =>
        decimal.TryParse(Text(number), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var hours) ? hours : 0;

    public async Task<JiraOption[]> TaskFilterOptions(string resource, CancellationToken cancellation = default)
    {
        var result = await Send(HttpMethod.Get, Api + resource, cancellation: cancellation);
        bool project = resource == "project";
        return Items(result).Select(item =>
        {
            string name = Text(item["name"]);
            string value = project ? Text(item["key"]) : name;
            return new JiraOption(value, project ? $"{value} · {name}" : name);
        }).DistinctBy(option => option.Id, StringComparer.OrdinalIgnoreCase)
            .OrderBy(option => option.Label, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    // A saved release is scoped by its own project and fixVersion, independently of the task list.
    internal async Task<JiraTaskRow[]> ReleaseTasks(string project, string version, Func<bool> stale, string scope = "")
    {
        string query = $"project = {JiraTaskFilter.Quote(project)} AND fixVersion = {JiraTaskFilter.Quote(version)} ORDER BY key ASC";
        var rows = new List<JiraTaskRow>();
        query = JiraTotalGroup.Combine(query, scope);
        while (!stale())
        {
            var page = await SearchTasks(query, rows.Count, 50, ["customfield_10204"]);
            rows.AddRange(page.Tasks);
            if (rows.Count >= page.Total) break;
            if (page.Tasks.Length == 0) throw new InvalidOperationException("版本任务已变化，请刷新重试。");
        }
        return rows.Where(t => t.Project == project && t.Releases.Any(v => v.Name == version))
            .DistinctBy(t => t.Key).ToArray();
    }

    public async Task<string[]> ReleaseCustomers(string project, CancellationToken cancellation)
    {
        var result = await Send(HttpMethod.Get, Api + $"issue/createmeta?projectKeys={Uri.EscapeDataString(project)}&expand=projects.issuetypes.fields",
            cancellation: cancellation);
        return Items(result["projects"]).SelectMany(p => Items(p["issuetypes"]))
            .SelectMany(t => Items(t["fields"]?["customfield_10204"]?["allowedValues"]))
            .Select(v => Text(v["value"] ?? v["name"])).Where(v => !string.IsNullOrWhiteSpace(v))
            .Distinct(StringComparer.OrdinalIgnoreCase).Order().ToArray();
    }

    public async Task<JiraTaskRow.Release[]> ReleaseVersions(string project, CancellationToken cancellation)
    {
        var values = await Send(HttpMethod.Get, Api + $"project/{Uri.EscapeDataString(project)}/versions", cancellation: cancellation);
        return Items(values).Select(JiraTaskRow.ReadRelease).Where(v => v.Name.Length > 0).ToArray();
    }

    public Task<JiraOption[]> TaskVersions(string project) =>
        TaskFilterOptions($"project/{Uri.EscapeDataString(project)}/versions");

    public async Task<JiraOption[]> CreateVersions(string project, CancellationToken cancellation)
    {
        var values = await Send(HttpMethod.Get, Api + $"project/{Uri.EscapeDataString(project)}/versions", cancellation:cancellation);
        return Items(values).Select(v => new JiraOption(Text(v["id"]),Text(v["name"]))).ToArray();
    }

    public async Task<JiraOption[]> TaskUsers(string field, string query, CancellationToken cancellation = default)
    {
        var result = await Send(HttpMethod.Get,
            $"rest/api/1.0/users/picker?fieldName={field}&query={Uri.EscapeDataString(query)}", cancellation: cancellation);
        return Items(result["users"]).Select(user => new JiraOption(Text(user["name"]),
            $"{Text(user["displayName"])} ({Text(user["name"])})")).ToArray();
    }

    internal static readonly string[] SubtaskTypes = ["Sub-开发", "Sub-测试", "Sub-Bug", "子任务"];
    internal static bool IsSubtaskType(string? type) => type is not null && SubtaskTypes.Contains(type);

    public async Task<JsonNode> Metadata(string project, string type, CancellationToken cancellation = default)
    {
        bool bug = type == "Bug";
        bool subtask = IsSubtaskType(type);
        string typeFilter = bug || subtask ? "" : $"&issuetypeNames={Uri.EscapeDataString(type)}";
        var result = await Send(HttpMethod.Get, Api + $"issue/createmeta?projectKeys={Uri.EscapeDataString(project)}{typeFilter}&expand=projects.issuetypes.fields", cancellation: cancellation);
        var types = Items(Items(result["projects"]).FirstOrDefault()?["issuetypes"]);
        if (subtask)
        {
            return types.FirstOrDefault(item => item["subtask"]?.GetValue<bool>() == true &&
                (Text(item["name"]).Equals(type, StringComparison.OrdinalIgnoreCase) ||
                 (type == "子任务" && Text(item["name"]).Equals("Sub-task", StringComparison.OrdinalIgnoreCase))))
                ?? throw new InvalidOperationException($"项目 {project} 不支持创建「{type}」或当前账号没有权限。");
        }
        return (bug
            ? types.Where(item => item["subtask"]?.GetValue<bool>() != true)
                .OrderBy(item => !Text(item["name"]).Equals("Bug", StringComparison.OrdinalIgnoreCase))
                .FirstOrDefault(item => Text(item["name"]).Equals("Bug", StringComparison.OrdinalIgnoreCase)
                    || Text(item["name"]) == "缺陷")
            : types.FirstOrDefault())
            ?? throw new InvalidOperationException("该项目或任务类型不可创建，请检查 Jira 权限。");
    }

    private sealed record ProductOptions(DateTimeOffset SavedAt, string[] Names);

    public async Task<string[]> StandardProducts(string projectId, string typeId, CancellationToken cancellation = default,
        bool useCache = false)
    {
        var key = $"{_credentials.Username.ToUpperInvariant()}:{projectId}:{typeId}";
        var file = "jira-products-" + Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key))) + ".bin";
        if (useCache)
        {
            try
            {
                var cached = LocalDataStore.ReadProtected<ProductOptions>(file);
                if (cached is { Names.Length: > 0 } && DateTimeOffset.UtcNow - cached.SavedAt < TimeSpan.FromHours(12))
                    return cached.Names;
            }
            catch (Exception ex) when (CacheError(ex)) { /* Refresh unreadable local data from Jira. */ }
        }
        const string field = "validvaluescustomfield_19100";
        var path = $"secure/CreateIssueDetails!init.jspa?pid={Uri.EscapeDataString(projectId)}&issuetype={Uri.EscapeDataString(typeId)}";
        using var request = AuthorizedRequest(HttpMethod.Get, path);
        request.Headers.Accept.ParseAdd("text/html");
        var http = ReferenceEquals(_http, Http) ? ProductHttp : _http;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(http.Timeout);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        // Stop after the product list. The rest of the Jira form can be several MB.
        using var reader = new System.IO.StreamReader(await response.Content.ReadAsStreamAsync(timeout.Token));
        var html = new System.Text.StringBuilder();
        var buffer = new char[16384];
        var select = Match.Empty;
        int count;
        const string close = "</select>";
        while ((count = await reader.ReadAsync(buffer.AsMemory(), timeout.Token)) > 0)
        {
            int start = Math.Max(0, html.Length - close.Length);
            html.Append(buffer, 0, count);
            string tail = html.ToString(start, html.Length - start);
            int end = tail.LastIndexOf(close, StringComparison.OrdinalIgnoreCase);
            if (end < 0) continue;
            int length = start + end + close.Length;
            select = Regex.Match(html.ToString(0, length), $"""<select\b[^>]*\bid\s*=\s*["']{field}["'][^>]*>(?<options>.*?)</select>""",
                RegexOptions.IgnoreCase | RegexOptions.Singleline);
            if (select.Success) break;
            html.Remove(0, length);
        }
        var options = Regex.Matches(select.Groups["options"].Value, """<option\b[^>]*>(?<name>.*?)</option>""",
            RegexOptions.IgnoreCase | RegexOptions.Singleline)
            .Select(match => WebUtility.HtmlDecode(match.Groups["name"].Value.Trim()))
            .Where(name => name.Length > 0).Distinct(StringComparer.Ordinal).ToArray();
        if (options.Length == 0) throw new InvalidOperationException("Jira 网页没有返回标准产品选项，请重新读取。");
        cancellation.ThrowIfCancellationRequested();
        if (ReferenceEquals(http, ProductHttp))
        {
            try { LocalDataStore.WriteProtected(file, new ProductOptions(DateTimeOffset.UtcNow, options)); }
            catch (Exception ex) when (CacheError(ex)) { /* A cache failure must not hide valid options. */ }
        }
        return options;

        static bool CacheError(Exception ex) => ex is System.IO.IOException or UnauthorizedAccessException
            or System.Security.Cryptography.CryptographicException or System.Text.Json.JsonException;
    }

    public async Task<string> Create(Dictionary<string, object> fields)
    {
        var result = await Send(HttpMethod.Post, Api + "issue", new { fields });
        string key = Text(result["key"]);
        return key.Length > 0 ? key : throw new InvalidOperationException("Jira 未返回任务单号，请在 Jira 核对创建结果。");
    }

    public async Task Link(string task, string demand) =>
        _ = await Send(HttpMethod.Post, Api + "issueLink", new
        {
            type = new { name = "需求-研发" },
            inwardIssue = new { key = demand },
            outwardIssue = new { key = task }
        });

    public async Task<bool> HasDemandLink(string task, string demand)
    {
        var issue = await Issue(task);
        return Items(issue["fields"]?["issuelinks"]).Any(link =>
            Text(link["type"]?["id"]) == "10600" && Text(link["inwardIssue"]?["key"]) == demand);
    }

    public static IEnumerable<JsonNode> Items(JsonNode? node) =>
        node is JsonArray array ? array.OfType<JsonNode>() : Enumerable.Empty<JsonNode>();

    public static string Text(JsonNode? node) => node?.ToString() ?? "";

    private HttpRequestMessage AuthorizedRequest(HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = BasicAuthentication.Create(_credentials.Username, _credentials.Password);
        return request;
    }

    private async Task<JsonNode> Send(HttpMethod method, string path, object? body = null, CancellationToken cancellation = default)
    {
        using var request = AuthorizedRequest(method, path);
        request.Headers.Accept.ParseAdd("application/json");
        if (body is not null) request.Content = JsonContent.Create(body);
        using var response = await _http.SendAsync(request, cancellation);
        var content = await response.Content.ReadAsStringAsync(cancellation);
        if ((int)response.StatusCode is 401 or 403)
            throw new HttpRequestException("Jira 拒绝请求，请检查账号密码和项目权限。", null, response.StatusCode);
        JsonNode? data = null;
        if (response.Content.Headers.ContentType?.MediaType == "application/json" && content.Length > 0)
            data = JsonNode.Parse(content);
        if (!response.IsSuccessStatusCode)
        {
            var messages = Items(data?["errorMessages"]).Select(Text);
            if (data?["errors"] is JsonObject errors)
                messages = messages.Concat(errors.Select(error => $"{error.Key}: {Text(error.Value)}"));
            var details = string.Join("；", messages);
            throw new HttpRequestException(details.Length > 0 ? details : $"Jira 请求失败（HTTP {(int)response.StatusCode}）。",
                null, response.StatusCode);
        }
        return data ?? new JsonObject();
    }
}
