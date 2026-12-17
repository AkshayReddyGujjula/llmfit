using System.Runtime.InteropServices;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.Wire;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Engine;

/// <summary>llmfit is created inside its job, so there is no moment in which a closing app leaves a suspended one.</summary>
[Collection(ProcessCollection.Name)]
public sealed class EngineJobTests
{
    private static string SystemJson => Path.Combine(TestPaths.RealFixtures, "system.json");

    [Fact]
    public async Task LlmfitIsInItsJob_FromTheMomentItExists()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { log = fake.LogFile, steps = new object[] { new { out_file = SystemJson } }, exit = 0 });
        using var runner = fake.Runner();
        bool? inJob = null;
        EngineProcess.AfterCreateProcessForTests = (process, job) => inJob = IsProcessInJob(process, job.Handle, out var yes) && yes;
        try
        {
            var r = await runner.RunAsync(LlmFitCommands.System(), LlmFitParsers.System);
            Assert.True(r.IsOk, r.Message);
        }
        finally
        {
            EngineProcess.AfterCreateProcessForTests = null;
        }
        Assert.True(inJob);
    }

    [Fact]
    public void TheJobHandleClosesBeforeLlmfitRuns_AsWhenTheAppDies_NothingStays()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { log = fake.LogFile, steps = new object[] { new { hang = true } } });
        var ended = false;
        EngineProcess.AfterCreateProcessForTests = (process, job) =>
        {
            job.Dispose();
            ended = WaitForSingleObject(process, 10_000) == 0;
        };
        try
        {
            using var proc = EngineProcess.TryStart(FakeEngine.Exe, ["--no-dashboard", "run", "x"], out _);
        }
        finally
        {
            EngineProcess.AfterCreateProcessForTests = null;
        }
        Assert.True(ended, "the suspended llmfit was still there");
        Assert.Empty(fake.LogLines());
    }

    [Fact]
    public async Task WindowsRefusesToCreateItInTheJob_ItIsPutThereBeforeItRuns()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { log = fake.LogFile, spawn_child = true, steps = new object[] { new { hang = true } } });
        EngineProcess.RefuseJobAtCreationForTests = true;
        try
        {
            using var proc = EngineProcess.TryStart(FakeEngine.Exe, ["--no-dashboard", "run", "x"], out var failure);
            Assert.True(proc is not null, failure);
            await LlmFitRunnerTests.WaitForAsync(() => fake.LoggedPids("CHILD").Count == 1, 15_000);
            proc.CloseJobHandleForTests();
            foreach (var pid in fake.LoggedPids("PID").Concat(fake.LoggedPids("CHILD")))
                Assert.True(FakeEngine.WaitGone(pid, TimeSpan.FromSeconds(10)), $"process {pid} still running");
        }
        finally
        {
            EngineProcess.RefuseJobAtCreationForTests = false;
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsProcessInJob(IntPtr process, IntPtr job, [MarshalAs(UnmanagedType.Bool)] out bool result);

    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
}
