using LlmFitWindows.Core.Engine;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Engine;

/// <summary>The one-long-task slot as the app's close check and the pages see it (about-settings-updates review).</summary>
[Collection(ProcessCollection.Name)]
public sealed class LongTaskSlotTests
{
    [Fact]
    public async Task BusyKind_ReportsAHeldHfSearch_AndARunningCommand()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { steps = new object[] { new { sleep_ms = 1500 }, new { out_file = Path.Combine(TestPaths.RealFixtures, "hf-search.txt") } }, exit = 0 });
        using var host = fake.Host();
        var changes = 0;
        host.Long.BusyChanged += () => Interlocked.Increment(ref changes);
        Assert.Null(host.Long.BusyKind);
        Assert.False(host.Long.IsBusy);

        var search = host.Client.HfSearchAsync("qwen");
        Assert.Equal(LlmFitCommandKind.HfSearch, host.Long.BusyKind);
        Assert.True(host.Long.IsBusy);
        Assert.False(host.Long.IsRunning); // no LongCommand runs: IsRunning keeps its meaning
        Assert.Null(host.Long.Current);
        Assert.True((await search).IsOk);
        Assert.Null(host.Long.BusyKind);
        Assert.False(host.Long.IsBusy);
        Assert.True(Volatile.Read(ref changes) >= 2, $"{changes} BusyChanged events");

        fake.Scenario(new { steps = new object[] { new { hang = true } } });
        Assert.True(host.Long.TryStart(LlmFitCommands.Update(), out var cmd, out var why), why);
        Assert.Equal(LlmFitCommandKind.Update, host.Long.BusyKind);
        Assert.True(host.Long.IsBusy);
        cmd!.Cancel();
        await cmd.Completion.WaitAsync(TimeSpan.FromSeconds(20));
        await LlmFitRunnerTests.WaitForAsync(() => host.Long.BusyKind is null, 5_000);
        Assert.Null(host.Long.BusyKind);
    }

    [Fact]
    public void CommandWord_IsLlmfitsName() =>
        Assert.Equal("hf-search", LongCommandRunner.CommandWord(LlmFitCommandKind.HfSearch));
}
