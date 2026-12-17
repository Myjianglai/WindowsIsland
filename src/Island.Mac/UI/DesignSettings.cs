using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Island.Core;

namespace Island.Mac;

internal sealed partial class IslandWindow : IDesignRows
{
    private int _themeSection, _actionSection;
    private bool _moreThemes, _pageModes;
    private bool? _editLight;
    private string? _presetName;
    private bool SystemLight => Application.Current?.PlatformSettings?.GetColorValues().ThemeVariant == Avalonia.Platform.PlatformThemeVariant.Light;
    private IslandDesign CurrentDesign => _prefs.Design ?? new IslandDesign
    {
        Mode = _prefs.Light || _prefs.Skin is "奶油" or "浅色" ? "浅色" : "深色",
        Material = _prefs.Material == "透明" ? "清透" : _prefs.Material,
        Opacity = _prefs.Transparency
    };
    private IslandInteraction Interaction => _prefs.Interaction ?? new IslandInteraction
    {
        Trigger = _prefs.HoverSeconds == 0 ? "点击" : "鼠标悬停",
        HoverDelay = _prefs.HoverSeconds * 1000,
        Collapse = _prefs.CollapseOnBlur ? "点击岛外" : "手动收起",
        Wheel = _prefs.WheelPages,
        Start = _prefs.StartPage == null ? "上次停留的页面" : "指定页面",
        Fixed = _prefs.StartPage ?? "首页"
    };
    private void RefreshDesignEditor()
    {
        var offset = _settingsScroll?.Offset ?? default;
        RenderSettings(_settingsSection);
        Dispatcher.UIThread.Post(() => { if (_settingsScroll != null) _settingsScroll.Offset = offset; }, DispatcherPriority.Loaded);
    }
    private void SetDesign(IslandDesign d)
    {
        var light = d.IsLight(SystemLight, "settings");
        _prefs = _prefs with
        {
            Design = d,
            Light = light,
            Skin = light ? "浅色" : "经典黑",
            Transparency = d.Opacity,
            Material = d.Material == "纯色" ? "纯色" : "磨砂",
            Accent = d.Palette(light).Accent
        };
        SavePreferences();
    }
    private void SetBehavior(IslandInteraction options)
    {
        _prefs = _prefs with { Interaction = options, WheelPages = options.Wheel, CollapseOnBlur = options.Collapse == "点击岛外" };
        UpdateCollapseButton();
        SavePreferences();
    }
    private void DesignSettings(bool theme)
    {
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };
        var names = theme ? DesignEditor.Look : DesignEditor.Behavior;
        foreach (var name in names)
        {
            int index = Array.IndexOf(names, name);
            void Choose() { if (theme) _themeSection = index; else _actionSection = index; RenderSettings(_settingsSection); }
            var tab = Flat(name, Choose);
            tab.Margin = new Thickness(0);
            tab.CornerRadius = new CornerRadius(7);
            if (index == (theme ? _themeSection : _actionSection)) Resource(tab, Avalonia.Controls.Button.BackgroundProperty, "SettingsSelection");
            tabs.Children.Add(tab);
        }
        var strip = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(3), Child = tabs, HorizontalAlignment = HorizontalAlignment.Left };
        Resource(strip, Border.BackgroundProperty, "SettingsSurface");
        _settingsBody.Children.Add(strip);
        if (!theme)
        {
            DesignEditor.Actions(this, () => Interaction, SetBehavior, _actionSection, Modules.Select(item => item.Name).ToArray(), _pageModes);
            if (_actionSection == 0) AddSettingsRow("按页面单独设置", Flat(_pageModes ? "收起" : $"已设置 {Interaction.PageModes.Count} 页  ›", () => { _pageModes = !_pageModes; RefreshDesignEditor(); }));
            _settingsBody.Children.Add(Flat("恢复默认", () => { SetBehavior(new()); RefreshDesignEditor(); }));
            return;
        }
        var design = CurrentDesign;
        bool light = _editLight ?? design.IsLight(SystemLight, "settings");
        var palette = design.Palette(light);
        var preview = Text($"●   {DateTime.Now:HH:mm}    ·    {design.Name}", 14);
        preview.Foreground = SolidColorBrush.Parse(palette.Ink);
        _settingsBody.Children.Add(new Border
        {
            Child = preview,
            HorizontalAlignment = HorizontalAlignment.Center,
            Background = new SolidColorBrush(Color.Parse(palette.Background), design.Opacity / 100d),
            Padding = new Thickness(42, 16),
            Margin = new Thickness(0, 12),
            CornerRadius = new CornerRadius(design.Radius),
            Opacity = design.WholeOpacity / 100d
        });
        if (_themeSection == 1) DesignEditor.Style(this, () => CurrentDesign, SetDesign);
        else
        {
            DesignEditor.Theme(this, () => CurrentDesign, SetDesign, light, false);
            SettingsSection("内置主题");
            var cards = new Avalonia.Controls.Primitives.UniformGrid { Columns = 4 };
            foreach (var themeItem in IslandDesign.Themes.Take(_moreThemes ? 12 : 8))
            {
                var p = themeItem.Palette(light);
                var btn = Flat("", () =>
                {
                    SetDesign(themeItem with
                    {
                        Mode = design.Mode,
                        DarkPanel = design.DarkPanel,
                        DarkWindows = design.DarkWindows,
                        DarkCompact = design.DarkCompact
                    }); _presetName = themeItem.Name; RefreshDesignEditor();
                });
                var desk = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), Height = 62 };
                var right = new Border { Background = SolidColorBrush.Parse(themeItem.Light.Background) };
                Grid.SetColumn(right, 1);
                desk.Children.Add(new Border { Background = SolidColorBrush.Parse(themeItem.Light.Accent) });
                desk.Children.Add(right);
                var island = new Border
                {
                    Background = SolidColorBrush.Parse(p.Background),
                    Width = 88,
                    Height = 40,
                    CornerRadius = new CornerRadius(Math.Min(themeItem.Radius, 12)),
                    Child = new StackPanel
                    {
                        Margin = new Thickness(12, 7),
                        Spacing = 5,
                        Children ={new Border{Width=6,Height=6,HorizontalAlignment=HorizontalAlignment.Left,CornerRadius=new CornerRadius(3),Background=SolidColorBrush.Parse(p.Glow)},
                        new Border{Height=3,Background=SolidColorBrush.Parse(p.Ink),Opacity=.7},
                        new Border{Height=3,Width=36,HorizontalAlignment=HorizontalAlignment.Left,Background=SolidColorBrush.Parse(p.Ink),Opacity=.4}}
                    }
                };
                Grid.SetColumnSpan(island, 2); desk.Children.Add(island);
                btn.Content = new StackPanel
                {
                    Spacing = 6,
                    Children ={new Border{CornerRadius=new CornerRadius(7),ClipToBounds=true,Child=desk},
                    new TextBlock{Text=themeItem.Name,HorizontalAlignment=HorizontalAlignment.Center}}
                };
                btn.HorizontalAlignment = HorizontalAlignment.Stretch;
                btn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                btn.Padding = new Thickness(5);
                if (themeItem.Name == design.Name) Resource(btn, Avalonia.Controls.Button.BackgroundProperty, "SettingsSelection");
                cards.Children.Add(btn);
            }
            _settingsBody.Children.Add(cards);
            if (_moreThemes) _settingsBody.Children.Add(Row(IslandDesign.Materials.Skip(1).Select(mat => Flat("玻璃 · " + mat, () => { SetDesign(CurrentDesign with { Material = mat }); RefreshDesignEditor(); })).ToArray()));
            _settingsBody.Children.Add(Flat(_moreThemes ? "收起" : "再看 9 套", () => { _moreThemes = !_moreThemes; RefreshDesignEditor(); }));
            DesignPresets();
            SettingsSection("颜色");
            AddSettingsRow("调整哪一套", Row(Flat("深色", () => { _editLight = false; RefreshDesignEditor(); }), Flat("浅色", () => { _editLight = true; RefreshDesignEditor(); }),
                Flat("重置此套", () => { SetDesign(CurrentDesign.SetPalette(light, new IslandDesign().Palette(light))); RefreshDesignEditor(); })));
            DesignEditor.Theme(this, () => CurrentDesign, SetDesign, light, true);
        }
        _settingsBody.Children.Add(Flat("恢复默认", () => { SetDesign(new()); _editLight = null; RefreshDesignEditor(); }));
    }
    private void DesignPresets()
    {
        SettingsSection("我的预设");
        var name = new TextBox { Text = _presetName ?? CurrentDesign.Name, Watermark = "预设名称", Width = 135, MaxLength = 40 };
        name.TextChanged += (_, _) => _presetName = name.Text;
        var saved = _prefs.Presets ?? [];
        void Store(IslandDesign[] items) { _prefs = _prefs with { Presets = items }; SavePreferences(); RefreshDesignEditor(); }
        async Task Export(IslandDesign item)
        {
            var file = await _settingsWindow!.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { SuggestedFileName = "Island-theme.json" });
            if (file?.TryGetLocalPath() is { } path) await File.WriteAllTextAsync(path, DesignEditor.Export(item));
        }
        AddSettingsRow("保存当前外观", Row(name, Flat("保存", () =>
        {
            if (string.IsNullOrWhiteSpace(name.Text)) { SettingsFeedback("请输入名称"); return; }
            Store(saved.Where(d => d.Name != name.Text).Append(CurrentDesign with { Name = name.Text }).ToArray());
        }), ActionButton("导入", async () =>
        {
            var selection = await _settingsWindow!.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions());
            if (selection.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
            var item = DesignEditor.Import(await File.ReadAllTextAsync(path));
            SetDesign(item); _presetName = item.Name; RefreshDesignEditor();
        }), ActionButton("导出", () => Export(CurrentDesign))));
        foreach (var item in saved)
            AddSettingsRow(item.Name, Row(Flat("应用", () => { SetDesign(item); _presetName = item.Name; RefreshDesignEditor(); }),
                Flat("重命名", () => { if (!string.IsNullOrWhiteSpace(name.Text) && !saved.Any(d => d.Name == name.Text)) Store(saved.Select(d => d == item ? d with { Name = name.Text } : d).ToArray()); else SettingsFeedback("请在上方填写新名称"); }),
                ActionButton("导出", () => Export(item)), Flat("删除", () => Store(saved.Where(d => d != item).ToArray()))));
    }
    void IDesignRows.Section(string label) => SettingsSection(label);
    void IDesignRows.Note(string text) => AddSettingsNote(text);
    void IDesignRows.Pick(string label, string current, string[] choices, Action<string> set)
    {
        void Pick(string v) { set(v); if (label == "深浅模式") _editLight = null; RefreshDesignEditor(); }
        if (choices.Length <= 3) AddSettingsRow(label, Row(choices.Select(c => c == current ? Primary(c, () => Pick(c)) : Flat(c, () => Pick(c))).ToArray()));
        else AddSettingsChoice(label, choices, current, Pick);
    }
    void IDesignRows.Toggle(string label, bool current, Action<bool> set) => AddSettingsToggle(label, current, v => { set(v); RefreshDesignEditor(); });
    void IDesignRows.Number(string label, int current, int min, int max, Action<int> set)
    {
        var slider = AddSettingsSlider(label, min, max, current, set);
        if (slider.Parent is StackPanel panel) panel.Children.Add(Flat("↺", () => slider.Value = DesignEditor.DefaultNumber(label.Split('（')[0], min, max)));
    }
    void IDesignRows.Entry(string label, string text, Action<string> set)
    {
        var input = new TextBox { Text = text, Width = 230 };
        AddSettingsRow(label, Row(input, Flat("保存", () => set(input.Text ?? ""))));
    }
    void IDesignRows.Color(string label, string hex, Action<string> set)
    {
        var input = new TextBox { Text = hex, Width = 100, MaxLength = 7 };
        AddSettingsRow(label, Row(new Border { Background = SolidColorBrush.Parse(hex), Height = 20, Width = 20, CornerRadius = new CornerRadius(10) }, input,
            Flat("应用", () => { if (IslandPalette.Valid(input.Text)) { set(input.Text!); RefreshDesignEditor(); } else SettingsFeedback("请输入 #RRGGBB 颜色"); })));
    }
    void IDesignRows.Source(string label, bool enabled, Action<bool> set, Action<int> move)
    {
        var toggle = new ToggleSwitch { IsChecked = enabled, OnContent = null, OffContent = null };
        toggle.IsCheckedChanged += (_, _) => set(toggle.IsChecked == true);
        AddSettingsRow(label, Row(toggle, Flat("↑", () => { move(-1); RefreshDesignEditor(); }), Flat("↓", () => { move(1); RefreshDesignEditor(); })));
    }
}
