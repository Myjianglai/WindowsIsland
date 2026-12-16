using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Island.App.Persistence;
using Island.Core;

namespace Island.App.UI;

internal sealed class IslandAppearanceSettings : StackPanel, IDesignRows
{
    public IslandPreferences Value { get; private set; }
    public StackPanel Actions { get; } = new();
    private readonly Action _changed;
    private StackPanel _body = null!;
    private readonly Border _preview = new()
    {
        Margin = new Thickness(0, 14, 0, 0),
        Padding = new Thickness(16),
        Background = SettingsRows.Field,
        CornerRadius = new CornerRadius(14)
    };
    private IslandDesign _look;
    private IslandInteraction _behavior;
    private bool _light, _more, _overrides, _behaviorPage;
    private int _themeTab, _actionTab;
    private readonly TextBox _presetName = new() { Width = 160, MaxLength = 40, ToolTip = "预设名称" };
    private readonly TextBlock _notice = new() { Foreground = SettingsRows.Accent, TextWrapping = TextWrapping.Wrap };

    public IslandAppearanceSettings(IslandPreferences settings, Action changed)
    {
        Value = settings;
        _changed = changed;
        _light = IslandTheme.ResolveSkin(settings.Skin) != IslandSkin.Dark;
        var legacy = new IslandDesign
        {
            Mode = settings.Skin == IslandSkin.System ? "跟随系统" : _light ? "浅色" : "深色",
            Radius = settings.ExpandedRadius,
            Opacity = settings.IslandOpacity,
            Material = settings.Material switch
            {
                IslandMaterial.Solid => "纯色",
                IslandMaterial.Frosted => "磨砂",
                IslandMaterial.Iridescent => "流光",
                IslandMaterial.ClearGlass => "清透",
                IslandMaterial.TintedGlass => "染色",
                _ => "云母"
            }
        };
        var p = legacy.Palette(_light);
        _look = settings.Design ?? legacy.SetPalette(_light, p with
        {
            Background = settings.IslandBackground ?? (settings.Skin == IslandSkin.Cream ? "#FFFAEF" : p.Background),
            Text = settings.IslandText ?? p.Text,
            AutoText = settings.IslandText == null,
            Accent = settings.IslandAccent ?? p.Accent
        });
        _behavior = settings.Interaction ?? new IslandInteraction
        {
            Start = settings.ExpandPage == null ? "首页" : "指定页面",
            Fixed = GeneralSettings.PageLabel(settings.ExpandPage ?? IslandPage.Home),
            Animation = new[] { "弹性", "平滑", "快速", "Q 弹", "无动画" }[(int)settings.Motion]
        };
        _presetName.Text = _look.Name;
        BuildTheme();
        BuildActions();
    }

    private static StackPanel Row(params UIElement[] controls)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var control in controls) row.Children.Add(control);
        return row;
    }
    private static Button Link(string text, Action click)
    {
        var btn = new Button
        {
            Content = text,
            Foreground = SettingsRows.Accent,
            Background = SettingsRows.Field,
            Padding = new Thickness(10, 6, 10, 6),
            Margin = new Thickness(4, 0, 0, 0),
            BorderThickness = new Thickness(0)
        };
        btn.SetResourceReference(StyleProperty, "DesignCard");
        btn.BorderBrush = Brushes.Transparent;
        btn.Click += (_, _) => click();
        return btn;
    }

    private void SetLook(IslandDesign next)
    {
        _look = next;
        var skin = next.Mode switch { "跟随系统" => IslandSkin.System, "浅色" => IslandSkin.Light, _ => IslandSkin.Dark };
        var palette = next.Palette(IslandTheme.ResolveSkin(skin) == IslandSkin.Light);
        Value = Value with
        {
            Design = next,
            Skin = skin,
            IslandBackground = palette.Background,
            IslandText = palette.Ink,
            IslandAccent = palette.Accent,
            IslandOpacity = next.Opacity,
            ExpandedRadius = next.Radius,
            Material = IslandTheme.MaterialFor(next.Material)
        };
        Preview();
        _changed();
    }
    private void SetActions(IslandInteraction next)
    {
        _behavior = next;
        Value = Value with { Interaction = next };
        _changed();
    }
    private void Preview()
    {
        var p = _look.Palette(_light);
        var sample = new Border { Opacity = _look.WholeOpacity / 100d, Width = 330, Padding = new Thickness(18, 10, 18, 10), CornerRadius = new CornerRadius(_look.Radius) };
        IslandTheme.Apply(sample.Resources, Value with { Design = _look with { Mode = _light ? "浅色" : "深色", DarkPanel = false } }, "panel");
        sample.SetResourceReference(Border.BackgroundProperty, IslandTheme.Surface);
        sample.SetResourceReference(Border.BorderBrushProperty, IslandTheme.Edge);
        sample.BorderThickness = new Thickness(_look.Rim ? _look.RimWidth : 0);
        var title = ExpandedTabs.Label("  " + DateTime.Now.ToString("HH:mm") + "    ·    " + _look.Name, 14);
        title.FontWeight = FontWeights.SemiBold;
        var dot = new TextBlock { Text = "●", Foreground = SettingsRows.Brush(p.Glow) };
        var caption = new TextBlock { Text = "今日待办     日程与会议", Foreground = SettingsRows.Brush(p.Task), Margin = new Thickness(0, 7, 0, 0) };
        sample.Child = new StackPanel { Children = { Row(dot, title), caption } };
        _preview.Child = sample;
    }
    internal void SetOffset(double offset)
    {
        Panel.SetZIndex(_preview, 2);
        _preview.RenderTransform = new TranslateTransform(0, Math.Max(0, offset - 52));
    }
    private void BuildTheme()
    {
        _behaviorPage = false;
        Children.Clear();
        Children.Add(Tabs(_themeTab, i => { _themeTab = i; BuildTheme(); }, DesignEditor.Look));
        Children.Add(_preview);
        Preview();
        _body = new StackPanel();
        _sections = _body;
        Children.Add(_body);
        if (_themeTab == 1) DesignEditor.Style(this, () => _look, SetLook);
        else
        {
            DesignEditor.Theme(this, () => _look, SetLook, false, false);
            Section("内置主题");
            var cards = new UniformGrid { Columns = 4, Margin = new Thickness(-4, 10, -4, 4) };
            cards.SizeChanged += (_, e) => cards.Columns = e.NewSize.Width >= 665 ? 4 : e.NewSize.Width >= 480 ? 3 : 2;
            _body.Children.Add(cards);
            foreach (var theme in IslandDesign.Themes.Take(_more ? 12 : 8))
                cards.Children.Add(ThemeCard(theme, theme.Name, () =>
                {
                    _presetName.Text = theme.Name; SetLook(theme with
                    {
                        Mode = _look.Mode,
                        DarkCompact = _look.DarkCompact,
                        DarkPanel = _look.DarkPanel,
                        DarkWindows = _look.DarkWindows
                    }); BuildTheme();
                }));
            if (_more) foreach (var glass in IslandDesign.Materials.Skip(1))
                cards.Children.Add(ThemeCard(_look with { Material = glass }, "玻璃 · " + glass, () => { SetLook(_look with { Material = glass }); BuildTheme(); }));
            var more = Link(_more ? "收起  ⌃" : "再看 9 套  ⌄", () => { _more = !_more; BuildTheme(); });
            more.HorizontalAlignment = HorizontalAlignment.Center; more.Background = Brushes.Transparent; more.Margin = new Thickness(0, 0, 0, 6);
            _body.Children.Add(more);
            Presets();
            Section("颜色");
            AddRow("调整哪一套", Row(SettingsRows.Choices(_light ? 1 : 0, i => { _light = i == 1; BuildTheme(); }, "深色", "浅色"),
                Link("重置此套", () => { SetLook(_look.SetPalette(_light, new IslandDesign().Palette(_light))); BuildTheme(); })));
            DesignEditor.Theme(this, () => _look, SetLook, _light, true);
        }
        _sections.Children.Add(SettingsRows.ResetButton(() => { _light = false; SetLook(new()); BuildTheme(); }));
    }
    private Button ThemeCard(IslandDesign theme, string label, Action select)
    {
        var palette = theme.Palette(_light);
        var desk = new LinearGradientBrush { StartPoint = new Point(0, .25), EndPoint = new Point(1, .75) };
        var a = ((SolidColorBrush)SettingsRows.Brush(theme.Dark.Accent)).Color;
        var b = ((SolidColorBrush)SettingsRows.Brush(theme.Light.Background)).Color;
        desk.GradientStops.Add(new GradientStop(System.Windows.Media.Color.FromRgb((byte)(a.R * .45), (byte)(a.G * .49), (byte)(a.B * .6)), .499));
        desk.GradientStops.Add(new GradientStop(b, .501));
        var glyph = new StackPanel();
        glyph.Children.Add(new Border
        {
            Width = 6,
            Height = 6,
            CornerRadius = new CornerRadius(3),
            HorizontalAlignment = HorizontalAlignment.Left,
            Background = SettingsRows.Brush(palette.Glow),
            Margin = new Thickness(0, 0, 0, 6)
        });
        foreach (int width in new[] { 72, 44 })
            glyph.Children.Add(new Border
            {
                Width = width,
                Height = 3,
                Margin = new Thickness(0, 0, 0, 5),
                HorizontalAlignment = HorizontalAlignment.Left,
                CornerRadius = new CornerRadius(2),
                Background = SettingsRows.Brush(palette.Ink),
                Opacity = width == 72 ? .72 : .38
            });
        var shell = new Border
        {
            Width = 96,
            Height = 44,
            Padding = new Thickness(11, 8, 10, 6),
            CornerRadius = new CornerRadius(Math.Min(14, theme.Radius * .55)),
            Child = glyph,
            Background = SettingsRows.Brush(palette.Background),
            Opacity = theme.Material == "纯色" ? 1 : .78,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 9, ShadowDepth = 2, Opacity = .28 }
        };
        var art = new Border { Background = desk, Height = 64, CornerRadius = new CornerRadius(7), Child = shell };
        var selected = label == _look.Name;
        var text = new TextBlock
        {
            Text = (selected ? "✓  " : "") + label,
            FontSize = 13,
            Foreground = selected ? SettingsRows.Accent : SettingsRows.Ink,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 7, 0, 1)
        };
        var btn = Link("", select);
        btn.Content = new StackPanel { Children = { art, text } };
        btn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        btn.Margin = new Thickness(4); btn.Padding = new Thickness(5);
        btn.BorderBrush = selected ? SettingsRows.Accent : Brushes.Transparent;
        btn.Background = selected ? SettingsRows.Selection : Brushes.Transparent;
        btn.ToolTip = $"{theme.Material} · {theme.Font} · {theme.Opacity}%";
        System.Windows.Automation.AutomationProperties.SetName(btn, label);
        return btn;
    }
    private void Presets()
    {
        Section("我的预设");
        if (_presetName.Parent is Panel old) old.Children.Remove(_presetName);
        if (_notice.Parent is Panel previous) previous.Children.Remove(_notice);
        void Run(Action action)
        {
            try { _notice.Text = ""; action(); }
            catch (Exception ex) { _notice.Text = ex.Message; }
        }
        void Update(IslandDesign[] themes)
        {
            Value = Value with { Presets = themes };
            _changed(); BuildTheme();
        }
        void Export(IslandDesign d) => Run(() =>
        {
            var file = new Microsoft.Win32.SaveFileDialog { Filter = "岛主题 (*.json)|*.json", FileName = "Island-theme.json" };
            if (file.ShowDialog() == true) File.WriteAllText(file.FileName, DesignEditor.Export(d));
        });
        AddRow("保存当前外观", Row(_presetName, Link("保存", () => Run(() =>
        {
            var name = _presetName.Text.Trim();
            if (name.Length == 0) throw new ArgumentException("请输入名称");
            Update(Value.Presets.Where(x => x.Name != name).Append(_look with { Name = name }).ToArray());
        })), Link("导入", () => Run(() =>
        {
            var file = new Microsoft.Win32.OpenFileDialog { Filter = "岛主题 (*.json)|*.json" };
            if (file.ShowDialog() != true) return;
            var d = DesignEditor.Import(File.ReadAllText(file.FileName));
            SetLook(d); _presetName.Text = d.Name; BuildTheme();
        })), Link("导出", () => Export(_look))));
        _body.Children.Add(_notice);
        foreach (var d in Value.Presets)
            _body.Children.Add(SettingsRows.Row(d.Name, Row(Link("应用", () => { SetLook(d); _presetName.Text = d.Name; BuildTheme(); }),
                Link("重命名", () => { var name = _presetName.Text.Trim(); if (name != "" && !Value.Presets.Any(x => x.Name == name)) Update(Value.Presets.Select(x => x == d ? x with { Name = name } : x).ToArray()); else _notice.Text = "请先在上方填写新名称"; }),
                Link("导出", () => Export(d)), Link("删除", () => Update(Value.Presets.Where(x => x != d).ToArray())))));
    }
    private readonly StackPanel _windowsRows = new();
    internal void WindowsOption(string label, FrameworkElement control)
    {
        var row = SettingsRows.Row(label, control, true);
        row.MinHeight = 52;
        if (_windowsRows.Children.Count == 0) row.BorderThickness = new Thickness(0);
        _windowsRows.Children.Add(row);
    }

    private void BuildActions()
    {
        _behaviorPage = true;
        Actions.Children.Clear();
        Actions.Children.Add(Tabs(_actionTab, i => { _actionTab = i; BuildActions(); }, DesignEditor.Behavior));
        _body = new StackPanel();
        _sections = _body;
        Actions.Children.Add(_body);
        DesignEditor.Actions(this, () => _behavior, SetActions, _actionTab, Enum.GetValues<IslandPage>().Select(GeneralSettings.PageLabel).ToArray(), _overrides);

        if (_actionTab == 3)
        {
            Section("Windows 窗口行为");
            if (_windowsRows.Parent is Panel old) old.Children.Remove(_windowsRows);
            _body.Children.Add(_windowsRows);
        }
        _sections.Children.Add(SettingsRows.ResetButton(() => { SetActions(new()); BuildActions(); }));
    }
    private Action Refresh() => _behaviorPage ? BuildActions : BuildTheme;
    private StackPanel _sections = null!;
    private static Border Tabs(int index, Action<int> click, string[] labels)
    {
        var tabs = SettingsRows.Choices(index, click, labels);
        tabs.HorizontalAlignment = HorizontalAlignment.Left;
        tabs.Margin = new Thickness(0, 2, 0, 4);
        tabs.Background = SettingsRows.Field;
        return tabs;
    }
    public void Section(string label)
    {
        if (label == "页面切换")
        {
            var index = _overrides ? _body.Children.Count - Enum.GetValues<IslandPage>().Length : _body.Children.Count; AddRow("按页面单独设置", Link(_overrides ? "收起" : $"已设置 {_behavior.PageModes.Count} 页  ›", () => { _overrides = !_overrides; BuildActions(); }));
            if (_overrides) { var toggle = _body.Children[_body.Children.Count - 1]; _body.Children.Remove(toggle); _body.Children.Insert(Math.Max(0, index), toggle); }
        }
        _sections.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(4, 20, 0, 10),
            Foreground = SettingsRows.Ink
        });
        _body = new StackPanel();
        _sections.Children.Add(new Border
        {
            Background = SettingsRows.Surface,
            BorderBrush = SettingsRows.Rule,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(16, 2, 16, 2),
            Child = _body
        });
    }
    private void AddRow(string label, FrameworkElement control)
    {
        var row = SettingsRows.Row(label, control, true);
        row.Padding = new Thickness(0, 9, 0, 9);
        row.MinHeight = 52;
        if (_body.Children.Count == 0) row.BorderThickness = new Thickness(0);
        if (control is Border choice) choice.Background = SettingsRows.Field;
        _body.Children.Add(row);
    }
    public void Note(string text)
    {
        if (text.StartsWith("保持深色"))
        {
            var choices = new StackPanel { Orientation = Orientation.Horizontal };
            void Keep(string title, bool active, Action<bool> set)
            {
                var button = Link((active ? "✓  " : "") + title, () => { set(!active); BuildTheme(); });
                button.Foreground = active ? SettingsRows.Accent : SettingsRows.Muted;
                button.Background = active ? SettingsRows.Selection : SettingsRows.Field;
                choices.Children.Add(button);
            }
            Keep("收起的岛", _look.DarkCompact, x => SetLook(_look with { DarkCompact = x }));
            Keep("面板", _look.DarkPanel, x => SetLook(_look with { DarkPanel = x }));
            Keep("独立窗口", _look.DarkWindows, x => SetLook(_look with { DarkWindows = x }));
            choices.ToolTip = text;
            AddRow("保持深色", choices);
            return;
        }
        _body.Children.Add(new TextBlock { Text = text, Foreground = SettingsRows.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 13, 0, 6) });
    }
    private void MotionPicker(string current, string[] options, Action<string> set)
    {
        var island = new Border
        {
            Background = SettingsRows.Brush("#08090B"),
            CornerRadius = new CornerRadius(0, 0, 15, 15),
            Width = 94,
            Height = 23,
            VerticalAlignment = VerticalAlignment.Top,
            ClipToBounds = true
        };
        var lines = new StackPanel { Margin = new Thickness(20, 10, 20, 0) };
        foreach (var width in new[] { 54, 32 })
            lines.Children.Add(new Border
            {
                Width = width,
                Height = 3,
                CornerRadius = new CornerRadius(2),
                Background = width == 54 ? SettingsRows.Accent : SettingsRows.Muted,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 12)
            });
        island.Child = lines;
        void Replay(string name)
        {
            var timing = IslandWindow.MotionFor(_behavior with { Animation = name }, true);
            void Play(DependencyProperty property, double from, double to, int ms, double bounce)
            {
                if (ms == 0) { island.BeginAnimation(property, null); return; }
                var animation = IslandMotionTiming.Dimension(from, to, ms, bounce);
                animation.AutoReverse = true;
                island.BeginAnimation(property, animation);
            }
            Play(WidthProperty, 94, 222, timing.Width, timing.Rebound);
            Play(HeightProperty, 23, 62, timing.Height, timing.Rebound * .45);
        }
        var play = Link("▷  重播", () => Replay(current));
        play.HorizontalAlignment = HorizontalAlignment.Right;
        play.VerticalAlignment = VerticalAlignment.Bottom;
        play.Margin = new Thickness(8);
        var preview = new Grid { Height = 92, Children = { island, play } };
        _body.Children.Add(new TextBlock { Text = "动画曲线", Foreground = SettingsRows.Ink, Margin = new Thickness(0, 12, 0, 10) });
        _body.Children.Add(new Border { Background = SettingsRows.Field, CornerRadius = new CornerRadius(10), Child = preview });
        var strip = new WrapPanel { Margin = new Thickness(-4, 8, 0, 8) };
        foreach (var name in options)
        {
            var button = Link(name, () =>
            {
                current = name;
                set(name);
                foreach (Button item in strip.Children)
                {
                    bool active = Equals(item.Content, current);
                    item.Background = active ? SettingsRows.Selection : SettingsRows.Field;
                    item.Foreground = active ? SettingsRows.Accent : SettingsRows.Muted;
                }
                Replay(name);
            });
            button.Margin = new Thickness(4, 3, 0, 3);
            button.Background = current == name ? SettingsRows.Selection : SettingsRows.Field;
            button.Foreground = current == name ? SettingsRows.Accent : SettingsRows.Muted;
            button.MouseEnter += (_, _) => Replay(name);
            strip.Children.Add(button);
        }
        _body.Children.Add(strip);
    }

    public void Pick(string label, string current, string[] choices, Action<string> set)
    {
        var refresh = Refresh();
        if (label == "动画曲线")
        {
            MotionPicker(current, choices, set);
            return;
        }
        if (label is "露出样式" or "悬停效果")
        {
            var cards = new UniformGrid { Columns = 3, Margin = new Thickness(-3, 8, -3, 8) };
            foreach (var choice in choices)
            {
                bool lip = label == "露出样式";
                var island = new Border
                {
                    Width = lip ? 68 : 54,
                    Height = lip ? choice == "标准露边" ? 8 : choice == "极简细线" ? 4 : 2 : 15,
                    Background = choice == "贴边隐身" ? SettingsRows.Accent : SettingsRows.Brush("#090A0C"),
                    CornerRadius = new CornerRadius(0, 0, 8, 8),
                    VerticalAlignment = VerticalAlignment.Top,
                    RenderTransformOrigin = new Point(.5, 0)
                };
                if (choice == "贴边隐身") island.Width = 6;
                if (!lip)
                {
                    island.Width = 64; island.Height = 20;
                    island.Child = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Children ={new Border{Width=5,Height=5,CornerRadius=new CornerRadius(3),Background=SettingsRows.Accent},
                        new TextBlock{Text="  9:41",FontSize=10,VerticalAlignment=VerticalAlignment.Center,Foreground=Brushes.White}}
                    };
                }
                var desktop = new Grid();
                desktop.Children.Add(new Border { Background = SettingsRows.Brush("#30465B"), CornerRadius = new CornerRadius(7) });
                desktop.Children.Add(new Border { Height = 1, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(7, 0, 7, 0), Background = SettingsRows.Brush("#69839A") });
                desktop.Children.Add(island);
                var stage = new Border { Height = 52, CornerRadius = new CornerRadius(7), Child = desktop };
                var btn = Link("", () => { set(choice); refresh(); });
                btn.Content = new StackPanel
                {
                    Children ={stage,new TextBlock{Text=choice,HorizontalAlignment=HorizontalAlignment.Center,
                    Margin=new Thickness(0,6,0,1),Foreground=choice==current?SettingsRows.Accent:SettingsRows.Muted}}
                };
                btn.Margin = new Thickness(3); btn.Padding = new Thickness(6);
                btn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                btn.Background = current == choice ? SettingsRows.Selection : Brushes.Transparent;
                btn.BorderBrush = current == choice ? SettingsRows.Accent : Brushes.Transparent;
                System.Windows.Automation.AutomationProperties.SetName(btn, choice);
                btn.MouseEnter += (_, _) =>
                {
                    if (choice == "高亮") { island.BorderBrush = SettingsRows.Accent; island.BorderThickness = new Thickness(1); return; }
                    if (choice is "无动画" or "无" || !SystemParameters.ClientAreaAnimation) return;
                    var scale = new ScaleTransform(); island.RenderTransform = scale;
                    var timing = IslandWindow.MotionFor(_behavior, true);
                    if (timing.Width == 0) return;
                    var x = lip ? 1.22 : choice == "向下鼓起" ? 1 : label == "悬停效果" ? 1.13 : 1.64;
                    var y = lip ? 1.3 : label == "悬停效果" ? 1.22 : 2.15;
                    scale.ScaleX = x; scale.ScaleY = y;
                    scale.BeginAnimation(ScaleTransform.ScaleXProperty, IslandMotionTiming.Dimension(1, x, timing.Width, timing.Rebound / 60d));
                    scale.BeginAnimation(ScaleTransform.ScaleYProperty, IslandMotionTiming.Dimension(1, y, timing.Height, timing.Rebound / 40d));
                };
                btn.MouseLeave += (_, _) => { island.RenderTransform = Transform.Identity; island.BorderThickness = new Thickness(0); };
                cards.Children.Add(btn);
            }
            if (label == "悬停效果") Section(label);
            _body.Children.Add(cards);
        }
        else if (choices.Length <= 3)
            AddRow(label, SettingsRows.Choices(Math.Max(0, Array.IndexOf(choices, current)), i => { set(choices[i]); if (label == "深浅模式") _light = IslandTheme.ResolveSkin(Value.Skin) == IslandSkin.Light; refresh(); }, choices));
        else
        {
            var combo = new ComboBox { ItemsSource = choices, SelectedItem = current, MinWidth = 170 };
            combo.SelectionChanged += (_, _) => { if (combo.SelectedItem is string value) { set(value); refresh(); } };
            AddRow(label, combo);
        }
    }
    public void Toggle(string label, bool current, Action<bool> set)
    {
        var refresh = Refresh();
        if (label is "收起的岛" or "展开面板" or "独立窗口") return;
        var toggle = new CheckBox { IsChecked = current };
        toggle.Click += (_, _) => { set(toggle.IsChecked == true); refresh(); };
        AddRow(label, toggle);
    }
    public void Number(string label, int current, int min, int max, Action<int> set)
    {
        var unit = label.Contains("毫秒") ? " ms" : label.Contains("秒") ? " s" : label.Contains("%") ? "%" : "";
        var clean = label.Split('（')[0];
        var slider = new Slider { Minimum = min, Maximum = max, Value = current, Width = 180, TickFrequency = 1, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center };
        slider.SetResourceReference(StyleProperty, "DesignSlider");
        System.Windows.Automation.AutomationProperties.SetName(slider, label);
        string ValueText(int n) => n == 0 && label.StartsWith("继续") ? "关闭" : n == 0 && label.StartsWith("露出宽度") ? "原宽" : n + unit;
        var text = new TextBlock { Text = ValueText(current), FontSize = 12, Foreground = SettingsRows.Muted, HorizontalAlignment = HorizontalAlignment.Center };
        var value = new Border
        {
            BorderBrush = SettingsRows.Rule,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            MinWidth = 66,
            Padding = new Thickness(7, 3, 7, 3),
            Margin = new Thickness(12, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = text
        };
        var reset = Link("↺", () => slider.Value = DesignEditor.DefaultNumber(clean, min, max));
        reset.ToolTip = "恢复默认"; reset.FontSize = 16; reset.Foreground = SettingsRows.Muted; reset.Background = Brushes.Transparent;
        reset.Padding = new Thickness(5, 1, 5, 1);
        AddRow(clean, Row(slider, value, reset));
        slider.ValueChanged += (_, _) => { text.Text = ValueText((int)slider.Value); set((int)slider.Value); };
    }
    public void Color(string label, string hex, Action<string> set)
    {
        var refresh = Refresh();
        var button = Link(hex, () => { });
        button.Content = Row(new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = SettingsRows.Brush(hex), Margin = new Thickness(0, 0, 8, 0) },
            new TextBlock { Text = hex, Foreground = SettingsRows.Ink });
        button.Click += (_, _) => AppearanceColorPicker.Open(button, ((SolidColorBrush)SettingsRows.Brush(hex)).Color, value => { set(value); refresh(); });
        AddRow(label, button);
    }
    public void Entry(string label, string text, Action<string> set)
    {
        var box = new TextBox { Width = 260, Text = text };
        box.TextChanged += (_, _) => set(box.Text);
        AddRow(label, box);
    }
    public void Source(string label, bool enabled, Action<bool> set, Action<int> move)
    {
        var toggle = new CheckBox { IsChecked = enabled };
        SettingsRows.StyleToggle(toggle, label);
        toggle.Click += (_, _) => set(toggle.IsChecked == true);
        AddRow(label, Row(toggle, Link("↑", () => { move(-1); BuildActions(); }), Link("↓", () => { move(1); BuildActions(); })));
    }
}
