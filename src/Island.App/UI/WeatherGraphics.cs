using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace Island.App.UI;

internal sealed class WeatherGlyph : FrameworkElement
{
    private readonly string _sky;
    internal WeatherGlyph(string sky, double size)
    {
        _sky = sky;
        Width = Height = size;
        VerticalAlignment = VerticalAlignment.Center;
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.PushTransform(new ScaleTransform(ActualWidth / 100, ActualHeight / 100));
        var gold = new LinearGradientBrush(Color.FromRgb(255, 227, 97), Color.FromRgb(255, 132, 20), 62);
        var white = new LinearGradientBrush(Colors.White, Color.FromRgb(163, 182, 205), 90);
        var rain = new Pen(new SolidColorBrush(Color.FromRgb(129, 221, 255)), 4)
            { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (_sky is "晴" or "晴间多云" or "多云")
        {
            bool clear = _sky == "晴";
            dc.PushTransform(clear ? Transform.Identity : new MatrixTransform(.62, 0, 0, .62, 26, 0));
            dc.DrawEllipse(gold, null, new Point(50, 50), 28, 28);
            var ray = new Pen(gold, 6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            for (int i = 0; i < 8; i++)
            {
                dc.PushTransform(new RotateTransform(i * 45, 50, 50));
                dc.DrawLine(ray, new Point(50, 4), new Point(50, 13));
                dc.Pop();
            }
            dc.Pop();
        }
        if (_sky != "晴")
        {
            bool wet = _sky.Contains('雨') || _sky.Contains('雪') || _sky == "雷暴";
            dc.PushTransform(new TranslateTransform(0, wet ? -14 : 0));
            dc.DrawGeometry(white, new Pen(new SolidColorBrush(Color.FromArgb(92, 112, 136, 161)), 2), Geometry.Parse("M25,84 C2,84 0,53 21,49 C26,22 65,19 73,46 C99,44 102,84 76,84 Z"));
            dc.Pop();
            if (_sky == "雷暴")
                dc.DrawGeometry(gold, null, Geometry.Parse("M46 55 L67 55 53 73 64 73 34 99 43 78 33 78 Z"));
            else if (wet)
                for (int i = 0; i < 3; i++)
                {
                    int x = 34 + 18 * i;
                    if (_sky.Contains('雪')) dc.DrawEllipse(white, null, new Point(x, 84), 5, 5);
                    else dc.DrawLine(rain, new Point(x, 78), new Point(x - 7, 91));
                }
            else if (_sky == "雾") dc.DrawLine(rain, new Point(25, 94), new Point(75, 94));
        }
        dc.Pop();
    }
}

internal sealed class HourlyCurve : FrameworkElement
{
    private static readonly DependencyProperty InkProperty = DependencyProperty.Register("Ink", typeof(Brush),
        typeof(HourlyCurve), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));
    private static readonly DependencyProperty AccentProperty = DependencyProperty.Register("Accent", typeof(Brush),
        typeof(HourlyCurve), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
    private readonly WeatherHour[] hours;
    private readonly bool fahrenheit;
    private readonly string? clock;

    internal HourlyCurve(WeatherHour[] readings, bool useFahrenheit, string? format)
    {
        hours = readings;
        fahrenheit = useFahrenheit;
        clock = format;
        SetResourceReference(InkProperty, IslandTheme.Ink);
        SetResourceReference(AccentProperty, IslandTheme.Accent);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double width = ActualWidth, height = ActualHeight;
        if (width < 10 || hours.Length < 2) return;
        var ink = (Brush)GetValue(InkProperty);
        var line = (Brush)GetValue(AccentProperty);
        var faint = ink.CloneCurrentValue();
        faint.Opacity = .16;
        var grid = new Pen(faint, 1) { DashStyle = DashStyles.Dash };
        double min = hours.Min(h => h.Celsius), max = hours.Max(h => h.Celsius);
        var points = hours.Select((h, i) => new Point(width * (i + .5) / hours.Length,
            29 + (height - 85) * (.5 + ((min + max) / 2 - h.Celsius) / Math.Max(3, max - min)))).ToArray();
        var curve = new PathFigure { StartPoint = new Point(0, points[0].Y), IsFilled = false };
        var previous = curve.StartPoint;
        foreach (var point in points)
        {
            double middle = (previous.X + point.X) / 2;
            curve.Segments.Add(new BezierSegment(new(middle, previous.Y), new(middle, point.Y), point, true));
            previous = point;
        }
        curve.Segments.Add(new LineSegment(new Point(width, previous.Y), true));
        var area = curve.Clone();
        area.IsFilled = area.IsClosed = true;
        area.Segments.Add(new LineSegment(new Point(width, height - 29), false));
        area.Segments.Add(new LineSegment(new Point(0, height - 29), false));
        dc.PushOpacityMask(new LinearGradientBrush(Color.FromArgb(60, 255, 255, 255), Colors.Transparent, 90));
        dc.DrawGeometry(line, null, new PathGeometry([area]));
        dc.Pop();
        dc.DrawGeometry(null, new Pen(line, 2.3), new PathGeometry([curve]));
        var format = clock switch { "12 小时" => "htt", "24 小时" => "HH时", _ => "t" };
        void Label(string value, double x, double y, double size)
        {
            var text = new FormattedText(value, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI, Microsoft YaHei UI"), size, ink, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(text, new Point(x - text.Width / 2, y));
        }
        for (int i = 0; i < points.Length; i++)
        {
            var p = points[i];
            dc.DrawLine(grid, p, new Point(p.X, height - 29));
            dc.DrawEllipse(ink, new Pen(line, 2), p, i == 0 ? 4 : 3, i == 0 ? 4 : 3);
            double c = hours[i].Celsius;
            Label($"{Math.Round(fahrenheit ? c * 1.8 + 32 : c, MidpointRounding.AwayFromZero)}°{(fahrenheit ? "F" : "C")}", p.X, p.Y - 25, 13);
            Label(i == 0 ? "现在" : hours[i].Time.ToString(format), p.X, height - 22, width < 390 ? 10 : 12);
        }
    }
}
