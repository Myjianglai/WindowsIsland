using System;
using System.Collections.Generic;
using System.Threading;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Island.App.Persistence;
using Island.App.Providers;

namespace Island.App.UI;

internal sealed partial class IslandWindow
{
    private readonly CancellationTokenSource _settlementLifetime = new();
    private DateTimeOffset _nextSettlementRefresh;
    private bool _settlementRefreshing;
    private int _settlementRevision;
    private JiraSettlementSettings? _compactSettlement;
    private JiraSettlementSnapshot? _settlementHours;
    private string? _settlementUser;
    private bool _settlementFailed;
    private bool _homeHoursFailed;
    private JiraCompactQuerySettings? _customHoursSettings;
    private JiraCompactHours? _customHours;
    private long _lastRotation;

    private void RefreshCustomRotation()
    {
        if (_preferences.CompactJiraSettlement == true || _customHoursSettings is not { Rotate: true, Query.Items: { } items } ||
            items.Count(item => item.ShowInCompact) <= 2) return;
        long frame = Environment.TickCount64 / 5000;
        if (_lastRotation == frame) return;
        _lastRotation = frame;
        RefreshCompact();
    }

    private void InvalidateSettlement()
    {
        _settlementRevision++;
        _compactSettlement = null;
        _settlementHours = null;
        _customHoursSettings = null;
        _customHours = null;
        _homeHoursFailed = _settlementFailed = false;
        _nextSettlementRefresh = default;
        RefreshCompact();
        _ = RefreshSettlementAsync();
    }

    private async Task RefreshSettlementAsync(bool manual = false)
    {
        if (_settlementRefreshing || _settlementLifetime.IsCancellationRequested || (!manual && DateTimeOffset.Now < _nextSettlementRefresh))
            return;

        _settlementRefreshing = true;
        // 手动刷新只查三段式工时，不能推迟自定义工时的周期同步。
        if (!manual) _nextSettlementRefresh = DateTimeOffset.Now.AddMinutes(1);
        int revision = _settlementRevision;
        try
        {
            var credentials = JiraCredentials.Load();
            _settlementUser = credentials?.Username;
            var settings = credentials is null ? null : JiraSettlementSettings.Load(credentials.Username);
            _compactSettlement = settings;
            UpdateHomeHours();
            _customHoursSettings = credentials is null ? null : JiraCompactQuerySettings.Load(credentials.Username);
            RefreshCompact();
            if (credentials is null) return;
            if (!manual && _preferences.CompactJiraSettlement != true)
            {
                if (_customHoursSettings is { Query.Items: { } items } custom && items.Any(item => item.ShowInCompact))
                {
                    try
                    {
                        var hours = await new JiraClient(credentials).CompactQueryHours(credentials.Username, DateTime.Now,
                            custom.Query, _settlementLifetime.Token);
                        if (revision != _settlementRevision) return;
                        _customHours = hours;
                        _settlementFailed = false;
                    }
                    catch (Exception error) when (error is not OperationCanceledException)
                    {
                        if (revision != _settlementRevision) return;
                        _settlementFailed = true;
                    }
                }
            }
            if (settings?.Options is not { Role: not null } options) return;
            var period = JiraSettlementPeriod.At(DateTime.Now);
            var snapshot = await new JiraClient(credentials).SettlementHours(credentials.Username, options, period, _settlementLifetime.Token);
            if (revision != _settlementRevision) return;
            _settlementHours = snapshot;
            _homeHoursFailed = false;
            if (_preferences.CompactJiraSettlement == true) _settlementFailed = false;
        }
        catch (OperationCanceledException) when (_settlementLifetime.IsCancellationRequested) { }
        catch (Exception)
        {
            if (revision == _settlementRevision)
            {
                _homeHoursFailed = true;
                if (_preferences.CompactJiraSettlement == true) _settlementFailed = true;
            }
        }
        finally
        {
            _settlementRefreshing = false;
            if (!_settlementLifetime.IsCancellationRequested)
            {
                UpdateHomeHours();
                RefreshCompact();
                if (revision != _settlementRevision) _ = RefreshSettlementAsync();
            }
        }
    }

    private void UpdateHomeHours()
    {
        var period = JiraSettlementPeriod.At(DateTime.Now);
        _tabs.ShowHomeHours(JiraHomeHours.Create(_settlementUser, _compactSettlement?.Options, period,
            _compactSettlement?.RestDays.GetValueOrDefault(period.Key) ?? 0, _settlementHours, _homeHoursFailed));
    }

    private StackPanel? BuildCustomHoursPreview()
    {
        if (_customHoursSettings is not { Query.Items: { } items } settings || _settlementUser is null) return null;
        var visible = items.Where(item => item.ShowInCompact).ToArray();
        if (visible.Length == 0) return null;
        var totals = _customHours is { } snapshot && snapshot.Matches(_settlementUser, DateTime.Now, settings.Query.Key)
            ? snapshot.Metrics : null;
        var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (settings.Rotate)
        {
            int page = (int)(Environment.TickCount64 / 5000 % ((visible.Length + 1) / 2));
            visible = visible.Skip(page * 2).Take(2).ToArray();
        }
        foreach (var item in visible)
        {
            var total = totals?.FirstOrDefault(result => result.Id == item.Id);
            string value = total is null ? "—" : JiraSettlementSnapshot.Format(total.Value) + total.Unit;
            int badge = settings.Badges.GetValueOrDefault(item.Id);
            string icon = badge switch
            {
                1 => "\uE73E", 2 => "\uE787", 3 => "\uE823", 4 => "",
                _ => item.Id.Contains("completed", StringComparison.OrdinalIgnoreCase)
                    || item.Name.Contains("已完成", StringComparison.Ordinal) ? "\uE73E"
                    : item.Field is "customfield_10106" or "customfield_10301" ? "\uE823" : "\uE787"
            };
            var group = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(5, 0, 5, 0), ToolTip = $"{item.Name} · {value}" };
            if (icon.Length > 0)
            {
                var glyph = SettingsRows.Icon(icon);
                glyph.Width = 14;
                glyph.FontSize = 12;
                glyph.SetResourceReference(TextBlock.ForegroundProperty, IslandTheme.Ink);
                glyph.Margin = new Thickness(0, 0, 4, 0);
                group.Children.Add(glyph);
            }
            var label = ExpandedTabs.Label(value, 12, total is null ? IslandTheme.Muted : IslandTheme.Ink);
            label.VerticalAlignment = VerticalAlignment.Center;
            group.Children.Add(label);
            System.Windows.Automation.AutomationProperties.SetName(group, $"{item.Name} {value}");
            content.Children.Add(group);
        }
        if (_settlementFailed) content.ToolTip = totals is null ? "Jira 查询失败" : "Jira 查询失败，显示上次结果";
        return content;
    }

    private StackPanel BuildSettlementPreview()
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(7, 0, 4, 0) };
        var period = JiraSettlementPeriod.At(DateTime.Now);
        var options = _compactSettlement?.Options;
        bool configured = options?.Role is not null;
        decimal rest = _compactSettlement?.RestDays.GetValueOrDefault(period.Key) ?? 0;
        decimal? due = configured ? period.DueHours(rest) : null;
        var snapshot = _settlementUser is not null && options is not null &&
            _settlementHours?.Matches(_settlementUser, options, period) == true ? _settlementHours : null;
        string Hours(decimal? value) => value is null ? "—" : JiraSettlementSnapshot.Format(value.Value) + "h";
        void Add(string label, string icon, decimal? value, string color)
        {
            if (content.Children.Count > 0)
            {
                var separator = ExpandedTabs.Label("/", 11, IslandTheme.Muted);
                separator.Margin = new Thickness(5, 0, 5, 0);
                separator.VerticalAlignment = VerticalAlignment.Center;
                content.Children.Add(separator);
            }
            var group = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var glyph = SettingsRows.Icon(icon);
            glyph.Width = 14;
            glyph.FontSize = 12;
            glyph.Margin = new Thickness(0, 0, 4, 0);
            glyph.SetResourceReference(TextBlock.ForegroundProperty, color);
            var total = ExpandedTabs.Label(Hours(value), 12, value is null ? IslandTheme.Muted : IslandTheme.Ink);
            total.FontWeight = FontWeights.SemiBold;
            total.VerticalAlignment = VerticalAlignment.Center;
            group.Children.Add(glyph);
            group.Children.Add(total);
            System.Windows.Automation.AutomationProperties.SetName(group, label + " " + Hours(value));
            content.Children.Add(group);
        }

        Add("已完成", "\uE73E", snapshot?.Completed, "AccountGreen");
        Add("已分配计划", "\uE787", snapshot?.Planned, IslandTheme.Accent);
        Add("应结算", "\uE8C7", due, IslandTheme.Muted);
        content.ToolTip = !configured ? "在「设置 → Jira → 基础配置」保存账号和岗位。" :
            $"{options!.RoleName} · {period.Caption}\n已完成 {Hours(snapshot?.Completed)} / 已分配计划 {Hours(snapshot?.Planned)} / 应结算 {Hours(due)}\n({period.Weekdays} 个工作日 − {rest:0.#} 天休息) × 8h"
            + (_settlementFailed ? snapshot is null ? "\nJira 同步失败，稍后重试" : "\nJira 同步失败，显示上次结果"
                : snapshot is null ? "\n正在同步 Jira 工时" : "");
        return content;
    }
}
