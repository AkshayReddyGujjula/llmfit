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
