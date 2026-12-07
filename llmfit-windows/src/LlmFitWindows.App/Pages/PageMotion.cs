using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Animation;
using LlmFitWindows.App.Controls;
using Windows.Foundation;

namespace LlmFitWindows.App.Pages;

/// <summary>A small page motion: a 167 ms fade-in when the
/// page's answer changes, decelerating. It follows <see cref="Motion.Enabled"/> (off when
/// Windows "Animation effects" is off, and in snapshot and walk runs).
/// <see cref="Motion.Grow"/>'s 333 ms is the meters' grow.</summary>
internal static class PageMotion
{
    /// <summary>Fades <paramref name="element"/> in over 167 ms (decelerate). Without motion it just shows.</summary>
    public static void FadeIn(UIElement element, int milliseconds = 167)
    {
        if (!Motion.Enabled)
        {
            element.Opacity = 1;
            return;
        }
        var fade = new DoubleAnimationUsingKeyFrames();
        fade.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = TimeSpan.Zero, Value = 0 });
        // Fluent "decelerate": cubic-bezier(0, 0, 0, 1).
        fade.KeyFrames.Add(new SplineDoubleKeyFrame
        {
            KeyTime = TimeSpan.FromMilliseconds(milliseconds),
            Value = 1,
            KeySpline = new KeySpline { ControlPoint1 = new Point(0, 0), ControlPoint2 = new Point(0, 1) },
        });
        Storyboard.SetTarget(fade, element);
        Storyboard.SetTargetProperty(fade, "Opacity");
        var story = new Storyboard();
        story.Children.Add(fade);
        story.Begin();
    }
}
