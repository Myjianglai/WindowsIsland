using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using System.Globalization;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private Control QuotaRing(double used)
    {
        used = double.IsFinite(used) ? Math.Clamp(used, 0, 100) : 0;
        if (_prefs.RemainingQuota) used = 100 - used;
        if (!_prefs.UseQuotaRing) return new ProgressBar { Value = used, Maximum = 100, Height = 6 };
        var ring = new Grid { Width = 52, Height = 52 };
        ring.Children.Add(new Avalonia.Controls.Shapes.Ellipse
        {
            Stroke = new SolidColorBrush(Color.Parse("#50637285")), StrokeThickness = 4, Margin = new Thickness(2)
        });
        var accent = new SolidColorBrush(Color.Parse(used >= 90 ? "#F87171" : used >= 70 ? "#FBBF24" : "#38BDF8"));
        if (used >= 100)
            ring.Children.Add(new Avalonia.Controls.Shapes.Ellipse { Stroke = accent, StrokeThickness = 4, Margin = new Thickness(2) });
        else if (used > 0)
        {
            double radians = used * Math.Tau / 100;
            double x = 26 + 24 * Math.Sin(radians), y = 26 - 24 * Math.Cos(radians);
            var arc = Geometry.Parse(string.Format(CultureInfo.InvariantCulture,
                "M 26,2 A 24,24 0 {0},1 {1},{2}", used > 50 ? 1 : 0, x, y));
            ring.Children.Add(new Avalonia.Controls.Shapes.Path { Data = arc, Stroke = accent, StrokeThickness = 4 });
        }

        var value = Text($"{used:0.#}%", 11);
        value.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center;
        value.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        ring.Children.Add(value);
        return ring;
    }
}
