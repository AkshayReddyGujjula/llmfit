using LlmFitWindows.Core.Shell;

namespace LlmFitWindows.Tests.Shell;

/// <summary>The main window fitted to the screen's work area (review 3): on a small screen at high scaling the
/// smallest size and the start size must not be larger than the work area, and the window must start inside it.</summary>
public sealed class WindowSizesTests
{
    private static void AssertInside(WindowFitting f, int x, int y, int w, int h)
    {
        Assert.InRange(f.X, x, x + w - f.StartWidth);
        Assert.InRange(f.Y, y, y + h - f.StartHeight);
        Assert.True(f.StartWidth <= w && f.StartHeight <= h);
        Assert.True(f.MinWidth <= w && f.MinHeight <= h);
        Assert.True(f.MinWidth <= f.StartWidth && f.MinHeight <= f.StartHeight);
    }

    [Fact]
    public void Full_hd_at_100_percent_uses_the_start_size_centred_in_the_work_area()
    {
        var f = WindowSizes.Fit(0, 0, 1920, 1040, 1.0);
        Assert.Equal(new WindowFitting(960, 540, 1280, 800, 320, 120), f);
        AssertInside(f, 0, 0, 1920, 1040);
    }

    [Fact]
    public void A_1366x768_laptop_at_150_percent_fits_in_its_small_work_area()
    {
        // 1366 x 768 screen, task bar about 40 px high: the whole window is inside 1366 x 728 real pixels.
        var f = WindowSizes.Fit(0, 0, 1366, 728, 1.5);
        Assert.Equal(new WindowFitting(1366, 728, 1366, 728, 0, 0), f);
        AssertInside(f, 0, 0, 1366, 728);
        // Smaller than 960 x 540 logical: the smallest size is the work area, so the bottom can be reached.
        Assert.True(f.MinWidth < 960 * 1.5);
        Assert.True(f.MinHeight < 540 * 1.5);
    }

    [Fact]
    public void Full_hd_at_200_percent_is_capped_to_the_work_area()
    {
        // 1920 x 1080 screen, task bar 48 px high, 200%.
        var f = WindowSizes.Fit(0, 0, 1920, 1032, 2.0);
        Assert.Equal(new WindowFitting(1920, 1032, 1920, 1032, 0, 0), f);
        AssertInside(f, 0, 0, 1920, 1032);
        Assert.True(f.MinHeight < 540 * 2.0);
    }

    [Fact]
    public void A_window_smaller_than_the_work_area_is_centred()
    {
        var f = WindowSizes.Fit(100, 50, 1400, 900, 1.0);
        Assert.Equal(new WindowFitting(960, 540, 1280, 800, 160, 100), f);
        AssertInside(f, 100, 50, 1400, 900);
    }

    [Fact]
    public void A_screen_left_of_the_primary_keeps_the_whole_window_inside_it()
    {
        var f = WindowSizes.Fit(-1920, -100, 1920, 1040, 1.0);
        Assert.Equal(new WindowFitting(960, 540, 1280, 800, -1600, 20), f);
        AssertInside(f, -1920, -100, 1920, 1040);
    }

    [Fact]
    public void A_missing_scale_or_an_empty_work_area_never_gives_sizes_outside_it()
    {
        var normal = WindowSizes.Fit(0, 0, 1000, 700, 1.0);
        Assert.Equal(new WindowFitting(960, 540, 1000, 700, 0, 0), normal);
        Assert.Equal(normal, WindowSizes.Fit(0, 0, 1000, 700, double.NaN));
        Assert.Equal(normal, WindowSizes.Fit(0, 0, 1000, 700, 0));

        var empty = WindowSizes.Fit(10, 20, 0, 0, 1.5);
        Assert.Equal(new WindowFitting(1440, 810, 1920, 1200, 10, 20), empty);
    }
}
