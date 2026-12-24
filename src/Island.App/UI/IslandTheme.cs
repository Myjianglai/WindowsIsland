using System;
using System.Windows;
using System.Windows.Media;
using Island.App.Persistence;

namespace Island.App.UI;

internal static class IslandTheme
{
    private static readonly object ThemedWindow = new();

    internal static void AttachWindow(Window window, IslandPreferences preferences)
    {
        window.Resources[ThemedWindow] = true;
        Apply(window.Resources, preferences);
        window.SetResourceReference(Window.BackgroundProperty, BackgroundColor);
        window.SetResourceReference(Window.ForegroundProperty, Ink);
        window.SourceInitialized += (_, _) => SyncCaption(window);
    }

    internal static void RefreshWindows(IslandPreferences preferences)
    {
        if (Application.Current is not { } app) return;
        foreach (Window window in app.Windows)
        {
            if (!window.Resources.Contains(ThemedWindow)) continue;
            Apply(window.Resources, preferences);
            SyncCaption(window);
        }
    }

    private static void SyncCaption(Window window) =>
        WindowTitleBar.Apply(window, ((SolidColorBrush)window.Resources[BackgroundColor]).Color,
            ((SolidColorBrush)window.Resources[Ink]).Color);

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

    public static IslandMaterial MaterialFor(string material) => material switch
    {
        "清透"=>IslandMaterial.ClearGlass,"染色"=>IslandMaterial.TintedGlass,"流光"=>IslandMaterial.Iridescent,
        "磨砂"=>IslandMaterial.Frosted,"云母"=>IslandMaterial.Slate,_=>IslandMaterial.Solid
    };

    public static void Apply(ResourceDictionary resources, IslandPreferences preferences, string surfaceName = "window")
    {
        var design = preferences.Design;
        if (design != null)
        {
            bool light = design.IsLight(ResolveSkin(IslandSkin.System)==IslandSkin.Light,surfaceName);
            var palette = design.Palette(light);
            string accentColor = palette.AccentMode switch
            {
                "默认" => light ? "#246582" : "#75CEF3",
                "跟随系统" => "#" + SystemParameters.WindowGlassColor.ToString()[3..],
                _ => palette.Accent
            };
            preferences = preferences with { Skin=light?IslandSkin.Light:IslandSkin.Dark, IslandBackground=palette.Background,
                IslandText=palette.Ink, IslandAccent=accentColor, Material=MaterialFor(design.Material), IslandOpacity=design.Opacity };
            resources["IslandTask"]=Brush(palette.Task);
            resources["IslandPulse"]=Brush(palette.Glow);
        }
        else
        {
            resources["IslandTask"]=Brush(preferences.IslandText ?? (ResolveSkin(preferences.Skin)==IslandSkin.Dark?"#F3F4F6":"#192732"));
            resources["IslandPulse"]=Brush(preferences.IslandAccent ?? "#65CDEE");
        }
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
        bool darkRelease = skin == IslandSkin.Dark;
        resources["ReleaseFlyout"] = Brush(darkRelease ? "#23262B" : "#F8FAFC");
        resources["ReleaseOutline"] = Brush(darkRelease ? "#41464F" : "#C4CBD3");
        resources["ReleaseRail"] = Brush(darkRelease ? "#18191C" : colors[4]);
        resources["ReleaseRow"] = Brush(darkRelease ? "#1B1C20" : colors[4]);
        resources["ReleaseInput"] = Brush(darkRelease ? "#15171A" : colors[3]);
        resources["ReleaseEdge"] = Brush(darkRelease ? "#32363B" : "#CCD4DA");
        resources["ReleaseMuted"] = Brush(darkRelease ? "#8393A4" : "#536677");
        resources["ReleaseAccent"] = Brush(darkRelease ? "#81D2EC" : "#216582");
        resources["ReleaseActive"] = Brush(darkRelease ? "#24343D" : "#D9EDF5");
        resources["ReleaseSelected"] = Brush(darkRelease ? "#34596A" : "#28637C");
        resources["ReleaseOrange"] = Brush(darkRelease ? "#FFA969" : "#AD510F");
        resources["ReleaseYellow"] = Brush(darkRelease ? "#F0D673" : "#856609");
        resources["ReleaseGreen"] = Brush(darkRelease ? "#82D99C" : "#206A3B");
        resources["ReleaseRed"] = Brush(darkRelease ? "#FF837D" : "#AD3731");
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
            if (design is not null)
            {
                var tone = design.Tint switch { "自选"=>design.TintColor,"强调色"=>colors[5],_=>colors[2] };
                surface=Mix(surface,((SolidColorBrush)Brush(tone)).Color,design.TintAmount/100d);
                double saturation=design.Saturation/100d;
                var gray=(byte)((surface.R+surface.G+surface.B)/3);
                byte Sat(byte channel)=>(byte)Math.Clamp(gray+(channel-gray)*saturation,0,255);
                surface=Color.FromRgb(Sat(surface.R),Sat(surface.G),Sat(surface.B));
            }
            var sheen = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1),
                Opacity = preferences.IslandOpacity / 100d };
            var strength=(design?.Glass??50)/50d;
            if(design?.Guard==true) { strength=Math.Min(1.1,strength); sheen.Opacity=Math.Max(.68,sheen.Opacity); }
            sheen.GradientStops.Add(new GradientStop(Mix(surface, light, design?.Specular==false?0:.28*strength), 0));
            sheen.GradientStops.Add(new GradientStop(Mix(surface, middle, design?.Sheen==false?0:.12*strength), .48));
            sheen.GradientStops.Add(new GradientStop(Mix(surface, shadow, .24*strength), 1));
            if(design?.Material=="流光" && design.Flow>0 && design.Animate!="关闭" && SystemParameters.ClientAreaAnimation &&
                (design.Animate!="展开时" || surfaceName=="panel") && preferences.Interaction?.Power!="节能")
            {
                var turn=new RotateTransform(0,.5,.5);
                sheen.RelativeTransform=new TransformGroup { Children={new ScaleTransform(design.Blob/100d,design.Blob/100d,.5,.5),turn} };
                turn.BeginAnimation(RotateTransform.AngleProperty,new System.Windows.Media.Animation.DoubleAnimation(0,360,TimeSpan.FromSeconds(800d/design.Flow))
                    { RepeatBehavior=System.Windows.Media.Animation.RepeatBehavior.Forever });
                sheen.GradientStops[1].BeginAnimation(GradientStop.OffsetProperty,new System.Windows.Media.Animation.DoubleAnimation(.48,.48+design.Morph*.004,TimeSpan.FromSeconds(300d/design.Flow))
                    { AutoReverse=true,RepeatBehavior=System.Windows.Media.Animation.RepeatBehavior.Forever });
            }
            else sheen.Freeze();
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
