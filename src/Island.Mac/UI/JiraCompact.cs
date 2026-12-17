using Avalonia.Controls;
using Island.App.Persistence;
using Island.App.Providers;
using System.Net;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private JiraCompactHours? _jiraCompact;
    private JiraHoursQuery _jiraHoursQuery=JiraHoursQuery.Default;
    private JiraCompactDisplay _jiraDisplay=new();
    private CompletedHoursBasis _completedBasis = Load<CompletedHoursBasis?>("jira-hours-basis.json") ?? CompletedHoursBasis.PlannedDevelopment;
    private DateTimeOffset _nextJiraRefresh;
    private bool _jiraCompactBusy;
    private DateOnly? _jiraRequestedMonth;
    private int _jiraLoginGeneration;
    private string? _jiraSyncError;
    private JiraCredentials? _pendingJiraRestore;
    private bool _jiraRestoring;
    private DateTimeOffset _nextJiraRestore;
    private string? _jiraRememberedUsername=Load<string>("jira-remembered-user.json");

    private async Task RestoreJiraLogin()
    {
        try
        {
            _pendingJiraRestore=await Task.Run(JiraCredentialVault.Read);
            await RetryJiraRestore();
        }
        catch(Exception error){_jiraSyncError=FriendlyError(error);SettingsFeedback(_jiraSyncError);}
    }

    private async Task RetryJiraRestore()
    {
        if(_pendingJiraRestore is not{}saved||_jiraRestoring||DateTimeOffset.UtcNow<_nextJiraRestore)return;
        _jiraRestoring=true;_nextJiraRestore=DateTimeOffset.UtcNow.AddMinutes(1);
        try{await SignInJira(saved,remember:false);_pendingJiraRestore=null;}
        catch(HttpRequestException error) when(error.StatusCode==HttpStatusCode.Unauthorized)
        {_pendingJiraRestore=null;_jiraSyncError="保存的 Jira 登录已失效，请重新登录。";}
        catch(Exception error){_jiraSyncError=FriendlyError(error);}
        finally{_jiraRestoring=false;}
    }

    private async Task SignInJira(JiraCredentials credentials,bool remember)
    {
        if(remember)_pendingJiraRestore=null;
        int generation=++_jiraLoginGeneration;
        string username=await new JiraClient(credentials).CurrentUsername(_lifetime.Token);
        if(generation!=_jiraLoginGeneration)return;
        var verified=credentials with{Username=username};
        if(remember)await Task.Run(()=>JiraCredentialVault.Save(verified));
        if(generation!=_jiraLoginGeneration)return;
        _jiraHoursQuery=JiraQueryStore.Hours(username);
        _jiraDisplay=JiraQueryStore.Display(username);
        _settlement=JiraQueryStore.Settlement(username);_settlementRestKey=null;
        var settlementCache=Load<JiraSettlementSnapshot>("jira-settlement-cache.json");
        _settlementSnapshot=settlementCache?.Matches(username,_settlement,JiraSettlementPeriod.At(DateTime.Now))==true?settlementCache:null;
        _jiraCredentials=verified;_jiraRememberedUsername=username;_jiraFilter=null;_jiraOffset=0;
        LocalDataStore.WriteProtected("jira-remembered-user.json",username);
        var cached=Load<JiraCompactHours>("jira-compact-hours.json");
        _jiraCompact=cached?.Matches(username,DateTime.Now,_jiraHoursQuery.Key)==true?cached:null;
        _jiraSyncError=null;_nextJiraRefresh=DateTimeOffset.MinValue;UpdateSummary();
        await RefreshJiraCompact(force:true);
    }

    private async Task RefreshJiraCompact(bool force=false)
    {
        if(_jiraCredentials is not{}credentials||_jiraCompactBusy)return;
        bool showSettlement = ShowJiraSettlement;
        if(showSettlement&&_settlement.Role is null){UpdateSummary();return;}
        var period=JiraSettlementPeriod.At(DateTime.Now);
        var month=showSettlement?new DateOnly(period.End.Year,period.End.Month,1):new DateOnly(DateTime.Now.Year,DateTime.Now.Month,1);
        if(_jiraRequestedMonth!=month){_jiraRequestedMonth=month;_nextJiraRefresh=DateTimeOffset.MinValue;}
        if(!force&&DateTimeOffset.UtcNow<_nextJiraRefresh)return;
        int generation=_jiraLoginGeneration;
        var query=_jiraHoursQuery;
        var options=_settlement;
        _jiraCompactBusy=true;_nextJiraRefresh=DateTimeOffset.UtcNow.AddMinutes(1);
        try
        {
            if(options.Role != null)
            {
                try
                {
                    var settlement = await new JiraClient(credentials).SettlementHours(credentials.Username,options,period,_lifetime.Token);
                    if(generation!=_jiraLoginGeneration || options.Key(period)!=_settlement.Key(period)) return;
                    _settlementSnapshot = settlement;
                    _homeHoursFailed = false;
                    if (showSettlement) _jiraSyncError = null;
                    LocalDataStore.WriteProtected("jira-settlement-cache.json",settlement);
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    if (generation != _jiraLoginGeneration) return;
                    _homeHoursFailed = true;
                    if (showSettlement || error is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized }) throw;
                }
                if (showSettlement) return;
            }
            var result=await new JiraClient(credentials).CompactQueryHours(credentials.Username,DateTime.Now,query,_lifetime.Token);
            if(ShowJiraSettlement)return;
            if(generation!=_jiraLoginGeneration||query.Key!=_jiraHoursQuery.Key)return;
            _jiraCompact=result;_jiraSyncError=null;LocalDataStore.WriteProtected("jira-compact-hours.json",result);
        }
        catch(HttpRequestException error) when(error.StatusCode == HttpStatusCode.Unauthorized)
        {
            if(generation==_jiraLoginGeneration&&showSettlement==ShowJiraSettlement&&query.Key==_jiraHoursQuery.Key){_jiraCredentials=null;_jiraCompact=null;_settlementSnapshot=null;_jiraSyncError="Jira 登录已失效，请重新登录。";SettingsFeedback(_jiraSyncError);}
        }
        catch(Exception error)
        {
            if(generation==_jiraLoginGeneration&&showSettlement==ShowJiraSettlement&&(!showSettlement||options.Key(period)==_settlement.Key(period))&&query.Key==_jiraHoursQuery.Key){_jiraSyncError=FriendlyError(error);SettingsFeedback("工时同步失败，保留上次结果。");}
        }
        finally{_jiraCompactBusy=false;if(!_lifetime.IsCancellationRequested)UpdateSummary();}
    }

    private async Task SignOutJira()
    {
        // Remove only this application's saved Jira login, keeping the unrelated tools' credentials intact.
        await Task.Run(JiraCredentialVault.Delete);
        _jiraDraft = null; _jiraCreateWindow?.Close();
        _jiraLoginGeneration++;_pendingJiraRestore=null;_jiraCredentials=null;_jiraCompact=null;_jiraRememberedUsername=null;_jiraSyncError=null;
        LocalDataStore.WriteProtected<string?>("jira-remembered-user.json",null);
        LocalDataStore.WriteProtected<JiraCompactHours?>("jira-compact-hours.json",null);
        _settlementSnapshot=null;_settlementRestKey=null;
        UpdateSummary();RenderSettings("基础配置");
    }

    private string CompactClock(DateTime now) => now.ToString(_prefs.Use24Hour ? "M月d日 HH:mm" : "M月d日 h:mm tt");

    private (string Caption, MetricChip[] Chips, bool Stale) CompactPresentation(DateTime now)
    {
        string clock = _prefs.Clock ? CompactClock(now) : "Island";
        if(ShowJiraSettlement)return SettlementPresentation(now);
        if (_jiraCredentials is null) return (clock, [], false);
        var definitions = _jiraHoursQuery.Metrics(_completedBasis);
        if (!definitions.Any(m => _jiraDisplay.IsVisible(m.Id, m.ShowInCompact))) return (clock, [], false);
        if (_jiraCompact?.Matches(_jiraCredentials.Username, now, _jiraHoursQuery.Key) != true)
            return (_jiraSyncError is null ? "Jira · 工时同步中…" : "Jira · 工时同步失败", [], false);
        bool stale = _jiraSyncError is not null || DateTimeOffset.Now - _jiraCompact.UpdatedAt > TimeSpan.FromMinutes(3);
        var shown = DisplaySnapshot(_jiraCompact);
        if (shown.Metrics is null) return (shown.Caption(_completedBasis) + (stale ? " · 旧数据" : ""), [], stale);
        var byId = shown.Metrics.ToDictionary(m => m.Id);
        var visible = definitions.Where(m => byId.TryGetValue(m.Id, out var total) && total.ShowInCompact).ToArray();
        if (visible.Length == 0) return (clock, [], false);
        var page = _jiraDisplay.Rotate && visible.Length > 2
            ? visible.Skip((now.Second / 5 % ((visible.Length + 1) / 2)) * 2).Take(2)
            : visible;
        var chips = page.Select(m => Chip(byId[m.Id], m)).ToArray();
        return (string.Join(" · ", chips.Select(m => m.Caption)) + (stale ? " · 旧数据" : ""), chips, stale);
    }

    private JiraCompactHours DisplaySnapshot(JiraCompactHours snapshot)
    {
        var metrics=snapshot.Metrics;
        if(metrics is null&&_jiraHoursQuery.Items is null)
            metrics=_jiraHoursQuery.Metrics(_completedBasis).Select(item=>new JiraMetricTotal(item.Id,item.Name,
                item.Id=="planned"?snapshot.Planned:snapshot.Completed(_completedBasis),0,"h",item.ShowInCompact)).ToArray();
        return snapshot with{Metrics=metrics?.Select(item=>item with{ShowInCompact=_jiraDisplay.IsVisible(item.Id,item.ShowInCompact)}).ToArray()};
    }
}
