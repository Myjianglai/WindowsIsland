using System;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;

namespace Island.App.Providers;

internal enum CompletedHoursBasis { PlannedDevelopment, ActualDevelopment }
internal sealed record JiraMetricTotal(string Id,string Name,decimal Value,int Tasks,string Unit,bool ShowInCompact);
internal sealed record JiraCompactHours(string Username, DateOnly Month, decimal CompletedPlanned,
    decimal CompletedActual, decimal Planned, int Tasks, int CompletedTasks, DateTimeOffset UpdatedAt, string? QueryKey = null,JiraMetricTotal[]? Metrics=null)
{
    public string MetricsCaption(bool compact=false,int page=0,bool rotate=false)
    {
        var visible=(Metrics??Array.Empty<JiraMetricTotal>()).Where(item=>!compact||item.ShowInCompact).ToArray();
        if(compact&&rotate&&visible.Length>2)visible=visible.Skip((page%((visible.Length+1)/2))*2).Take(2).ToArray();
        return string.Join(" · ",visible.Select(item=>$"{item.Name} {item.Value.ToString("0.##",CultureInfo.InvariantCulture)}{item.Unit}"));
    }
    public decimal Completed(CompletedHoursBasis basis) => basis == CompletedHoursBasis.ActualDevelopment ? CompletedActual : CompletedPlanned;
    public string Caption(CompletedHoursBasis basis) => $"已完成 {Completed(basis).ToString("0.##",CultureInfo.InvariantCulture)}h · 当月计划 {Planned.ToString("0.##",CultureInfo.InvariantCulture)}h";
    public bool Matches(string username, DateTime now, string? queryKey = null) => string.Equals(Username,username,StringComparison.OrdinalIgnoreCase)
        && Month == new DateOnly(now.Year,now.Month,1) && QueryKey == queryKey;
}

internal sealed class JiraCompactAccumulator
{
    public decimal Planned { get; private set; }
    public decimal CompletedPlanned { get; private set; }
    public decimal CompletedActual { get; private set; }
    public int Tasks { get; private set; }
    public int CompletedTasks { get; private set; }
    public void Add(JsonNode issue, bool forceCompleted = false)
    {
        var fields=issue["fields"];
        decimal Hours(string id)
        {
            var value=fields?[id];
            if(value is null)return 0;
            if(!decimal.TryParse(JiraClient.Text(value),NumberStyles.Float,CultureInfo.InvariantCulture,out var hours)||hours<0)
                throw new InvalidOperationException("Jira 返回了无效的工时字段，未更新统计。");
            return hours;
        }
        decimal planned=Hours("customfield_10110");
        Planned+=planned;Tasks++;
        if(forceCompleted || JiraClient.Text(fields?["status"]?["statusCategory"]?["key"])=="done")
        {CompletedPlanned+=planned;CompletedActual+=Hours("customfield_10106");CompletedTasks++;}
    }
}
