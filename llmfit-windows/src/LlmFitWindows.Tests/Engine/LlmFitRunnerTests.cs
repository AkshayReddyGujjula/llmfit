using System.Diagnostics;
using System.Text.Json;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Engine;

[Collection(ProcessCollection.Name)]
public sealed class LlmFitRunnerTests
{
    private static readonly OutputParser<JsonElement> AnyJson = async (s, ct) =>
    {
        using var doc = await JsonDocument.ParseAsync(s, cancellationToken: ct);
        return doc.RootElement.Clone();
    };

    [Fact]
    public async Task Ok_ParsesStdout_AndKeepsStderr()
    {
        using var fake = new FakeEngine().Scenario(new
        {
            log = (string?)null,
            steps = new object[] { new { err = "a warning\n" }, new { @out = "{\"system\":{\"cpu_cores\":8}}\n" } },
            exit = 0,
        });
        using var runner = fake.Runner();
        var r = await runner.RunAsync(LlmFitCommands.System(), AnyJson);
        Assert.Equal(LlmFitStatus.Ok, r.Status);
        Assert.Equal(8, r.Value.GetProperty("system").GetProperty("cpu_cores").GetInt32());
        Assert.Contains("a warning", r.Stderr);
        Assert.Equal(0, r.ExitCode);
        Assert.Equal("", r.Message);
    }

    [Fact]
    public async Task EveryCall_PassesNoDashboardFirst_AndJson()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { log = fake.LogFile, steps = new object[] { new { @out = "{}" } }, exit = 0 });
        using var runner = fake.Runner();
        var r = await runner.RunAsync(LlmFitCommands.Fit(new FitOptions { Limit = 5, Perfect = true }, new GlobalOptions { Memory = "8G" }), AnyJson);
        Assert.Equal(LlmFitStatus.Ok, r.Status);
        var line = Assert.Single(fake.LogLines(), l => l.StartsWith("ARGS ", StringComparison.Ordinal));
        Assert.Equal("ARGS --no-dashboard|--memory=8G|fit|--perfect|--limit=5|--json", line);
    }

    [Fact]
    public async Task ExitOne_WithErrorDocument_GivesLlmFitsOwnMessage()
    {
        using var fake = new FakeEngine().Scenario(new
        {
            steps = new object[] { new { @out = "{\n  \"error\": {\n    \"kind\": \"model_not_found\",\n    \"message\": \"No model found matching 'x'\"\n  }\n}\n" } },
            exit = 1,
        });
        using var runner = fake.Runner();
        var r = await runner.RunAsync(LlmFitCommands.Info("x"), AnyJson);
        Assert.Equal(LlmFitStatus.Failed, r.Status);
        Assert.Equal(1, r.ExitCode);
        Assert.Equal("model_not_found", r.ErrorKind);
        Assert.Equal("No model found matching 'x'", r.EngineError);
        Assert.Contains("No model found matching 'x'", r.Message);
    }

    [Fact]
    public async Task ExitOne_WithStderrOnly_GivesStderrText()
    {
        using var fake = new FakeEngine().Scenario(new
        {
            steps = new object[] { new { err = "Unknown --use-case 'nonsense'. Valid options: general, coding\n" } },
            exit = 1,
        });
        using var runner = fake.Runner();
        var r = await runner.RunAsync(LlmFitCommands.Recommend(new RecommendOptions { UseCase = "nonsense" }), AnyJson);
        Assert.Equal(LlmFitStatus.Failed, r.Status);
        Assert.Null(r.ErrorKind);
        Assert.Contains("Unknown --use-case 'nonsense'", r.Message);
    }

    [Fact]
    public async Task ExitTwo_IsAUsageError_WithoutClapsUsageLines()
    {
        using var fake = new FakeEngine().Scenario(new
        {
            steps = new object[] { new { err = "error: the argument '--profile <NAME|PATH>' cannot be used with '--memory <SIZE>'\n\nUsage: llmfit.exe --no-dashboard --profile <NAME|PATH>\n\nFor more information, try '--help'.\n" } },
            exit = 2,
        });
        using var runner = fake.Runner();
        var r = await runner.RunAsync(LlmFitCommands.Fit(), AnyJson);
        Assert.Equal(LlmFitStatus.Failed, r.Status);
        Assert.Equal(2, r.ExitCode);
        Assert.StartsWith("llmfit did not accept these options:", r.Message);
        Assert.Contains("cannot be used with '--memory <SIZE>'", r.Message);
        Assert.DoesNotContain("Usage:", r.Message);
    }

    [Fact]
    public async Task Crash_Exit101_SaysItCrashed()
    {
        using var fake = new FakeEngine().Scenario(new { steps = new object[] { new { err = "thread 'main' panicked\n" } }, exit = 101 });
        using var runner = fake.Runner();
        var r = await runner.RunAsync(LlmFitCommands.Fit(), AnyJson);
        Assert.Equal(LlmFitStatus.Failed, r.Status);
        Assert.Contains("crashed", r.Message);
        Assert.Contains("panicked", r.Message);
    }

    [Fact]
    public async Task Rubbish_IsBadOutput_AndTheWholePipeIsDrained()
    {
        using var fake = new FakeEngine().Scenario(new { steps = new object[] { new { rubbish_bytes = 3_000_000 } }, exit = 0 });
        using var runner = fake.Runner(TimeSpan.FromSeconds(30));
        var sw = Stopwatch.StartNew();
        var r = await runner.RunAsync(LlmFitCommands.Fit(), AnyJson);
        Assert.Equal(LlmFitStatus.BadOutput, r.Status);
        Assert.StartsWith("llmfit's output could not be read:", r.Message);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(20), "a parse error must not leave llmfit blocked on a full pipe");
    }

    [Fact]
    public async Task CutOffDocument_IsBadOutput()
    {
        var file = Path.Combine(TestPaths.RealFixtures, "fit-n5.json");
        using var fake = new FakeEngine().Scenario(new { steps = new object[] { new { half_file = file } }, exit = 0 });
        using var runner = fake.Runner();
        var r = await runner.RunAsync(LlmFitCommands.Fit(), AnyJson);
        Assert.Equal(LlmFitStatus.BadOutput, r.Status);
    }

    [Fact]
    public async Task Hang_TimesOut_AndKillsTheTree()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { log = fake.LogFile, spawn_child = true, steps = new object[] { new { hang = true } } });
        using var runner = fake.Runner();
        var sw = Stopwatch.StartNew();
        var r = await runner.RunAsync(LlmFitCommands.Fit() with { Timeout = TimeSpan.FromSeconds(2) }, AnyJson);
        Assert.Equal(LlmFitStatus.Timeout, r.Status);
        Assert.Contains("2 seconds", r.Message);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(15));
        foreach (var pid in fake.LoggedPids("PID").Concat(fake.LoggedPids("CHILD")))
            Assert.True(FakeEngine.WaitGone(pid, TimeSpan.FromSeconds(5)), $"process {pid} is still running");
        Assert.Equal(0, runner.RunningCount);
    }

    [Fact]
    public async Task Cancel_KillsTheTree_AndSaysStopped()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { log = fake.LogFile, spawn_child = true, steps = new object[] { new { @out = "{\"models\":[" }, new { hang = true } } });
        using var runner = fake.Runner();
        using var cts = new CancellationTokenSource();
        var task = runner.RunAsync(LlmFitCommands.Fit(), AnyJson, cts.Token);
        await WaitForAsync(() => fake.LoggedPids("CHILD").Count > 0);
        cts.Cancel();
        var r = await task.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(LlmFitStatus.Cancelled, r.Status);
        Assert.Equal(LlmFitMessages.Cancelled, r.Message);
        foreach (var pid in fake.LoggedPids("PID").Concat(fake.LoggedPids("CHILD")))
            Assert.True(FakeEngine.WaitGone(pid, TimeSpan.FromSeconds(5)), $"process {pid} is still running");
    }

    [Fact]
    public async Task CancelBeforeStart_NeverStartsAProcess()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { log = fake.LogFile, steps = new object[] { new { @out = "{}" } } });
        using var runner = fake.Runner();
        var r = await runner.RunAsync(LlmFitCommands.System(), AnyJson, new CancellationToken(true));
        Assert.Equal(LlmFitStatus.Cancelled, r.Status);
        Assert.Empty(fake.LogLines());
    }

    [Fact]
    public async Task MissingEngine_IsEngineMissing_NotAnException()
    {
        using var runner = new LlmFitRunner(Path.Combine(TestPaths.Scratch, "nope", "llmfit.exe"));
        var r = await runner.RunAsync(LlmFitCommands.System(), AnyJson);
        Assert.Equal(LlmFitStatus.EngineMissing, r.Status);
        Assert.Contains("was not found", r.Message);
    }

    [Fact]
    public async Task NotAnExe_IsStartFailed()
    {
        var path = Path.Combine(TestPaths.Scratch, "not-an-exe-" + Guid.NewGuid().ToString("N")[..6] + ".exe");
        File.WriteAllText(path, "this is text");
        using var runner = new LlmFitRunner(path);
        var r = await runner.RunAsync(LlmFitCommands.System(), AnyJson);
        Assert.Equal(LlmFitStatus.StartFailed, r.Status);
    }

    [Theory]
    [InlineData("serve")]
    [InlineData("cluster")]
    [InlineData("claim")]
    public async Task LeftOutCommands_AreRefused(string word)
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { log = fake.LogFile, steps = new object[] { new { @out = "{}" } } });
        using var runner = fake.Runner();
        var inv = new LlmFitInvocation { Kind = LlmFitCommandKind.System, Command = [word] };
        var r = await runner.RunAsync(inv, AnyJson);
        Assert.Equal(LlmFitStatus.StartFailed, r.Status);
        Assert.Empty(fake.LogLines());
    }

    [Fact]
    public async Task SameKind_RunsOneAtATime_DifferentKinds_Overlap()
    {
        using var fake = new FakeEngine().Scenario(new { steps = new object[] { new { sleep_ms = 700 }, new { @out = "{}" } } });
        using var runner = fake.Runner();

        var sw = Stopwatch.StartNew();
        var a = runner.RunAsync(LlmFitCommands.Fit(), AnyJson);
        var b = runner.RunAsync(LlmFitCommands.Fit(), AnyJson);
        await Task.WhenAll(a, b);
        var sameKind = sw.Elapsed;
        Assert.True(sameKind >= TimeSpan.FromMilliseconds(1300), $"two fit calls overlapped ({sameKind})");

        sw.Restart();
        var c = runner.RunAsync(LlmFitCommands.Fit(), AnyJson);
        var d = runner.RunAsync(LlmFitCommands.System(), AnyJson);
        await Task.WhenAll(c, d);
        Assert.True(sw.Elapsed < sameKind, $"fit and system did not overlap ({sw.Elapsed} vs {sameKind})");
        foreach (var t in new[] { a, b, c, d }) Assert.Equal(LlmFitStatus.Ok, (await t).Status);
    }

    [Fact]
    public async Task CancelWhileQueued_ReturnsCancelled_AndTheFirstCallCompletes()
    {
        using var fake = new FakeEngine().Scenario(new { steps = new object[] { new { sleep_ms = 800 }, new { @out = "{}" } } });
        using var runner = fake.Runner();
        using var cts = new CancellationTokenSource();
        var first = runner.RunAsync(LlmFitCommands.Fit(), AnyJson);
        var second = runner.RunAsync(LlmFitCommands.Fit(), AnyJson, cts.Token);
        await Task.Delay(150);
        cts.Cancel();
        Assert.Equal(LlmFitStatus.Cancelled, (await second).Status);
        Assert.Equal(LlmFitStatus.Ok, (await first).Status);
    }

    [Fact]
    public async Task Dispose_KillsARunningCall()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { log = fake.LogFile, steps = new object[] { new { hang = true } } });
        var runner = fake.Runner();
        var task = runner.RunAsync(LlmFitCommands.Fit(), AnyJson);
        await WaitForAsync(() => fake.LoggedPids("PID").Count > 0);
        runner.Dispose();
        var r = await task.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(LlmFitStatus.Cancelled, r.Status);
        Assert.True(FakeEngine.WaitGone(fake.LoggedPids("PID")[0], TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void ReadErrorDocument_IgnoresOtherJson()
    {
        Assert.Equal((null, null), LlmFitRunner.ReadErrorDocument("{\"models\":[]}"u8.ToArray()));
        Assert.Equal((null, null), LlmFitRunner.ReadErrorDocument("not json"u8.ToArray()));
        Assert.Equal(("plan", "No feasible run path"),
            LlmFitRunner.ReadErrorDocument("{\"error\":{\"kind\":\"plan\",\"message\":\"No feasible run path\"}}"u8.ToArray()));
    }

    internal static async Task WaitForAsync(Func<bool> condition, int timeoutMs = 10_000)
    {
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.ElapsedMilliseconds > timeoutMs) throw new TimeoutException("condition not met");
            await Task.Delay(25);
        }
    }
}
