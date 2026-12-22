using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Island.App.Persistence;
using Island.Core.Events;

namespace Island.App.UI;

internal static class QuotaDisplay
{
    public static IEnumerable<QuotaMetric?> RingsFor(QuotaAccountStatus account, int count)
    {
        var metrics = account.Metrics ?? [];
        var selected = new HashSet<string>(StringComparer.Ordinal);
        var keys = account.RingKeys ?? [];
        var reserved = keys.Take(count).Where(key => !string.IsNullOrWhiteSpace(key) && key != "-").ToHashSet(StringComparer.Ordinal);
        for (int index = 0; index < count; index++)
        {
            var key = keys.ElementAtOrDefault(index);
            if (key == "-") continue;
            var metric = string.IsNullOrWhiteSpace(key)
                ? metrics.FirstOrDefault(item => !selected.Contains(item.Key) && !reserved.Contains(item.Key))
                : metrics.FirstOrDefault(item => item.Key == key);
            if (metric is not null && selected.Add(metric.Key))
                yield return metric;
            else if (!string.IsNullOrWhiteSpace(key))
                yield return null;
        }
    }

    internal static string ModelBrand(string model)
    {
        if (model.Contains("deepseek")) return "DeepSeek";
        if (model.Contains("gpt") || model.Contains("openai")) return "ChatGPT";
        return QuotaBrand.All.FirstOrDefault(b => model.Contains(b.Id,StringComparison.OrdinalIgnoreCase))?.Id ?? "Custom";
    }
    internal static string TokenCount(long count) => count >= 1000000 ? $"{count / 1000000d:0.##}M" :
        count >= 1000 ? $"{count / 1000d:0.#}K" : count.ToString();

    internal static string RemainingText(QuotaAccountStatus account, bool multiple)
    {
        if (account.Balances is { Count: > 0 } balances)
            return string.Join(" · ", balances.Select(b => b.Currency switch
            {
                "CNY" => $"¥{b.Amount:0.00####}",
                "USD" => $"＄{b.Amount:0.00####}",
                _ => $"{b.Amount:0.00####} {b.Currency}"
            }));
        if (account.Remaining is { Length: > 0 } amount) return amount;
        var values = RingsFor(account, multiple ? 3 : 1).Where(m => m?.Used != null)
            .Select(m => $"{Value(m!.Used, true):0.#}%").ToArray();
        if (values.Length > 0) return string.Join(" / ", values);
        return "—";
    }

    internal static FrameworkElement CompactAccounts(IReadOnlyList<QuotaAccountStatus> accounts, IslandPreferences settings)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        bool stacked = settings.CompactHeight >= 32 && (accounts.Count >= 3 || !settings.AutoCompactWidth);
        foreach (var account in accounts)
        {
            if (row.Children.Count > 0)
            {
                var divider = new Border { Width = 1, Height = 17, Margin = new Thickness(5,0,5,0), VerticalAlignment = VerticalAlignment.Center };
                divider.SetResourceReference(Border.BackgroundProperty, IslandTheme.Edge);
                row.Children.Add(divider);
            }
            var icon = QuotaBrand.Icon(account.Service, stacked ? 23 : 19);
            icon.Margin = new Thickness(0,0,5,0);
            string caption = string.IsNullOrWhiteSpace(account.Name) ? account.Service : account.Name;
            var model = account.Tokens?.FirstOrDefault()?.Model;
            bool showTokens = model != null;
            if (showTokens && account.Service == "Claude")
            {
                var brand = ModelBrand(model!);
                if (brand != "Claude") caption = (caption == "Claude Code" ? "Claude" : caption) + " · " + (brand == "Custom" ? model : brand);
            }
            var name = ExpandedTabs.Label(caption, stacked ? 10.5 : 12, stacked ? IslandTheme.Muted : IslandTheme.Ink);
            name.MaxWidth = showTokens ? 144 : accounts.Count > 1 ? 86 : 128;
            name.VerticalAlignment = VerticalAlignment.Center;
            var amount = RemainingText(account, settings.MultipleRings);
            string? tokenHint = null;
            if (showTokens)
            {
                bool deepSeek = account.Service == "DeepSeek";
                long total = account.Tokens!.Where(t => (deepSeek || t.Model == model) && t.At >= DateTimeOffset.UtcNow.AddDays(-7)).Sum(t => t.Input + t.Output);
                tokenHint = $"{(deepSeek ? "Claude Code 调用 DeepSeek" : model)} · 近 7 天 {total:N0} Token（不含缓存）";
                if (deepSeek)
                {
                    var estimate = DeepSeekUsage.Estimate(account.Tokens!.Where(t => t.At >= DateTimeOffset.UtcNow.AddDays(-7)));
                    tokenHint += " · 预估 " + DeepSeekUsage.Money(estimate) + "（不另计）";
                }
                if (!deepSeek || amount == "—") amount = (amount == "—" ? "" : amount + " · ") + TokenCount(total) + " Token";
            }
            if (account.Service == "DeepSeek" && account.Balances?.FirstOrDefault() is { } balance)
            {
                var now = DateTimeOffset.UtcNow;
                var spent = DeepSeekUsage.Spending(account.History?.GetValueOrDefault(balance.Currency) ?? [], now.AddDays(-7), now);
                if (spent != null) amount += " · 近7天约耗 " + DeepSeekUsage.Money(spent,balance.Currency);
            }
            var value = ExpandedTabs.Label(amount, stacked ? 12 : 13,
                amount == "—" ? IslandTheme.Muted : IslandTheme.Account(account.Color));
            value.FontWeight = FontWeights.SemiBold;
            value.VerticalAlignment = VerticalAlignment.Center;
            value.Margin = new Thickness(stacked ? 0 : 5,0,0,0);
            var info = new StackPanel { Orientation = stacked ? Orientation.Vertical : Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center, Children = { name, value } };
            var details = new List<string> { account.Service == caption ? caption : $"{account.Service} · {caption}",
                amount == "—" ? "暂无可用余额" : amount };
            if (tokenHint != null) details.Add(tokenHint);
            foreach (var metric in account.Metrics ?? [])
            {
                var reset = metric.Reset == null ? "" : " · " + ResetDate(metric.Reset, settings.Use24HourClock);
                details.Add($"{metric.Label} · {Describe(Value(metric.Used, true), true)}{reset}");
            }
            details.AddRange(account.Details);
            var group = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
                Background = Brushes.Transparent, Margin = new Thickness(4,0,4,0), ToolTip = string.Join("\n",details),
                Children = { icon, info } };
            System.Windows.Automation.AutomationProperties.SetName(group, details[0] + "，" + details[1]);
            row.Children.Add(group);
        }
        return row;
    }


    public static FrameworkElement Badge(QuotaAccountStatus account, IslandPreferences settings)
    {
        var rings = RingsFor(account, settings.MultipleRings ? 3 : 1).ToArray();
        var caption = $"{account.Service} · {account.Name}";
        if (account.Metrics is null || account.Metrics.Count == 0 || rings.Length == 0)
        {
            var label = account.Metrics is { Count: > 0 } ? account.Name : $"{account.Name} {account.Summary}";
            var text = ExpandedTabs.Label(label, 10, IslandTheme.Account(account.Color));
            text.Margin = new Thickness(4, 0, 4, 0);
            text.VerticalAlignment = VerticalAlignment.Center;
            text.ToolTip = $"{caption} · {account.Summary}";
            return text;
        }

        var circle = new Canvas { Width = 34, Height = 34, Margin = new Thickness(1, 0, 1, 0), ToolTip = caption };
        var summary = new List<string> { caption };
        const double center = 17;
        for (int ring = 0; ring < rings.Length; ring++)
        {
            double radius = 14 - 3.6 * ring;
            var track = new Ellipse { Width = radius * 2, Height = radius * 2, StrokeThickness = 2 };
            track.SetResourceReference(Shape.StrokeProperty, IslandTheme.Edge);
            Canvas.SetLeft(track, center - radius);
            Canvas.SetTop(track, center - radius);
            circle.Children.Add(track);
            var metric = rings[ring];
            var progress = Value(metric?.Used, settings.ShowRemaining);
            string detail = $"{metric?.Label ?? "所选额度"} · {Describe(progress, settings.ShowRemaining)}";
            if (account.Service == "Codex" && metric is not null)
                detail += $" · {ResetDate(metric.Reset, settings.Use24HourClock)}";
            summary.Add(detail);
            if (progress is > 0)
            {
                var stroke = new Path
                {
                    Data = Arc(center, radius, Math.Clamp(progress.Value / 100, 0, 1)),
                    StrokeThickness = 2.3, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                };
                stroke.SetResourceReference(Shape.StrokeProperty, IslandTheme.Account(account.Color));
                stroke.Opacity = 1 - ring * .20;
                circle.Children.Add(stroke);
            }
        }
        circle.ToolTip = string.Join(Environment.NewLine, summary);
        if (settings.RingInitial && account.Name.Length > 0)
        {
            var initial = StringInfo.GetNextTextElement(account.Name);
            var name = ExpandedTabs.Label(initial.ToUpperInvariant(), 9);
            name.Width = name.Height = 16;
            name.TextAlignment = TextAlignment.Center;
            Canvas.SetLeft(name, 9);
            Canvas.SetTop(name, 10);
            circle.Children.Add(name);
        }
        if (string.Equals(account.Name, account.Service, StringComparison.OrdinalIgnoreCase)) return circle;
        var title = ExpandedTabs.Label(account.Name, 11, IslandTheme.Account(account.Color));
        title.VerticalAlignment = VerticalAlignment.Center;
        title.Margin = new Thickness(2, 0, 6, 0);
        return new StackPanel
        {
            Orientation = Orientation.Horizontal, ToolTip = circle.ToolTip, Children = { circle, title }
        };
    }

    public static double? Value(double? used, bool remaining) => used is { } number
        ? (remaining ? Math.Clamp(100 - number, 0, 100) : Math.Max(0, number)) : null;

    public static string Describe(double? value, bool remaining) =>
        value is { } number ? $"{(remaining ? "剩余" : "已用")} {number:0.#}%" : "额度未知";

    public static string ResetDate(DateTimeOffset? reset, bool use24HourClock) => reset is { } at
        ? "重置 " + at.ToLocalTime().ToString(use24HourClock ? "M月d日 HH:mm" : "M月d日 tt h:mm",
            CultureInfo.GetCultureInfo("zh-CN"))
        : "重置时间未知";

    public static string ResetCountdown(DateTimeOffset? reset, DateTimeOffset now)
    {
        if (reset is null) return "重置时间未知";
        var left = reset.Value - now;
        if (left <= TimeSpan.Zero) return "等待更新";
        return left.TotalDays >= 1 ? $"{left.Days} 天 {left.Hours} 小时后"
            : left.TotalHours >= 1 ? $"{left.Hours} 时 {left.Minutes} 分后" : $"{Math.Max(1, left.Minutes)} 分后";
    }

    public static Canvas MetricRing(double value, string color, string description)
    {
        const double center = 21;
        const double radius = 17;
        var ring = new Canvas { Width = center * 2, Height = center * 2, ToolTip = description };
        var track = new Path { Data = new EllipseGeometry(new Point(center, center), radius, radius), StrokeThickness = 4 };
        track.SetResourceReference(Shape.StrokeProperty, IslandTheme.Edge);
        ring.Children.Add(track);
        if (value > 0)
        {
            var fill = new Path { Data = Arc(center, radius, Math.Clamp(value / 100, 0, 1)), StrokeThickness = 4,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            fill.SetResourceReference(Shape.StrokeProperty, IslandTheme.Account(color));
            ring.Children.Add(fill);
        }
        return ring;
    }

    internal static Geometry Arc(double center, double radius, double fraction)
    {
        if (fraction >= .9999)
            return new EllipseGeometry(new Point(center, center), radius, radius);
        var angle = 2 * Math.PI * fraction;
        var result = new StreamGeometry();
        using (var path = result.Open())
        {
            path.BeginFigure(new Point(center, center - radius), false, false);
            path.ArcTo(new Point(center + radius * Math.Sin(angle), center - radius * Math.Cos(angle)),
                new Size(radius, radius), 0, fraction > .5, SweepDirection.Clockwise, true, false);
        }
        result.Freeze();
        return result;
    }
}
