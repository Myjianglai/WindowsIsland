using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Interop;
using Island.App.Persistence;
using Forms = System.Windows.Forms;

namespace Island.App.UI;

internal sealed class TrayPanel : Window
{
    public TrayPanel(bool islandVisible, bool fullscreen, bool clipboard, bool startup,
        Action settings, Action toggleIsland, Action<IslandPage> openPage, Action openClipboard,
        Action<bool> toggleFullscreen, Action<bool> toggleClipboard, Action<bool> toggleStartup,
        Action reset, Action restart, Action exit, bool useLight)
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        Width = 356;
        SizeToContent = SizeToContent.Height;
        Foreground = SettingsRows.Brush(useLight ? "#252A31" : "#EDF1F6");
        var tile = SettingsRows.Brush(useLight ? "#EEEFF1" : "#25262A");
        var muted = SettingsRows.Brush(useLight ? "#626B75" : "#ABB4C0");
        var surface = SettingsRows.Brush(useLight ? "#F8F9FA" : "#191A1E");
        var border = SettingsRows.Brush(useLight ? "#D9DEE5" : "#373E49");

        Border Frame(UIElement content, Brush fill, int radius, Thickness padding) =>
            new() { Child = content, Background = fill, CornerRadius = new CornerRadius(radius), Padding = padding };
        Button ActionButton(object text, Action action)
        {
            var button = new Button { Content = text, Foreground = Foreground, Background = tile, Padding = new Thickness(8, 5, 8, 5),
                BorderThickness = new Thickness(0), Margin = new Thickness(2) };
            var face = new FrameworkElementFactory(typeof(Border), "Face");
            face.SetValue(Border.CornerRadiusProperty, new CornerRadius(11));
            face.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding(nameof(Control.Background)) {
                RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
            face.SetValue(Border.PaddingProperty, new Thickness(8, 5, 8, 5));
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            face.AppendChild(presenter);
            var template = new ControlTemplate(typeof(Button)) { VisualTree = face };
            foreach (var property in new[] { IsMouseOverProperty, IsKeyboardFocusedProperty })
            {
                var trigger = new Trigger { Property = property, Value = true };
                trigger.Setters.Add(new Setter(Border.OpacityProperty, .78, "Face"));
                template.Triggers.Add(trigger);
            }
            button.Template = template;
            button.Click += (_, _) => { Close(); action(); };
            return button;
        }

        FrameworkElement Icon(IslandPage page, Brush? color = null)
        {
            var icon = PanelIcons.Page(page);
            icon.Stroke = color ?? Foreground;
            return icon;
        }

        StackPanel Shortcut(FrameworkElement icon, string title, string subtitle, bool primary = false)
        {
            var caption = new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 5, 0, 2) };
            var hint = new TextBlock { Text = subtitle, FontSize = 11, Foreground = primary ? Brushes.White : muted,
                HorizontalAlignment = HorizontalAlignment.Center };
            return new StackPanel { Children = { icon, caption, hint } };
        }

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 9) };
        var gearIcon = PanelIcons.Settings();
        gearIcon.Stroke = Foreground;
        var gear = ActionButton(gearIcon, settings);
        gear.Width = gear.Height = 34;
        gear.ToolTip = "设置";
        DockPanel.SetDock(gear, Dock.Right);
        header.Children.Add(gear);
        var label = new TextBlock { Text = "Windows 灵动岛", FontSize = 16, FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center };
        var version = typeof(TrayPanel).Assembly.GetName().Version?.ToString(3);
        header.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children =
        {
            label, new TextBlock { Text = $"v{version}", Foreground = muted, Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center }
        } });
        var shortcuts = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
        var mark = new System.Windows.Shapes.Path { Width = 18, Height = 16, Stroke = Brushes.White,
            StrokeThickness = 1.5, Stretch = Stretch.Uniform,
            Data = Geometry.Parse("M1,8 Q8,-1 15,8 Q8,17 1,8 Z M10,8 A2,2 0 1 1 6,8 A2,2 0 1 1 10,8") };
        var main = ActionButton(Shortcut(mark, "灵动岛", islandVisible ? "显示中" : "已隐藏", primary: true), toggleIsland);
        main.Background = SettingsRows.Brush("#1678B7");
        main.Foreground = Brushes.White;
        shortcuts.Children.Add(main);
        shortcuts.Children.Add(ActionButton(Shortcut(Icon(IslandPage.Calendar), "日历", "查看日程"), () => openPage(IslandPage.Calendar)));
        shortcuts.Children.Add(ActionButton(Shortcut(Icon(IslandPage.Clipboard), "剪贴板", "查看记录"), openClipboard));
        shortcuts.Height = 82;

        var open = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
        open.Children.Add(new TextBlock { Text = "打开", Foreground = muted, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center });
        foreach (var page in new[] { IslandPage.Home, IslandPage.Todo, IslandPage.Calendar, IslandPage.Shelf, IslandPage.Agent, IslandPage.Messages })
        {
            var button = ActionButton(Icon(page), () => openPage(page));
            button.Background = Brushes.Transparent;
            button.ToolTip = GeneralSettings.PageLabel(page);
            System.Windows.Automation.AutomationProperties.SetName(button, GeneralSettings.PageLabel(page));
            open.Children.Add(button);
        }

        var openRow = Frame(open, tile, 12, new Thickness(0, 4, 0, 4));
        openRow.Margin = new Thickness(2, 8, 2, 3);
        var content = new StackPanel { Children = { header, shortcuts, openRow } };
        void Toggle(string name, bool on, Action<bool> apply)
        {
            var button = new CheckBox { IsChecked = on, VerticalAlignment = VerticalAlignment.Center };
            button.Width = 36;
            button.Height = 21;
            var track = new FrameworkElementFactory(typeof(Border), "Track");
            track.SetValue(Border.BackgroundProperty, SettingsRows.Brush(useLight ? "#BFC3C8" : "#55575E"));
            track.SetValue(Border.CornerRadiusProperty, new CornerRadius(11));
            track.SetValue(Border.PaddingProperty, new Thickness(3));
            var thumb = new FrameworkElementFactory(typeof(System.Windows.Shapes.Ellipse), "Thumb");
            thumb.SetValue(WidthProperty, 15d);
            thumb.SetValue(HeightProperty, 15d);
            thumb.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Left);
            thumb.SetValue(System.Windows.Shapes.Shape.FillProperty, Brushes.White);
            track.AppendChild(thumb);
            var toggle = new ControlTemplate(typeof(CheckBox)) { VisualTree = track };
            var active = new Trigger { Property = System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, Value = true };
            active.Setters.Add(new Setter(Border.BackgroundProperty, SettingsRows.Brush("#167FC4"), "Track"));
            active.Setters.Add(new Setter(HorizontalAlignmentProperty, HorizontalAlignment.Right, "Thumb"));
            toggle.Triggers.Add(active);
            button.Template = toggle;
            System.Windows.Automation.AutomationProperties.SetName(button, name);
            button.Click += (_, _) => apply(button.IsChecked == true);
            DockPanel.SetDock(button, Dock.Right);
            var row = new DockPanel { Margin = new Thickness(8, 7, 6, 3), MinHeight = 24, Children = { button,
                new TextBlock { Text = name, Foreground = Foreground, VerticalAlignment = VerticalAlignment.Center } } };
            content.Children.Add(row);
        }
        Toggle(WorkMode.Registered ? "手动工作模式    Ctrl + Alt + M" : "手动工作模式", WorkMode.Manual, _ => WorkMode.Toggle());
        Toggle("全屏应用勿扰", fullscreen, toggleFullscreen);
        Toggle("记录剪贴板", clipboard, toggleClipboard);
        Toggle("开机自启", startup, toggleStartup);
        content.Children.Add(new Border { Height = 1, Background = border, Margin = new Thickness(0, 9, 0, 5) });
        var close = ActionButton("⏻ 退出", exit);
        close.Foreground = SettingsRows.Brush(useLight ? "#B82030" : "#FF7D86");
        var resetButton = ActionButton("重置位置", reset);
        var restartButton = ActionButton("↻ 重启", restart);
        foreach (var button in new[] { resetButton, restartButton, close }) button.Background = Brushes.Transparent;
        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Children = { resetButton, restartButton, close } };
        content.Children.Add(footer);
        Content = new Border { Child = content, CornerRadius = new CornerRadius(14), Background = surface,
            BorderBrush = border, BorderThickness = new Thickness(1), Padding = new Thickness(12) };
        bool closing = false;
        Closing += (_, _) => closing = true;
        Deactivated += (_, _) => { if (!closing) Close(); };
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) Close(); };
        Loaded += (_, _) =>
        {
            var cursor = Forms.Cursor.Position;
            var work = Forms.Screen.FromPoint(cursor).WorkingArea;
            var source = PresentationSource.FromVisual(this);
            var dpi = source?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
            var anchor = dpi.Transform(new Point(cursor.X, cursor.Y));
            var min = dpi.Transform(new Point(work.Left, work.Top));
            var max = dpi.Transform(new Point(work.Right, work.Bottom));
            Left = Math.Clamp(anchor.X - ActualWidth, min.X, Math.Max(min.X, max.X - ActualWidth));
            Top = Math.Clamp(anchor.Y - ActualHeight, min.Y, Math.Max(min.Y, max.Y - ActualHeight));
        };
    }
}
