using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Island.App.UI;

internal static class SettingsOverview
{
    internal sealed record Card(string Title, string Description, string Glyph, Button Destination)
    {
        public static implicit operator Card((string Title, string Description, string Glyph, Button Destination) item)
            => new(item.Title, item.Description, item.Glyph, item.Destination);
    }

    public static void Build(StackPanel overview, Card[] common, Card[] features)
    {
        AddCards("常用设置", common);
        AddCards("功能", features);
        return;

        void AddCards(string title, Card[] cards)
        {
            SettingsRows.Section(overview, title);
            var grid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 8, -10, 0) };
            overview.SizeChanged += (_, e) => grid.Columns = e.NewSize.Width >= 740 ? 3 : e.NewSize.Width >= 480 ? 2 : 1;
            foreach (var card in cards)
            {
                var icon = SettingsIcons.Create(card.Glyph, SettingsRows.Ink, size: 19);
                var iconTile = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(8),
                    Background = SettingsRows.Field, Child = icon,
                    VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 10, 0) };
                var copy = new StackPanel { Children =
                {
                    new TextBlock { Text = card.Title, Foreground = SettingsRows.Ink, FontSize = 15, FontWeight = FontWeights.SemiBold },
                    new TextBlock { Text = card.Description, Foreground = SettingsRows.Muted, TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 5, 0, 0) }
                } };
                var layout = new DockPanel { Children = { iconTile, copy } };
                DockPanel.SetDock(iconTile, Dock.Left);
                var button = new Button { Content = layout, Margin = new Thickness(0, 0, 10, 10), Padding = new Thickness(12),
                    Background = SettingsRows.Surface, BorderBrush = SettingsRows.Rule };
                button.SetResourceReference(FrameworkElement.StyleProperty, "SettingsCard");
                AutomationProperties.SetName(button, $"打开{card.Title}设置");
                button.Click += (_, _) => card.Destination.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                grid.Children.Add(button);
            }
            overview.Children.Add(grid);
        }
    }
}
