using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using static Island.App.UI.SettingsRows;

namespace Island.App.UI;

internal sealed class UpdateCard : Window
{
    private readonly StackPanel _body = new();
    private readonly Grid _actions = new() { Margin = new Thickness(0, 20, 0, 0) };
    private readonly TextBlock _amount = Label("", 13, Muted);
    private readonly TextBlock _percent = Label("", 20, Ink, true);
    private readonly Border _fill = new() { Background = Accent, CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly double _size;
    private readonly Window? _anchor;

    internal UpdateCard(string title, string subtitle, string icon, double size, Window? anchor = null)
    {
        _size = size;
        _anchor = anchor;
        Title = title;
        Width = 428;
        SizeToContent = SizeToContent.Height;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI");
        UseLayoutRounding = true;
        WindowStartupLocation = anchor is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.Manual;
        var head = new DockPanel { Margin = new Thickness(0,0,0,18) };
        var glyph = new Path { Data = Geometry.Parse(icon), Stroke = Accent, StrokeThickness = 2,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round, Stretch = Stretch.Uniform, Width = 23, Height = 23,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        head.Children.Add(new Border { Width = 46, Height = 46, CornerRadius = new CornerRadius(15),
            Background = Selection, Child = glyph, Margin = new Thickness(0,0,14,0) });
        head.Children.Add(new StackPanel { Children = { Label(title,19,Ink,true), Label(subtitle,12,Muted) } });
        Content = new Border { Background = SettingsRows.Canvas, BorderBrush = Rule, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(20), Padding = new Thickness(22,21,22,20),
            Child = new StackPanel { Children = { head, _body, _actions } } };
        head.MouseLeftButtonDown += (_,e) => { if (e.LeftButton == MouseButtonState.Pressed) DragMove(); };
        Loaded += (_,_) =>
        {
            if (_anchor is { IsVisible:true } host)
            {
                var screen = System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(host).Handle).WorkingArea;
                var transform = PresentationSource.FromVisual(host)!.CompositionTarget.TransformFromDevice;
                var area = new MatrixTransform(transform).TransformBounds(new Rect(screen.X,screen.Y,screen.Width,screen.Height));
                Left = Math.Max(area.Left, Math.Min(area.Right - ActualWidth,host.Left + (host.ActualWidth - ActualWidth)/2));
                var below = host.Top + host.ActualHeight + 8;
                Top = below + ActualHeight <= area.Bottom ? below : Math.Max(area.Top,host.Top - ActualHeight - 8);
            }
            if (SystemParameters.ClientAreaAnimation)
            {
                var slide = new TranslateTransform();
                ((Border)Content).RenderTransform = slide;
                slide.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(-10,0,TimeSpan.FromMilliseconds(180))
                    { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            }
        };
    }

    private static TextBlock Label(string text, double size, Brush color, bool bold=false) => new()
    {
        Text = text, Foreground = color, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        TextWrapping = TextWrapping.Wrap, LineHeight = size + 8
    };

    private void ActionButton(string text, Action action, bool primary=false, bool quiet=false)
    {
        var light = Accent.Color.R * .299 + Accent.Color.G * .587 + Accent.Color.B * .114 > 148;
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty,new CornerRadius(10));
        border.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Button.BackgroundProperty));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(HorizontalAlignmentProperty,HorizontalAlignment.Center);
        presenter.SetValue(VerticalAlignmentProperty,VerticalAlignment.Center);
        border.AppendChild(presenter);
        var button = new Button { Content = text, FontSize = 13, FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal,
            Background = primary ? Accent : quiet ? Brushes.Transparent : Field,
            Foreground = primary ? (light ? Brushes.Black : Brushes.White) : quiet ? Muted : Ink,
            Cursor = Cursors.Hand, Height = 37, Template = new ControlTemplate(typeof(Button)) { VisualTree = border } };
        button.MouseEnter += (_,_) => button.Opacity = .78;
        button.MouseLeave += (_,_) => button.Opacity = 1;
        button.Click += (_,_) => action();
        if (_actions.Children.Count > 0) button.Margin = new Thickness(8,0,0,0);
        Grid.SetColumn(button,_actions.ColumnDefinitions.Count);
        _actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(primary ? 1.25 : 1,GridUnitType.Star) });
        _actions.Children.Add(button);
    }

    private const string Arrow = "M12,3 V16 M6,10 L12,16 18,10 M3,16 V21 H21 V16";

    internal static UpdateCard Offer(Window? host, Version current, Version target, string source, double size,
        string notes, Action download, Action<bool> decide)
    {
        var card = new UpdateCard("发现新版本",$"v{current}   →   v{target}     ·     {source}     ·     {size:0.0} MB",
            "M12,21 V4 M5,11 L12,4 19,11 M4,21 H20",size,host);
        var list = new StackPanel();
        var lines = notes.Split('\n',StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(x => !x.StartsWith('#') && !x.StartsWith("SHA",StringComparison.OrdinalIgnoreCase)
                && !x.StartsWith("下载 Island.exe") && !x.StartsWith("[Island.exe]"))
            .Select(x => x.TrimStart('-', '*', ' ').Replace("**","").Trim()).Where(x => x.Length > 0).Take(20);
        foreach (var line in lines)
        {
            var row = new DockPanel { Margin = new Thickness(0,4,0,4) };
            row.Children.Add(new Ellipse { Fill = Accent, Width = 5, Height = 5, Margin = new Thickness(0,8,10,0), VerticalAlignment = VerticalAlignment.Top });
            row.Children.Add(Label(line,13,Ink));
            list.Children.Add(row);
        }
        if (list.Children.Count == 0) list.Children.Add(Label($"可从 {source} 下载 Windows v{target}，下载完成后由你确认安装。",13,Ink));
        card._body.Children.Add(new Border { CornerRadius = new CornerRadius(12), Background = Surface, Padding = new Thickness(15,10,12,10),
            Child = new ScrollViewer { MaxHeight = 165, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list } });
        card.ActionButton("跳过此版本",()=>decide(true),quiet:true);
        card.ActionButton("稍后提醒",()=>decide(false));
        card.ActionButton("立即更新",download,true);
        card.PreviewKeyDown += (_,e)=> { if (e.Key == Key.Escape) decide(false); };
        return card;
    }

    internal static UpdateCard Download(Version target,double size,Action cancel)
    {
        var card = new UpdateCard("正在下载更新",$"Windows Island   ·   v{target}",Arrow,size);
        var line = new DockPanel();
        DockPanel.SetDock(card._percent,Dock.Right);
        card._amount.VerticalAlignment = VerticalAlignment.Center;
        line.Children.Add(card._percent);
        line.Children.Add(card._amount);
        card._body.Children.Add(line);
        card._body.Children.Add(new Border { Background = Field, Height = 7, CornerRadius = new CornerRadius(4),
            Margin = new Thickness(0,8,0,0), Child = card._fill });
        card.ActionButton("取消下载",cancel);
        card.ActionButton("后台下载",card.Hide,true);
        card.Progress(0);
        return card;
    }

    internal void Progress(int percent)
    {
        _amount.Text = percent == 100 ? "正在校验文件…" : $"{_size * percent / 100:0.0} MB  /  {_size:0.0} MB";
        _percent.Text = $"{percent}%";
        _fill.Width = (Width - 46) * percent / 100;
    }

    internal static UpdateCard Ready(Version target,double size, Action install)
    {
        var card = new UpdateCard("更新已就绪",$"Windows Island   ·   v{target}   ·   {size:0.0} MB",
            "M12,2 L21,6 V12 Q21,19 12,23 Q3,19 3,12 V6 Z M7,12 L11,16 17,9",size);
        card._body.Children.Add(Label("文件校验通过，是否立即安装？\n安装将重启灵动岛，请先保存正在编辑的内容。",14,Ink));
        card.ActionButton("稍后安装",card.Close);
        card.ActionButton("立即安装并重启",install,true);
        card.PreviewKeyDown += (_,e)=> { if (e.Key == Key.Escape) card.Close(); };
        return card;
    }
}
