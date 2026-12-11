using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Island.App.Providers;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private async Task CheckSettlementDisplay(string directory)
    {
        _jiraCredentials=new("settlement-preview","fixture-only");
        _settlement=new(Role:JiraSettlementRole.Development);
        var period=JiraSettlementPeriod.At(DateTime.Now);
        JiraQueryStore.SaveSettlement(_jiraCredentials.Username,_settlement);
        JiraQueryStore.SaveRestDays(_jiraCredentials.Username,period,.5m);
        _settlementRestKey=null;
        _settlementSnapshot=new(_jiraCredentials.Username,_settlement.Key(period),100,60,DateTimeOffset.Now);
        ShowCompact();UpdateLayout();await Task.Delay(50);UpdateLayout();
        var expected="100 / 60 / "+JiraSettlementSnapshot.Format(period.DueHours(.5m));
        if(_summary.Text!=expected||_root.Child!=_metricStrip||Width>380||_metricContext?.Text!=CompactClock(DateTime.Now))
            throw new Exception("Settlement summary did not display the compact completed/plan/due format");
        if(_metricStrip.Bounds.X<0||_metricStrip.Bounds.Right>_root.Bounds.Width+0.5)
            throw new Exception("Settlement segments overflow the compact island");
        var chips=_metricStrip.Children.OfType<Border>().ToArray();
        var tips=chips.Select(chip=>ToolTip.GetTip(chip)?.ToString()).ToArray();
        if(tips.Length!=3||tips[0]!="已完成 100h"||tips[1]!="已分配计划 60h"||tips[2]!=$"应结算 {JiraSettlementSnapshot.Format(period.DueHours(.5m))}h")
            throw new Exception("Settlement summary is missing the three labelled segments");
        if(chips.Any(chip=>chip.Child is not StackPanel row||row.Children.Count!=2||row.Children[0] is not Canvas))
            throw new Exception("Settlement summary is missing a segment icon");
        if(!ToolTip.GetTip(_summary)!.ToString()!.Contains(period.Caption))throw new Exception("Settlement cycle tooltip is missing");
        using(var bitmap=new RenderTargetBitmap(new PixelSize((int)Width,(int)Height),new Vector(96,96)))
        {bitmap.Render(_root);bitmap.Save(Path.Combine(directory,"compact-settlement.png"));}
        OpenSettings("基础配置");await Task.Delay(50);_settingsWindow!.UpdateLayout();
        using(var bitmap=new RenderTargetBitmap(new PixelSize((int)_settingsWindow.Width,(int)_settingsWindow.Height),new Vector(96,96)))
        {bitmap.Render((Visual)_settingsWindow.Content!);bitmap.Save(Path.Combine(directory,"settlement-settings.png"));}
        var role=_settingsBody.GetVisualDescendants().OfType<ComboBox>().First(c=>c.ItemsSource is string[] names&&names.SequenceEqual(new[]{"开发","测试"}));
        role.SelectedIndex=1;
        _settingsBody.GetVisualDescendants().OfType<Button>().First(b=>Equals(b.Content,"保存月度设置"))
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        if(_settlement.Role!=JiraSettlementRole.Testing||_summary.Text!.StartsWith("100 /"))
            throw new Exception("Role change exposed a previous role's cached result");
        if(JiraQueryStore.Settlement(_jiraCredentials.Username).Role!=JiraSettlementRole.Testing)
            throw new Exception("Selected job role was not persisted");
        RenderSettings("收起样式");_settingsWindow.UpdateLayout();
        var toggle = _settingsBody.GetVisualDescendants().OfType<ToggleSwitch>().Single(item =>
            Avalonia.Automation.AutomationProperties.GetName(item) == "Jira 月度工时（三段式）");
        toggle.IsChecked = false;
        if (ShowJiraSettlement || _metricContext is not null) throw new Exception("Compact Jira toggle did not turn off immediately");
        toggle.IsChecked = true;
        if (!ShowJiraSettlement || _metricContext is null || _renderedChips.Length != 3)
            throw new Exception("Compact Jira toggle did not restore the settlement segments beside the clock");
        _prefs = _prefs with { CompactJiraSettlement = null };
        _settingsWindow.Close();_settlement=new(Enabled:false);_settlementSnapshot=null;_jiraCredentials=null;ShowCompact();
        Console.WriteLine("PASS compact settlement format, cycle tooltip, user-selected role, rest days and role-isolated cache");
    }
}
