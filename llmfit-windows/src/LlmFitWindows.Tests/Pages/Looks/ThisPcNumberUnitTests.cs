using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.Looks;

/// <summary>On This PC a number could be left at the end of a line without its unit, and a "|" could stand alone
/// at a line end in the Graphics and Backend tiles. Shown numbers keep their unit, and a "|" keeps the word
/// after it: word joiner plus no-break space (a no-break space alone still breaks in a WinUI TextBlock). Only
/// the page's shown strings change: texts that are copied or compared (the Core view texts, the doctor
/// report) keep their plain spaces.</summary>
public sealed class ThisPcNumberUnitTests
{
    private static string PageSource => File.ReadAllText(Path.Combine(
        TestPaths.AppRoot, "src", "LlmFitWindows.App", "Pages", "ThisPcPage.xaml.cs"));

    [Fact]
    public void Summary_line_keeps_each_number_with_its_unit()
    {
        Assert.Contains("\\u2060\\u00A0GB avail", PageSource);
        Assert.Contains("\\u2060\\u00A0GB total", PageSource);
    }

    [Fact]
    public void Summary_and_tiles_keep_a_bar_with_the_word_after_it()
    {
        Assert.Contains("|\\u2060\\u00A0\\u00A0\\u00A0{ramSummary}", PageSource);
        Assert.Contains("|\\u2060\\u00A0\\u00A0\\u00A0{gpuSummary}", PageSource);
        Assert.Contains("|\\u2060\\u00A0\\u00A0Count:", PageSource);
        Assert.Contains("|\\u2060\\u00A0\\u00A0GPU", PageSource);
    }

    [Fact]
    public void Units_added_by_the_page_join_with_word_joiner_and_no_break_space()
    {
        var at = PageSource.IndexOf("private static string WithUnit", StringComparison.Ordinal);
        Assert.True(at >= 0);
        Assert.Contains("Replace(\" \", \"\\u2060\\u00A0\")", PageSource[at..]);
    }
}
