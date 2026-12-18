using System;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Island.App.Persistence;

namespace Island.App.UI;

internal static class PanelIcons
{
    public static Path Page(IslandPage page) => page == IslandPage.Tools ? Iconfont(ToolShape) : Draw(page switch
    {
        IslandPage.Home => "M2,9 L9,3 L16,9 M4,8 V16 H14 V8 M8,16 V11 H10 V16",
        IslandPage.Quota => "M3,16 H16 M5,13 V10 M9,13 V7 M13,13 V4 M3,7 L7,4 L10,5 L14,2",
        IslandPage.Agent => "M4,6 H14 V14 H4 Z M9,6 V3 M2,9 V12 M16,9 V12 M7,9 V11 M11,9 V11",
        IslandPage.Music => "M7,13 V4 L15,2 V11 M7,13 A2,2 0 1 1 3,13 A2,2 0 1 1 7,13 M15,11 A2,2 0 1 1 11,11 A2,2 0 1 1 15,11",
        IslandPage.Clipboard => "M6,4 H3 V16 H15 V4 H12 M6,2 H12 V6 H6 Z M6,9 H12 M6,12 H12",
        IslandPage.Devices => "M3,5 H14 V13 H3 Z M16,7 V11 M6,7 V11 M9,7 V11",
        IslandPage.Shelf => "M2,6 H16 V15 H2 Z M4,6 L6,3 H12 L14,6 M7,9 H11",
        IslandPage.Todo => "M3,4 L4.5,5.5 L7,2.5 M9,4 H16 M3,9 L4.5,10.5 L7,7.5 M9,9 H16 M3,14 L4.5,15.5 L7,12.5 M9,14 H16",
        IslandPage.Calendar => "M2,4 H16 V16 H2 Z M2,8 H16 M6,2 V6 M12,2 V6 M6,11 H7 M11,11 H12 M6,14 H7 M11,14 H12",
        IslandPage.JiraTasks => "M4,3 H15 V16 H4 Z M7,7 H12 M7,10 H12 M7,13 H12",
        IslandPage.Messages => "M3,13 L5,10 V7 A4,4 0 0 1 13,7 V10 L15,13 Z M7,15 Q9,18 11,15",
        IslandPage.Xiaohongshu => "M3,3 H15 V16 H3 Z M6,6 H12 M6,9 H12 M6,12 H10",
        _ => "M1,9 H5 L7,4 L10,14 L12,9 H17"
    });

    // Iconfont collection 51731, icons 43971753, 43970349 and 43970413, from IconPark designs.
    // https://www.iconfont.cn/collections/detail?cid=51731
    private const string ToolShape = """
        M653.793882 135.529412a237.176471 237.176471 0 0 0-237.17647 237.17647l0.240941 10.63153c1.264941 28.310588 7.499294 55.777882 18.311529 81.408l0.451765 1.024-292.382118 292.382117a26.352941 26.352941 0 0 0 0 37.25553l87.853177 87.853176 2.710588 2.349177a26.352941 26.352941 0 0 0 34.544941-2.349177l292.382118-292.382117 1.024 0.481882A237.176471 237.176471 0 0 0 863.503059 261.812706l-1.807059-2.981647a26.352941 26.352941 0 0 0-40.116706-3.312941l-115.079529 115.019294-50.56753-50.56753 115.049412-115.049411a26.352941 26.352941 0 0 0-6.264471-41.923765 236.242824 236.242824 0 0 0-110.923294-27.467294z m10.149647 53.007059c13.432471 0.692706 26.593882 2.861176 39.333647 6.415058l2.409412 0.722824-105.652706 105.712941a26.352941 26.352941 0 0 0 0 37.25553l87.853177 87.823058 2.710588 2.379294a26.352941 26.352941 0 0 0 34.544941-2.379294l105.652706-105.682823 0.783059 2.439529a184.470588 184.470588 0 0 1-264.011294 212.600471l-3.46353-1.505883a26.352941 26.352941 0 0 0-27.497411 6.174118L249.675294 827.331765l-50.567529-50.56753 286.900706-286.870588a26.352941 26.352941 0 0 0 4.638117-30.960941 184.470588 184.470588 0 0 1 163.117177-270.697412l10.149647 0.301177z
        """;

    private const string KeyShape = """
        M213.323294 498.206118a199.619765 199.619765 0 0 0-2.439529 280.847058 201.938824 201.938824 0 0 0 194.981647 53.067295 200.734118 200.734118 0 0 0 142.848-142.155295l1.897412-7.740235a199.68 199.68 0 0 0-55.115295-186.307765l-0.210823-0.150588a201.878588 201.878588 0 0 0-281.961412 2.409412z m245.458824 35.538823a146.733176 146.733176 0 0 1 39.002353 142.637177 148.028235 148.028235 0 0 1-105.411765 104.779294 149.112471 149.112471 0 0 1-143.872-39.032471 146.853647 146.853647 0 0 1 1.987765-206.576941 149.172706 149.172706 0 0 1 208.293647-1.807059z
        M759.416471 192.180706A26.352941 26.352941 0 0 1 799.021176 226.785882l-2.349176 2.710589-298.676706 298.646588a26.352941 26.352941 0 0 1-39.604706-34.544941l2.349177-2.710589 298.676706-298.676705z
        M700.385882 255.397647l-111.254588 110.682353a26.352941 26.352941 0 0 0 0 37.345882l95.382588 94.870589c10.24 10.24 26.864941 10.24 37.165177 0l111.254588-110.682353a26.352941 26.352941 0 0 0 0-37.345883L737.581176 255.397647a26.352941 26.352941 0 0 0-37.195294 0z m18.582589 55.838118l58.006588 57.675294-73.908706 73.517176-57.976471-57.675294 73.878589-73.517176z
        """;

    private const string JsonBracketsShape = """
        M386.499765 124.235294a26.352941 26.352941 0 1 1 0 52.705882c-34.996706 0-59.301647 17.076706-61.349647 56.018824l-0.120471 5.481412v158.117647c0 31.834353-18.944 58.307765-49.332706 81.046588l-5.842823 4.216471-3.794824 2.56 3.794824 2.590117c31.804235 22.256941 52.615529 48.188235 54.934588 79.36l0.240941 5.903059v193.264941l0.120471 5.421177c2.048 38.972235 26.352941 56.048941 61.349647 56.048941a26.352941 26.352941 0 0 1 0 52.705882c-60.988235 0-110.983529-36.050824-114.025412-107.218823l-0.150588-6.957177V572.235294c0-12.257882-11.595294-27.316706-32.677647-42.10447a214.497882 214.497882 0 0 0-26.895059-15.841883l-8.252235-3.945412-3.46353-1.505882c-22.076235-8.824471-22.076235-40.056471 0-48.911059l5.842824-2.56 5.872941-2.861176c9.216-4.608 18.432-9.938824 26.895059-15.872 19.335529-13.552941 30.659765-27.316706 32.436706-38.972236l0.240941-3.102117v-158.117647c0-75.776 51.230118-114.206118 114.176-114.206118zM667.617882 124.235294c60.988235 0 110.983529 36.080941 114.025412 107.218824l0.150588 6.987294v158.117647c0 12.257882 11.595294 27.316706 32.677647 42.074353 8.463059 5.933176 17.679059 11.264 26.895059 15.872l10.24 4.818823 1.475765 0.602353c20.931765 8.372706 22.016 36.864 3.312941 47.344941l-11.926588 5.481412a214.497882 214.497882 0 0 0-29.997177 17.408c-19.335529 13.522824-30.659765 27.286588-32.436705 38.942118l-0.240942 3.132235v193.264941l-0.150588 6.987294c-3.041882 71.137882-53.037176 107.218824-114.025412 107.218824a26.352941 26.352941 0 1 1 0-52.705882c34.996706 0 59.301647-17.106824 61.349647-56.048942l0.120471-5.451294V572.235294c0-31.864471 18.944-58.337882 49.332706-81.046588l5.842823-4.216471 3.764706-2.590117-3.764706-2.56c-31.804235-22.287059-52.615529-48.188235-54.934588-79.36l-0.240941-5.903059v-158.117647c0-42.827294-24.877176-61.500235-61.470118-61.500236a26.352941 26.352941 0 1 1 0-52.705882z
        """;

    public static Path AuthenticationKey() => Iconfont(KeyShape);
    public static Path Reimbursement() => Draw(
        "M2,17 V1 L5,3 9,1 13,3 16,1 V17 L13,15 9,17 5,15 Z M6,5 L9,8 12,5 M6,8 H12 M6,11 H12 M9,8 V13");
    public static Path JsonBrackets() => Iconfont(JsonBracketsShape);

    private static Path Iconfont(string data)
    {
        var icon = new Path
        {
            Data = Geometry.Parse("F1 " + data), Width = 16, Height = 16, Stretch = Stretch.Uniform,
            StrokeThickness = 0, IsHitTestVisible = false
        };
        icon.SetResourceReference(Shape.StrokeProperty, IslandTheme.Muted);
        icon.SetBinding(Shape.FillProperty, new Binding(nameof(Shape.Stroke)) { Source = icon });
        return icon;
    }

    public static FrameworkElement Jira(string brushKey = IslandTheme.Ink)
    {
        var image = new BitmapImage(new Uri("pack://application:,,,/Island;component/Assets/jira.png"));
        var icon = new Rectangle
        {
            Width = 32, Height = 17, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center,
            OpacityMask = new ImageBrush(image) { Stretch = Stretch.Uniform }
        };
        icon.SetResourceReference(Shape.FillProperty, brushKey);
        return icon;
    }

    public static Path Collapse() => Draw("M2,3 H16 M4,12 L9,7 L14,12 M9,7 V16");
    public static Path Refresh() => Draw("M15,7 A6,6 0 0 0 4,5 L2,7 M2,3 V7 H6 M3,11 A6,6 0 0 0 14,13 L16,11 M16,15 V11 H12");

    public static Path Settings() => Draw("M7,2 H11 L12,5 L15,5 L17,8 L15,10 L15,13 L12,14 L11,17 H7 L6,14 L3,13 L3,10 L1,8 L3,5 H6 Z M11.5,9 A2.5,2.5 0 1 1 6.5,9 A2.5,2.5 0 1 1 11.5,9");

    public static Path? Playback(string action)
    {
        string? data = action switch
        {
            "上一首" => "M0,8 L10,0 V16 Z M10,8 L20,0 V16 Z",
            "下一首" => "M0,0 L10,8 L0,16 Z M10,0 L20,8 L10,16 Z",
            "播放" => "M3,0 L17,8 L3,16 Z",
            "暂停" => "M3,0 H8 V16 H3 Z M12,0 H17 V16 H12 Z",
            _ => null
        };
        if (data is null) return null;
        var icon = new Path { Data = Geometry.Parse(data), Width = 22, Height = 17, Stretch = Stretch.Uniform,
            IsHitTestVisible = false };
        icon.SetResourceReference(Shape.FillProperty, IslandTheme.Ink);
        return icon;
    }

    private static Path Draw(string data)
    {
        var icon = new Path
        {
            Data = Geometry.Parse(data), Width = 16, Height = 16, Stretch = Stretch.Uniform,
            StrokeThickness = 1.35, StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            IsHitTestVisible = false
        };
        icon.SetResourceReference(Shape.StrokeProperty, IslandTheme.Muted);
        return icon;
    }
}
