using LlmFitWindows.Core.ViewState.Compare;

namespace LlmFitWindows.Tests.Pages.Compare;

/// <summary>A Compare table on a very narrow window fits its card: nothing is cut off.</summary>
public sealed class CompareNarrowTableTests
{
    [Theory]
    [InlineData(1200, 150, 180)]
    [InlineData(600, 150, 180)]
    [InlineData(346, 150, 180)] // 150 + 16 + 180: one model column just fits.
    public void Normal_widths_keep_the_usual_columns(double width, double label, double modelMin)
    {
        Assert.Equal((label, modelMin), CompareTableLayout.Columns(width));
    }

    [Theory]
    [InlineData(345, 149)]
    [InlineData(318, 122)] // a window of about 400: page margins and card padding taken off.
    [InlineData(259, 72)]
    [InlineData(200, 72)]
    public void A_narrow_table_shrinks_its_label_column_and_drops_the_model_minimum(double width, double label)
    {
        var (labelWidth, modelMinWidth) = CompareTableLayout.Columns(width);
        Assert.Equal(label, labelWidth);
        Assert.Equal(0, modelMinWidth);
        // The one model column shown gets the rest of the card: it is there, and the table fits.
        var modelWidth = width - labelWidth - CompareTableLayout.TableSpacing;
        Assert.True(modelWidth >= 90, $"model column {modelWidth} at width {width}");
        Assert.True(labelWidth + CompareTableLayout.TableSpacing + modelMinWidth <= width);
    }

    [Theory]
    [InlineData(0, 5, 1)]
    [InlineData(318, 2, 1)]
    [InlineData(346, 2, 1)]
    [InlineData(542, 20, 2)]
    [InlineData(1200, 3, 3)]
    [InlineData(1200, 0, 1)]
    public void Models_that_fit_are_clamped_to_at_least_one(double width, int count, int expected) =>
        Assert.Equal(expected, CompareTableLayout.ModelsThatFit(width, count));

    [Fact]
    public void Unknown_width_keeps_the_normal_columns()
    {
        Assert.Equal((150d, 180d), CompareTableLayout.Columns(0));
        Assert.Equal((150d, 180d), CompareTableLayout.Columns(double.NaN));
    }
}
