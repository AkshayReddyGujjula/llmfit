using LlmFitWindows.Core.ViewState;

namespace LlmFitWindows.Tests.Pages;

public sealed class AnswerScrollTests
{
    [Theory]
    [InlineData(0, 600, 100, 80)]     // all of it is visible
    [InlineData(0, 600, 520, 80)]     // down to the last pixel
    [InlineData(300, 600, 360, 2000)] // a long answer: enough of it is visible
    public void StaysWhenTheAnswerCanBeSeen(double offset, double view, double top, double height) =>
        Assert.Null(AnswerScroll.Offset(offset, view, top, height));

    [Theory]
    [InlineData(0, 600, 700, 80, 684)]     // starts below the visible area
    [InlineData(200, 600, 590, 80, 774)]   // only its edge is visible
    [InlineData(0, 725, 622, 180, 606)]    // Plan without a model: its sentence is cut by the edge
    [InlineData(200, 600, 500, 2000, 684)] // too little of a long answer is visible
    [InlineData(500, 600, -400, 130, 84)]  // above it: Benchmark's running card while Start is at the page's end
    [InlineData(5, 600, -2, 130, 0)]       // never before the start of the page
    public void ScrollsToTheAnswerWithAGapAboveIt(double offset, double view, double top, double height, double expected) =>
        Assert.Equal(expected, AnswerScroll.Offset(offset, view, top, height));

    [Theory]
    [InlineData(0, 700, 80)]
    [InlineData(600, 700, 0)]
    [InlineData(double.NaN, 700, 80)]
    public void StaysBeforeThePageIsLaidOut(double view, double top, double height) =>
        Assert.Null(AnswerScroll.Offset(0, view, top, height));

    [Theory]
    [InlineData(null, 300, 900, false)] // no scroll of this press yet
    [InlineData(300.0, 300.4, 900, false)] // where the page was left
    [InlineData(300.0, 100, 900, true)]  // scrolled up
    [InlineData(300.0, 600, 900, true)]  // scrolled down
    [InlineData(300.0, 200, 200, false)] // at the very end: the page got shorter
    public void KnowsWhenTheUserScrolledOn(double? left, double offset, double scrollable, bool expected) =>
        Assert.Equal(expected, AnswerScroll.UserScrolled(left, offset, scrollable));
}
