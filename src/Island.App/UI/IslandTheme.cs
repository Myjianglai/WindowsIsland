using System.Windows;
using System.Windows.Media;
using Island.App.Persistence;

namespace Island.App.UI;

internal static class IslandTheme
{
    public const string Ink = "IslandInk";
    public const string Muted = "IslandMuted";
    public const string Surface = "IslandSurface";
    public const string BackgroundColor = "IslandBackgroundColor";
    public const string Edge = "IslandEdge";
    public const string Tile = "IslandTile";
    public const string MessagePanel = "IslandMessagePanel";
    public const string MessageCard = "IslandMessageCard";
    public const string CalendarSurface = "IslandCalendarSurface";
    public const string CalendarMuted = "IslandCalendarMuted";
    public const string CalendarAccent = "IslandCalendarAccent";
    public const string Accent = "IslandAccent";
    public const string Alert = "IslandAlert";

    public static void Apply(ResourceDictionary resources, IslandSkin skin) =>
        Apply(resources, new IslandPreferences { Skin = skin });

    public static void Apply(ResourceDictionary resources, IslandPreferences preferences)
    {
        var skin = ResolveSkin(preferences.Skin);
        var colors = skin switch
        {
            IslandSkin.Cream => new[] { "#30241B", "#68594C", "#FFFAEF", "#DED0BB", "#F3E9D7", "#825329", "#A33D32" },
            IslandSkin.Light => new[] { "#192732", "#465966", "#F1F5FA", "#C5D3DF", "#DDE8F1", "#245B89", "#A33D32" },
            _ => new[] { "#F3F4F6", "#A5A8B1", "#111217", "#31323C", "#22242E", "#B5BEFF", "#FF9C91" }
        };
        if (preferences.IslandBackground is { } background) colors[2] = background;
        if (preferences.IslandText is { } text) colors[0] = text;
        if (preferences.IslandAccent is { } accent) colors[5] = accent;
        string[] keys = [Ink, Muted, Surface, Edge, Tile, Accent, Alert];
        for (int index = 0; index < keys.Length; index++)
        {
            var brush = Brush(colors[index], keys[index] == Surface ? preferences.IslandOpacity / 100d : 1);
            resources[keys[index]] = brush;
        }
        resources[BackgroundColor] = Brush(colors[2]);
        resources[CalendarSurface] = Brush(preferences.IslandBackground is null && skin == IslandSkin.Dark ? "#080809" : colors[2],
            preferences.IslandOpacity / 100d);
        resources[CalendarMuted] = Brush(skin == IslandSkin.Dark ? "#939396" : colors[1]);
        resources[CalendarAccent] = Brush(preferences.IslandAccent ?? (skin == IslandSkin.Dark ? "#68C4E5" : colors[5]));
        resources[MessagePanel] = Brush(skin == IslandSkin.Dark ? "#17181B" : colors[4]);
        resources[MessageCard] = Brush(skin == IslandSkin.Dark ? "#26272B" : colors[3]);
        resources["JiraActionBlue"] = Brush(skin == IslandSkin.Dark ? "#85D0F1" : "#236582");
        resources["JiraPrimaryBlue"] = Brush(skin == IslandSkin.Dark ? "#39748B" : "#246582");
        resources["JiraPositiveText"] = Brush(skin == IslandSkin.Dark ? "#9ADBC2" : "#25674F");
        resources["JiraPositiveFill"] = Brush(skin == IslandSkin.Dark ? "#293733" : "#DCEFE5");
        resources["JiraInProgressText"] = Brush(skin == IslandSkin.Dark ? "#F7D580" : "#754C0E");
        resources["JiraInProgressFill"] = Brush(skin == IslandSkin.Dark ? "#42371F" : "#FAECCB");
        resources["JiraRequiredText"] = Brush(skin == IslandSkin.Dark ? "#FF8191" : "#A83249");
        resources["JsonTreeString"] = Brush(skin == IslandSkin.Dark ? "#9ADBC2" : "#25674F");
        resources["JsonTreeNumber"] = Brush(skin == IslandSkin.Dark ? "#A9C5FF" : "#284FA2");
        resources["JsonTreeBoolean"] = Brush(skin == IslandSkin.Dark ? "#F7D580" : "#754C0E");
        if (preferences.Material != IslandMaterial.Solid)
        {
            var (light, middle, shadow, rim) = preferences.Material switch
            {
                IslandMaterial.Frosted => (Colors.White, Colors.White, Colors.SlateGray, Colors.White),
                IslandMaterial.ClearGlass => (Colors.LightSkyBlue, Colors.White, Colors.SteelBlue, Colors.LightSkyBlue),
                IslandMaterial.TintedGlass => (Colors.CornflowerBlue, Colors.SteelBlue, Colors.MidnightBlue, Colors.LightSteelBlue),
                IslandMaterial.Iridescent => (Colors.DeepSkyBlue, Colors.MediumSeaGreen, Colors.MediumSlateBlue, Colors.MediumTurquoise),
                IslandMaterial.SmokyGlass => (Colors.SlateGray, Colors.DarkSlateBlue, Colors.Black, Colors.LightSlateGray),
                _ => (Colors.LightSlateGray, Colors.SlateGray, Colors.DarkSlateGray, Colors.LightSlateGray)
            };
            var surface = ((SolidColorBrush)resources[Surface]).Color;
            var sheen = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1),
                Opacity = preferences.IslandOpacity / 100d };
            sheen.GradientStops.Add(new GradientStop(Mix(surface, light, .28), 0));
            sheen.GradientStops.Add(new GradientStop(Mix(surface, middle, .12), .48));
            sheen.GradientStops.Add(new GradientStop(Mix(surface, shadow, .24), 1));
            sheen.Freeze();
            resources[Surface] = sheen;
            var edge = new SolidColorBrush(Mix(surface, rim, .58));
            edge.Freeze();
            resources[Edge] = edge;
        }
        resources["AccountBlue"] = Brush(skin == IslandSkin.Cream ? "#245A83" : "#91CBFF");
        resources["AccountOrange"] = Brush(skin == IslandSkin.Cream ? "#854C17" : "#F3AE72");
        resources["AccountGreen"] = Brush(skin == IslandSkin.Cream ? "#32634A" : "#7FD99E");
        resources["AccountPurple"] = Brush(skin == IslandSkin.Cream ? "#694591" : "#CDAAFC");
    }

    public static IslandSkin ResolveSkin(IslandSkin skin) => skin != IslandSkin.System ? skin :
        Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
            "AppsUseLightTheme", 1) is 0 ? IslandSkin.Dark : IslandSkin.Light;

    private static Color Mix(Color first, Color second, double amount) => Color.FromRgb(
        (byte)(first.R + (second.R - first.R) * amount),
        (byte)(first.G + (second.G - first.G) * amount),
        (byte)(first.B + (second.B - first.B) * amount));

    public static string Account(string color) => color is "Orange" or "Green" or "Purple" ? "Account" + color : "AccountBlue";

    private static SolidColorBrush Brush(string hex, double opacity = 1)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)) { Opacity = opacity };
        brush.Freeze();
        return brush;
    }
}
