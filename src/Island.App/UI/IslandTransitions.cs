using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Island.Core;

namespace Island.App.UI;

internal static class IslandTransitions
{
    private static int _turn;
    public static void Play(FrameworkElement view, string mode, IslandInteraction settings, int direction = 1, int delay = 0)
    {
        if (!SystemParameters.ClientAreaAnimation || settings.Power == "节能" || mode is "无" or "直接跳") return;
        if (mode == "轮播") mode = new[] { "淡入", "涟漪", "幕布", "光扫", "落位" }[_turn++ % 5];
        int duration = settings.TransitionSpeed switch { "快" => 145, "慢" => 430, _ => 255 };
        int sign = settings.Directional ? Math.Sign(direction) : 0;
        void Animate(Animatable target, DependencyProperty property, double start, double end)
        {
            target.BeginAnimation(property, new DoubleAnimation(start, end, TimeSpan.FromMilliseconds(duration))
            { BeginTime = TimeSpan.FromMilliseconds(delay), EasingFunction = IslandMotionTiming.Ease(), FillBehavior = FillBehavior.Stop });
        }
        view.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(.15, 1, TimeSpan.FromMilliseconds(duration + delay))
        { FillBehavior = FillBehavior.Stop });
        view.RenderTransformOrigin = new Point(sign > 0 ? 0 : sign < 0 ? 1 : .5, .5);
        if (mode is "滑动" or "落位" or "水母吐泡泡" or "光波")
        {
            var shift = new TranslateTransform(); view.RenderTransform = shift;
            if (mode == "滑动") Animate(shift, TranslateTransform.XProperty, sign * 14, 0);
            else Animate(shift, TranslateTransform.YProperty, mode == "落位" ? -20 : 18, 0);
        }
        if (mode is "伸缩" or "涟漪" or "跟随撑开" or "翻牌" or "幕布")
        {
            var scale = new ScaleTransform(); view.RenderTransform = scale;
            Animate(scale, ScaleTransform.ScaleXProperty, mode is "翻牌" or "幕布" ? .05 : .78, 1);
            if (mode is "涟漪" or "跟随撑开") Animate(scale, ScaleTransform.ScaleYProperty, .78, 1);
        }
        if (mode is "光扫" or "骨架扫光" or "像素溶解")
        {
            var brush = new LinearGradientBrush(Colors.White, Colors.Transparent, 0);
            view.OpacityMask = brush;
            var sweep = new PointAnimation(new Point(-1, 0), new Point(1, 0), TimeSpan.FromMilliseconds(duration + delay));
            sweep.Completed += (_, _) => { if (view.OpacityMask == brush) view.OpacityMask = null; };
            brush.BeginAnimation(LinearGradientBrush.StartPointProperty, sweep);
        }
        if (mode is "对焦" or "逐个通电" or "描边点亮")
        {
            if (mode == "对焦")
            {
                var blur = new System.Windows.Media.Effects.BlurEffect { Radius = 0 }; view.Effect = blur;
                Animate(blur, System.Windows.Media.Effects.BlurEffect.RadiusProperty, 10, 0);
            }
            else
            {
                var glow = new System.Windows.Media.Effects.DropShadowEffect { Opacity = 0, Color = Colors.LightSkyBlue, ShadowDepth = 0, BlurRadius = mode == "逐个通电" ? 18 : 5 };
                view.Effect = glow;
                Animate(glow, System.Windows.Media.Effects.DropShadowEffect.OpacityProperty, 1, 0);
            }
        }
    }
}
