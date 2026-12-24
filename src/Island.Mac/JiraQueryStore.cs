using Island.App.Persistence;
using Island.App.Providers;
using System.Security.Cryptography;
using System.Text;

namespace Island.Mac;

internal sealed record JiraSavedQuery(string Name,string Jql);
internal sealed record JiraQueryProfile(bool Advanced=false,string Jql="",JiraSavedQuery[]? Saved=null);
internal sealed record JiraCompactDisplay(bool Rotate=false,Dictionary<string,bool>? Visibility=null,Dictionary<string,string>? Badges=null)
{
    public static readonly string[] BadgeValues = ["auto","planned","completed","actual","none"];
    public static readonly string[] BadgeNames = ["自动识别","计划","已完成","实际","无状态"];
    public string Badge(string id) => Badges?.TryGetValue(id,out var value)==true && BadgeValues.Contains(value) ? value : "auto";
    public JiraCompactDisplay WithBadge(string id,string value)
    {
        var values=new Dictionary<string,string>(Badges??new());values[id]=value;
        return this with{Badges=values};
    }
    public bool IsVisible(string id,bool fallback)=>Visibility?.TryGetValue(id,out var visible)==true?visible:fallback;
    public JiraCompactDisplay WithVisible(string id,bool visible)
    {
        var values=new Dictionary<string,bool>(Visibility??new());values[id]=visible;
        return this with{Visibility=values};
    }
}
internal static class JiraQueryStore
{
    public static string[] MonthlyStatuses(string user) => Read<string[]>(File(user,"monthly-statuses")) ?? MonthlyWorkStandard.DefaultStatuses;
    public static void SaveMonthlyStatuses(string user,string[]? statuses) => LocalDataStore.WriteProtected(File(user,"monthly-statuses"),statuses);
    public static decimal DailyHours(string user,string person) => Read<decimal?>(File(user+"|"+person,"daily")) ?? 8m;
    public static void SaveDailyHours(string user,string person,decimal hours) => LocalDataStore.WriteProtected(File(user+"|"+person,"daily"),hours);
    public static MonthlyTotalSettings MonthlyTotals(string user) =>
        Read<MonthlyTotalSettings>(File(user,"monthly-totals")) ?? new(
            Read<MonthlyHoursSelection>(File(user,"monthly-selection")) is { Any: true } saved ? saved : new(),
            Read<MonthlyTotalRule[]>(File(user,"monthly-rules")) ?? [MonthlyTotalRule.Default]);
    public static void SaveMonthlyTotals(string user,MonthlyTotalSettings value) =>
        LocalDataStore.WriteProtected(File(user,"monthly-totals"),value);
    private static string File(string user,string kind) => "jira-queries/"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(user.Trim().ToLowerInvariant()))).ToLowerInvariant()+"-"+kind+".json";
    public static JiraSettlementOptions Settlement(string user)=>Read<JiraSettlementOptions>(File(user,"settlement"))??new();
    public static decimal RestDays(string user,JiraSettlementPeriod period)=>Read<decimal?>(File(user,"rest-"+period.Key))??0;
    public static void SaveSettlement(string user,JiraSettlementOptions options){if(options.Enabled)options.Validate();LocalDataStore.WriteProtected(File(user,"settlement"),options);}
    public static void SaveRestDays(string user,JiraSettlementPeriod period,decimal days){_=period.DueHours(days);LocalDataStore.WriteProtected(File(user,"rest-"+period.Key),days);}
    public static JiraHoursQuery Hours(string user) => Read<JiraHoursQuery>(File(user,"hours")) ?? JiraHoursQuery.Default;
    public static JiraQueryProfile List(string user) => Read<JiraQueryProfile>(File(user,"list")) ?? new();
    public static JiraCompactDisplay Display(string user)=>Read<JiraCompactDisplay>(File(user,"display"))??new();
    public static void SaveDisplay(string user,JiraCompactDisplay display)=>LocalDataStore.WriteProtected(File(user,"display"),display);
    public static void SaveHours(string user,JiraHoursQuery query){query.Validate();LocalDataStore.WriteProtected(File(user,"hours"),query);}
    public static void SaveList(string user,JiraQueryProfile profile)=>LocalDataStore.WriteProtected(File(user,"list"),profile);
    private static T? Read<T>(string path)
    {
        try{return LocalDataStore.ReadProtected<T>(path);}
        catch(Exception error)when(error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException){return default;}
    }
}
