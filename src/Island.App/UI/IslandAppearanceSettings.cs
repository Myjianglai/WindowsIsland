using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

using Island.App.Persistence;

namespace Island.App.UI;

internal sealed class IslandAppearanceSettings : StackPanel
{
    public IslandPreferences Value { get; private set; }

    public IslandAppearanceSettings(IslandPreferences settings, Action changed)
    {
        Value = settings;
        Action? refreshSwatches = null;
        Action? refreshPresets = null;
        var preview = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, -8, 8) };
        preview.Children.Add(Preview("收起预览", false));
        var expanded = Preview("展开预览", true);
        preview.Children.Add(expanded);
        Children.Add(preview);

        void Update(IslandPreferences value)
        {
            Value = value;
            RefreshPreview();
            changed();
        }

        void RefreshPreview()
        {
            IslandTheme.Apply(preview.Resources, Value);
            ((Border)expanded.Child).CornerRadius = new CornerRadius(Value.ExpandedRadius);
            refreshSwatches?.Invoke();
            refreshPresets?.Invoke();
        }
        RefreshPreview();

        SettingsRows.Section(this, "一键配色");
        var presets = new UniformGrid { Columns = 4, Margin = new Thickness(0, 8, -8, 0) };
        presets.SizeChanged += (_, e) => presets.Columns = e.NewSize.Width >= 760 ? 4 : e.NewSize.Width >= 540 ? 3 : 2;
        Children.Add(presets);

        SettingsRows.Section(this, "主题");
        IslandSkin[] skins = [IslandSkin.Dark, IslandSkin.Light, IslandSkin.Cream, IslandSkin.System];
        var theme = SettingsRows.Choices(Array.IndexOf(skins, Value.Skin), index => Update(Value with { Skin = skins[index] }),
            "深色", "浅色", "暖白", "跟随 Windows");
        theme.Margin = new Thickness(0, 8, 0, 0);
        Children.Add(theme);

        SettingsRows.Section(this, "颜色");
        AddColor("岛体背景", IslandTheme.BackgroundColor, (value, hex) => value with { IslandBackground = hex });
        AddColor("岛上文字", IslandTheme.Ink, (value, hex) => value with { IslandText = hex });
        AddColor("强调色", IslandTheme.Accent, (value, hex) => value with { IslandAccent = hex });

        SettingsRows.Section(this, "样式");
        var opacity = AppearanceSettings.Number(this, "背景不透明度", 55, 100, Value.IslandOpacity, "%");
        var radius = AppearanceSettings.Number(this, "展开面板圆角", 0, 32, Value.ExpandedRadius, " DIP");
        opacity.ValueChanged += (_, _) => Update(Value with { IslandOpacity = (int)opacity.Value });
        radius.ValueChanged += (_, _) => Update(Value with { ExpandedRadius = (int)radius.Value });

        (string Name, string Caption, IslandSkin? Skin, IslandMaterial Material, int Opacity)[] options =
        [
            ("经典黑", "深色 · 不透明", IslandSkin.Dark, IslandMaterial.Solid, 100),
            ("灰白", "浅色 · 不透明", IslandSkin.Light, IslandMaterial.Solid, 100),
            ("冷白磨砂", "浅色 · 86% 不透明", IslandSkin.Light, IslandMaterial.Frosted, 86),
            ("暖白磨砂", "暖色 · 90% 不透明", IslandSkin.Cream, IslandMaterial.Frosted, 90),
            ("清透玻璃", "淡蓝高光", null, IslandMaterial.ClearGlass, 58),
            ("蓝调玻璃", "蓝色渐变", null, IslandMaterial.TintedGlass, 72),
            ("流彩玻璃", "蓝绿渐变", null, IslandMaterial.Iridescent, 82),
            ("烟灰玻璃", "深灰高光", null, IslandMaterial.SmokyGlass, 81),
            ("石板", "低透灰调", null, IslandMaterial.Slate, 94)
        ];
        foreach (var option in options)
        {
            IslandPreferences WithPreset(IslandPreferences current) => current with
            {
                Skin = option.Skin ?? current.Skin, Material = option.Material, IslandOpacity = option.Opacity,
                IslandBackground = option.Skin is null ? current.IslandBackground : null,
                IslandText = option.Skin is null ? current.IslandText : null,
                IslandAccent = option.Skin is null ? current.IslandAccent : null
            };
            var sample = Preview("Aa", false);
            sample.MinHeight = 57;
            sample.Margin = new Thickness(0);
            var caption = new TextBlock { Text = option.Caption, Foreground = SettingsRows.Muted, TextWrapping = TextWrapping.Wrap };
            var button = new Button
            {
                Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(8), Background = SettingsRows.Surface,
                Content = new StackPanel { Children = { sample,
                    new TextBlock { Text = option.Name, Margin = new Thickness(0, 6, 0, 3), FontWeight = FontWeights.SemiBold },
                    caption } }
            };
            button.SetResourceReference(StyleProperty, "SettingsCard");
            System.Windows.Automation.AutomationProperties.SetName(button, option.Name);
            button.Click += (_, _) =>
            {
                var selection = WithPreset(Value);
                SettingsRows.SelectChoice(theme, Array.IndexOf(skins, selection.Skin));
                opacity.Value = selection.IslandOpacity;
                Update(selection);
            };
            refreshPresets += () =>
            {
                var selection = WithPreset(Value);
                IslandTheme.Apply(sample.Resources, selection);
                button.BorderBrush = selection == Value ? SettingsRows.Accent : SettingsRows.Rule;
                button.ToolTip = selection == Value ? "当前配色" : option.Caption;
            };
            presets.Children.Add(button);
        }
        refreshPresets?.Invoke();

        Children.Insert(0, SettingsRows.ResetButton(() =>
        {
            SettingsRows.SelectChoice(theme, 0);
            opacity.Value = 100;
            radius.Value = 23;
            Update(Value with { Skin = IslandSkin.Dark, Material = IslandMaterial.Solid,
                IslandBackground = null, IslandText = null, IslandAccent = null });
        }));

        void AddColor(string caption, string key, Func<IslandPreferences, string?, IslandPreferences> apply)
        {
            var swatch = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(7),
                Margin = new Thickness(0, 0, 7, 0) };
            var hexText = new TextBlock();
            void RefreshColor()
            {
                var color = ((SolidColorBrush)preview.Resources[key]).Color;
                hexText.Text = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
                swatch.Background = new SolidColorBrush(color);
            }
            refreshSwatches += RefreshColor;
            RefreshColor();
            var picker = new Button { Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { swatch, hexText } },
                Margin = new Thickness(0, 0, 6, 0) };
            picker.Click += (_, _) =>
            {
                var current = ((SolidColorBrush)preview.Resources[key]).Color;
                AppearanceColorPicker.Open(picker, current, hex => Update(apply(Value, hex)));
            };
            var reset = new Button { Content = "默认" };
            reset.Click += (_, _) => Update(apply(Value, null));
            var controls = new StackPanel { Orientation = Orientation.Horizontal, Children = { picker, reset } };
            System.Windows.Automation.AutomationProperties.SetName(picker, caption);
            System.Windows.Automation.AutomationProperties.SetName(reset, "恢复" + caption);
            Children.Add(SettingsRows.Row(caption, controls));
        }
    }

    private static Border Preview(string caption, bool expanded)
    {
        var title = new TextBlock { Text = caption, FontWeight = FontWeights.SemiBold };
        title.SetResourceReference(TextBlock.ForegroundProperty, IslandTheme.Ink);
        var icon = SettingsRows.Icon("\uE8A9");
        icon.SetResourceReference(TextBlock.ForegroundProperty, IslandTheme.Accent);
        var content = new StackPanel { Children =
        {
            new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, title } }
        } };
        if (expanded)
        {
            var sample = new TextBlock { Text = "AI 会话   ·   待办   ·   消息", Margin = new Thickness(0, 12, 0, 0),
                TextWrapping = TextWrapping.Wrap };
            sample.SetResourceReference(TextBlock.ForegroundProperty, IslandTheme.Ink);
            content.Children.Add(sample);
        }
        var island = new Border { Padding = new Thickness(12), CornerRadius = new CornerRadius(18),
            BorderThickness = new Thickness(1), Child = content, VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = expanded ? HorizontalAlignment.Stretch : HorizontalAlignment.Center };
        island.SetResourceReference(Border.BackgroundProperty, IslandTheme.Surface);
        island.SetResourceReference(Border.BorderBrushProperty, IslandTheme.Edge);
        return new Border { MinHeight = 108, Padding = new Thickness(10), Margin = new Thickness(0, 0, 8, 0),
            CornerRadius = new CornerRadius(10), Child = island, Background = new LinearGradientBrush(
                Color.FromRgb(72, 94, 123), Color.FromRgb(91, 68, 104), 25) };
    }
}
