using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Collections.Generic;
using Island.App.Persistence;

namespace Island.App.UI;

internal static class SettingsRows
{
    private static readonly List<SolidColorBrush> ThemeColors = new();
    public static readonly SolidColorBrush Ink = LiveBrush();
    public static readonly SolidColorBrush Muted = LiveBrush();
    public static readonly SolidColorBrush Rule = LiveBrush();
    public static readonly SolidColorBrush Canvas = LiveBrush();
    public static readonly SolidColorBrush Surface = LiveBrush();
    public static readonly SolidColorBrush Accent = LiveBrush();
    public static readonly SolidColorBrush Hover = LiveBrush();
    public static readonly SolidColorBrush Selection = LiveBrush();
    public static readonly SolidColorBrush Field = LiveBrush();
    public static readonly SolidColorBrush Track = LiveBrush();
    public static readonly SolidColorBrush Grip = LiveBrush();
    public static readonly SolidColorBrush MailInset = LiveBrush();
    public static readonly SolidColorBrush MailField = LiveBrush();

    private static SolidColorBrush LiveBrush()
    {
        var colorSource = new SolidColorBrush();
        ThemeColors.Add(colorSource);
        var brush = new SolidColorBrush();
        BindingOperations.SetBinding(brush, SolidColorBrush.ColorProperty,
            new Binding(nameof(SolidColorBrush.Color)) { Source = colorSource, Mode = BindingMode.OneWay });
        return brush;
    }

    static SettingsRows() => ApplyTheme(new IslandPreferences());

    public static void RegisterTheme(ResourceDictionary resources)
    {
        resources["SettingsInk"] = Ink;
        resources["SettingsMuted"] = Muted;
        resources["SettingsRule"] = Rule;
        resources["SettingsSurface"] = Surface;
        resources["SettingsAccent"] = Accent;
        resources["SettingsHover"] = Hover;
        resources["SettingsSelection"] = Selection;
        resources["SettingsField"] = Field;
        resources["SettingsTrack"] = Track;
        resources["SettingsGrip"] = Grip;
        resources["MailField"] = MailField;
    }

    public static void ApplyTheme(IslandPreferences preferences)
    {
        var skin = IslandTheme.ResolveSkin(preferences.Skin);
        string[] colors = skin switch
        {
            IslandSkin.Light => ["#202B36", "#506373", "#CBD6E0", "#EFF3F8", "#FFFFFF", "#236A9C",
                "#E4EDF5", "#D6E8F5", "#F2F6FA", "#DDE6EE", "#7A95AC", "#F5F5F6", "#E9EAED"],
            IslandSkin.Cream => ["#352820", "#68584A", "#DACDBD", "#F6F0E6", "#FFFBF4", "#875326",
                "#F2E7D8", "#EDDDC8", "#FAF3EA", "#EDE1D2", "#A68D72", "#F6EFE5", "#EDE3D7"],
            _ => ["#EFEFF2", "#A5A5AB", "#303034", "#141415", "#1C1C1E", "#79D3F4",
                "#303033", "#253845", "#272729", "#202022", "#56565B", "#1F1F21", "#272729"]
        };
        if (preferences.IslandAccent is { } accent) colors[5] = accent;
        for (int i = 0; i < colors.Length; i++)
            ThemeColors[i].Color = (Color)ColorConverter.ConvertFromString(colors[i]);
    }

    public static TextBlock Icon(string glyph, Brush? foreground = null)
    {
        var icon = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"),
            Width = 24, FontSize = 15, VerticalAlignment = VerticalAlignment.Center };
        if (foreground is not null) icon.Foreground = foreground;
        return icon;
    }

    public static void Section(Panel panel, string title)
    {
        panel.Children.Add(new Border
        {
            Margin = new Thickness(0, panel.Children.Count == 0 ? 0 : 26, 0, 0),
            Padding = new Thickness(0, 0, 0, 8), BorderBrush = Rule, BorderThickness = new Thickness(0, 0, 0, 1),
            Child = new TextBlock { Text = title, Foreground = Ink, FontSize = 13, FontWeight = FontWeights.SemiBold }
        });
    }

    public static void StyleToggle(CheckBox check, string label)
    {
        check.Content = null;
        check.SetResourceReference(FrameworkElement.StyleProperty, "SettingsToggle");
        AutomationProperties.SetName(check, label);
    }

    public static Border Row(string label, FrameworkElement control, bool grouped = false)
    {
        return Row(new TextBlock { Text = label }, control, grouped);
    }

    public static Border Row(TextBlock title, FrameworkElement control, bool grouped = false)
    {
        title.FontSize = 14;
        title.Foreground = Ink;
        title.Margin = new Thickness(0, 0, 14, 0);
        title.VerticalAlignment = VerticalAlignment.Center;
        title.TextWrapping = TextWrapping.Wrap;
        control.Margin = new Thickness(0);
        control.VerticalAlignment = VerticalAlignment.Center;
        if (control is CheckBox check)
        {
            StyleToggle(check, title.Text);
        }
        if (control is ComboBox or TextBox or PasswordBox)
        {
            control.MinWidth = 165;
            control.MaxWidth = 280;
        }
        if (control is DockPanel)
            control.Width = 250;
        if (control is Slider)
            control.Width = 220;
        AutomationProperties.SetName(control, title.Text);
        var columns = new Grid();
        columns.ColumnDefinitions.Add(new ColumnDefinition());
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(control, 1);
        columns.Children.Add(title);
        columns.Children.Add(control);
        var row = new Border { BorderBrush = Rule, BorderThickness = grouped ? new Thickness(0, 1, 0, 0) : new Thickness(1),
            CornerRadius = new CornerRadius(grouped ? 0 : 8), Background = grouped ? Brushes.Transparent : Surface,
            Margin = new Thickness(0, 0, 0, grouped ? 0 : 5),
            MinHeight = grouped ? 48 : 46, Padding = new Thickness(14, 7, 14, 7), Child = columns };
        row.SetBinding(UIElement.VisibilityProperty, new System.Windows.Data.Binding(nameof(UIElement.Visibility)) { Source = title });
        return row;
    }

    public static StackPanel Group(Panel page, string title)
    {
        var group = new StackPanel();
        group.Children.Add(new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold,
            Foreground = Muted, Margin = new Thickness(14, 10, 14, 9) });
        page.Children.Add(new Border { BorderBrush = Rule, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
            Background = Surface, Margin = new Thickness(0, 0, 0, 12), Child = group });
        return group;
    }

    public static Brush Brush(string value)
    {
        var result = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        result.Freeze();
        return result;
    }

    public static Border Choices(int selected, System.Action<int> choose, params object[] labels)
    {
        var group = new UniformGrid { Rows = 1 };
        for (int i = 0; i < labels.Length; i++)
        {
            int index = i;
            var button = new RadioButton { Content = labels[i], IsChecked = i == selected,
                HorizontalContentAlignment = HorizontalAlignment.Center };
            button.SetResourceReference(FrameworkElement.StyleProperty, "SettingsChoice");
            button.Checked += (_, _) => choose(index);
            group.Children.Add(button);
        }
        return new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(3),
            Background = Surface, Child = group };
    }

    public static void SelectChoice(Border choices, int index) =>
        ((RadioButton)((UniformGrid)choices.Child).Children[index]).IsChecked = true;

    public static Button ResetButton(System.Action reset)
    {
        var button = new Button { Content = "恢复默认", Background = Brushes.Transparent, Foreground = Muted,
            BorderThickness = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Right,
            Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 0, 0, 4) };
        button.Click += (_, _) => reset();
        return button;
    }
}
