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
    public async Task TryStart_NeverWaitsLong_ForASlowFirstVersionCheck_AndTryStartAsyncWaitsForIt()
    {
        using var fake = new FakeEngine().VersionDelay(3000);
        fake.Scenario(new { steps = new object[] { new { hang = true } } });
        using var host = fake.Host();

        var sw = System.Diagnostics.Stopwatch.StartNew();
        Assert.False(host.Long.TryStart(LlmFitCommands.Update(), out var none, out var why));
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(1), $"TryStart blocked for {sw.Elapsed}");
        Assert.Null(none);
        Assert.Equal(LongCommandRunner.CheckingEngineMessage, why);
        Assert.Null(host.Long.BusyKind);

        var start = await host.Long.TryStartAsync(LlmFitCommands.Update()).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.True(start.Started, start.Reason);
        Assert.Equal(LlmFitCommandKind.Update, host.Long.BusyKind);

        // The check is done now, so TryStart answers at once (here: busy).
        sw.Restart();
        Assert.False(host.Long.TryStart(LlmFitCommands.Update(), out _, out var busy));
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(1));
        Assert.Contains("Another long task is running (update)", busy);
        var second = await host.Long.TryStartAsync(LlmFitCommands.Update());
        Assert.False(second.Started);
        Assert.Contains("update", second.Reason);

        start.Command!.Cancel();
        Assert.Equal(LongCommandState.Cancelled, (await start.Command.Completion.WaitAsync(TimeSpan.FromSeconds(20))).State);
    }

    [Fact]
    public async Task TryStartAsync_RefusesATooOldEngine_AndStopsWaitingOnCancel()
    {
        using var fake = new FakeEngine().Version("llmfit 1.1.21");
        fake.Scenario(new { steps = new object[] { new { hang = true } } });
        using (var host = fake.Host())
        {
            var old = await host.Long.TryStartAsync(LlmFitCommands.Update());
            Assert.False(old.Started);
            Assert.Contains("1.1.21", old.Reason);
        }

        fake.Version("llmfit 1.1.22").VersionDelay(5000);
        using var slow = fake.Host();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => slow.Long.TryStartAsync(LlmFitCommands.Update(), ct: cts.Token));
        Assert.Null(slow.Long.BusyKind);
    }

    [Fact]
    public void CommandWord_IsLlmfitsName() =>
        Assert.Equal("hf-search", LongCommandRunner.CommandWord(LlmFitCommandKind.HfSearch));

    [Fact]
    public void TryHold_WithCancelCallback_InvokesOnCancelCurrentAndDispose()
    {
        using var fake = new FakeEngine();
        using var runner = fake.LongRunner();
        var cancelled = 0;
        using (var hold = runner.TryHold(LlmFitCommandKind.Run, () => Interlocked.Increment(ref cancelled), out var why))
        {
            Assert.NotNull(hold);
            Assert.Null(why);
            Assert.Equal(LlmFitCommandKind.Run, runner.BusyKind);
            runner.CancelCurrent();
            Assert.Equal(1, Volatile.Read(ref cancelled));
        }
        Assert.Null(runner.BusyKind);

        var disposedCancelled = 0;
        var hold2 = runner.TryHold(LlmFitCommandKind.Run, () => Interlocked.Increment(ref disposedCancelled), out _);
        Assert.NotNull(hold2);
        runner.Dispose();
        Assert.Equal(1, Volatile.Read(ref disposedCancelled));
        hold2!.Dispose();
    }

    [Fact]
    public async Task TryStartAsync_ReservesSlotDuringVersionCheck_AndBeginClosingBlocksLaunchAndNewStarts()
    {
        using var fake = new FakeEngine().VersionDelay(1200);
        fake.Scenario(new { log = fake.LogFile, steps = new object[] { new { hang = true } }, exit = 0 });
        using var host = fake.Host();

        var pending = host.Long.TryStartAsync(LlmFitCommands.Download(new DownloadOptions { Model = "a/b" }));
        // The slot is reserved synchronously before the async version check returns, so app close sees it immediately.
        Assert.Equal(LlmFitCommandKind.Download, host.Long.BusyKind);
        Assert.True(host.Long.IsBusy);

        // Concurrent starts see the reserved slot and are refused.
        var concurrent = await host.Long.TryStartAsync(LlmFitCommands.Update());
        Assert.False(concurrent.Started);
        Assert.Contains("Another long task", concurrent.Reason);

        // Accepting close stops the pending reservation from launching once the version check finishes.
        host.Long.BeginClosing();
        Assert.True(host.Long.IsClosing);

        var outcome = await pending.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.False(outcome.Started);
        Assert.Equal(LlmFitMessages.Closing, outcome.Reason);
        Assert.Null(host.Long.BusyKind);
        Assert.Empty(fake.LogLines());

        // New starts and holds are refused immediately after BeginClosing.
        var afterClose = await host.Long.TryStartAsync(LlmFitCommands.Update());
        Assert.False(afterClose.Started);
        Assert.Equal(LlmFitMessages.Closing, afterClose.Reason);
        Assert.False(host.Long.TryStart(LlmFitCommands.Update(), out _, out var syncWhy));
        Assert.Equal(LlmFitMessages.Closing, syncWhy);
        Assert.Null(host.Long.TryHold(LlmFitCommandKind.HfSearch, out var holdWhy));
        Assert.Equal(LlmFitMessages.Closing, holdWhy);
    }
}
