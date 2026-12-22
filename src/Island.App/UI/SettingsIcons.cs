using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Island.App.UI;

internal static class SettingsIcons
{
    // Lucide 8e3f283942b76e31d97515695d2cc250db1f2fa4, converted from the upstream SVGs. See Licenses/Lucide.txt.
    private static readonly Dictionary<string, string> Paths = new()
    {
        ["folder-open"] = "M3 18V5Q3 3 5 3H9L12 6H19Q21 6 21 8V9 M3 18L6 11H22L19 19Q18.5 21 17 21H5Q2 21 3 18Z",
        ["activity"] = "M2 12H7L10 4L14 20L17 12H22",
        ["restart"] = "M3 10A9 9 0 1 1 4 17 M3 4V10H9",
        ["trash"] = "M3 6H21 M9 6V3H15V6 M5 6L6 21H18L19 6 M10 10V17 M14 10V17",
        ["upload"] = "M12 16V3 M7 8L12 3L17 8 M3 15V19Q3 21 5 21H19Q21 21 21 19V15",
        ["check"] = "M4 13L9 18L20 6",
        ["puzzle"] = "M3 5 H8 A3 3 0 1 1 14 5 H19 V10 A3 3 0 1 1 19 16 V21 H14 A3 3 0 1 0 8 21 H3 V16 A3 3 0 1 0 3 10 Z",
        ["store"] = "M3 10 L5 4 H19 L21 10 A3 3 0 0 1 15 10 A3 3 0 0 1 9 10 A3 3 0 0 1 3 10 M4 13 V21 H20 V13 M10 21 V16 H14 V21",
        ["cloud-sun"] = "M13 12 A4 4 0 1 0 6 9 M10 1 V3 M3 3 L4.5 4.5 M17 3 L15.5 4.5 M17 9 H20 M1 9 H3 M7 21 A3.5 3.5 0 1 1 8 14 A5 5 0 0 1 18 14 A3.5 3.5 0 0 1 18 21 Z",
        ["bell"] = "M18 8a6 6 0 0 0-12 0c0 7-3 7-3 9h18c0-2-3-2-3-9 M10 21a2 2 0 0 0 4 0",
        ["compass"] = "M 2.0,12.0 A 10.0,10.0 0 1 0 22.0,12.0 A 10.0,10.0 0 1 0 2.0,12.0 Z M 0,0 m16.24 7.76-1.804 5.411a2 2 0 0 1-1.265 1.265L7.76 16.24l1.804-5.411a2 2 0 0 1 1.265-1.265z",
        ["settings-2"] = "M14 17H5 M19 7h-9 M 14.0,17.0 A 3.0,3.0 0 1 0 20.0,17.0 A 3.0,3.0 0 1 0 14.0,17.0 Z M 4.0,7.0 A 3.0,3.0 0 1 0 10.0,7.0 A 3.0,3.0 0 1 0 4.0,7.0 Z",
        ["sliders-horizontal"] = "M10 5H3 M12 19H3 M14 3v4 M16 17v4 M21 12h-9 M21 19h-5 M21 5h-7 M8 10v4 M8 12H3",
        ["palette"] = "M12 22a1 1 0 0 1 0-20 10 9 0 0 1 10 9 5 5 0 0 1-5 5h-2.25a1.75 1.75 0 0 0-1.4 2.8l.3.4a1.75 1.75 0 0 1-1.4 2.8z M 13.0,6.5 A 0.5,0.5 0 1 0 14.0,6.5 A 0.5,0.5 0 1 0 13.0,6.5 Z M 17.0,10.5 A 0.5,0.5 0 1 0 18.0,10.5 A 0.5,0.5 0 1 0 17.0,10.5 Z M 6.0,12.5 A 0.5,0.5 0 1 0 7.0,12.5 A 0.5,0.5 0 1 0 6.0,12.5 Z M 8.0,7.5 A 0.5,0.5 0 1 0 9.0,7.5 A 0.5,0.5 0 1 0 8.0,7.5 Z",
        ["panel-top"] = "M 5.0,3.0 H 19.0 A 2.0,2.0 0 0 1 21.0,5.0 V 19.0 A 2.0,2.0 0 0 1 19.0,21.0 H 5.0 A 2.0,2.0 0 0 1 3.0,19.0 V 5.0 A 2.0,2.0 0 0 1 5.0,3.0 Z M3 9h18",
        ["layout-dashboard"] = "M 4.0,3.0 H 9.0 A 1.0,1.0 0 0 1 10.0,4.0 V 11.0 A 1.0,1.0 0 0 1 9.0,12.0 H 4.0 A 1.0,1.0 0 0 1 3.0,11.0 V 4.0 A 1.0,1.0 0 0 1 4.0,3.0 Z M 15.0,3.0 H 20.0 A 1.0,1.0 0 0 1 21.0,4.0 V 7.0 A 1.0,1.0 0 0 1 20.0,8.0 H 15.0 A 1.0,1.0 0 0 1 14.0,7.0 V 4.0 A 1.0,1.0 0 0 1 15.0,3.0 Z M 15.0,12.0 H 20.0 A 1.0,1.0 0 0 1 21.0,13.0 V 20.0 A 1.0,1.0 0 0 1 20.0,21.0 H 15.0 A 1.0,1.0 0 0 1 14.0,20.0 V 13.0 A 1.0,1.0 0 0 1 15.0,12.0 Z M 4.0,16.0 H 9.0 A 1.0,1.0 0 0 1 10.0,17.0 V 20.0 A 1.0,1.0 0 0 1 9.0,21.0 H 4.0 A 1.0,1.0 0 0 1 3.0,20.0 V 17.0 A 1.0,1.0 0 0 1 4.0,16.0 Z",
        ["monitor"] = "M 4.0,3.0 H 20.0 A 2.0,2.0 0 0 1 22.0,5.0 V 15.0 A 2.0,2.0 0 0 1 20.0,17.0 H 4.0 A 2.0,2.0 0 0 1 2.0,15.0 V 5.0 A 2.0,2.0 0 0 1 4.0,3.0 Z M 8,21 L 16,21 M 12,17 L 12,21",
        ["mouse-pointer-2"] = "M13.97 15.76a3 3 0 0 1 1.8-1.8l5.71-2.08a1 1 0 0 0-.1-1.8l-17-7a1 1 0 0 0-1.3 1.3l7 17a1 1 0 0 0 1.86-.04z",
        ["grid-2x2"] = "M12 3v18 M3 12h18 M 5.0,3.0 H 19.0 A 2.0,2.0 0 0 1 21.0,5.0 V 19.0 A 2.0,2.0 0 0 1 19.0,21.0 H 5.0 A 2.0,2.0 0 0 1 3.0,19.0 V 5.0 A 2.0,2.0 0 0 1 5.0,3.0 Z",
        ["database"] = "M 3.0,5.0 A 9.0,3.0 0 1 0 21.0,5.0 A 9.0,3.0 0 1 0 3.0,5.0 Z M3 5v14a9 3 0 0 0 18 0V5 M3 12a9 3 0 0 0 18 0",
        ["list-todo"] = "M13 5h8 M13 12h8 M13 19h8 M 0,0 m3 17 2 2 4-4 M 4.0,4.0 H 8.0 A 1.0,1.0 0 0 1 9.0,5.0 V 9.0 A 1.0,1.0 0 0 1 8.0,10.0 H 4.0 A 1.0,1.0 0 0 1 3.0,9.0 V 5.0 A 1.0,1.0 0 0 1 4.0,4.0 Z",
        ["calendar-days"] = "M8 2v3 M16 2v3 M 5.0,3.0 H 19.0 A 2.0,2.0 0 0 1 21.0,5.0 V 19.0 A 2.0,2.0 0 0 1 19.0,21.0 H 5.0 A 2.0,2.0 0 0 1 3.0,19.0 V 5.0 A 2.0,2.0 0 0 1 5.0,3.0 Z M3 9h18 M8 13h.01 M12 13h.01 M16 13h.01 M8 17h.01 M12 17h.01 M16 17h.01",
        ["message-circle"] = "M2.992 16.342a2 2 0 0 1 .094 1.167l-1.065 3.29a1 1 0 0 0 1.236 1.168l3.413-.998a2 2 0 0 1 1.099.092 10 10 0 1 0-4.777-4.719",
        ["clipboard-list"] = "M 9.0,2.0 H 15.0 A 1.0,1.0 0 0 1 16.0,3.0 V 5.0 A 1.0,1.0 0 0 1 15.0,6.0 H 9.0 A 1.0,1.0 0 0 1 8.0,5.0 V 3.0 A 1.0,1.0 0 0 1 9.0,2.0 Z M16 4h2a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2h2 M12 11h4 M12 16h4 M8 11h.01 M8 16h.01",
        ["battery-charging"] = "M 0,0 m11 7-3 5h4l-3 5 M14.856 6H16a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2h-2.935 M22 14v-4 M5.14 18H4a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2h2.936",
        ["bot"] = "M12 8V4H8 M 6.0,8.0 H 18.0 A 2.0,2.0 0 0 1 20.0,10.0 V 18.0 A 2.0,2.0 0 0 1 18.0,20.0 H 6.0 A 2.0,2.0 0 0 1 4.0,18.0 V 10.0 A 2.0,2.0 0 0 1 6.0,8.0 Z M2 14h2 M20 14h2 M15 13v2 M9 13v2",
        ["gauge"] = "M 0,0 m12 14 4-4 M3.34 19a10 10 0 1 1 17.32 0",
        ["file-plus"] = "M6 22a2 2 0 0 1-2-2V4a2 2 0 0 1 2-2h8a2.4 2.4 0 0 1 1.704.706l3.588 3.588A2.4 2.4 0 0 1 20 8v12a2 2 0 0 1-2 2z M14 2v5a1 1 0 0 0 1 1h5 M9 15h6 M12 18v-6",
        ["list-filter"] = "M2 5h20 M6 12h12 M9 19h6",
        ["refresh-cw"] = "M3 12a9 9 0 0 1 9-9 9.75 9.75 0 0 1 6.74 2.74L21 8 M21 3v5h-5 M21 12a9 9 0 0 1-9 9 9.75 9.75 0 0 1-6.74-2.74L3 16 M8 16H3v5",
        ["power"] = "M12 2v10 M18.4 6.6a9 9 0 1 1-12.77.04",
        ["search"] = "M 0,0 m21 21-4.34-4.34 M 3.0,11.0 A 8.0,8.0 0 1 0 19.0,11.0 A 8.0,8.0 0 1 0 3.0,11.0 Z",
        ["pin"] = "M12 17v5 M9 10.76a2 2 0 0 1-1.11 1.79l-1.78.9A2 2 0 0 0 5 15.24V16a1 1 0 0 0 1 1h12a1 1 0 0 0 1-1v-.76a2 2 0 0 0-1.11-1.79l-1.78-.9A2 2 0 0 1 15 10.76V7a1 1 0 0 1 1-1 2 2 0 0 0 0-4H8a2 2 0 0 0 0 4 1 1 0 0 1 1 1z",
        ["pin-off"] = "M12 17v5 M15 9.34V7a1 1 0 0 1 1-1 2 2 0 0 0 0-4H7.89 M 0,0 m2 2 20 20 M9 9v1.76a2 2 0 0 1-1.11 1.79l-1.78.9A2 2 0 0 0 5 15.24V16a1 1 0 0 0 1 1h11",
        ["x"] = "M18 6 6 18 M 0,0 m6 6 12 12",
        ["copy"] = "M 10.0,8.0 H 20.0 A 2.0,2.0 0 0 1 22.0,10.0 V 20.0 A 2.0,2.0 0 0 1 20.0,22.0 H 10.0 A 2.0,2.0 0 0 1 8.0,20.0 V 10.0 A 2.0,2.0 0 0 1 10.0,8.0 Z M4 16c-1.1 0-2-.9-2-2V4c0-1.1.9-2 2-2h10c1.1 0 2 .9 2 2",
        ["star"] = "M11.525 2.295a.53.53 0 0 1 .95 0l2.31 4.679a2.12 2.12 0 0 0 1.595 1.16l5.166.756a.53.53 0 0 1 .294.904l-3.736 3.638a2.12 2.12 0 0 0-.611 1.878l.882 5.14a.53.53 0 0 1-.771.56l-4.618-2.428a2.12 2.12 0 0 0-1.973 0L6.396 21.01a.53.53 0 0 1-.77-.56l.881-5.139a2.12 2.12 0 0 0-.611-1.879L2.16 9.795a.53.53 0 0 1 .294-.906l5.165-.755a2.12 2.12 0 0 0 1.597-1.16z",
        ["ellipsis"] = "M 11.0,12.0 A 1.0,1.0 0 1 0 13.0,12.0 A 1.0,1.0 0 1 0 11.0,12.0 Z M 18.0,12.0 A 1.0,1.0 0 1 0 20.0,12.0 A 1.0,1.0 0 1 0 18.0,12.0 Z M 4.0,12.0 A 1.0,1.0 0 1 0 6.0,12.0 A 1.0,1.0 0 1 0 4.0,12.0 Z",
    };
    private static readonly Dictionary<string, Geometry> Geometries = new();

    public static Viewbox Create(string name, Brush? stroke = null, int size = 17)
    {
        if (!Geometries.TryGetValue(name, out var geometry))
        {
            geometry = Geometry.Parse(Paths[name]);
            geometry.Freeze();
            Geometries.Add(name, geometry);
        }
        var path = new Path
        {
            Data = geometry, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
        };
        if (stroke is not null) path.Stroke = stroke;
        else path.SetBinding(Shape.StrokeProperty, new Binding
        {
            Path = new PropertyPath(TextElement.ForegroundProperty), RelativeSource = RelativeSource.Self
        });
        var canvas = new Canvas { Width = 24, Height = 24, Children = { path } };
        return new Viewbox { Width = size, Height = size, Child = canvas, IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    }
}
