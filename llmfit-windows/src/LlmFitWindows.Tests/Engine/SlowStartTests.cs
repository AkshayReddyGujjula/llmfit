using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.Wire;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Engine;

/// <summary>A virus scanner holds up Windows while it creates llmfit, after the version check has passed: the calling
/// thread (the window's) goes on, and Cancel or closing the app in that time means that llmfit never runs.</summary>
[Collection(ProcessCollection.Name)]
public sealed class SlowStartTests
{
    private static string SystemJson => Path.Combine(TestPaths.RealFixtures, "system.json");

    /// <summary>A fake that logs every start, with the version check already done, and a creation that waits.</summary>
    private static async Task<(FakeEngine Fake, EngineHost Host)> ReadyAsync(object step)
    {
        var fake = new FakeEngine();
        fake.Scenario(new { log = fake.LogFile, steps = new[] { step }, exit = 0 });
        var host = fake.Host();
        Assert.True((await host.CheckEngineAsync()).IsReady);
        Assert.Empty(fake.LogLines());
        return (fake, host);
    }

    [Fact]
    public async Task QuickCommand_TheCallerGoesOn_WhileWindowsCreatesLlmfit()
    {
        var (fake, host) = await ReadyAsync(new { out_file = SystemJson });
        using var _ = fake;
        using var __ = host;
        using var scanner = new FolderGate();
        EngineProcess.BeforeCreateProcessForTests = scanner.Ask;
        try
        {
            var call = await Soon.ReturnsAsync(() => host.Client.SystemAsync());
            await LlmFitRunnerTests.WaitForAsync(() => scanner.Asked == 1, 10_000);
            Assert.False(call.IsCompleted);
            scanner.Open();
            var r = await call.WaitAsync(TimeSpan.FromSeconds(20));
            Assert.True(r.IsOk, r.Message);
        }
        finally
        {
            EngineProcess.BeforeCreateProcessForTests = null;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task QuickCommand_StoppedWhileWindowsCreatesLlmfit_ItNeverRuns(bool closing)
    {
        var (fake, host) = await ReadyAsync(new { out_file = SystemJson });
        using var _ = fake;
        using var __ = host;
        using var scanner = new FolderGate();
        using var cts = new CancellationTokenSource();
        var created = new Created();
        EngineProcess.BeforeCreateProcessForTests = scanner.Ask;
        try
        {
            var call = await Soon.ReturnsAsync(() => host.Client.SystemAsync(ct: cts.Token));
            await LlmFitRunnerTests.WaitForAsync(() => scanner.Asked == 1, 10_000);
            if (closing) await Soon.AnswersAsync(() => { host.Dispose(); return Task.FromResult(0); });
            else await cts.CancelAsync();
            scanner.Open();
            Assert.Equal(LlmFitStatus.Cancelled, (await call.WaitAsync(TimeSpan.FromSeconds(20))).Status);
        }
        finally
        {
            EngineProcess.BeforeCreateProcessForTests = null;
            created.Dispose();
        }
        created.AssertOneThatNeverRan(fake);
    }

    [Fact]
    public async Task LongCommand_TheCallerAndTheSlotQuestionsGoOn_WhileWindowsCreatesLlmfit()
    {
        var (fake, host) = await ReadyAsync(new { hang = true });
        using var _ = fake;
        using var __ = host;
        using var scanner = new FolderGate();
        EngineProcess.BeforeCreateProcessForTests = scanner.Ask;
        try
        {
            var first = await Soon.ReturnsAsync(() => host.Long.TryStartAsync(LlmFitCommands.Update()));
            await LlmFitRunnerTests.WaitForAsync(() => scanner.Asked == 1, 10_000);

            // What the window asks in the meantime is answered at once, and a second start finds the slot taken.
            var second = await Soon.AnswersAsync(() => host.Long.TryStartAsync(LlmFitCommands.Update()));
            Assert.False(second.Started);
            Assert.Contains("Another long task is running (update)", second.Reason);
            Assert.Equal(LlmFitCommandKind.Update, await Soon.AnswersAsync(() => Task.FromResult(host.Long.BusyKind)));
            Assert.Null(host.Long.Current);
            Assert.False(first.IsCompleted);

            scanner.Open();
            var start = await first.WaitAsync(TimeSpan.FromSeconds(20));
            Assert.True(start.Started, start.Reason);
            Assert.Same(start.Command, host.Long.Current);
            await LlmFitRunnerTests.WaitForAsync(() => fake.LoggedPids("PID").Count == 1, 15_000);
            start.Command!.Cancel();
            Assert.Equal(LongCommandState.Cancelled, (await start.Command.Completion.WaitAsync(TimeSpan.FromSeconds(20))).State);
            Assert.Null(host.Long.BusyKind);
            Assert.Equal(1, scanner.Asked);
        }
        finally
        {
            EngineProcess.BeforeCreateProcessForTests = null;
        }
    }

    [Theory]
    [InlineData("token")]
    [InlineData("stop")]
    [InlineData("close accepted")]
    [InlineData("app ends")]
    public async Task LongCommand_StoppedWhileWindowsCreatesLlmfit_ItNeverRuns(string how)
    {
        var (fake, host) = await ReadyAsync(new { hang = true });
        using var _ = fake;
        using var __ = host;
        using var scanner = new FolderGate();
        using var cts = new CancellationTokenSource();
        var created = new Created();
        EngineProcess.BeforeCreateProcessForTests = scanner.Ask;
        try
        {
            var call = await Soon.ReturnsAsync(() => host.Long.TryStartAsync(LlmFitCommands.Update(), ct: cts.Token));
            await LlmFitRunnerTests.WaitForAsync(() => scanner.Asked == 1, 10_000);
            await Soon.AnswersAsync(() =>
            {
                if (how == "token") cts.Cancel();
                else if (how == "stop") host.Long.CancelCurrent();
                else if (how == "close accepted") host.Long.BeginClosing();
                else host.Dispose();
                return Task.FromResult(0);
            });
            scanner.Open();
            if (how == "token")
            {
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call.WaitAsync(TimeSpan.FromSeconds(20)));
            }
            else
            {
                var start = await call.WaitAsync(TimeSpan.FromSeconds(20));
                Assert.False(start.Started);
                Assert.Equal(how == "stop" ? LlmFitMessages.Cancelled : LlmFitMessages.Closing, start.Reason);
            }
            Assert.Null(host.Long.BusyKind); // the slot is free again
            Assert.Null(host.Long.Current);
        }
        finally
        {
            EngineProcess.BeforeCreateProcessForTests = null;
            created.Dispose();
        }
        created.AssertOneThatNeverRan(fake);
    }

    /// <summary>Notes every process that Windows creates.</summary>
    private sealed class Created : IDisposable
    {
        private readonly List<int> _pids = [];

        public Created() => EngineProcess.AfterCreateProcessForTests = (process, _) =>
        {
            lock (_pids) _pids.Add(GetProcessId(process));
        };

        public void Dispose() => EngineProcess.AfterCreateProcessForTests = null;

        public void AssertOneThatNeverRan(FakeEngine fake)
        {
            lock (_pids) Assert.True(FakeEngine.WaitGone(Assert.Single(_pids), TimeSpan.FromSeconds(5)), "llmfit is still there");
            Assert.Empty(fake.LogLines());
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern int GetProcessId(IntPtr process);
    }
}
