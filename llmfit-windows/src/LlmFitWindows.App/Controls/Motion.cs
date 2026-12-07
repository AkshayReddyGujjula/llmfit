using Microsoft.UI.Xaml.Media;

namespace LlmFitWindows.App.Controls;

/// <summary>Shared motion rules: meters and rings grow to their value once on first show (333 ms,
/// decelerate); nothing moves when Windows "Animation effects" is off, or in the snapshot tool and the walk (so a
/// picture never catches a half-drawn meter).</summary>
public static class Motion
{
    public static readonly TimeSpan Grow = TimeSpan.FromMilliseconds(333);

    /// <summary>A short entrance (167 ms decelerate), such as a tab's content on a tab switch.</summary>
    public static readonly TimeSpan Enter = TimeSpan.FromMilliseconds(167);

    private static Windows.UI.ViewManagement.UISettings? _ui;

    /// <summary>True when controls may animate.</summary>
    public static bool Enabled
    {
        get
        {
            try
            {
                var o = App.Options;
                if (o.IsSnapshot || o.IsWalk) return false;
                return (_ui ??= new Windows.UI.ViewManagement.UISettings()).AnimationsEnabled;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return false;
            }
        }
    }

    /// <summary>Calls <paramref name="apply"/> with 0 → 1 (cubic decelerate) over <see cref="Grow"/>, once per frame,
    /// ending exactly at 1. Without motion it calls apply(1) at once. Returns an action that stops it early (at 1);
    /// controls keep it and call it on Unloaded, so the Rendering handler never outlives the control. If Windows turns
    /// animation effects off mid-way, the next frame jumps to the end.</summary>
    public static Action Run(Action<double> apply) => Run(apply, Grow);

    /// <summary>Fades <paramref name="element"/> in over <see cref="Enter"/> (decelerate); at once without motion.</summary>
    public static void FadeIn(Microsoft.UI.Xaml.UIElement element) => Run(t => element.Opacity = t, Enter);

    /// <summary>As <see cref="Run(Action{double})"/>, over <paramref name="duration"/>.</summary>
    public static Action Run(Action<double> apply, TimeSpan duration)
    {
        if (!Enabled)
        {
            apply(1);
            return () => { };
        }
        var start = DateTime.UtcNow;
        var done = false;
        void Tick(object? s, object e)
        {
            if (done) return;
            if (!Enabled)
            {
                Stop();
                return;
            }
            var t = Math.Clamp((DateTime.UtcNow - start).TotalMilliseconds / duration.TotalMilliseconds, 0, 1);
            apply(1 - Math.Pow(1 - t, 3));
            if (t >= 1) Stop();
        }
        void Stop()
        {
            if (done) return;
            done = true;
            CompositionTarget.Rendering -= Tick;
            apply(1);
        }
        apply(0);
        CompositionTarget.Rendering += Tick;
        return Stop;
    }
}
