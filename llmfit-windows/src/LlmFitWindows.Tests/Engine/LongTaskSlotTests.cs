using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.Shell;
using LlmFitWindows.Core.ViewState.GetModels;
using LlmFitWindows.Tests.Pages.GetModels;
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
        using var fake = new FakeEngine().Version("llmfit 1.1.22");
        fake.Scenario(new { steps = new object[] { new { hang = true } } });
        using (var host = fake.Host())
        {
            var old = await host.Long.TryStartAsync(LlmFitCommands.Update());
            Assert.False(old.Started);
            Assert.Contains("1.1.22", old.Reason);
        }

        fake.Version("llmfit 1.1.24").VersionDelay(5000);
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
        // With a proxy of the user's own Windows is not asked, so the version check is the first thing the start waits for.
        using var host = fake.Host(proxy: new WindowsProxy(_ => null, name => name == "HTTPS_PROXY" ? "http://proxy:8080" : null, Patience));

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

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    /// <summary>Windows needs a while to name the proxy, and the app closes in the meantime.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClosingWhileWindowsLooksForTheProxy_StartsNothing(bool dispose)
    {
        using var answer = new ManualResetEventSlim();
        using var fake = new FakeEngine();
        fake.Scenario(new { log = fake.LogFile, steps = new object[] { new { hang = true } }, exit = 0 });
        using var host = fake.Host(proxy: new WindowsProxy(_ => { answer.Wait(Patience); return null; }, _ => null, Patience));
        await ClosesBeforeTheAnswer(fake, host, LlmFitCommands.Download(new DownloadOptions { Model = "a/b" }), answer, dispose);
    }

    /// <summary>The same for a model server while the saved llama.cpp folder gives no answer yet.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClosingWhileTheLlamaCppFolderGivesNoAnswer_StartsNoServer(bool dispose)
    {
        using var answer = new ManualResetEventSlim();
        using var fake = new FakeEngine();
        fake.Scenario(new { log = fake.LogFile, steps = new object[] { new { hang = true } }, exit = 0 });
        using var host = fake.Host(() => new EngineDefaults { LlamaCppPath = @"Z:\llama" },
            llamaCppFolder: new LlamaCppFolder(_ => { answer.Wait(Patience); return true; }, Patience));
        await ClosesBeforeTheAnswer(fake, host, LlmFitCommands.Run(new RunOptions { Model = "a.gguf", Server = true, Port = 8080 }), answer, dispose);
    }

    private static async Task ClosesBeforeTheAnswer(FakeEngine fake, EngineHost host, LlmFitInvocation invocation,
        ManualResetEventSlim answer, bool dispose)
    {
        var pending = host.Long.TryStartAsync(invocation);
        Assert.False(pending.IsCompleted);
        if (dispose) host.Dispose();
        else host.Long.BeginClosing();
        answer.Set();

        var start = await pending.WaitAsync(Patience);
        Assert.False(start.Started);
        Assert.Equal(LlmFitMessages.Closing, start.Reason);
        Assert.Null(host.Long.BusyKind);
        Assert.Empty(fake.LogLines());
    }

    [Fact]
    public async Task TwoStartsWhileWindowsLooksForTheProxy_RunOnlyOne()
    {
        using var answer = new ManualResetEventSlim();
        using var fake = new FakeEngine();
        fake.Scenario(new { log = fake.LogFile, steps = new object[] { new { hang = true } }, exit = 0 });
        using var host = fake.Host(proxy: new WindowsProxy(_ => { answer.Wait(Patience); return null; }, _ => null, Patience));

        var download = host.Long.TryStartAsync(LlmFitCommands.Download(new DownloadOptions { Model = "a/b" }));
        var update = host.Long.TryStartAsync(LlmFitCommands.Update());
        answer.Set();
        var starts = await Task.WhenAll(download, update).WaitAsync(Patience);

        var running = Assert.Single(starts, s => s.Started).Command!;
        Assert.Contains("Another long task", Assert.Single(starts, s => !s.Started).Reason);
        Assert.Equal(running.Kind, host.Long.BusyKind);
        await Wait.UntilAsync(() => Runs(fake) > 0);
        running.Cancel();
        await running.Completion.WaitAsync(Patience);
        Assert.Equal(1, Runs(fake));
        await Wait.UntilAsync(() => host.Long.BusyKind is null);
    }

    [Fact]
    public async Task TheSlotIsTaken_OnceWindowsHasNamedTheProxy()
    {
        using var answer = new ManualResetEventSlim();
        using var fake = new FakeEngine().VersionDelay(1200);
        fake.Scenario(new { log = fake.LogFile, steps = new object[] { new { hang = true } }, exit = 0 });
        using var host = fake.Host(proxy: new WindowsProxy(_ => { answer.Wait(Patience); return null; }, _ => null, Patience));

        var pending = host.Long.TryStartAsync(LlmFitCommands.Download(new DownloadOptions { Model = "a/b" }));
        answer.Set();
        await Wait.UntilAsync(() => host.Long.BusyKind is not null);
        Assert.Equal(LlmFitCommandKind.Download, host.Long.BusyKind);
        Assert.Contains("Another long task", (await host.Long.TryStartAsync(LlmFitCommands.Update())).Reason);

        var start = await pending.WaitAsync(Patience);
        Assert.True(start.Started, start.Reason);
        Assert.Equal(LlmFitCommandKind.Download, host.Long.BusyKind);
        start.Command!.Cancel();
        await start.Command.Completion.WaitAsync(Patience);
        await Wait.UntilAsync(() => host.Long.BusyKind is null);
    }

    private static int Runs(FakeEngine fake) => fake.LogLines().Count(l => l.StartsWith("ARGS", StringComparison.Ordinal));

    [Fact]
    public async Task ShellCloseFlow_WithPendingServerStart_ChecksKeepRunningAndStopAndClose()
    {
        // Choice 1: Keep running -> pending server completes version check, launches with expected argv + child, and Stop kills both.
        using (var keepFake = new FakeEngine().VersionDelay(600))
        {
            keepFake.Scenario(new
            {
                log = keepFake.LogFile,
                spawn_child = true,
                steps = new object[]
                {
                    new { @out = "Starting llama-server on port 8080 with a.gguf...\n" },
                    new { sleep_ms = 150 },
                    new { err = "main: server is listening on http://127.0.0.1:8080 - starting the main loop\n" },
                    new { hang = true },
                },
                exit = 0,
            });
            using var host = keepFake.Host();
            var hooks = new ShellHooks();
            using var wired = hooks.WireEngine(host);
            var session = new GetModelsSession(host, new TestNetwork(), new RecordingTerminal());

            var serverTask = session.StartServerAsync(new RunRequest { Model = "a.gguf", Port = 8080 });
            await Wait.UntilAsync(() => session.State.Server.Phase == ServerPhase.Starting && host.Long.BusyKind is not null);

            CloseDecision? keepDecision = null;
            var keepAccepted = await hooks.AcceptCloseAsync(d =>
            {
                keepDecision = d;
                return Task.FromResult(false); // Keep running
            });
            Assert.False(keepAccepted);
            Assert.NotNull(keepDecision);
            Assert.True(keepDecision!.MustAsk);
            Assert.Contains("A model is still running.", keepDecision.Running);
            Assert.False(host.Long.IsClosing);

            var started = await serverTask.WaitAsync(TimeSpan.FromSeconds(20));
            Assert.True(started.Started, started.Reason);
            await Wait.UntilAsync(() => session.State.Server.Phase == ServerPhase.Running && keepFake.LoggedPids("CHILD").Count > 0);

            var lines = keepFake.LogLines();
            Assert.Contains(lines, l => l.Contains("ARGS --no-dashboard|run|--server|--port=8080|--json|--|a.gguf", StringComparison.Ordinal));
            var serverPids = keepFake.LoggedPids("PID");
            var childPids = keepFake.LoggedPids("CHILD");
            Assert.NotEmpty(serverPids);
            Assert.NotEmpty(childPids);

            session.StopServer();
            await Wait.UntilAsync(() => session.State.Server.Phase == ServerPhase.Stopped);
            foreach (var pid in serverPids.Concat(childPids))
                Assert.True(FakeEngine.WaitGone(pid, TimeSpan.FromSeconds(5)), $"process {pid} stayed alive after Stop");
        }

        // Choice 2: Stop and close -> AcceptCloseAsync gates launches synchronously before the yield into shutdown disposal.
        using (var stopFake = new FakeEngine().VersionDelay(800))
        {
            stopFake.Scenario(new
            {
                log = stopFake.LogFile,
                spawn_child = true,
                steps = new object[] { new { hang = true } },
                exit = 0,
            });
            using var host = stopFake.Host();
            var hooks = new ShellHooks();
            using var wired = hooks.WireEngine(host);
            var session = new GetModelsSession(host, new TestNetwork(), new RecordingTerminal());

            var pending = session.StartServerAsync(new RunRequest { Model = "a.gguf", Port = 8080 });
            await Wait.UntilAsync(() => session.State.Server.Phase == ServerPhase.Starting && host.Long.BusyKind is not null);

            CloseDecision? stopDecision = null;
            var stopAccepted = await hooks.AcceptCloseAsync(d =>
            {
                stopDecision = d;
                return Task.FromResult(true); // Stop and close
            });
            Assert.True(stopAccepted);
            Assert.NotNull(stopDecision);
            Assert.True(stopDecision!.MustAsk);
            Assert.Contains("A model is still running.", stopDecision.Running);
            Assert.True(host.Long.IsClosing);

            // Simulate the yield window before background shutdown disposal runs: the version check finishes,
            // and the pending server MUST NOT launch.
            await Task.Yield();
            var outcome = await pending.WaitAsync(TimeSpan.FromSeconds(20));
            Assert.False(outcome.Started);
            Assert.Equal(LlmFitMessages.Closing, outcome.Reason);
            Assert.Empty(stopFake.LogLines());
            Assert.Empty(stopFake.LoggedPids("PID"));
            Assert.Empty(stopFake.LoggedPids("CHILD"));

            await hooks.RunShutdownAsync((_, _) => { });
            Assert.Null(host.Long.BusyKind);
        }
    }
}
