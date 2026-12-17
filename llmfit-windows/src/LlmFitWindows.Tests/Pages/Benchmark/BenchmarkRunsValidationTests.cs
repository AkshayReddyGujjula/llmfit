using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Benchmark;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.Benchmark;

[Collection(ProcessCollection.Name)]
public sealed class BenchmarkRunsValidationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RefusesZeroRunsBeforeStartingLlmfit(bool unsigned)
    {
        using var fake = new FakeEngine().Fixtures().Case("bench/success-ollama").Log();
        using var host = fake.Host();
        var request = unsigned ? new BenchmarkRequest { RunsU32 = 0 } : new BenchmarkRequest { Runs = 0 };
        var start = await new BenchmarkSession(host).StartAsync(request);
        if (start.Command is { } command) await command.Completion.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.False(start.Started);
        Assert.Equal("Number of runs must be a whole number from 1 to 4294967295.", start.Reason);
        Assert.Empty(fake.LogLines());
    }
}
