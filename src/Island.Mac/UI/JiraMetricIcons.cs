using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Island.App.Providers;
using ShapePath = Avalonia.Controls.Shapes.Path;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private enum MetricSymbol { Design, Development, Count, Completed, Plan, Settlement }
    private enum MetricBadge { None, Planned, Completed, Actual }
    private readonly record struct MetricIcon(MetricSymbol Symbol, MetricBadge Badge);
    private sealed record MetricChip(MetricIcon Icon, string Name, string Value, string Unit)
    {
        public string Caption => $"{Name} {Value}{Unit}";
    }

    private readonly WrapPanel _metricStrip = new()
    {
        Margin = new Thickness(6, 0), VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center
    };
    private MetricChip[] _renderedChips = [];
    private bool _renderedStale;
    private string? _renderedNote;
    private TextBlock? _metricContext;

    private static MetricIcon IconFor(JiraHourMetric metric, string badgeOverride = "auto")
    {
        if (metric.Field == "count") return new(MetricSymbol.Count, MetricBadge.None);
        bool design = metric.Field is "customfield_10300" or "customfield_10301";
        var template = JiraHoursQuery.Default.Items![design ? 0 : 2];
        bool completed = metric.Id is "completed" or "design-completed" or "development-completed"
            || metric.Name.Contains("已完成",StringComparison.Ordinal) || string.Equals(metric.Jql.Trim(), template.Jql, StringComparison.Ordinal);
        var badge = completed ? MetricBadge.Completed :
            metric.Field is "customfield_10301" or "customfield_10106" ? MetricBadge.Actual : MetricBadge.Planned;
        badge = badgeOverride switch
        {
            "completed" => MetricBadge.Completed, "planned" => MetricBadge.Planned,
            "actual" => MetricBadge.Actual, "none" => MetricBadge.None, _ => badge
        };
        return new(design ? MetricSymbol.Design : MetricSymbol.Development, badge);
    }

    private static Control MetricGlyph(MetricIcon icon)
    {
        // Keep the stage marker beside the main symbol so neither shape is obscured at Retina scale.
        var canvas = new Canvas { Width = icon.Badge == MetricBadge.None ? 18 : 30, Height = 20, IsHitTestVisible = false };
        void Stroke(string geometry, double thickness = 1.45, bool muted = false)
        {
            var path = new ShapePath { Data = Geometry.Parse(geometry), StrokeThickness = thickness,
                StrokeLineCap = PenLineCap.Round, Stretch = Stretch.None };
            Resource(path, Avalonia.Controls.Shapes.Shape.StrokeProperty, muted ? "IslandMuted" : "IslandInk");
            canvas.Children.Add(path);
        }
        Stroke(icon.Symbol switch
        {
            MetricSymbol.Design => "M2.5,16 L4.5,11 L13,2.5 L16.5,6 L8,14.5 Z M11,4.5 L14.5,8",
            MetricSymbol.Development => "M6,4 L1,10 L6,16 M12,4 L17,10 L12,16",
            // 三段式月度汇总：完成勾选、日历计划、钱包结算。
            MetricSymbol.Completed => "M9,2.5 A7.5,7.5 0 1 1 8.99,2.5 M5.7,10.1 L8.2,12.6 L12.6,7.4",
            MetricSymbol.Plan => "M2.5,5 H15.5 V17 H2.5 Z M5,3 V6.5 M13,3 V6.5 M2.5,8.5 H15.5 M6,12.5 L8,14.5 L12,10.5",
            MetricSymbol.Settlement => "M3,6.5 H15.5 V16 H3 Z M3,8.5 H15.5 M11.5,10.5 H15.5 V13 H11.5 Z",
            _ => "M6,3 L4,17 M13,3 L11,17 M2,8 H16 M1,12 H15"
        });
        if (icon.Badge != MetricBadge.None)
            Stroke(icon.Badge switch
            {
                MetricBadge.Completed => "M21,11 L24,14 L29,7",
                MetricBadge.Actual => "M29,10 A4.5,4.5 0 1 1 20,10 A4.5,4.5 0 1 1 29,10 M24.5,7.3 V10 L26.5,11.5",
                _ => "M20.5,6 H29 V15 H20.5 Z M22.5,4.5 V7.5 M27,4.5 V7.5 M20.5,9 H29"
            }, 1.25, muted: true);
        return canvas;
    }

    private void SetMetricChips(MetricChip[] chips, bool stale, string? note = null, string? context = null)
    {
        if (_renderedStale == stale && _renderedNote == note && (_metricContext is null) == (context is null) &&
            _renderedChips.SequenceEqual(chips))
        {
            if (_metricContext is not null) _metricContext.Text = context;
            return;
        }
        _renderedChips = chips;
        _renderedStale = stale;
        _renderedNote = note;
        _metricStrip.Children.Clear();
        _metricContext = null;
        if (context is not null)
        {
            _metricContext = Muted(context, 12);
            _metricContext.VerticalAlignment = VerticalAlignment.Center;
            _metricContext.Margin = new Thickness(7, 0);
            _metricContext.MaxWidth = 230;
            _metricContext.TextWrapping = TextWrapping.NoWrap;
            _metricContext.TextTrimming = TextTrimming.CharacterEllipsis;
            _metricStrip.Children.Add(_metricContext);
        }
        foreach (var chip in chips)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            row.Children.Add(MetricGlyph(chip.Icon));
            var value = Text(chip.Value + chip.Unit, 14);
            value.TextWrapping = TextWrapping.NoWrap;
            value.FontWeight = FontWeight.Medium;
            row.Children.Add(value);
            var tile = new Border { Padding = new Thickness(7, 0), Child = row, Background = Brushes.Transparent };
            if (_metricStrip.Children.Count > 0)
            {
                tile.BorderThickness = new Thickness(1, 0, 0, 0);
                Resource(tile, Border.BorderBrushProperty, "IslandEdge");
            }
            ToolTip.SetTip(tile, chip.Caption);
            ToolTip.SetShowDelay(tile, 200);
            AutomationProperties.SetName(tile, chip.Caption);
            _metricStrip.Children.Add(tile);
        }
        if (chips.Length == 0) return;
        if (stale) _metricStrip.Children.Add(Muted("旧数据", 11));
        else if (note is { Length: >0 }) _metricStrip.Children.Add(Muted(note, 11));
    }

    private MetricChip Chip(JiraMetricTotal total, JiraHourMetric definition) =>
        new(IconFor(definition,_jiraDisplay.Badge(definition.Id)), total.Name, total.Value.ToString("0.##", CultureInfo.InvariantCulture), total.Unit);
}
