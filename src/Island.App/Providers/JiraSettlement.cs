using System;
using System.Globalization;
using System.Linq;

namespace Island.App.Providers;

internal enum JiraSettlementRole { Development, Testing }
internal sealed record JiraSettlementPeriod(DateOnly Start,DateOnly End)
{
    // The cycle changes on the 26th. A cycle is named for the month containing its closing date.
    public static JiraSettlementPeriod At(DateTime date)
    {
        var closeMonth=new DateOnly(date.Year,date.Month,1).AddMonths(date.Day>=26?1:0);
        return new(closeMonth.AddMonths(-1).AddDays(25),closeMonth.AddDays(24));
    }
    public string Key=>End.ToString("yyyy-MM",CultureInfo.InvariantCulture);
    public int Weekdays
    {
        get{int days=0;for(var d=Start;d<=End;d=d.AddDays(1))if(d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))days++;return days;}
    }
    public decimal DueHours(decimal restDays)
    {
        if(restDays<0||restDays>Weekdays||restDays*2!=decimal.Truncate(restDays*2))
            throw new ArgumentException($"休息天数须为 0–{Weekdays} 天，可填写半天。");
        return (Weekdays-restDays)*8;
    }
    public string Caption=>$"{Start:yyyy-MM-dd} 至 {End:yyyy-MM-dd}";
}
internal sealed record JiraSettlementOptions(bool Enabled=true,JiraSettlementRole? Role=null,string Projects="HDCS,HB,TM")
{
    public string[] ProjectKeys=>Projects.Split(new[]{',','，'},StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
    public string Scope=>ProjectKeys.Length==0?"":$"project in ({string.Join(", ",ProjectKeys.Select(JiraTaskFilter.Quote))}) AND ";
    public string Key(JiraSettlementPeriod period)=>period.Key+"|"+Role+"|"+string.Join(",",ProjectKeys.OrderBy(x=>x,StringComparer.Ordinal));
    public string RoleName=>Role==JiraSettlementRole.Testing?"测试":Role==JiraSettlementRole.Development?"开发":"未选择岗位";
    public void Validate()
    {
        if(Role is null)throw new ArgumentException("请选择开发或测试岗位。");
        if(Projects.Length>1000||ProjectKeys.Length>50)throw new ArgumentException("项目条件过长。");
    }
    public JiraSettlementComponent[] Components(JiraSettlementPeriod period)
    {
        Validate();
        string Range(int person,int date)=>Scope+$"cf[{person}] = currentUser() AND cf[{date}] >= \"{period.Start:yyyy-MM-dd}\" AND cf[{date}] < \"{period.End.AddDays(1):yyyy-MM-dd}\"";
        return Role==JiraSettlementRole.Testing?
            [new("测试","customfield_10200",Range(10109,10201),["测试完成","resolved","Closed"])]:
            [new("设计","customfield_10300",Range(10202,10302),["设计完成","设计已审核","开发中","开发完成","测试中","测试完成","resolved","Closed"]),
             new("开发","customfield_10110",Range(10108,10205),["开发完成","测试中","测试完成","resolved","Closed"])];
    }
}
internal sealed record JiraSettlementComponent(string Name,string Field,string PlannedJql,string[] CompletedStatuses)
{
    public string CompletedJql=>PlannedJql+" AND status in ("+string.Join(", ",CompletedStatuses.Select(JiraTaskFilter.Quote))+")";
}
internal sealed record JiraSettlementSnapshot(string Username,string Key,decimal Completed,decimal Planned,DateTimeOffset UpdatedAt)
{
    public bool Matches(string username,JiraSettlementOptions options,JiraSettlementPeriod period)=>
        Username.Equals(username,StringComparison.OrdinalIgnoreCase)&&Key==options.Key(period);
    public string Caption(decimal due)=>$"{Format(Completed)} / {Format(Planned)} / {Format(due)}";
    public static string Format(decimal hours)=>hours.ToString("0.##",CultureInfo.InvariantCulture);
}

internal sealed record JiraHomeHours(string Status, string Completed, string Planned, string Due, string Hint)
{
    public static JiraHomeHours Create(string? user, JiraSettlementOptions? options, JiraSettlementPeriod period,
        decimal rest, JiraSettlementSnapshot? snapshot, bool failed)
    {
        if (user is null || options?.Role is null)
            return new(user is null ? "未登录" : "未选岗位", "—", "—", "—", "请在设置 → Jira → 基础配置中登录并选择岗位");
        if (snapshot?.Matches(user, options, period) != true) snapshot = null;
        string Hours(decimal? value) => value is decimal hours ? JiraSettlementSnapshot.Format(hours) + "h" : "—";
        string due;
        try { due = Hours(period.DueHours(rest)); }
        catch (ArgumentException) { due = "检查休假"; }
        string status = failed ? snapshot is null ? "同步失败" : "上次数据"
            : snapshot is null ? "同步中" : $"{period.End.Month}月";
        return new(status, Hours(snapshot?.Completed), Hours(snapshot?.Planned), due,
            $"{options.RoleName} · {period.Caption} · 休息 {rest:0.#} 天" +
            (snapshot is null ? "" : $" · 更新于 {snapshot.UpdatedAt:MM-dd HH:mm}"));
    }
}
