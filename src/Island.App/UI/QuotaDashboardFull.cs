using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Island.Core.Events;

namespace Island.App.UI;

internal sealed partial class QuotaDashboard
{
    static void AddUsageTile(UniformGrid grid, string label, string value, string? hint, string? glyph)
    {
        var stack = new StackPanel();
        var title = Text(label,11);
        if (glyph != null)
        {
            var icon = SettingsRows.Icon(glyph,SettingsRows.Muted);
            icon.FontSize = 12;
            icon.Width = 18;
            stack.Children.Add(new DockPanel { Children = { icon,title } });
        }
        else stack.Children.Add(title);
        var number = Text(value,hint == null ? 13 : 16,SettingsRows.Ink,true);
        number.Margin = new Thickness(0,5,0,hint == null ? 0 : 3);
        stack.Children.Add(number);
        if (hint != null) stack.Children.Add(Text(hint,10));
        var tile = Card(stack);
        tile.Margin = new Thickness(5);
        tile.CornerRadius = new CornerRadius(7);
        tile.Padding = new Thickness(11,10,9,10);
        tile.Background = Brushes.Transparent;
        grid.Children.Add(tile);
    }

    FrameworkElement FullUsage(QuotaAccountStatus account, QuotaMetric? metric, QuotaBalance? balance,
        bool tokens, bool credits, string period, DateTimeOffset now, QuotaPoint[] raw, ModelTokens[] calls,
        StackPanel chart)
    {
        var panel = new StackPanel();
        var summary = new UniformGrid { Columns = narrow ? 1 : 3, Margin = new Thickness(-5,0,-5,0) };
        var stats = new UniformGrid { Columns = narrow ? 2 : 3, Margin = new Thickness(-5,8,-5,6) };
        panel.Children.Add(summary);
        panel.Children.Add(DetailSection(chart));
        panel.Children.Add(stats);

        void Item(string label, string value, string? hint = null, string? glyph = null)
        {
            var grid = hint == null ? summary : stats;
            AddUsageTile(grid,label,value,hint,glyph);
        }
        void Note(string text)
        {
            var line = Text(text,11);
            line.TextTrimming = TextTrimming.None;
            line.TextWrapping = TextWrapping.Wrap;
            line.Margin = new Thickness(0,3,0,2);
            panel.Children.Add(line);
        }

        var deepSeek = calls.Where(DeepSeekUsage.IsDeepSeek).ToArray();
        var estimate = DeepSeekUsage.Estimate(deepSeek);
        var spending = balance == null ? null : DeepSeekUsage.Spending(raw,now.AddDays(-days),now);
        var input = calls.Sum(c=>c.Input);
        var output = calls.Sum(c=>c.Output);
        var total = input + output;
        var count = calls.Length;
        string Share(long amount) => total > 0 ? $"{100d*amount/total:0.#}%" : "—";
        string Percent(double? value) => value.HasValue ? $"{value:0.#}%" : "—";
        Item("统计周期",period);
        if (tokens)
        {
            Item("调用来源","Claude Code · 本机");
            if (deepSeek.Length > 0) Item("DeepSeek 预估花费",DeepSeekUsage.Money(estimate));
            else Item("使用模型",$"{calls.Select(c=>c.Model).Distinct().Count()} 个");
        }
        else if (balance != null)
        {
            Item("额度重置时间","余额制 · 无重置周期");
            Item("预估周期花费",spending == null ? "—" : balance.Currency == "CNY" ? $"¥ {spending:0.00}" : $"{spending:0.00} {balance.Currency}");
        }
        else if (credits)
        {
            Item("消耗积分",$"{raw.Sum(p=>p.Value):N2}");
            Item("用量记录",$"{raw.Sum(p=>p.Count):N0} 条");
        }
        else
        {
            Item("额度重置时间",QuotaDisplay.ResetDate(metric?.Reset,prefs.Use24HourClock));
            Item("剩余额度",account.Remaining ?? Percent(QuotaDisplay.Value(metric?.Used,true)));
        }

        if (tokens || balance != null || credits)
        {
            if (credits)
            {
                count = raw.Sum(x=>x.Count);
                input = raw.Sum(x=>x.Input ?? 0);
                output = raw.Sum(x=>x.Output ?? 0);
                total = raw.All(x=>x.Input.HasValue && x.Output.HasValue) ? input + output : 0;
            }
            var source = credits ? "本机会话" : "本机 Claude Code";
            Item(credits ? "用量记录" : "请求次数",count > 0 ? count.ToString("N0") : "—",source,"\uE9D9");
            Item("Token 使用量",total > 0 ? QuotaDisplay.TokenCount(total) : "—","输入 / 输出总量","\uE8EF");
            Item("输入占比",Share(input),"输出 " + Share(output),"\uE8AB");
            if (credits)
            {
                Item("平均积分",count > 0 ? $"{raw.Sum(p=>p.Value)/count:0.####}" : "—","每条记录","\uE8C7");
                Item("输入 Token",total > 0 ? input.ToString("N0") : "—","本机记录","\uE896");
                Item("输出 Token",total > 0 ? output.ToString("N0") : "—","本机记录","\uE898");
                Note("按最近 256 份本机会话文件统计，仅读取每份前 4 MB。");
            }
            else
            {
                if (tokens && deepSeek.Length == 0)
                    Item("平均 Token",count > 0 ? $"{total/(double)count:N0}" : "—","每次调用","\uE8C7");
                else Item("平均成本",DeepSeekUsage.Money(estimate / Math.Max(1,deepSeek.Length)),"每次 DeepSeek 调用","\uE8C7");
                if (!tokens && balance != null)
                {
                    Item("已用额度",$"{Math.Max(0,balance.Reference-balance.Amount):0.00} {balance.Currency}",$"剩余 {balance.Amount:0.00} {balance.Currency}","\uE8A1");
                    Item("额度使用率",balance.Reference > 0 ? Percent(100-balance.RemainingPercent) : "—","相对本机历史最高余额","\uE9D9");
                    Note("周期花费按余额下降估算，充值可能抵消消费。请求及 Token 仅统计本机 Claude Code，预估费用不另计。");
                }
                else
                {
                    Item("缓存读取",calls.Sum(c=>c.CacheRead).ToString("N0"),"Token","\uE896");
                    Item("缓存写入",calls.Sum(c=>c.CacheWrite).ToString("N0"),"Token","\uE898");
                    Note("输入输出不含缓存，按模型与消息 ID 去重。");
                    if (deepSeek.Length > 0) Note(estimate == null ? "包含未知价格模型，暂无法预估 DeepSeek 花费。" : "DeepSeek 预估含缓存读写，按现行人民币分时价格计算，未校正节假日及历史调价。");
                    foreach (var g in calls.GroupBy(t=>t.Model))
                        Note($"{g.Key}   {g.Count()} 次   输入 {g.Sum(t=>t.Input):N0}   输出 {g.Sum(t=>t.Output):N0}   缓存读取 {g.Sum(t=>t.CacheRead):N0}   写入 {g.Sum(t=>t.CacheWrite):N0}");
                }
            }
        }
        else if (metric != null)
        {
            Item("已用额度",Percent(metric.Used),metric.Label,"\uE9D9");
            Item("期间最高",Percent(raw.Length > 0 ? raw.Max(p=>p.Value) : null),"使用率","\uE898");
            Item("期间最低",Percent(raw.Length > 0 ? raw.Min(p=>p.Value) : null),"使用率","\uE896");
            Item("平均使用率",Percent(raw.Length > 0 ? raw.Average(p=>p.Value) : null),"按采样点平均","\uE8EF");
            Item("采样次数",raw.Length.ToString("N0"),period,"\uE8A1");
            Item("最近采样",raw.Length > 0 ? DateTimeOffset.FromUnixTimeSeconds(raw[^1].Time).LocalDateTime.ToString("MM/dd HH:mm") : "—","本地时间","\uE823");
        }
        foreach (var m in account.Metrics ?? [])
            Note($"{m.Label}    {QuotaDisplay.Describe(QuotaDisplay.Value(m.Used,prefs.ShowRemaining),prefs.ShowRemaining)}    {QuotaDisplay.ResetDate(m.Reset,prefs.Use24HourClock)}");
        foreach (var b in account.Balances ?? []) Note($"{b.Currency}  {b.Amount:0.00####}    本机最高记录 {b.Reference:0.00####}");
        foreach (var info in account.Details) Note(info);
        return panel;
    }
}
