using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Island.App.UI;

internal static class SettingsOverview
{
    internal sealed record Card(string Title, string Description, string Glyph, string Accent, Button Destination)
    {
        public static implicit operator Card((string Title, string Description, string Glyph, string Accent, Button Destination) item)
            => new(item.Title, item.Description, item.Glyph, item.Accent, item.Destination);
    }

    public static void Build(StackPanel overview, Card[] common, Card[] features)
    {
        var previewIcon = SettingsRows.Icon("\uE8A9", SettingsRows.Accent);
        var previewText = new TextBlock { Text = "Windows 灵动岛", Foreground = Brushes.WhiteSmoke, FontWeight = FontWeights.SemiBold };
        var preview = new Border { CornerRadius = new CornerRadius(14), Background = SettingsRows.Brush("#111317"),
            HorizontalAlignment = HorizontalAlignment.Center, Padding = new Thickness(16, 9, 16, 9),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { previewIcon, previewText } } };
        var introduction = new StackPanel { Children = { preview,
            new TextBlock { Text = "配置你的灵动岛", Foreground = SettingsRows.Ink, FontSize = 24,
                FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 4) },
            new TextBlock { Text = "从下方打开常用设置或配置各项功能。", Foreground = SettingsRows.Muted,
                TextWrapping = TextWrapping.Wrap } } };
        overview.Children.Add(new Border { Padding = new Thickness(20), CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1), BorderBrush = SettingsRows.Rule,
            Background = SettingsRows.Surface,
            Child = introduction });

        AddCards("常用", common);
        AddCards("功能", features);
        return;

        void AddCards(string title, Card[] cards)
        {
            SettingsRows.Section(overview, title);
            var grid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 8, -10, 0) };
            overview.SizeChanged += (_, e) => grid.Columns = e.NewSize.Width >= 740 ? 3 : e.NewSize.Width >= 480 ? 2 : 1;
            foreach (var card in cards)
            {
                var accent = SettingsRows.Brush(card.Accent);
                var icon = SettingsRows.Icon(card.Glyph, accent);
                icon.TextAlignment = TextAlignment.Center;
                var iconTile = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(8),
                    Background = new SolidColorBrush(((SolidColorBrush)accent).Color) { Opacity = .15 }, Child = icon,
                    VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 10, 0) };
                var copy = new StackPanel { Children =
                {
                    new TextBlock { Text = card.Title, Foreground = SettingsRows.Ink, FontSize = 15, FontWeight = FontWeights.SemiBold },
                    new TextBlock { Text = card.Description, Foreground = SettingsRows.Muted, TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 5, 0, 8) },
                    new TextBlock { Text = "设置  ›", Foreground = SettingsRows.Muted, HorizontalAlignment = HorizontalAlignment.Right }
                } };
                var layout = new DockPanel { Children = { iconTile, copy } };
                DockPanel.SetDock(iconTile, Dock.Left);
                var button = new Button { Content = layout, Margin = new Thickness(0, 0, 10, 10), Padding = new Thickness(12),
                    Background = SettingsRows.Surface, BorderBrush = new SolidColorBrush(((SolidColorBrush)accent).Color) { Opacity = .35 } };
                button.SetResourceReference(FrameworkElement.StyleProperty, "SettingsCard");
                AutomationProperties.SetName(button, $"打开{card.Title}设置");
                button.Click += (_, _) => card.Destination.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                grid.Children.Add(button);
            }
            overview.Children.Add(grid);
        }
    }
}
