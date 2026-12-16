using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Island.App.Persistence;
using Island.App.Presentation;
using Island.Core;

namespace Island.App.UI;

internal sealed partial class IslandWindow
{
    private static readonly IslandInteraction Legacy = new() { HoverDelay = 0 };
    internal IslandInteraction Behavior => _preferences.Interaction ?? Legacy;
    internal event Action? CollapseRequested;
    internal string CollapseMode => Behavior.CollapseFor(_tabs.CurrentPage);
    internal bool Quiet => _game && Behavior.GameQuiet;
    internal bool Saving => Behavior.Power == "节能" || Behavior.Power == "自动" &&
        SystemParameters.PowerLineStatus == PowerLineStatus.Offline;
    private bool _tucked, _peek, _forceTuck, _game, _exposed, _over;
    private long _previewStarted;
    private long _idleAt = Environment.TickCount64, _entered, _rotateAt, _awayAt;
    private double _beforeTuck = 100;
    private int _previewIndex;
    private Point _previewAnchor;
    private bool _retractPending;
    private double WholeOpacity => (_preferences.Design?.WholeOpacity ?? 100) / 100d;
    private string? _context;

    private void RefreshSkin()
    {
        var d = _preferences.Design;
        var live = _preferences;
        if (d != null && (Saving || d.Animate == "悬停时" && !_over)) live = live with { Design = d with { Flow = 0 } };
        IslandTheme.Apply(Resources, live, _state == IslandState.Compact ? "compact" : "panel");
        FontFamily = new FontFamily(d?.Font switch
        {
            "衬线" => "Georgia, SimSun",
            "等宽" => "Consolas, Microsoft YaHei UI",
            "圆体" => "Arial Rounded MT Bold, Microsoft YaHei UI",
            "像素" => "Cascadia Mono, SimSun",
            _ => "Segoe UI, Microsoft YaHei UI"
        });
        if (d is not null && d.Material != "纯色") ApplyTexture(d);
    }

    private void ApplyTexture(IslandDesign design)
    {
        var layers = new DrawingGroup();
        var area = new System.Windows.Rect(0, 0, 1, 1);
        if (design.Backdrop == "壁纸" && Wallpaper() is { } image)
            layers.Children.Add(new ImageDrawing(image, area));
        Brush baseBrush = (Brush)Resources[IslandTheme.Surface];
        var overlay = new DrawingGroup { Opacity = design.Backdrop == "无" ? 1 : Math.Clamp(.45 + design.Blur / 115d, .4, .97) };
        overlay.Children.Add(new GeometryDrawing(baseBrush, null, new RectangleGeometry(area)));
        layers.Children.Add(overlay);
        if (design.Tint == "封面" && _tabs.CoverArt is BitmapSource { PixelWidth: > 0, PixelHeight: > 0 } art)
        {
            var tiny = new TransformedBitmap(art, new ScaleTransform(1d / art.PixelWidth, 1d / art.PixelHeight));
            var pixel = new FormatConvertedBitmap(tiny, PixelFormats.Bgra32, null, 0);
            byte[] rgb = new byte[4]; pixel.CopyPixels(new Int32Rect(0, 0, 1, 1), rgb, 4, 0);
            layers.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromArgb((byte)(design.TintAmount * 1.5), rgb[2], rgb[1], rgb[0])), null, new RectangleGeometry(area)));
        }
        var brush = new DrawingBrush(layers);
        if (design.Noise == 0) { Resources[IslandTheme.Surface] = brush; return; }
        var pixels = new byte[64 * 64 * 4];
        var random = new Random(43);
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = pixels[i + 1] = pixels[i + 2] = (byte)random.Next(256);
            pixels[i + 3] = (byte)design.Noise;
        }
        var noise = new ImageBrush(BitmapSource.Create(64, 64, 96, 96, PixelFormats.Bgra32, null, pixels, 256))
        { TileMode = TileMode.Tile, Viewport = new System.Windows.Rect(0, 0, .15, .36), ViewportUnits = BrushMappingMode.RelativeToBoundingBox };
        layers.Children.Add(new GeometryDrawing(noise, null, new RectangleGeometry(area)));
        Resources[IslandTheme.Surface] = brush;
    }

    private BitmapImage? _wallpaper;
    private int _blur;
    private BitmapImage? Wallpaper()
    {
        int blur = _preferences.Design?.Blur ?? 0;
        if (_wallpaper != null && blur == _blur) return _wallpaper;
        try
        {
            if (Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "WallPaper", null) is not string path ||
                !System.IO.Path.IsPathFullyQualified(path) || path.StartsWith(@"\\") || !System.IO.File.Exists(path)) return null;
            var image = new BitmapImage();
            image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = Math.Max(6, 900 / (1 + blur * 2));
            image.UriSource = new Uri(path); image.EndInit(); image.Freeze();
            _blur = blur;
            return _wallpaper = image;
        }
        catch (Exception) { return null; }
    }

    internal static IslandMotionTiming MotionFor(IslandInteraction config, bool open)
    {
        if (config.Power == "节能" || !SystemParameters.ClientAreaAnimation || config.Animation == "无动画") return default;
        int Ms(double value) => (int)(value * 100 / Math.Clamp(config.Speed, 40, 200));
        var (x, y, b) = config.Animation switch
        {
            "一体弹" => (430, 430, 9),
            "弹开" => (320, 370, 16),
            "灵动" => (420, 350, 12),
            "利落" => (240, 200, 3),
            "柔弹" => (560, 500, 5),
            "先横后竖" => open ? (190, 610, 0) : (610, 190, 0),
            "生长" => (570, 405, 0),
            "平滑" => (500, 500, 0),
            "快速" => (235, 205, 0),
            "Q 弹" => (610, 550, 18),
            _ => (510, 460, 9)
        };
        return new(Ms(open ? x : x * .72), Ms(open ? y : y * .72), Ms(260), Ms(open ? 165 : 85), Ms(open ? 80 : 0), b * config.Bounce / 100d * (open ? 1 : .45));
    }

    internal void SetTucked(bool tucked)
    {
        if (_tucked == tucked) return;
        if (tucked) _beforeTuck = Math.Max(50, Math.Max(_surface.ActualWidth, _surface.ActualHeight));
        _retractPending = !tucked && _over;
        _tucked = tucked; _peek = false; _entered = 0; _exposed = !tucked; _idleAt = Environment.TickCount64;
        if (_state == IslandState.Compact) RefreshCompact();
    }

    private FrameworkElement TuckVisual()
    {
        var b = Behavior;
        bool hidden = b.Lip == "贴边隐身";
        var brush = hidden ? b.HintMode switch
        {
            "白色描边" => Brushes.White,
            "跟随岛色" => (Brush)Resources[IslandTheme.Surface],
            _ => SettingsRows.Brush(b.HintColor)
        } : (Brush)Resources[b.Lip == "极简细线" ? IslandTheme.Accent : IslandTheme.Surface];
        var mark = new Border { Background = hidden && b.Hint == "无" ? Brushes.Transparent : brush, CornerRadius = new CornerRadius(12) };
        if (hidden)
        {
            mark.Width = mark.Height = 5;
            if (b.Hint == "光晕") mark.Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = (brush as SolidColorBrush)?.Color ?? Colors.White, ShadowDepth = 0, BlurRadius = 10 };
            if (b.Breathe && !Saving && SystemParameters.ClientAreaAnimation)
                mark.BeginAnimation(OpacityProperty, new DoubleAnimation(.35, 1, TimeSpan.FromSeconds(1.4)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
        }
        return mark;
    }

    internal void RevealMessage()
    {
        if (Behavior.Reveal) { SetTucked(false); _idleAt = Environment.TickCount64; }
        if (Behavior.Pulse && !_tucked && !Saving && SystemParameters.ClientAreaAnimation)
        {
            var glow = new System.Windows.Media.Effects.DropShadowEffect
            {
                ShadowDepth = 0,
                BlurRadius = 16,
                Opacity = 0,
                Color = (Resources["IslandPulse"] as SolidColorBrush)?.Color ?? Colors.DeepSkyBlue
            };
            _surface.Effect = glow;
            glow.BeginAnimation(System.Windows.Media.Effects.DropShadowEffect.OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(270)) { AutoReverse = true, RepeatBehavior = new RepeatBehavior(2) });
        }
    }
    internal bool SuppressPreview => _tucked && !Behavior.Reveal;
    internal bool CompactPointer(bool near)
    {
        var b = Behavior;
        var now = Environment.TickCount64;
        if (_over != near)
        {
            _over = near;
            if (!near) { _exposed = false; _idleAt = now; }
            _entered = near ? now : 0;
            _awayAt = near ? 0 : now;
            if (_preferences.Design?.Animate == "悬停时") RefreshSkin();
            _surface.RenderTransformOrigin = new Point(.5, .5);
            var zoom = new ScaleTransform();
            _surface.RenderTransform = zoom;
            if (near && !_tucked && !Saving && b.Hover is "轻微放大" or "碰到弹一下" or "向下鼓起" or "触碰鼓起")
            {
                var anim = new DoubleAnimation(1, b.Hover == "轻微放大" ? 1.04 : 1 + .0008 * b.Bounce, TimeSpan.FromMilliseconds(145)) { AutoReverse = b.Hover == "碰到弹一下" };
                if (b.Hover != "向下鼓起") zoom.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
                zoom.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
            }
            if (b.Hover == "高亮") _surface.SetResourceReference(Border.BorderBrushProperty, near ? IslandTheme.Accent : IslandTheme.Edge);
        }
        if (!near)
        {
            if (_peek) { _peek = false; RefreshCompact(); }
            _entered = 0;
            if (_exposed && _awayAt != 0 && now - _awayAt > Math.Max(300, b.RetractDelay)) _exposed = false;
            bool hold = b.HoldTodo && _tabs.ActiveTimer != null || b.HoldAgent && (RunningAgentCount > 0 || _tabs.Activity.HasApproval) || b.HoldMusic && _tabs.Playing || b.HoldMessage && _tabs.Activity.UnreadCount > 0;
            if (hold) _idleAt = now;
            if (!_tucked && (_forceTuck && !_exposed || b.Tuck && !hold && now - _idleAt >= (b.Retract && _retractPending && _awayAt > 0 ? b.RetractDelay : b.Idle * 1000L))) SetTucked(true);
            if (_tucked && hold && !_forceTuck) SetTucked(false);
            _surface.Opacity = !_tucked && _preferences.Design is { Dim: true } d && now - _idleAt >= d.DimSeconds * 1000L ? Math.Min(WholeOpacity, d.DimOpacity / 100d) : WholeOpacity;
            return false;
        }
        _surface.Opacity = WholeOpacity;
        _idleAt = now;
        if (_entered == 0) _entered = now;
        if (_tucked)
        {
            if (now - _entered < b.RevealDelay) return false;
            SetTucked(false);
            return b.ExpandOnReveal;
        }
        if (_exposed || b.Trigger == "点击" || now - _entered < b.HoverDelay) return false;
        if (!b.RequiresPreviewKey()) return true;
        if (!_peek)
        {
            var keys = System.Windows.Forms.Control.ModifierKeys;
            if (!_surface.IsMouseOver || !b.PreviewKeyDown(
                keys.HasFlag(System.Windows.Forms.Keys.Shift),
                keys.HasFlag(System.Windows.Forms.Keys.Control),
                keys.HasFlag(System.Windows.Forms.Keys.Alt))) return false;
            _previewStarted = now;
            _context = b.Context ? FindContext() : null;
            _previewIndex = 0;
            if (PreviewContent() == null) return false;
            _peek = true; _rotateAt = now; _previewAnchor = Mouse.GetPosition(this);
            RefreshCompact();
        }
        if (b.Rotate && (Mouse.GetPosition(this) - _previewAnchor).Length < 10 && now - _rotateAt >= 3500)
        { _previewIndex++; _rotateAt = now; RefreshCompact(); }
        return b.PreviewDelay > 0 && now - _previewStarted >= b.PreviewDelay;
    }

    private string? FindContext()
    {
        for (var child = Mouse.DirectlyOver as DependencyObject; child is Visual; child = VisualTreeHelper.GetParent(child))
            if (child is FrameworkElement { ToolTip: string tip } && tip.Length > 0) return tip;
        return null;
    }

    private StackPanel? PreviewContent()
    {
        var b = Behavior;
        var cards = b.Sources.Except(b.Disabled).Select(source => (source, value: source switch
        {
            "AI 代理" => _activeAgent?.Title,
            "正在播放" => _tabs.Playing ? _tabs.TrackTitle : null,
            "日程与会议" => _tabs.Upcoming,
            "待办任务" => _tabs.GetTodoPreview(DateTimeOffset.Now)?.Text,
            "未读消息" => _tabs.Activity.Latest?.Title,
            "计时器" => _tabs.ActiveTimer,
            "时间与日期" => DateTime.Now.ToString("MM月dd日 ddd HH:mm"),
            _ => null
        })).Where(item => !string.IsNullOrWhiteSpace(item.value)).ToList();
        if (_context != null) cards.Insert(0, ("详情", _context));
        if (cards.Count == 0)
        {
            if (b.Empty == "不弹出预览") return null;
            cards.Add((b.Empty, b.Empty == "显示时间" ? DateTime.Now.ToString("HH:mm") : $"{DateTime.Today:MM月dd日} · {_tabs.Activity.UnreadCount} 条未读"));
        }
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        for (int n = 0; n < Math.Min(cards.Count, b.Dual ? 2 : 1); n++)
        {
            var card = cards[(_previewIndex + n) % cards.Count];
            var text = ExpandedTabs.Label(card.value ?? "", 14);
            text.TextTrimming = TextTrimming.CharacterEllipsis; text.TextWrapping = TextWrapping.NoWrap;
            panel.Children.Add(new StackPanel
            {
                Width = 216,
                Margin = new Thickness(8, 3, 8, 3),
                Children = { ExpandedTabs.Label(card.source, 12, IslandTheme.Accent), text }
            });
        }
        panel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return panel;
    }
}
