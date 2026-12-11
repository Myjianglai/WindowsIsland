using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Island.App.UI;

internal static class SettingsCards
{

    internal static ScrollViewer Page(params UIElement[] sections)
    {
        var page = new StackPanel { Margin = new Thickness(0, 0, 12, 12), MaxWidth = 1000 };
        foreach (var section in sections) page.Children.Add(section);
        return new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    internal static FrameworkElement CardPair(Border first, Border second, double minWidth)
    {
        var pair = new UniformGrid { Columns = 1, Children = { first, second } };
        pair.SizeChanged += (_, e) =>
        {
            bool wide = e.NewSize.Width >= minWidth;
            pair.Columns = wide ? 2 : 1;
            first.Margin = wide ? new Thickness(0, 0, 8, 14) : new Thickness(0, 0, 0, 14);
            second.Margin = wide ? new Thickness(8, 0, 0, 14) : new Thickness(0, 0, 0, 14);
        };
        return pair;
    }

    internal static Border Card(FrameworkElement content) => new()
    {
        Background = SettingsRows.Surface, BorderBrush = SettingsRows.Rule, BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(12), Padding = new Thickness(18), Margin = new Thickness(0, 0, 0, 14), Child = content
    };

    internal static TextBlock Note(string text) => new()
    {
        Text = text, FontSize = 12, Foreground = SettingsRows.Muted, TextWrapping = TextWrapping.Wrap
    };

    internal static FrameworkElement SectionHeader(string title, string detail, string icon)
    {
        var tile = new Border { Width = 36, Height = 36, Background = SettingsRows.Field, CornerRadius = new CornerRadius(8),
            Margin = new Thickness(0, 0, 11, 0), VerticalAlignment = VerticalAlignment.Top,
            Child = Icon(icon, SettingsRows.Accent, 20) };
        var heading = new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = SettingsRows.Ink };
        var note = Note(detail);
        note.Margin = new Thickness(0, 2, 0, 0);
        return new DockPanel { Margin = new Thickness(0, 0, 0, 16), Children = { tile,
            new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { heading, note } } } };
    }

    internal static Viewbox Icon(string data, Brush brush, double size)
    {
        var path = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(data), Stroke = brush, StrokeThickness = 3.4,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round
        };
        var canvas = new Canvas { Width = 48, Height = 48, Children = { path } };
        return new Viewbox { Width = size, Height = size, Child = canvas };
    }

    internal static StackPanel Field(string label, Control control, string? help = null)
    {
        AutomationProperties.SetName(control, label);
        var caption = new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeights.Medium,
            Foreground = SettingsRows.Ink, Margin = new Thickness(0, 0, 0, 5) };
        var field = new StackPanel { Margin = new Thickness(0, 0, 0, 12), Children = { caption, control } };
        if (help is not null)
        {
            var note = Note(help);
            note.Margin = new Thickness(0, 4, 0, 0);
            field.Children.Add(note);
        }
        return field;
    }

    internal static FrameworkElement FieldColumns(params FrameworkElement[] fields)
    {
        var grid = new UniformGrid { Columns = fields.Length, Margin = new Thickness(-5, 0, -5, 0) };
        foreach (var field in fields)
            grid.Children.Add(new Border { Padding = new Thickness(5, 0, 5, 0), Child = field });
        return grid;
    }

    internal static Button PrimaryButton(string text) => new()
    {
        Content = text, Background = SettingsRows.Selection, BorderBrush = SettingsRows.Grip,
        FontWeight = FontWeights.SemiBold, MinHeight = 32, Padding = new Thickness(13, 5, 13, 5)
    };

    internal static StackPanel FormFooter(Button save, TextBlock feedback)
    {
        AutomationProperties.SetLiveSetting(feedback, AutomationLiveSetting.Polite);
        save.HorizontalAlignment = HorizontalAlignment.Left;
        feedback.Margin = new Thickness(0, 6, 0, 0);
        return new StackPanel { Children = { save, feedback } };
    }

}
