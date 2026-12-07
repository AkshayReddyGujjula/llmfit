using System.Text.Json;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Benchmark;
using LlmFitWindows.Core.ViewState.GetModels;
using LlmFitWindows.Core.Wire;
using LlmFitWindows.Tests.Pages.GetModels;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.Benchmark;

/// <summary>Every Benchmark flow, against the fake llmfit only (bench never runs for real on the development laptop).</summary>
[Collection(ProcessCollection.Name)]
public sealed class BenchmarkSessionTests
{
    private static async Task<BenchmarkViewState> RunToEnd(BenchmarkSession s, BenchmarkRequest r)
    {
        await Wait.Started(s.StartAsync(r));
        await Wait.UntilAsync(() => s.State.Phase != BenchPhase.Running, 20000);
        return s.State;
    }

    [Fact]
    public async Task Success_Ollama_ShowsLlmfitsDocument_AndItsSaveNote()
    {
        using var fake = new FakeEngine().Fixtures().Case("bench/success-ollama");
        using var host = fake.Host();
        var s = await RunToEnd(new BenchmarkSession(host), new BenchmarkRequest { Model = "qwen2.5:0.5b" });
        Assert.Equal(BenchPhase.Done, s.Phase);
        Assert.Equal(BenchProblem.None, s.Problem);
        var expected = JsonSerializer.Deserialize<BenchDocument>(
            File.ReadAllText(Path.Combine(TestPaths.ModelledFixtures, "bench", "success-ollama.stdout.json")), LlmFitParsers.Options)!;
        Assert.Equal(LlmNumber.Show(expected.Result!.Summary!.AvgTps), LlmNumber.Show(s.Document!.Result!.Summary!.AvgTps));
        Assert.Equal(expected.Result.Runs!.Count, s.Document.Result.Runs!.Count);
        Assert.StartsWith("Results saved locally", s.SavedNote);
        Assert.Contains("bench", s.CommandText);
        Assert.Null(s.Busy);
    }

    [Fact]
    public async Task Success_LlamaCpp_KeepsNullTtftAsMissing()
    {
        using var fake = new FakeEngine().Fixtures().Case("bench/success-llamacpp");
        using var host = fake.Host();
        var s = await RunToEnd(new BenchmarkSession(host), new BenchmarkRequest { Provider = "llamacpp" });
        Assert.Equal(BenchPhase.Done, s.Phase);
        Assert.Null(s.Document!.Result!.Summary!.AvgTtftMs);
        Assert.Equal("-", LlmNumber.Show(s.Document.Result.Summary.AvgTtftMs));
        Assert.Equal("56.5", LlmNumber.Show(s.Document.Result.Summary.AvgTps));
    }

    [Theory]
    [InlineData("bench/provider-not-running", BenchProblem.ProviderNotRunning)]
    [InlineData("bench/ollama-not-running", BenchProblem.ProviderNotRunning)]
    [InlineData("bench/lmstudio-not-running", BenchProblem.ProviderNotRunning)]
    [InlineData("bench/all-no-providers", BenchProblem.ProviderNotRunning)]
    [InlineData("bench/model-not-found", BenchProblem.ModelNotFound)]
    [InlineData("bench/bad-arguments", BenchProblem.BadOptions)]
    [InlineData("bench/warmup-failed", BenchProblem.Other)]
    public async Task Failures_KeepLlmfitsOwnText_AndPickAHeading(string caseId, BenchProblem problem)
    {
        using var fake = new FakeEngine().Fixtures().Case(caseId);
        using var host = fake.Host();
        var s = await RunToEnd(new BenchmarkSession(host), new BenchmarkRequest { Model = "qwen2.5:0.5b" });
        Assert.Equal(BenchPhase.Failed, s.Phase);
        Assert.Equal(problem, s.Problem);
        var expected = File.ReadAllLines(Path.Combine(TestPaths.ModelledFixtures, caseId + ".stderr.txt")).Where(l => l.Trim().Length > 0);
        Assert.Equal(expected, s.ErrorLines.Where(l => l.Trim().Length > 0));
        Assert.Null(s.Document);
    }

    [Fact]
    public async Task AllWithEveryTargetFailed_IsAnEmptyResult()
    {
        using var fake = new FakeEngine().Fixtures().Case("bench/all-empty");
        using var host = fake.Host();
        var s = await RunToEnd(new BenchmarkSession(host), new BenchmarkRequest { All = true });
        Assert.Equal(BenchPhase.Done, s.Phase);
        Assert.Equal(BenchProblem.NoResults, s.Problem);
        Assert.Empty(s.Document!.Results!);
    }

    [Fact]
    public async Task BadJson_Fails()
    {
        using var fake = new FakeEngine().Scenario(new { steps = new object[] { new { @out = "{ \"result\": {" } }, exit = 0 });
        using var host = fake.Host();
        var s = await RunToEnd(new BenchmarkSession(host), new BenchmarkRequest { Model = "m" });
        Assert.Equal(BenchPhase.Failed, s.Phase);
        Assert.Contains("could not be read", s.Message);
    }

    [Fact]
    public async Task Crash_NonZeroExit_Fails()
    {
        using var fake = new FakeEngine().Scenario(new { steps = new object[] { new { err = "thread 'main' panicked\n" } }, exit = 101 });
        using var host = fake.Host();
        var s = await RunToEnd(new BenchmarkSession(host), new BenchmarkRequest { Model = "m" });
        Assert.Equal(BenchPhase.Failed, s.Phase);
        Assert.Contains("crashed", s.Message);
    }

    [Fact]
    public async Task Slow_ShowsRunning_ThenTheResult()
    {
        var doc = Path.Combine(TestPaths.ModelledFixtures, "bench", "success-ollama.stdout.json");
        using var fake = new FakeEngine().Scenario(new { steps = new object[] { new { sleep_ms = 1200 }, new { out_file = doc } }, exit = 0 });
        using var host = fake.Host();
        var session = new BenchmarkSession(host);
        await Wait.Started(session.StartAsync(new BenchmarkRequest { Model = "m" }));
        await Task.Delay(300);
        Assert.Equal(BenchPhase.Running, session.State.Phase);
        Assert.NotNull(session.State.StartedAt);
        Assert.NotNull(session.State.Busy);
        await Wait.UntilAsync(() => session.State.Phase != BenchPhase.Running);
        Assert.Equal(BenchPhase.Done, session.State.Phase);
    }

    [Fact]
    public async Task Cancel_KillsTheTree_AndShowsCancelled()
    {
        using var fake = new FakeEngine().Fixtures().Case("bench/cancel").HangAfter().SpawnChild().Log();
        using var host = fake.Host();
        var session = new BenchmarkSession(host);
        await Wait.Started(session.StartAsync(new BenchmarkRequest { Model = "m" }));
        await Wait.UntilAsync(() => fake.LoggedPids("CHILD").Count > 0);
        session.Cancel();
        await Wait.UntilAsync(() => session.State.Phase != BenchPhase.Running);
        Assert.Equal(BenchPhase.Cancelled, session.State.Phase);
        foreach (var pid in fake.LoggedPids("PID").Concat(fake.LoggedPids("CHILD")))
            Assert.True(FakeEngine.WaitGone(pid, TimeSpan.FromSeconds(5)), $"process {pid} was left running");
    }

    [Fact]
    public async Task OneLongCommandAppWide_BenchAndDownloadExcludeEachOther()
    {
        using var fake = new FakeEngine().Fixtures().Case("bench/cancel").HangAfter();
        using var host = fake.Host();
        var bench = new BenchmarkSession(host);
        var models = new GetModelsSession(host, new TestNetwork(), new RecordingTerminal());
        await Wait.Started(bench.StartAsync(new BenchmarkRequest { Model = "m" }));
        Assert.NotNull(models.State.Busy);
        Assert.Contains("benchmark", models.State.Busy);
        var refused = await models.StartServerAsync(new RunRequest { Model = "a" });
        Assert.False(refused.Started);
        Assert.Contains("Another long task", refused.Reason);
        Assert.Equal(ServerPhase.Idle, models.State.Server.Phase);
        Assert.False((await bench.StartAsync(new BenchmarkRequest { Model = "m" })).Started);
        Assert.Equal(BenchPhase.Running, bench.State.Phase); // the refused second start left the first one shown
        bench.Cancel();
        await Wait.UntilAsync(() => bench.State.Phase != BenchPhase.Running);
        Assert.Null(models.State.Busy);
    }

    [Fact]
    public async Task ResultsDir_IsPassedAsLlmfitsBenchStore()
    {
        using var fake = new FakeEngine();
        var log = Path.Combine(fake.Dir, "args.txt");
        var doc = Path.Combine(TestPaths.ModelledFixtures, "bench", "success-ollama.stdout.json");
        fake.Scenario(new { log, log_env = new[] { "LLMFIT_BENCH_STORE" }, steps = new object[] { new { out_file = doc } }, exit = 0 });
        using var host = fake.Host();
        var s = await RunToEnd(new BenchmarkSession(host), new BenchmarkRequest { Model = "m", Runs = 5, ResultsDir = @"D:\bench" });
        Assert.Equal(BenchPhase.Done, s.Phase);
        var text = File.ReadAllText(log);
        Assert.Contains("ARGS --no-dashboard|bench|--runs=5|--json|--|m", text);
        Assert.Contains(@"ENV LLMFIT_BENCH_STORE=D:\bench", text);
    }

    [Fact]
    public void Request_MapsEveryOptionToLlmfitsFlag()
    {
        string Args(BenchmarkRequest r) => string.Join(' ', r.ToInvocation().ToArgumentList());

        Assert.Equal("--no-dashboard bench --json -- qwen", Args(new BenchmarkRequest { Model = "qwen", Provider = "auto" }));
        Assert.Equal("--no-dashboard bench --provider=lmstudio --url=http://h:1 --runs=2 --json -- q",
            Args(new BenchmarkRequest { Model = "q", Provider = "lmstudio", Url = "http://h:1", Runs = 2 }));
        Assert.Equal("--no-dashboard bench --all --json", Args(new BenchmarkRequest { All = true, Model = "ignored" }));
        Assert.Equal("--no-dashboard bench --all --quality --routing --roles=coding,chat --quality-config=C:\\q.yaml --skip=big,huge --json",
            Args(new BenchmarkRequest
            {
                Mode = BenchMode.Quality, All = true, Routing = true, Roles = ["coding", " chat "],
                QualityConfig = @"C:\q.yaml", Skip = ["big", "huge"],
            }));
        Assert.Equal("--no-dashboard bench --quality --json -- q", Args(new BenchmarkRequest { Mode = BenchMode.Quality, Model = "q", Skip = ["x"] }));
        Assert.Equal("--no-dashboard bench --runs=4 --tool-calls --json -- q",
            Args(new BenchmarkRequest { Mode = BenchMode.ToolCalls, Model = "q", Runs = 4, All = true, Routing = true }));
        Assert.DoesNotContain("--share", Args(new BenchmarkRequest { All = true }));
    }

    [Fact]
    public async Task ToolCalls_NeedAModel()
    {
        using var fake = new FakeEngine();
        using var host = fake.Host();
        var start = await new BenchmarkSession(host).StartAsync(new BenchmarkRequest { Mode = BenchMode.ToolCalls });
        Assert.False(start.Started);
        Assert.Contains("one model", start.Reason);
    }

    [Fact]
    public void StateData_EveryBenchmarkWalkState_Reads()
    {
        var files = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "ui-states"), "benchmark-*.json");
        Assert.NotEmpty(files);
        foreach (var f in files)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(f), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            Assert.Equal("Benchmark", doc.RootElement.GetProperty("page").GetString());
            var data = doc.RootElement.TryGetProperty("data", out var d) ? d : (JsonElement?)null;
            var s = BenchmarkStateData.FromJson(data);
            if (data is { } x && x.TryGetProperty("document", out _)) Assert.True(s.Document?.HasContent);
        }
    }
}
