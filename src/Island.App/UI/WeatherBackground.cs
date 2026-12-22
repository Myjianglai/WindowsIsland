using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace Island.App.UI;

// Cache alpha only. The island supplies the ink and the underlying surface, including glass and opacity.
internal static class WeatherBackground
{
    private static readonly Dictionary<WeatherScene, Brush> Cache = new();

    internal static Brush For(WeatherScene scene)
    {
        if (Cache.TryGetValue(scene, out var cached)) return cached;
        var drawing = new DrawingGroup();
        var bounds = new Rect(0, 0, 920, 360);
        using (var dc = drawing.Open())
        {
            dc.PushClip(new RectangleGeometry(bounds));
            dc.DrawRectangle(Brushes.Transparent, null, bounds);
            if (scene == WeatherScene.Clear)
                Glow(dc, 64, 103, 100, 100, 22);
            if (scene is WeatherScene.PartlyCloudy or WeatherScene.Overcast or WeatherScene.Rain or WeatherScene.Storm)
            {
                byte tint = scene == WeatherScene.PartlyCloudy ? (byte)20 : (byte)32;
                Glow(dc, 290, 12, 236, 83, tint);
                Glow(dc, 418, 42, 173, 83, tint);
                Glow(dc, 529, 15, 190, 112, tint);
                if (scene == WeatherScene.Overcast)
                {
                    Glow(dc, 95, 25, 280, 100, 24);
                    Glow(dc, 340, 113, 360, 64, 22);
                }
            }
            if (scene == WeatherScene.Fog)
                for (int i = 0; i < 9; i++)
                    Glow(dc, i % 2 == 0 ? 130 : 410, 16 + i * 42, 475, 20 + i % 3 * 8, 27);
            if (scene == WeatherScene.Wind)
            {
                var pen = new Pen(Alpha(89), 1.6) { EndLineCap = PenLineCap.Round };
                foreach (var path in new[] {
                    "M245,92 C298,92 322,52 378,52 C414,52 407,18 388,27",
                    "M286,103 C333,88 344,69 397,69 S461,60 497,42",
                    "M327,102 C376,76 433,83 422,109 C416,121 399,116 401,106",
                    "M-8,337 C105,311 202,375 340,336 S519,315 590,295" })
                    dc.DrawGeometry(null, pen, Geometry.Parse(path));
            }
            if (scene == WeatherScene.Storm)
            {
                Glow(dc, 370, 56, 155, 124, 46);
                dc.DrawGeometry(Alpha(172), null,
                    Geometry.Parse("M388,0 L326,70 355,64 314,129 373,54 340,61 395,0 Z"));
            }
            if (scene is WeatherScene.Snow or WeatherScene.Rain or WeatherScene.Storm)
                Precipitation(dc, scene == WeatherScene.Snow);
            dc.Pop();
        }
        var brush = new DrawingBrush(drawing) { Stretch = Stretch.Fill };
        brush.Freeze();
        Cache.Add(scene, brush);
        return brush;
    }

    private static Brush Alpha(byte opacity) => new SolidColorBrush(Color.FromArgb(opacity, 255, 255, 255));

    private static void Glow(DrawingContext dc, double x, double y, double rx, double ry, byte opacity)
    {
        dc.DrawEllipse(new RadialGradientBrush(Color.FromArgb(opacity, 255, 255, 255), Colors.Transparent), null, new Point(x, y), rx, ry);
    }

    private static void Precipitation(DrawingContext dc, bool snow)
    {
        var random = new Random(19);
        var white = Brushes.White;
        var stroke = new Pen(white, 1.1);
        for (int i = 0; i < 245; i++)
        {
            double x = random.NextDouble() * 930, y = random.NextDouble() * 360;
            double depth = random.NextDouble();
            // Keep most detail in the open sky beside the current temperature.
            double opacity = x is > 260 and < 475 && y is > 32 and < 128 ? .55 : .105;
            dc.PushOpacity(opacity * (.35 + .65 * depth));
            if (snow)
            {
                double radius = .9 + 2.2 * depth;
                dc.DrawEllipse(white, null, new Point(x, y), radius, radius);
            }
            else
            {
                double length = 8 + 17 * depth;
                dc.DrawLine(stroke, new Point(x, y), new Point(x - length * .38, y + length));
            }
            dc.Pop();
        }
    }
}
