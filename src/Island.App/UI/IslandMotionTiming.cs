using System;
using System.Windows;
using System.Windows.Media.Animation;
using Island.App.Persistence;

namespace Island.App.UI;

internal readonly record struct IslandMotionTiming(int Width, int Height, int Radius, int Fade, int Reveal, double Rebound)
{
    public static IslandMotionTiming For(IslandMotion motion, bool opening, bool systemAnimations)
    {
        if (motion == IslandMotion.None) return default;
        if (!systemAnimations) return opening ? new(190, 180, 160, 110, 35, 0) : new(135, 125, 110, 75, 0, 0);
        return (motion, opening) switch
        {
            (IslandMotion.Spring, true) => new(510, 460, 420, 210, 105, 9),
            (IslandMotion.Spring, false) => new(395, 365, 335, 105, 0, 4),
            (IslandMotion.Smooth, true) => new(520, 520, 475, 220, 135, 0),
            (IslandMotion.Smooth, false) => new(385, 360, 320, 120, 0, 0),
            (IslandMotion.Fast, true) => new(270, 245, 220, 135, 45, 0),
            (IslandMotion.Fast, false) => new(190, 185, 165, 80, 0, 0),
            (IslandMotion.Bouncy, true) => new(600, 545, 490, 220, 135, 16),
            _ => new(482, 430, 390, 115, 0, 8)
        };
    }

    public static CubicEase Ease() => new() { EasingMode = EasingMode.EaseOut };

    public static DoubleAnimationBase Dimension(double current, double target, int duration, double rebound)
    {
        if (rebound <= 0 || Math.Abs(target - current) < (current == 1 && target < 3 ? .1 : 35))
            return new DoubleAnimation(current, target, TimeSpan.FromMilliseconds(duration))
            { FillBehavior = FillBehavior.Stop, EasingFunction = Ease() };
        var over = target + Math.Sign(target - current) * rebound;
        var animation = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop,
            Duration = TimeSpan.FromMilliseconds(duration) };
        animation.KeyFrames.Add(new LinearDoubleKeyFrame(current, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(over, KeyTime.FromPercent(.67), Ease()));
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(target, KeyTime.FromPercent(1), Ease()));
        return animation;
    }
}

internal sealed class IslandCornerAnimation : AnimationTimeline
{
    public static readonly DependencyProperty FromProperty = DependencyProperty.Register(
        nameof(From), typeof(CornerRadius), typeof(IslandCornerAnimation), new PropertyMetadata(default(CornerRadius)));

    public CornerRadius From { get => (CornerRadius)GetValue(FromProperty); set => SetValue(FromProperty, value); }
    public override Type TargetPropertyType => typeof(CornerRadius);
    protected override Freezable CreateInstanceCore() => new IslandCornerAnimation();

    public override object GetCurrentValue(object defaultOriginValue, object defaultDestinationValue, AnimationClock clock)
    {
        var to = (CornerRadius)defaultDestinationValue;
        var from = From;
        double progress = 1 - Math.Pow(1 - (clock.CurrentProgress ?? 0), 3);
        double Blend(double a, double b) => a + (b - a) * progress;
        return new CornerRadius(Blend(from.TopLeft, to.TopLeft), Blend(from.TopRight, to.TopRight),
            Blend(from.BottomRight, to.BottomRight), Blend(from.BottomLeft, to.BottomLeft));
    }
}
