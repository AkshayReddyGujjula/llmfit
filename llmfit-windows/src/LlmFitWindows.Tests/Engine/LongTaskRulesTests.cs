using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.Shell;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Engine;

/// <summary>Which long tasks may run together: every pair, as a table and through the real runner.</summary>
[Collection(ProcessCollection.Name)]
public sealed class LongTaskRulesTests
{
    private static readonly LlmFitCommandKind[] Kinds =
        [LlmFitCommandKind.Download, LlmFitCommandKind.Run, LlmFitCommandKind.Bench, LlmFitCommandKind.Update, LlmFitCommandKind.HfSearch];

    [Fact]
    public void EveryPair_OnlyABenchBesideAReadyServerIsAllowed()
    {
        foreach (var next in Kinds)
        {
            Assert.Null(LongTaskRules.BlockedBy(next, null, ServerStage.None));
            Assert.Equal(LlmFitCommandKind.Run, LongTaskRules.BlockedBy(next, null, ServerStage.Starting));
            Assert.Equal(next == LlmFitCommandKind.Bench ? null : LlmFitCommandKind.Run, LongTaskRules.BlockedBy(next, null, ServerStage.Ready));
            foreach (var job in Kinds)
                foreach (var server in Enum.GetValues<ServerStage>())
                    Assert.Equal(job, LongTaskRules.BlockedBy(next, job, server));
        }
    }

    private static readonly object Hang = new { steps = new object[] { new { hang = true } }, exit = 0 };

    private static LlmFitInvocation Server(int port = 8080) => LlmFitCommands.Run(new RunOptions { Model = "a.gguf", Server = true, Port = port });

    private static LlmFitInvocation Next(string what) => what switch
    {
        "server" => Server(8081),
        "download" => LlmFitCommands.Download(new DownloadOptions { Model = "a/b" }),
        "files" => LlmFitCommands.Download(new DownloadOptions { Model = "a/b", List = true }),
        "update" => LlmFitCommands.Update(),
        _ => LlmFitCommands.Bench(),
    };

    [Fact]
    public async Task Runner_WithTheServerReady_StartsOneBench_AndNothingElse()
    {
        using var fake = new FakeEngine().ServerAndBench(Hang, listenAfterMs: 1500);
        using var host = fake.Host();
        var runner = host.Long;
        var server = await runner.TryStartAsync(Server());
        Assert.True(server.Started, server.Reason);

        // Until llama-server listens, a bench has nothing to talk to.
        Assert.Equal(ServerStage.Starting, runner.ServerStage);
        Assert.False((await runner.TryStartAsync(Next("bench"))).Started);
        var told = new TaskCompletionSource();
        runner.BusyChanged += () => { if (runner.ServerStage == ServerStage.Ready) told.TrySetResult(); };
        await told.Task.WaitAsync(TimeSpan.FromSeconds(20));

        foreach (var what in new[] { "server", "download", "files", "update" })
            Assert.Contains("(run)", (await runner.TryStartAsync(Next(what))).Reason);
        Assert.Null(runner.TryHold(LlmFitCommandKind.HfSearch, out _));
        Assert.Null(runner.TryHold(LlmFitCommandKind.Run, out _)); // chat
        Assert.Equal(LlmFitCommandKind.Run, runner.BusyKind);
        Assert.Null(runner.JobKind);

        var bench = await runner.TryStartAsync(Next("bench"));
        Assert.True(bench.Started, bench.Reason);
        Assert.Equal(LlmFitCommandKind.Bench, runner.BusyKind);
        Assert.Same(server.Command, runner.Server);
        Assert.Same(bench.Command, runner.Current);
        foreach (var what in new[] { "server", "download", "files", "update", "bench" })
            Assert.Contains("(bench)", (await runner.TryStartAsync(Next(what))).Reason);
        Assert.Null(runner.TryHold(LlmFitCommandKind.HfSearch, out _));

        // The server ends alone; the bench still keeps a second server out.
        server.Command!.Stop();
        await server.Command.Completion.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.True(bench.Command!.IsRunning);
        Assert.Equal(ServerStage.None, runner.ServerStage);
        Assert.Contains("(bench)", (await runner.TryStartAsync(Next("server"))).Reason);
    }

    [Fact]
    public async Task Closing_WithServerAndBench_AsksForBoth_AndEndsBothTrees()
    {
        using var fake = new FakeEngine();
        fake.ServerAndBench(new { log = fake.LogFile, spawn_child = true, steps = new object[] { new { hang = true } } });
        using var host = fake.Host();
        var hooks = new ShellHooks();
        using var wired = hooks.WireEngine(host);
        Assert.True((await host.Long.TryStartAsync(Server())).Started);
        await LlmFitRunnerTests.WaitForAsync(() => host.Long.ServerStage == ServerStage.Ready, 20_000);
        Assert.True((await host.Long.TryStartAsync(Next("bench"))).Started);
        await LlmFitRunnerTests.WaitForAsync(() => fake.LoggedPids("CHILD").Count == 2, 20_000);

        CloseDecision? asked = null;
        Assert.True(await hooks.AcceptCloseAsync(d => { asked = d; return Task.FromResult(true); }));
        Assert.Equal(["A benchmark is still running.", "A model is still running."], asked!.Running);
        await hooks.RunShutdownAsync((_, _) => { });

        var pids = fake.LoggedPids("PID").Concat(fake.LoggedPids("CHILD")).ToList();
        Assert.Equal(4, pids.Count);
        foreach (var pid in pids) Assert.True(FakeEngine.WaitGone(pid, TimeSpan.FromSeconds(5)), $"process {pid} was left running");
    }

    [Fact]
    public async Task Closing_WhileABenchWaitsForTheVersionCheck_NeverStartsIt_AndEndsTheServer()
    {
        using var fake = new FakeEngine();
        fake.ServerAndBench(new { log = fake.LogFile, steps = new object[] { new { hang = true } } });
        using var host = fake.Host();
        Assert.True((await host.Long.TryStartAsync(Server())).Started);
        await LlmFitRunnerTests.WaitForAsync(() => host.Long.ServerStage == ServerStage.Ready && fake.LoggedPids("CHILD").Count == 1, 20_000);

        // Hold the version check open, as a changed engine file would.
        var gate = new TaskCompletionSource<EngineStatus>();
        var check = host.Long.EngineCheck!;
        host.Long.EngineCheck = async (exe, ct) => { await gate.Task.WaitAsync(ct); return await check(exe, ct); };
        var pending = host.Long.TryStartAsync(Next("bench"));
        Assert.Equal(LlmFitCommandKind.Bench, host.Long.JobKind);
        Assert.False((await host.Long.TryStartAsync(Next("bench"))).Started);

        host.Long.BeginClosing();
        gate.SetResult(new EngineStatus { State = EngineState.Ready, ExePath = "", Message = "" });
        var start = await pending.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.False(start.Started);
        Assert.Equal(LlmFitMessages.Closing, start.Reason);
        host.Dispose();
        Assert.DoesNotContain(fake.LogLines(), l => l.Contains("bench", StringComparison.Ordinal));
        foreach (var pid in fake.LoggedPids("PID").Concat(fake.LoggedPids("CHILD")))
            Assert.True(FakeEngine.WaitGone(pid, TimeSpan.FromSeconds(5)), $"process {pid} was left running");
    }
}
