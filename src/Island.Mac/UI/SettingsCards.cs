using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using static Island.Core.SettingsIconPaths;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private static Border SettingsCard(Control content)
    {
        var card = new Border { Child = content, Padding = new Thickness(16), CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 9) };
        Resource(card, Border.BackgroundProperty, "SettingsSurface");
        Resource(card, Border.BorderBrushProperty, "SettingsRule");
        return card;
    }

    private static Control SettingsCardHeader(string title, string detail, string icon)
    {
        var path = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(icon), StrokeThickness = 3.4,
            StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round };
        Resource(path, Avalonia.Controls.Shapes.Shape.StrokeProperty, "SettingsAccent");
        var canvas = new Canvas { Width = 48, Height = 48, Children = { path } };
        var tile = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(8),
            VerticalAlignment = VerticalAlignment.Top, Child = new Viewbox { Width = 20, Height = 20, Child = canvas } };
        Resource(tile, Border.BackgroundProperty, "SettingsCanvas");
        var heading = Text(title, 17);
        heading.FontWeight = FontWeight.SemiBold;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("46,*"), Children = { tile } };
        var copy = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center,
            Children = { heading, Muted(detail, 12) } };
        Grid.SetColumn(copy, 1);
        grid.Children.Add(copy);
        return grid;
    }

    private static Control SettingsField(string label, Control input)
    {
        AutomationProperties.SetName(input, label);
        input.HorizontalAlignment = HorizontalAlignment.Stretch;
        return new StackPanel { Spacing = 4, Children = { Text(label, 12), input } };
    }

    private static Grid SettingsCardPair(Border first, Border second, double minWidth)
    {
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto"), Children = { first, second } };
        Grid.SetRow(second, 1);
        grid.SizeChanged += (_, e) =>
        {
            bool wide = e.NewSize.Width >= minWidth;
            if (wide == (Grid.GetColumn(second) == 2)) return;
            grid.ColumnDefinitions = new ColumnDefinitions(wide ? "*,16,*" : "*");
            Grid.SetRow(second, wide ? 0 : 1);
            Grid.SetColumn(second, wide ? 2 : 0);
        };
        return grid;
    }

    private void RenderFeedbackSettings()
    {
        Border IssueCard(string platform, string description, string icon, string url) => SettingsCard(new StackPanel
        {
            Spacing = 13, Children = { SettingsCardHeader(platform, description, icon),
                ActionButton($"在 {platform} 新建 Issue", () => MacServices.Open(url)) }
        });
        _settingsBody.Children.Add(SettingsCardPair(
            IssueCard("GitHub", "公开仓库 · Myjianglai/WindowsIsland", DiscussionIcon,
                "https://github.com/Myjianglai/WindowsIsland/issues/new"),
            IssueCard("GitLab", "公司仓库 · 需有项目访问权限", WorkbenchIcon,
                "https://gitlab.hd123.com/jianglai/island/-/issues/new"), 580));
        AddSettingsNote("在浏览器登录对应平台后，可以报告问题或提交功能建议。");
    }
}
