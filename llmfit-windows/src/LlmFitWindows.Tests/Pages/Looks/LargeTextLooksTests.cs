using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.Looks;

/// <summary>At 200 to 225 percent Windows text size, words in fixed-height rows and pills were cut in half. The
/// styles grow instead: a smallest height, never a fixed one, around text.</summary>
public sealed class LargeTextLooksTests
{
    private static string Style(string key)
    {
        var xaml = File.ReadAllText(Path.Combine(TestPaths.AppRoot, "src", "LlmFitWindows.App", "Themes", "Tokens.xaml"));
        var start = xaml.IndexOf($"x:Key=\"{key}\"", StringComparison.Ordinal);
        Assert.True(start >= 0, $"style {key} not found");
        var end = xaml.IndexOf("</Style>", start, StringComparison.Ordinal);
        return xaml[start..end];
    }

    [Theory]
    [InlineData("PillBorderStyle", "24")]
    [InlineData("PageHeaderRowStyle", "36")]
    [InlineData("PageHeaderButtonStyle", "36")]
    [InlineData("InfoButtonStyle", "28")]
    [InlineData("BadgeBorderStyle", "18")]
    public void Text_rows_and_chips_have_a_smallest_height_not_a_fixed_one(string key, string height)
    {
        var style = Style(key);
        Assert.Contains($"Property=\"MinHeight\" Value=\"{height}\"", style);
        Assert.DoesNotContain("Property=\"Height\"", style);
    }

    [Fact]
    public void Overflow_chip_button_has_no_fixed_height()
    {
        var style = Style("OverflowChipButtonStyle");
        Assert.Contains("Property=\"MinHeight\" Value=\"24\"", style);
        Assert.DoesNotContain("Property=\"Height\"", style);
    }

    [Fact]
    public void Menu_product_name_wraps_instead_of_running_past_the_pane()
    {
        var xaml = File.ReadAllText(Path.Combine(TestPaths.AppRoot, "src", "LlmFitWindows.App", "MainWindow.xaml"));
        var at = xaml.IndexOf("MenuProductName", StringComparison.Ordinal);
        Assert.True(at >= 0);
        var header = xaml[Math.Max(0, at - 900)..at];
        Assert.Contains("<Grid", header); // the name gets the pane's remaining width, so it can wrap
        Assert.DoesNotContain("TextWrapping=\"NoWrap\"", xaml[at..xaml.IndexOf("/>", at)]);
    }
}
