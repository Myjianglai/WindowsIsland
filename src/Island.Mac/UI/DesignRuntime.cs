using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Island.Core;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private bool _wasForced, _retractPending;
    private bool _macTucked, _peekCard, _macGame, _macForce, _hoverOpened, _revealed;
    private readonly DispatcherTimer _leaveTimer = new();
    private long _lastInteraction = Environment.TickCount64;
    private string? UpcomingTitle() => Schedule(DateTime.Today, 2).FirstOrDefault(x => !x.Declined && !x.AllDay && x.End > DateTime.Now && x.Start < DateTime.Now.AddHours(1))?.Title;
    private void MinimizeIsland()
    {
        _macTucked = Interaction.Minimize == "贴边隐藏";
        ShowCompact();
    }
    private string DesignAccent(IslandPalette palette, bool light) => palette.AccentMode switch
    {
        "跟随系统" => Application.Current?.PlatformSettings?.GetColorValues().AccentColor1.ToString() ?? palette.Accent,
        "默认" => light ? "#246582" : "#75CEF3",
        _ => palette.Accent
    };
    private void ApplyDesign(IslandDesign design)
    {
        bool light = design.IsLight(SystemLight, _expanded ? "panel" : "compact");
        var palette = design.Palette(light);
        var accent = DesignAccent(palette, light);
        _root.Resources["IslandInk"] = SolidColorBrush.Parse(palette.Ink);
        _root.Resources["IslandAccent"] = SolidColorBrush.Parse(accent);
        _root.Resources["IslandTile"] = SolidColorBrush.Parse(light ? "#DFE9F0" : "#232632");
        _root.Resources["IslandMuted"] = SolidColorBrush.Parse(light ? "#465966" : "#A5A8B1");
        _root.Resources["IslandEdge"] = SolidColorBrush.Parse(light ? "#C5D3DF" : "#31323C");
        _root.Opacity = design.WholeOpacity / 100d;
        _root.CornerRadius = new CornerRadius(_expanded ? design.Radius : design.CompactRadius);
        FontFamily = new FontFamily(design.Font switch { "衬线" => "Songti SC", "圆体" => "Hiragino Maru Gothic ProN", "等宽" => "Menlo", "像素" => "Monaco", _ => "PingFang SC" });
        var color = Color.Parse(palette.Background);
        if (design.Material == "纯色") _root.Background = new SolidColorBrush(color, design.Opacity / 100d);
        else
        {
            _root.BorderThickness = new Thickness(design.Rim ? design.RimWidth : 0);
            TransparencyLevelHint = design.Backdrop == "原生" || design.Material is "磨砂" or "云母" ?
                [WindowTransparencyLevel.Blur, WindowTransparencyLevel.Transparent] : [WindowTransparencyLevel.Transparent];
            var tint = Color.Parse(design.Tint switch { "自选" => design.TintColor, "底色" when design.Material != "流光" => palette.Background, _ => accent });
            Color Mix(Color other, double amount)
            {
                byte Blend(byte a, byte b) => (byte)Math.Clamp(a + (b - a) * amount, 0, 255);
                return Color.FromRgb(Blend(color.R, other.R), Blend(color.G, other.G), Blend(color.B, other.B));
            }
            double strength = design.Glass / 100d;
            double opacity = Math.Max(design.Guard ? .68 : .15, (design.Opacity / 100d) * (1 - strength * .55));
            var gradient = new LinearGradientBrush { StartPoint = RelativePoint.TopLeft, EndPoint = RelativePoint.BottomRight, Opacity = opacity };
            gradient.GradientStops.Add(new GradientStop(Mix(Colors.White, design.Specular ? strength * .28 : 0), 0));
            gradient.GradientStops.Add(new GradientStop(Mix(tint, design.TintAmount / 100d), .5));
            gradient.GradientStops.Add(new GradientStop(Mix(Color.Parse(palette.Glow), design.Sheen ? strength * .22 : 0), 1));
            _root.Background = gradient;
        }
    }
    private bool DesignCompact()
    {
        if (_prefs.Design == null && _prefs.Interaction == null) return false;
        var b = Interaction;
        var now = Environment.TickCount64;
        var idle = now - _lastInteraction;
        bool incoming = _alertEnd > DateTimeOffset.Now && !(_macGame && b.GameQuiet);
        if (_root.IsPointerOver || incoming && b.Reveal) _lastInteraction = now;
        if (_wasForced && !_macForce) { _macTucked = false; _lastInteraction = now; idle = 0; }
        _wasForced = _macForce;
        if (_revealed && !_root.IsPointerOver) { _revealed = false; _retractPending = true; }
        bool hold = b.Hold(b.HoldTodo && _todo.Items.Any(item => item.IsTiming), b.HoldAgent && AgentCompactCaption() != null, _track?.Playing == true, _messages.Length > 0);
        if (incoming && b.Reveal || hold && !_macForce) _macTucked = false;
        else if (!_root.IsPointerOver && !_revealed && (_macForce || b.Tuck && idle >= (b.Retract && _retractPending ? b.RetractDelay : b.Idle * 1000L))) _macTucked = true;
        if (_macTucked)
        {
            _retractPending = false;
            bool hidden = b.Lip == "贴边隐身";
            var hint = new Border
            {
                CornerRadius = new CornerRadius(12),
                Background = hidden && b.Hint == "无" ? Brushes.Transparent :
                SolidColorBrush.Parse(!hidden || b.HintMode == "跟随岛色" ? CurrentDesign.Palette(_prefs.Light).Accent : b.HintMode == "白色描边" ? "#FFFFFF" : b.HintColor)
            };
            if (hidden)
            {
                hint.Width = b.Hint == "光晕" ? 22 : 5; hint.Height = 5;
                if (b.Breathe && b.Power != "节能") hint.Opacity = .65 + .35 * Math.Sin(now / 950d);
            }
            _root.Child = hint; _root.Background = Brushes.Transparent; _root.BorderThickness = new Thickness(0);
            ResizeIsland(b.LipWidth == 0 ? Math.Max(72, _prefs.CompactWidth == 0 ? 230 : _prefs.CompactWidth) : b.LipWidth, hidden ? 6 : b.LipHeight);
            return true;
        }
        if (_root.Background == Brushes.Transparent) ApplyIslandPalette();
        if (_prefs.Design is { } design)
        {
            _root.Opacity = design.Dim && !_root.IsPointerOver && idle >= design.DimSeconds * 1000L ? Math.Min(design.WholeOpacity, design.DimOpacity) / 100d : design.WholeOpacity / 100d;
            if (design.Material == "流光" && _root.Background is LinearGradientBrush flow && design.Flow > 0 &&
                b.Power != "节能" && (design.Animate == "始终" || design.Animate == "悬停时" && _root.IsPointerOver))
                flow.GradientStops[1].Offset = .5 + .004 * design.Morph * Math.Sin(now * design.Flow / 100000d);
        }
        if (!_peekCard) return false;
        var cards = b.Sources.Except(b.Disabled).Select(label => (label, value: label switch
        {
            "AI 代理" => AgentCompactCaption(),
            "正在播放" => _track?.Playing == true ? _track.Title : CurrentNeteaseLyric(),
            "日程与会议" => UpcomingTitle(),
            "待办任务" => _todo.GetPreview(DateTimeOffset.Now, _prefs.CarryTodo)?.Text,
            "计时器" => _todo.Items.FirstOrDefault(item => item.IsTiming)?.Title,
            "未读消息" => _messages.FirstOrDefault()?.Subject,
            "时间与日期" => DateTime.Now.ToString("MM月dd日 ddd HH:mm"),
            _ => null
        })).Where(item => !string.IsNullOrEmpty(item.value)).ToList();
        if (cards.Count == 0)
        {
            if (b.Empty == "不弹出预览") { _peekCard = false; return false; }
            cards.Add((b.Empty, b.Empty == "今日概览" ? $"{DateTime.Today:MM月dd日} · {_messages.Length} 条消息" : DateTime.Now.ToString("HH:mm")));
        }
        var preview = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        for (int i = 0; i < Math.Min(cards.Count, b.Dual ? 2 : 1); i++)
        {
            var item = cards[(i + (b.Rotate && !_root.IsPointerOver ? (int)(now / 3500 % cards.Count) : 0)) % cards.Count];
            var text = Text(item.value ?? "", 14); text.TextTrimming = TextTrimming.CharacterEllipsis; text.TextWrapping = TextWrapping.NoWrap;
            preview.Children.Add(new StackPanel { Width = 208, Children = { Muted(item.label), text } });
        }
        _root.Child = preview;
        ResizeIsland(preview.Children.Count * 224, 66);
        return true;
    }

    private void AnimateMac(Control target, string effect)
    {
        if (_previewMode || Interaction.Power == "节能" || effect is "无" or "无动画" or "直接跳") return;
        var scale = new ScaleTransform(1, 1);
        target.RenderTransform = scale;
        var started = Environment.TickCount64;
        var duration = (effect switch { "快速" or "利落" => 180, "平滑" or "柔弹" => 460, _ => 320 }) * 100d / Math.Max(40, Interaction.Speed);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        timer.Tick += (_, _) =>
        {
            double t = Math.Clamp((Environment.TickCount64 - started) / duration, 0, 1);
            if (t >= 1 || target.RenderTransform != scale) { timer.Stop(); scale.ScaleX = scale.ScaleY = 1; return; }
            double bounce = effect is "Q 弹" or "弹开" or "弹性" or "一体弹" or "灵动" ?
                Interaction.Bounce * .0015 * Math.Sin(t * Math.PI * 2) * (1 - t) : 0;
            scale.ScaleX = 1 - .11 * Math.Pow(1 - t, 3) + bounce;
            scale.ScaleY = 1 - .18 * Math.Pow(1 - t, effect == "先横后竖" ? 1 : 3) + bounce;
        };
        timer.Start();
    }
}
