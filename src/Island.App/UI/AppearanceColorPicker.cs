using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Island.App.UI;

internal static class AppearanceColorPicker
{
    public static void Open(Button anchor, Color initial, Action<string> apply)
    {
        var (hue, saturation, value) = ToHsv(initial);
        var plane = new Canvas { Width = 256, Height = 144, ClipToBounds = true, Cursor = Cursors.Cross };
        plane.Children.Add(new Rectangle { Width = 256, Height = 144, IsHitTestVisible = false,
            Fill = new LinearGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255), 0) });
        plane.Children.Add(new Rectangle { Width = 256, Height = 144, IsHitTestVisible = false,
            Fill = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90) });
        var marker = new Ellipse { Width = 12, Height = 12, Stroke = Brushes.White, StrokeThickness = 2,
            IsHitTestVisible = false };
        plane.Children.Add(marker);
        var rainbow = new LinearGradientBrush { StartPoint = new Point(0, .5), EndPoint = new Point(1, .5) };
        for (int index = 0; index <= 6; index++)
            rainbow.GradientStops.Add(new GradientStop(FromHsv(index * 60, 1, 1), index / 6d));
        var hueTrack = new Canvas { Width = 256, Height = 14, Background = rainbow, Cursor = Cursors.Hand,
            Margin = new Thickness(0, 10, 0, 10) };
        var hueMarker = new Ellipse { Width = 12, Height = 12, Stroke = Brushes.White, StrokeThickness = 2,
            IsHitTestVisible = false };
        hueTrack.Children.Add(hueMarker);
        Canvas.SetTop(hueMarker, 1);
        var rgb = new UniformGrid { Columns = 3 };
        var fields = new TextBox[3];
        for (int i = 0; i < fields.Length; i++)
        {
            string name = "RGB"[i].ToString();
            var field = fields[i] = new TextBox { Margin = new Thickness(2), MaxLength = 3, TextAlignment = TextAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetName(field, name);
            rgb.Children.Add(new StackPanel { Children = { field,
                new TextBlock { Text = name, HorizontalAlignment = HorizontalAlignment.Center, Foreground = SettingsRows.Muted } } });
            field.LostKeyboardFocus += (_, _) => CommitRgb();
            field.KeyDown += (_, e) => { if (e.Key == Key.Enter) { CommitRgb(); e.Handled = true; } };
        }
        var content = new Border { Padding = new Thickness(12), Background = SettingsRows.Surface,
            BorderBrush = SettingsRows.Rule, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9),
            Child = new StackPanel { Children = { plane, hueTrack, rgb } } };
        var popup = new Popup { PlacementTarget = anchor, Placement = PlacementMode.Bottom, AllowsTransparency = true,
            StaysOpen = false, Child = content };
        content.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { popup.IsOpen = false; e.Handled = true; }
        };
        Listen(plane, point =>
        {
            saturation = Math.Clamp(point.X / plane.Width, 0, 1);
            value = 1 - Math.Clamp(point.Y / plane.Height, 0, 1);
            Publish();
        });
        Listen(hueTrack, point =>
        {
            hue = Math.Clamp(point.X / hueTrack.Width, 0, 1) * 360;
            Publish();
        });
        Render(initial);
        popup.IsOpen = true;

        void CommitRgb()
        {
            if (byte.TryParse(fields[0].Text, out var r) && byte.TryParse(fields[1].Text, out var g) &&
                byte.TryParse(fields[2].Text, out var b))
            {
                var color = Color.FromRgb(r, g, b);
                if (color == FromHsv(hue, saturation, value)) return;
                (hue, saturation, value) = ToHsv(color);
                Render(color);
                apply($"#{r:X2}{g:X2}{b:X2}");
            }
            else Render(FromHsv(hue, saturation, value));
        }

        void Publish()
        {
            var color = FromHsv(hue, saturation, value);
            Render(color);
            apply($"#{color.R:X2}{color.G:X2}{color.B:X2}");
        }

        void Render(Color color)
        {
            plane.Background = new SolidColorBrush(FromHsv(hue, 1, 1));
            Canvas.SetLeft(marker, Math.Clamp(saturation * plane.Width - 6, 0, plane.Width - 12));
            Canvas.SetTop(marker, Math.Clamp((1 - value) * plane.Height - 6, 0, plane.Height - 12));
            Canvas.SetLeft(hueMarker, Math.Clamp(hue / 360 * hueTrack.Width - 6, 0, hueTrack.Width - 12));
            fields[0].Text = color.R.ToString(CultureInfo.InvariantCulture);
            fields[1].Text = color.G.ToString(CultureInfo.InvariantCulture);
            fields[2].Text = color.B.ToString(CultureInfo.InvariantCulture);
        }
    }

    private static void Listen(Canvas surface, Action<Point> update)
    {
        surface.MouseLeftButtonDown += (_, e) => { surface.CaptureMouse(); update(e.GetPosition(surface)); e.Handled = true; };
        surface.MouseMove += (_, e) => { if (surface.IsMouseCaptured) update(e.GetPosition(surface)); };
        surface.MouseLeftButtonUp += (_, _) => surface.ReleaseMouseCapture();
    }

    private static (double Hue, double Saturation, double Value) ToHsv(Color color)
    {
        double r = color.R / 255d, g = color.G / 255d, b = color.B / 255d;
        double max = Math.Max(r, Math.Max(g, b)), delta = max - Math.Min(r, Math.Min(g, b));
        double hue = delta == 0 ? 0 : max == r ? (g - b) / delta : max == g ? 2 + (b - r) / delta : 4 + (r - g) / delta;
        return ((hue * 60 + 360) % 360, max == 0 ? 0 : delta / max, max);
    }

    private static Color FromHsv(double hue, double saturation, double value)
    {
        var sector = hue % 360 / 60;
        var chroma = value * saturation;
        var x = chroma * (1 - Math.Abs(sector % 2 - 1));
        var (r, g, b) = (int)sector switch
        {
            0 => (chroma, x, 0d), 1 => (x, chroma, 0d), 2 => (0d, chroma, x),
            3 => (0d, x, chroma), 4 => (x, 0d, chroma), _ => (chroma, 0d, x)
        };
        byte Channel(double channel) => (byte)Math.Round((channel + value - chroma) * 255);
        return Color.FromRgb(Channel(r), Channel(g), Channel(b));
    }
}
