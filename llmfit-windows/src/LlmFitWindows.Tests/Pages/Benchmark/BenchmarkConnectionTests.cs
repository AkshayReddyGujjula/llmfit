using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Benchmark;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.Benchmark;

public sealed class BenchmarkConnectionTests
{
    [Theory]
    [InlineData("Error: Warmup request failed: (os error 10060)")]
    [InlineData("Error: Warmup request failed: (os error 11001)")]
    [InlineData("Error: Request timed out")]
    [InlineData("Error: failed to lookup address information")]
    public void ConnectionTimeoutAndLookupErrorsShowServerAdvice(string stderr)
    {
        var state = BenchmarkSession.Finish(new BenchmarkViewState(), new LongCommandOutcome
        {
            State = LongCommandState.Failed,
            ExitCode = 1,
            StderrLines = [stderr],
        });

        Assert.Equal(BenchProblem.ProviderNotRunning, state.Problem);
        Assert.Equal(BenchmarkViewState.NoServerAdvice, state.Advice);
    }
}
