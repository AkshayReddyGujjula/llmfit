namespace LlmFitWindows.Core.ViewState;

/// <summary>Where a page scrolls after a run button was pressed, so the loading line, the answer or the problem is seen.
/// Presentation only. All sizes in logical pixels.</summary>
public static class AnswerScroll
{
    /// <summary>The space left above the target, as on Get models.</summary>
    public const double Gap = 16;

    /// <summary>How much of a tall target must be visible for the page to stay where it is. A problem's few lines fit in it.</summary>
    public const double Enough = 240;

    /// <summary>The new scroll position, or null when the target can be seen already. <paramref name="top"/> is the
    /// target's top edge measured from the top of the visible area (negative: above it).</summary>
    public static double? Offset(double offset, double viewHeight, double top, double height)
    {
        if (!(viewHeight > 0) || !(height > 0)) return null; // not laid out
        return top >= 0 && top + Math.Min(height, Enough) <= viewHeight ? null : Math.Max(0, offset + top - Gap);
    }

    /// <summary>True when the page no longer stands where the last scroll of this press left it (<paramref name="left"/>;
    /// null: no scroll yet). At the very end it may stand there only because the page got shorter.</summary>
    public static bool UserScrolled(double? left, double offset, double scrollable) =>
        left is { } at && Math.Abs(offset - at) > 1 && offset < scrollable - 1;
}
