using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.Looks;

/// <summary>On This PC a number could be left at the end of a line without its unit, and a line could start with "|"
/// or hold nothing else. Shown numbers keep their unit, a "|" in the summary keeps the word before it: word joiner plus
/// no-break space (a no-break space alone still breaks in a WinUI TextBlock). The small tiles have a line for each part
/// instead. Only the page's shown strings change: texts that are copied or compared (the Core view texts, the doctor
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
    public void No_line_starts_with_a_bar()
    {
        Assert.Contains("{cpuSummary}\\u2060\\u00A0\\u00A0\\u00A0|   {ramSummary}\\u2060\\u00A0\\u00A0\\u00A0|   {gpuSummary}", PageSource);
        Assert.Contains("\\nCount: ", PageSource);
        Assert.Contains("{sys.UnifiedMemoryText}\\nGPU", PageSource);
        Assert.DoesNotMatch(@"[^|\s] {2,}\|[^|]", PageSource);
    }

    [Fact]
    public void Units_added_by_the_page_join_with_word_joiner_and_no_break_space()
    {
        var at = PageSource.IndexOf("private static string WithUnit", StringComparison.Ordinal);
        Assert.True(at >= 0);
        Assert.Contains("Replace(\" \", \"\\u2060\\u00A0\")", PageSource[at..]);
    }
}
