using System.Diagnostics;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Engine;

/// <summary>Start-up paths: a slow virus scanner while Windows creates llmfit.exe must not hold up the caller.</summary>
[Collection(ProcessCollection.Name)]
public sealed class EngineStartTests
{
    [Fact]
    public async Task SlowProcessCreation_DoesNotBlockTheCaller()
    {
        const int blockMs = 2000;
        using var fake = new FakeEngine().Fixtures().Version("llmfit 1.1.24");
        using var host = fake.Host();
        var callerThread = Environment.CurrentManagedThreadId;
        var hookThread = 0;
        var hookCalls = 0;
        using var hookStarted = new ManualResetEventSlim(false);
        EngineProcess.BeforeCreateProcessForTests = () =>
        {
            Interlocked.Increment(ref hookCalls);
            Volatile.Write(ref hookThread, Environment.CurrentManagedThreadId);
            hookStarted.Set();
            Thread.Sleep(blockMs);
        };
        try
        {
            var sw = Stopwatch.StartNew();
            var first = host.CheckEngineAsync();
            var second = host.CheckEngineAsync();
            var returned = sw.Elapsed;

            var results = await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(15));
            Assert.True(hookStarted.IsSet, "The check did not reach process creation.");
            Assert.True(returned < TimeSpan.FromMilliseconds(750),
                $"CheckEngineAsync blocked the caller for {returned.TotalMilliseconds:N0} ms while process creation took {blockMs} ms.");
            Assert.NotEqual(callerThread, Volatile.Read(ref hookThread));
            Assert.All(results, s => Assert.Equal(EngineState.Ready, s.State));
            Assert.Equal(1, Volatile.Read(ref hookCalls));
        }
        finally
        {
            EngineProcess.BeforeCreateProcessForTests = null;
        }
    }
}
