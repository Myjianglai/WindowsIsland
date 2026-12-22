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
        var choice = !fullDetails && a.Balances?.Count > 0 ? null : selectedSeries.GetValueOrDefault(a.Id);
        var balance = a.Balances?.FirstOrDefault(b => b.Currency == choice) ?? a.Balances?.FirstOrDefault();
        metric = a.Metrics?.FirstOrDefault(m => m.Key == choice) ?? metric;
        bool credits = a.Service == "WorkBuddy";
        var key = credits ? "credits" : balance?.Currency ?? metric?.Key;
        const string prefix = "tokens:";
        var models = a.Tokens?.Select(t=>t.Model).Distinct().ToArray() ?? [];
        var tokenChoice = choice?.StartsWith(prefix,StringComparison.Ordinal) == true ? choice[prefix.Length..] : null;
        var tokenMode = models.Length > 0 && (tokenChoice != null || (a.Service == "DeepSeek" ? balance == null : choice == null));
        var selectedModel = tokenMode && models.Contains(tokenChoice) ? tokenChoice : null;
        if (tokenMode) key = prefix + selectedModel;
        var calls = (a.Tokens ?? []).Where(t => t.At >= now.AddDays(-days) && t.At <= now &&
            (selectedModel == null || t.Model == selectedModel)).ToArray();
        var deepSeekCalls = calls.Where(DeepSeekUsage.IsDeepSeek).ToArray();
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
        if (!tokenMode && balance is { Reference: > 0 })
        {
            title = fullDetails ? "使用趋势" : "消耗趋势";
            unit = "%";
            points = raw.Select(p => new QuotaPoint(p.Time,100 * (1 - Math.Clamp(p.Value / (double)balance.Reference,0,1)))).ToArray();
            delta = points.Length < 2 ? "" : $"{points[^1].Value - points[0].Value:+0.##;-0.##;0} 个百分点 · 较期初";
        }
        var period = days == 1 ? "近 24 小时" : $"近 {days} 天";
        var heading = new StackPanel();
        var chart = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var choices = (a.Metrics ?? []).Select(m => (Id:m.Key, Title:m.Label))
            .Concat((a.Balances ?? []).Select(b => (Id:b.Currency,Title:a.Service == "DeepSeek" ? $"余额与消费 · {b.Currency}" : b.Currency))).ToArray();
        if (models.Length > 0)
        {
            var tokenChoices = new[] { (Id:prefix,Title:a.Service == "DeepSeek" ? "Claude Code 调用" : "全部模型") }
                .Concat(models.Select(m => (Id:prefix + m,Title:m)));
            choices = (a.Service == "DeepSeek" ? choices.Concat(tokenChoices) : tokenChoices.Concat(choices)).ToArray();
        }
        if (choices.Length > 1 && (fullDetails || balance == null))
        {
            var switches = new WrapPanel { Margin = new Thickness(0,0,0,8) };
            foreach (var option in choices)
            {
                var select = new Button { Content = option.Title, MaxWidth = 165, ToolTip = option.Title,
                    Foreground = key == option.Id ? color : SettingsRows.Muted, FontSize = 11,
                    BorderBrush = key == option.Id ? color : SettingsRows.Rule,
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
            (fullDetails ? heading : chart).Children.Add(switches);
        }
        chart.Children.Add(Pair(Text(title + "   " + period,12,SettingsRows.Ink,true),Text(delta,11,color)));
        var graph = new Canvas { Height = 124, Margin = new Thickness(0,6,0,0), Background = Brushes.Transparent, ClipToBounds = true };
        graph.SizeChanged += (_,_) => Plot(graph,points,unit,color);
        chart.Children.Add(graph);

        if (fullDetails)
        {
            heading.Children.Add(FullUsage(a, metric, balance, tokenMode, credits, period, now, raw, calls, chart));
            var collapse = new Button { Content = "收起明细  ⌃", Background = Brushes.Transparent, Foreground = color,
                BorderThickness = new Thickness(0), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Left };
            collapse.Click += (_,_) => { fullDetails = false; List(); };
            heading.Children.Add(collapse);
            return DetailSection(heading);
        }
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
            if (a.Service == "DeepSeek" || deepSeekCalls.Length > 0)
            {
                var estimate = DeepSeekUsage.Estimate(deepSeekCalls);
                Tile("DeepSeek 预估消费", DeepSeekUsage.Money(estimate), calls.Length == 0 ? "暂无调用" : estimate == null ? "含未知价格模型" : "仅供参考，不重复计入");
            }
            else Tile("缓存读取占比",denominator == 0 ? "—" : $"{100d*cacheRead/denominator:0.##}%","占全部输入含缓存");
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
            var total = inputTokens + outputTokens;
            var cost = DeepSeekUsage.Estimate(deepSeekCalls);
            tiles.Margin = new Thickness(-5);
            AddUsageTile(tiles,"请求次数",calls.Length > 0 ? calls.Length.ToString("N0") : "—","本机 Claude Code","\uE9D9");
            AddUsageTile(tiles,"Token 使用量",total > 0 ? QuotaDisplay.TokenCount(total) : "—","输入 / 输出总量","\uE8EF");
            AddUsageTile(tiles,"输入占比",total > 0 ? $"{100d*inputTokens/total:0.#}%" : "—",
                total > 0 ? $"输出 {100d*outputTokens/total:0.#}%" : "暂无用量","\uE8AB");
            AddUsageTile(tiles,"平均成本",DeepSeekUsage.Money(cost / Math.Max(1,deepSeekCalls.Length)),"每次 DeepSeek 调用","\uE8C7");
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
        var arrow = new Path
        {
            Data = Geometry.Parse("M1,1 L5,5 1,9"), Stroke = color, StrokeThickness = 1.3,
            StrokeLineJoin = PenLineJoin.Round, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8,0,1,0)
        };
        var detailButton = new Button
        {
            Content = Line(Text("查看完整明细",11,color,true),arrow), MinHeight = 29,
            Padding = new Thickness(10,0,10,0), Background = Brushes.Transparent,
            BorderThickness = new Thickness(0), Cursor = System.Windows.Input.Cursors.Hand
        };
        System.Windows.Automation.AutomationProperties.SetName(detailButton,"查看完整明细");
        detailButton.Click += (_,_) =>
        {
            if (balance != null) selectedSeries.Remove(a.Id);
            fullDetails = true;
            List();
        };
        var note = tokenMode ? $"Claude Code · {period}共 {inputTokens+outputTokens:N0} Token（不含缓存）" : !Known(a) && !credits ? a.Details.FirstOrDefault() ?? "暂无可用数据" : Low(a) ? "额度紧张，请关注剩余用量。"
            : balance != null ? "花费按余额下降估算，调用数据仅来自本机 Claude Code。" : credits ? $"本地记录合计消耗 {raw.Sum(x=>x.Value):0.##} 积分"
            : $"{period} · {raw.Length} 个采样点，额度重置后使用率可能下降。";
        var message = Text(narrow && balance != null && !Low(a) ? "花费按余额下降估算" : note,11);
        message.ToolTip = note;
        var gauge = new Path
        {
            Data = Geometry.Parse("M2,12 A6.5,6.5 0 1 1 14,12 M8,9 L11.5,5 M7.25,9 A0.75,0.75 0 1 0 8.75,9 A0.75,0.75 0 1 0 7.25,9"),
            Stroke = color, StrokeThickness = 1.25, StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0,0,8,2)
        };
        var foot = new Border
        {
            Margin = new Thickness(0,16,0,0), Padding = new Thickness(11,3,5,3), CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(((SolidColorBrush)color).Color) { Opacity = 0.09 },
            Child = Pair(new DockPanel { Children = { gauge,message } },detailButton)
        };
        if (wide) area.Margin = new Thickness(52,3,0,0);
        var overview = new StackPanel { Children = { area,foot } };
        return DetailSection(overview);
    }

    static Border DetailSection(UIElement content) => new()
    {
        Margin = new Thickness(0,13,0,0), BorderBrush = SettingsRows.Rule, BorderThickness = new Thickness(0,1,0,0),
        Padding = new Thickness(0,15,0,0), Child = content
    };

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
