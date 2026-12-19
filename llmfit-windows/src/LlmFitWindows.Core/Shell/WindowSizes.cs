namespace LlmFitWindows.Core.Shell;

/// <summary>The main window's smallest size, start size and start position in real pixels, fitted to the work area of
/// its screen so the whole window is always inside it.</summary>
public readonly record struct WindowFitting(int MinWidth, int MinHeight, int StartWidth, int StartHeight, int X, int Y);

/// <summary>Fits the main window to the screen's work area (without the task bar). Small screens at high scaling can
/// be smaller than 960 x 540 logical pixels; the smallest size then becomes the work area itself, so the bottom and
/// right edge stay reachable.</summary>
public static class WindowSizes
{
    public const int MinWidth = 960, MinHeight = 540;
    public const int StartWidth = 1280, StartHeight = 800;

    /// <summary>Fits the window to the work area at <paramref name="workX"/>, <paramref name="workY"/> with
    /// <paramref name="workWidth"/> x <paramref name="workHeight"/> real pixels and DPI <paramref name="scale"/>
    /// (1 = 96 dpi). The smallest size is the smaller of 960 x 540 logical and the work area; the start size is the
    /// smaller of 1280 x 800 logical and the work area. The position is the middle of the work area, so the window lies
    /// completely inside it, also on a secondary screen left of or above the primary one. A missing scale counts as
    /// 100%.</summary>
    public static WindowFitting Fit(int workX, int workY, int workWidth, int workHeight, double scale)
    {
        if (!double.IsFinite(scale) || scale <= 0) scale = 1;
        if (workWidth <= 0 || workHeight <= 0) // no screen to read: the usual sizes, never a window without size
            return new(Pixels(MinWidth, scale), Pixels(MinHeight, scale), Pixels(StartWidth, scale), Pixels(StartHeight, scale), workX, workY);
        var minWidth = Math.Min(Pixels(MinWidth, scale), workWidth);
        var minHeight = Math.Min(Pixels(MinHeight, scale), workHeight);
        var startWidth = Math.Min(Pixels(StartWidth, scale), workWidth);
        var startHeight = Math.Min(Pixels(StartHeight, scale), workHeight);
        var x = workX + (workWidth - startWidth) / 2;
        var y = workY + (workHeight - startHeight) / 2;
        return new(minWidth, minHeight, startWidth, startHeight, x, y);
    }

    private static int Pixels(int logical, double scale) => (int)Math.Round(logical * scale);
}
