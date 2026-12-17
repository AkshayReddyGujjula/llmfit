using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Benchmark;
using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Tests.Pages.Benchmark;

public sealed class BenchmarkAllResultsTests
{
    [Theory]
    [InlineData(BenchMode.Throughput, 0, "0 results")]
    [InlineData(BenchMode.Throughput, 1, "1 result")]
    [InlineData(BenchMode.Quality, 2, "2 results")]
    public void AllModeExplainsOmittedResults(BenchMode mode, int count, string countText)
    {
        var document = mode == BenchMode.Quality
            ? new BenchDocument { QualityResults = Enumerable.Range(0, count).Select(_ => new QualityResult()).ToArray() }
            : new BenchDocument { Results = Enumerable.Range(0, count).Select(_ => new BenchResult()).ToArray() };
        var outcome = new LongCommandOutcome { State = LongCommandState.Done, Bench = document };
        var state = new BenchmarkViewState { Request = new BenchmarkRequest { All = true, Mode = mode } };

        var expected = $"llmfit returned {countText} and leaves out models that did not answer.";
        Assert.Equal(expected, BenchmarkSession.Finish(state, outcome).Message);
        var notAll = BenchmarkSession.Finish(state with { Request = state.Request with { All = false } }, outcome).Message;
        if (count == 0) Assert.NotEqual(expected, notAll);
        else Assert.Null(notAll);
    }
}
