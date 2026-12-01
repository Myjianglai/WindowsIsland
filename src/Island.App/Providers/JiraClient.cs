using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Island.App.Persistence;

namespace Island.App.Providers;

internal sealed record JiraCredentials(string Username, string Password)
{
    private const string FileName = "jira-account.dat";
    public static JiraCredentials? Load() => LocalDataStore.ReadProtected<JiraCredentials>(FileName);
    public void Save() => LocalDataStore.WriteProtected(FileName, this);
}

internal sealed record JiraOption(string Id, string Label)
{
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
    private readonly JiraCredentials _credentials;

    public JiraClient() : this(JiraCredentials.Load()
        ?? throw new InvalidOperationException("请先在「设置 → Jira → 基础配置」保存账号和密码。")) { }

    internal JiraClient(JiraCredentials credentials) => _credentials = credentials;

    public Task<JsonNode> Issue(string key) =>
        Send(HttpMethod.Get, Api + $"issue/{key}?fields=summary,project,issuetype,customfield_10204,customfield_12914,issuelinks");

    public async Task<JiraTaskPage> SearchTasks(JiraTaskFilter filter, int startAt, int pageSize)
    {
        var jql = Uri.EscapeDataString(filter.ToJql());
        var result = await Send(HttpMethod.Get, Api +
            $"search?jql={jql}&startAt={startAt}&maxResults={pageSize}&fields={Uri.EscapeDataString(JiraTaskRow.SearchFields + "," + string.Join(",", filter.ExtraColumns ?? []))}");
        return new JiraTaskPage(Items(result["issues"]).Select(JiraTaskRow.FromIssue).ToArray(),
            result["total"]?.GetValue<int>() ?? 0);
    }

    public async Task<JiraCatalogField[]> FieldCatalog()
    {
        var result = await Send(HttpMethod.Get, Api + "field");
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

    public async Task<JiraTaskTotals> TaskTotals(JiraTaskFilter filter, CancellationToken cancellation)
    {
        decimal development = 0, design = 0;
        var seen = new HashSet<string>();
        string jql = Uri.EscapeDataString(filter.ToJql());
        for (int start = 0; ;)
        {
            var result = await Send(HttpMethod.Get, Api +
                $"search?jql={jql}&startAt={start}&maxResults=500&fields=customfield_10110,customfield_10300",
                cancellation: cancellation);
            var issues = Items(result["issues"]).ToArray();
            foreach (var issue in issues)
            {
                if (!seen.Add(Text(issue["key"]))) continue;
                development += ReadHours(issue["fields"]?["customfield_10110"]);
                design += ReadHours(issue["fields"]?["customfield_10300"]);
            }
            start += issues.Length;
            int total = result["total"]?.GetValue<int>() ?? 0;
            if (start >= total) break;
            if (issues.Length == 0) throw new InvalidOperationException("Jira 未返回完整的工时结果。");
        }
        return new JiraTaskTotals(development, design);

        static decimal ReadHours(JsonNode? number) =>
            decimal.TryParse(Text(number), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var hours) ? hours : 0;
    }

    public async Task<JiraOption[]> TaskFilterOptions(string resource)
    {
        var result = await Send(HttpMethod.Get, Api + resource);
        bool project = resource == "project";
        return Items(result).Select(item =>
        {
            string name = Text(item["name"]);
            string value = project ? Text(item["key"]) : name;
            return new JiraOption(value, project ? $"{value} · {name}" : name);
        }).DistinctBy(option => option.Id, StringComparer.OrdinalIgnoreCase)
            .OrderBy(option => option.Label, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public Task<JiraOption[]> TaskVersions(string project) =>
        TaskFilterOptions($"project/{Uri.EscapeDataString(project)}/versions");

    public async Task<JiraOption[]> TaskUsers(string field, string query)
    {
        var result = await Send(HttpMethod.Get,
            $"rest/api/1.0/users/picker?fieldName={field}&query={Uri.EscapeDataString(query)}");
        return Items(result["users"]).Select(user => new JiraOption(Text(user["name"]),
            $"{Text(user["displayName"])} ({Text(user["name"])})")).ToArray();
    }

    public async Task<JsonNode> Metadata(string project, string type)
    {
        var result = await Send(HttpMethod.Get, Api + $"issue/createmeta?projectKeys={project}&issuetypeNames={Uri.EscapeDataString(type)}&expand=projects.issuetypes.fields");
        return Items(Items(result["projects"]).FirstOrDefault()?["issuetypes"]).FirstOrDefault()
            ?? throw new InvalidOperationException("该项目或任务类型不可创建，请检查 Jira 权限。");
    }

    public async Task<string[]> StandardProducts(string projectId, string typeId)
    {
        const string field = "validvaluescustomfield_19100";
        var path = $"secure/CreateIssueDetails!init.jspa?pid={Uri.EscapeDataString(projectId)}&issuetype={Uri.EscapeDataString(typeId)}";
        using var request = AuthorizedRequest(HttpMethod.Get, path);
        request.Headers.Accept.ParseAdd("text/html");
        using var response = await Http.SendAsync(request);
        response.EnsureSuccessStatusCode();
        string html = await response.Content.ReadAsStringAsync();
        var select = Regex.Match(html, $"""<select\b[^>]*\bid\s*=\s*["']{field}["'][^>]*>(?<options>.*?)</select>""",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        var options = Regex.Matches(select.Groups["options"].Value, """<option\b[^>]*>(?<name>.*?)</option>""",
            RegexOptions.IgnoreCase | RegexOptions.Singleline)
            .Select(match => WebUtility.HtmlDecode(match.Groups["name"].Value.Trim()))
            .Where(name => name.Length > 0).Distinct(StringComparer.Ordinal).ToArray();
        return options.Length > 0 ? options : throw new InvalidOperationException("Jira 网页没有返回标准产品选项，请重新读取。");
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
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{_credentials.Username}:{_credentials.Password}")));
        return request;
    }

    private async Task<JsonNode> Send(HttpMethod method, string path, object? body = null, CancellationToken cancellation = default)
    {
        using var request = AuthorizedRequest(method, path);
        request.Headers.Accept.ParseAdd("application/json");
        if (body is not null) request.Content = JsonContent.Create(body);
        using var response = await Http.SendAsync(request, cancellation);
        var content = await response.Content.ReadAsStringAsync(cancellation);
        if ((int)response.StatusCode is 401 or 403)
            throw new InvalidOperationException("Jira 拒绝请求，请检查账号密码和项目权限。");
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
