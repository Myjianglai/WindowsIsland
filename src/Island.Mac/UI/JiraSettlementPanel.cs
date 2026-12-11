using Avalonia.Controls;
using Island.App.Providers;
using static Island.Core.SettingsIconPaths;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private JiraSettlementOptions _settlement=new();
    private JiraSettlementSnapshot? _settlementSnapshot;
    private decimal _settlementRest;
    private string? _settlementRestKey;
    private bool ShowJiraSettlement => _prefs.CompactJiraSettlement ??
        (_jiraCredentials is not null && _settlement.Enabled && _settlement.Role is not null);

    private void ReadSettlementRest(JiraSettlementPeriod period)
    {
        if(_jiraCredentials is null||_settlementRestKey==_jiraCredentials.Username+"|"+period.Key)return;
        _settlementRest=JiraQueryStore.RestDays(_jiraCredentials.Username,period);
        _settlementRestKey=_jiraCredentials.Username+"|"+period.Key;
    }
    private (string Caption,MetricChip[] Chips,bool Stale) SettlementPresentation(DateTime now)
    {
        var period=JiraSettlementPeriod.At(now);ReadSettlementRest(period);
        bool configured = _jiraCredentials is { } && _settlement.Role is not null;
        decimal? due = null;
        if (configured)
        {
            try { due = period.DueHours(_settlementRest); }
            catch (ArgumentException) { return ("请检查本周期休息天数", [], false); }
        }
        bool match = configured && _settlementSnapshot?.Matches(_jiraCredentials!.Username, _settlement, period) == true;
        string completed=match?JiraSettlementSnapshot.Format(_settlementSnapshot!.Completed):"—";
        string planned=match?JiraSettlementSnapshot.Format(_settlementSnapshot!.Planned):"—";
        string dueText=due is { } total ? JiraSettlementSnapshot.Format(total) : "—";
        bool stale=match&&(_jiraSyncError is not null||DateTimeOffset.Now-_settlementSnapshot!.UpdatedAt>TimeSpan.FromMinutes(3));
        var chips=new[]
        {
            new MetricChip(new(MetricSymbol.Completed,MetricBadge.None),"已完成",completed,"h"),
            new MetricChip(new(MetricSymbol.Plan,MetricBadge.None),"已分配计划",planned,"h"),
            new MetricChip(new(MetricSymbol.Settlement,MetricBadge.None),"应结算",dueText,"h")
        };
        string caption=$"{completed} / {planned} / {dueText}"+(match?"":_jiraSyncError is null?"":" · 同步失败");
        return (caption,chips,stale);
    }
    private string SettlementTooltip(DateTime now)
    {
        var p=JiraSettlementPeriod.At(now);ReadSettlementRest(p);
        if(_jiraCredentials is null||_settlement.Role is null)return "请在设置 → Jira → 基础配置中登录并选择岗位。";
        var match=_settlementSnapshot?.Matches(_jiraCredentials!.Username,_settlement,p)==true;
        var a=match?JiraSettlementSnapshot.Format(_settlementSnapshot!.Completed):"—";
        var b=match?JiraSettlementSnapshot.Format(_settlementSnapshot!.Planned):"—";
        return $"{_settlement.RoleName} · {p.Caption}\n已完成 {a}h / 已分配计划 {b}h / 应结算\n"+
            $"({p.Weekdays} 个周一至周五工作日 - {_settlementRest:0.#} 天休息) × 8h"+
            (_jiraSyncError is null?"":"\n同步异常："+_jiraSyncError);
    }
    private Border BuildSettlementSettings()
    {
        var user=_jiraCredentials?.Username??_jiraRememberedUsername;
        var options=user is null?_settlement:JiraQueryStore.Settlement(user);
        var p=JiraSettlementPeriod.At(DateTime.Now);
        var rest=user is null?0:JiraQueryStore.RestDays(user,p);
        var role=new ComboBox{ItemsSource=new[]{"开发","测试"},SelectedIndex=options.Role is null?-1:options.Role==JiraSettlementRole.Development?0:1,PlaceholderText="请选择岗位"};
        var projects=new TextBox{Text=options.Projects,Watermark="逗号分隔，留空查询全部"};
        var leave=new NumericUpDown{Minimum=0,Maximum=p.Weekdays,Increment=.5m,Value=rest};
        var save = ActionButton("保存月度设置",async()=>
        {
            if(user is null)throw new InvalidOperationException("请先登录 Jira。");
            var current=JiraSettlementPeriod.At(DateTime.Now);
            if(current.Key!=p.Key)throw new InvalidOperationException("结算周期已切换，请重新打开设置。");
            var next=options with { Role = role.SelectedIndex < 0 ? null : (JiraSettlementRole)role.SelectedIndex,
                Projects = projects.Text?.Trim() ?? "" };
            next.Validate();decimal days=leave.Value??0;_=p.DueHours(days);
            JiraQueryStore.SaveSettlement(user,next);JiraQueryStore.SaveRestDays(user,p,days);
            if(_jiraCredentials?.Username==user)
            {
                _settlement=next;_settlementRest=days;_settlementRestKey=user+"|"+p.Key;_jiraSyncError=null;
                _nextJiraRefresh=DateTimeOffset.MinValue;UpdateSummary();
                if(!_previewMode)await RefreshJiraCompact(true);
            }
            RenderSettings("基础配置");SettingsFeedback("已保存。本周期休息天数单独记忆，下一周期默认 0 天。");
        });
        save.IsEnabled = user is not null;
        var fields = new Grid { ColumnDefinitions = new ColumnDefinitions("*,10,*") };
        fields.Children.Add(SettingsField("岗位", role));
        var leaveField = SettingsField("额外休息天数", leave);
        Grid.SetColumn(leaveField, 2);
        fields.Children.Add(leaveField);
        return SettingsCard(new StackPanel { Spacing = 11, Children =
        {
            SettingsCardHeader("月度岗位汇总", $"{p.Caption} · {p.Weekdays} 个工作日", CalendarIcon), fields,
            SettingsField("项目范围", projects), Muted("额外休息天数不含双休，支持半天。", 12), save
        } });
    }
}
