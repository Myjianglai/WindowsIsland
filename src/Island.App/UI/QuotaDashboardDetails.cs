using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using Island.Core.Events;

namespace Island.App.UI;

internal sealed partial class QuotaDashboard
{
    readonly Dictionary<Guid,string> selectedSeries = [];
    FrameworkElement Expanded(QuotaAccountStatus a, QuotaMetric? metric, Brush color)
    {
        var now = DateTimeOffset.Now;
        var choice = selectedSeries.GetValueOrDefault(a.Id);
        var balance = a.Balances?.FirstOrDefault(b => b.Currency == choice) ?? a.Balances?.FirstOrDefault();
        metric = a.Metrics?.FirstOrDefault(m => m.Key == choice) ?? metric;
        bool credits = a.Service == "WorkBuddy";
        var key = credits ? "credits" : balance?.Currency ?? metric?.Key;
        const string prefix = "tokens:";
        var models = a.Tokens?.Select(t=>t.Model).Distinct().ToArray() ?? [];
        var tokenMode = models.Length > 0 && (choice == null || choice.StartsWith(prefix,StringComparison.Ordinal));
        var selectedModel = tokenMode && choice != null && models.Contains(choice[prefix.Length..]) ? choice[prefix.Length..] : null;
        if (tokenMode) key = prefix + selectedModel;
        var calls = tokenMode ? a.Tokens!.Where(t => t.At >= now.AddDays(-days) && (selectedModel == null || t.Model == selectedModel)).ToArray() : [];
        var inputTokens = calls.Sum(t=>t.Input);
        var outputTokens = calls.Sum(t=>t.Output);
        var cacheRead = calls.Sum(t=>t.CacheRead);
        var cacheWrite = calls.Sum(t=>t.CacheWrite);
        var from = now.AddDays(-days).ToUnixTimeSeconds();
        var raw = key == null ? [] : (a.History?.GetValueOrDefault(key) ?? [])
            .Where(p => p.Time >= from && p.Time <= now.ToUnixTimeSeconds()).OrderBy(p => p.Time).ToArray();
        var points = raw;
        if (credits && days > 1)
            points = raw.GroupBy(p => DateTimeOffset.FromUnixTimeSeconds(p.Time).LocalDateTime.Date)
                .Select(g => new QuotaPoint(new DateTimeOffset(g.Key).ToUnixTimeSeconds(),g.Sum(p=>p.Value))).ToArray();
        string title = credits ? (days == 1 ? "每小时消耗积分" : "每日消耗积分") : balance != null ? $"余额变化 · {balance.Currency}"
            : metric == null ? "用量趋势" : metric.Label + " · 使用率";
        var unit = credits ? " 积分" : balance != null ? " " + balance.Currency : "%";
        var delta = points.Length < 2 || credits ? "" : $"{points[^1].Value - points[0].Value:+0.##;-0.##;0}" + (unit == "%" ? " 个百分点" : unit);
        if (tokenMode)
        {
            var span = calls.Length == 0 ? 0 : (calls.Max(t=>t.At) - calls.Min(t=>t.At)).TotalHours;
            int interval = span < 1 ? 60 : span < 6 ? 900 : span <= 24 || days == 1 ? 3600 : 86400;
            points = calls.GroupBy(t => interval == 86400 ? new DateTimeOffset(t.At.LocalDateTime.Date).ToUnixTimeSeconds()
                    : t.At.ToUnixTimeSeconds() / interval * interval)
                .OrderBy(g=>g.Key).Select(g=>new QuotaPoint(g.Key,g.Sum(t=>t.Input+t.Output))).ToArray();
            title = interval switch { 60 => "每分钟 Token", 900 => "每 15 分钟 Token", 3600 => "每小时 Token", _ => "每日 Token" };
            if (calls.Length > 0 && interval < 86400 && days > 1) title += $" · {calls[0].At.LocalDateTime:MM/dd}";
            unit = " Token";
            delta = $"{calls.Length:N0} 次调用";
        }
        var period = days == 1 ? "近 24 小时" : $"近 {days} 天";
        var chart = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var choices = (a.Metrics ?? []).Select(m => (Id:m.Key, Title:m.Label))
            .Concat((a.Balances ?? []).Select(b => (Id:b.Currency,Title:b.Currency))).ToArray();
        if (models.Length > 0)
            choices = new[] { (Id:prefix,Title:a.Service == "DeepSeek" ? "Claude 调用" : "全部模型") }
                .Concat(models.Select(m => (Id:prefix + m,Title:m))).Concat(choices).ToArray();
        if (choices.Length > 1)
        {
            var switches = new WrapPanel { Margin = new Thickness(0,0,0,8) };
            foreach (var option in choices)
            {
                var select = new Button { Content = option.Title, MaxWidth = 165, ToolTip = option.Title,
                    Foreground = key == option.Id ? color : SettingsRows.Muted, FontSize = 11,
                    Background = key == option.Id ? SettingsRows.Field : Brushes.Transparent,
                    Margin = new Thickness(0,0,5,3), Padding = new Thickness(7,2,7,2) };
                if (option.Id.StartsWith(prefix) && option.Id.Length > prefix.Length)
                {
                    var icon = QuotaBrand.Icon(QuotaDisplay.ModelBrand(option.Title),17);
                    icon.Margin = new Thickness(0,0,5,0);
                    var label = Text(option.Title,11,select.Foreground);
                    label.MaxWidth = 119;
                    select.Content = Line(icon,label);
                }
                select.Click += (_,_) => { selectedSeries[a.Id] = option.Id; List(); };
                switches.Children.Add(select);
            }
            chart.Children.Add(switches);
        }
        chart.Children.Add(Pair(Text(title + "   " + period,12,SettingsRows.Ink,true),Text(delta,11,color)));
        var graph = new Canvas { Height = 124, Margin = new Thickness(0,6,0,0), Background = Brushes.Transparent, ClipToBounds = true };
        graph.SizeChanged += (_,_) => Plot(graph,points,unit,color);
        chart.Children.Add(graph);

        var tiles = new UniformGrid { Columns = 2, Rows = 2, Margin = new Thickness(0,-3,-3,-3) };
        void Tile(string label, string value, string caption)
        {
            var number = Text(value,15,SettingsRows.Ink,true);
            number.Margin = new Thickness(0,2,0,2);
            var tile = Card(new StackPanel { Children = { Text(label,11,color),number,Text(caption,10) } });
            tile.Margin = new Thickness(3);
            tile.CornerRadius = new CornerRadius(7);
            tile.Padding = new Thickness(10,7,8,7);
            tile.Background = Brushes.Transparent;
            tiles.Children.Add(tile);
        }
        if (tokenMode)
        {
            var denominator = inputTokens + cacheRead + cacheWrite;
            Tile("输入 Token",inputTokens.ToString("N0"),"不含缓存");
            Tile("输出 Token",outputTokens.ToString("N0"),$"输入输出共 {QuotaDisplay.TokenCount(inputTokens + outputTokens)}");
            Tile("缓存读取",cacheRead.ToString("N0"),$"缓存写入 {cacheWrite:N0}");
            Tile("缓存读取占比",denominator == 0 ? "—" : $"{100d*cacheRead/denominator:0.##}%","占全部输入含缓存");
        }
        else if (credits)
        {
            int count = raw.Sum(x => x.Count);
            bool complete = count > 0 && raw.All(x => x.Input.HasValue && x.Output.HasValue);
            var input = raw.Sum(x=>x.Input ?? 0);
            var output = raw.Sum(x=>x.Output ?? 0);
            var total = input + output;
            Tile("用量记录",count.ToString("N0"),period + " · 已去重");
            Tile("Token 用量",complete ? total.ToString("N0") : "—","输入与输出合计");
            Tile("输入占比",complete && total > 0 ? $"{100d*input/total:0.#}%" : "—",complete ? $"输出 {output:N0}" : "缺少明细");
            Tile("平均积分",count > 0 ? $"{raw.Sum(p=>p.Value)/count:0.####}" : "—","每条用量记录");
        }
        else if (balance != null)
        {
            Tile("当前余额",$"{balance.Amount:0.00####}",balance.Currency);
            Tile("本机最高余额",$"{balance.Reference:0.00####}",balance.Currency);
            Tile("期间最低余额",raw.Length > 0 ? $"{raw.Min(p=>p.Value):0.00##}" : "—",period);
            Tile("期间最高余额",raw.Length > 0 ? $"{raw.Max(p=>p.Value):0.00##}" : "—",period);
        }
        else if (metric != null)
        {
            Tile("已用额度",metric.Used is { } percent ? $"{percent:0.#}%" : "—",metric.Label);
            Tile("剩余额度",a.Remaining ?? (metric.Used != null ? $"{QuotaDisplay.Value(metric.Used,true):0.#}%" : "—"),QuotaDisplay.ResetDate(metric.Reset,prefs.Use24HourClock));
            var others = (a.Metrics ?? []).Where(m => m.Key != metric.Key).Take(2).ToList();
            foreach (var m in others) Tile(m.Label,m.Used != null ? $"{m.Used:0.#}%" : "—",QuotaDisplay.ResetDate(m.Reset,prefs.Use24HourClock));
            if (others.Count < 2) Tile("期间最高使用率",raw.Length>0 ? $"{raw.Max(p=>p.Value):0.#}%" : "—",period);
            if (others.Count == 0) Tile("采样次数",$"{raw.Length:N0}",a.Details.FirstOrDefault() ?? period);
        }
        var area = new Grid();
        bool side = !small && tiles.Children.Count > 0;
        if (side)
        {
            area.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2,GridUnitType.Star) });
            area.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(tiles,1);
            chart.Margin = new Thickness(0,0,20,0);
        }
        else
        {
            area.RowDefinitions.Add(new RowDefinition());
            area.RowDefinitions.Add(new RowDefinition());
            Grid.SetRow(tiles,1);
            chart.Margin = new Thickness(0,0,0,8);
        }
        area.Children.Add(chart);
        if (tiles.Children.Count > 0) area.Children.Add(tiles);
        var more = new StackPanel { Visibility = Visibility.Collapsed };
        void Detail(string text)
        {
            var line = Text(text,12);
            line.TextWrapping = TextWrapping.Wrap;
            line.Margin = new Thickness(0,4,0,2);
            more.Children.Add(line);
        }
        if (tokenMode)
        {
            Detail("本机 Claude Code 会话 · 输入与输出不含缓存，按模型与消息 ID 去重。");
            foreach (var g in calls.GroupBy(t=>t.Model))
                Detail($"{g.Key}   {g.Count()} 次   输入 {g.Sum(t=>t.Input):N0}   输出 {g.Sum(t=>t.Output):N0}   缓存读取 {g.Sum(t=>t.CacheRead):N0}   写入 {g.Sum(t=>t.CacheWrite):N0}");
        }
        foreach (var m in a.Metrics ?? [])
            Detail($"{m.Label}    {QuotaDisplay.Describe(QuotaDisplay.Value(m.Used,prefs.ShowRemaining),prefs.ShowRemaining)}    {QuotaDisplay.ResetDate(m.Reset,prefs.Use24HourClock)}");
        foreach (var b in a.Balances ?? []) Detail($"{b.Currency}  {b.Amount:0.00####}    本机最高记录 {b.Reference:0.00####}");
        foreach (var info in a.Details) Detail(info);
        if (credits) Detail("按最近 256 份本机会话文件统计，仅读取每份前 4 MB。");
        var detailButton = new Button { Content = "查看完整明细  ›", Background = Brushes.Transparent, Foreground = color, BorderThickness = new Thickness(0), FontSize = 12 };
        detailButton.Click += (_,_) =>
        {
            bool show = more.Visibility != Visibility.Visible;
            more.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            detailButton.Content = show ? "收起明细  ⌃" : "查看完整明细  ›";
        };
        var note = tokenMode ? $"Claude Code · {period}共 {inputTokens+outputTokens:N0} Token（不含缓存）" : !Known(a) && !credits ? a.Details.FirstOrDefault() ?? "暂无可用数据" : Low(a) ? "额度紧张，请关注剩余用量。"
            : balance != null ? "余额变化包含充值和消费。" : credits ? $"本地记录合计消耗 {raw.Sum(x=>x.Value):0.##} 积分"
            : $"{period} · {raw.Length} 个采样点，额度重置后使用率可能下降。";
        var foot = new Border { Margin = new Thickness(0,13,0,0), Padding = new Thickness(10,2,3,2), CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(((SolidColorBrush)color).Color) { Opacity = 0.09 },
            Child = Pair(Text(note,11,SettingsRows.Ink),detailButton) };
        return new Border { Margin = new Thickness(0,13,0,0), BorderBrush = SettingsRows.Rule, BorderThickness = new Thickness(0,1,0,0),
            Padding = new Thickness(0,15,0,0), Child = new StackPanel { Children = { area,foot,more } } };
    }

    static void Plot(Canvas plot, QuotaPoint[] samples, string unit, Brush ink)
    {
        plot.Children.Clear();
        double width = plot.ActualWidth;
        if (width < 130) return;
        void Put(UIElement element, double x, double y)
        {
            Canvas.SetLeft(element,x);
            Canvas.SetTop(element,y);
            plot.Children.Add(element);
        }
        if (samples.Length < 2)
        {
            var empty = Text(samples.Length == 0 ? "此时段暂无可绘制的用量记录" : "已有 1 个数据点，等待下一次采样",12);
            empty.Width = width;
            empty.TextAlignment = TextAlignment.Center;
            Put(empty,0,49);
            return;
        }
        const double left = 53, top = 11, height = 85;
        double span = width-left-24;
        var min = unit == "%" ? 0 : Math.Min(0,samples.Min(x=>x.Value));
        var max = Math.Max(unit == "%" ? 100 : 0.001,samples.Max(x=>x.Value));
        var start = samples[0].Time;
        var duration = Math.Max(1,samples[^1].Time-start);
        for (int i = 0; i < 3; i++)
        {
            double y = top + height*i/2;
            var tick = max - (max-min)*i/2;
            var scale = Text(unit == " Token" ? QuotaDisplay.TokenCount((long)tick) : tick.ToString("0.###") + (unit == "%" ? "%" : ""),10);
            scale.MaxWidth = left-5;
            Put(scale,0,y-7);
            Put(new Line { X2 = span, StrokeThickness = 1, Stroke = SettingsRows.Rule },left,y);
            var date = DateTimeOffset.FromUnixTimeSeconds(start+duration*i/2).LocalDateTime;
            var label = Text(date.ToString(duration < 86400 ? "HH:mm" : "MM/dd"),10);
            Put(label,left + span*i/2 - 16,102);
        }
        var curve = new Polyline { Stroke = ink, StrokeThickness = 2.6, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        Put(curve,0,0);
        // Keep local minima and maxima when more points exist than horizontal pixels.
        var groups = samples.GroupBy(p => (int)((p.Time-start)*span/duration/10));
        foreach (var group in groups)
        {
            var chosen = new[] {group.First(),group.MinBy(p=>p.Value)!,group.MaxBy(p=>p.Value)!,group.Last()}.Distinct().OrderBy(p=>p.Time);
            foreach (var p in chosen)
            {
                var x = left + (p.Time-start)*span/duration;
                var y = top + height*(max-p.Value)/(max-min);
                curve.Points.Add(new Point(x,y));
                var dot = new Ellipse { Width = 7,Height = 7,Fill = p == samples[^1] || samples.Length < 10 ? ink : Brushes.Transparent,
                    ToolTip = $"{DateTimeOffset.FromUnixTimeSeconds(p.Time).LocalDateTime:MM/dd HH:mm}    {p.Value:0.####}{unit}" };
                Put(dot,x-3.5,y-3.5);
            }
        }
    }
}
