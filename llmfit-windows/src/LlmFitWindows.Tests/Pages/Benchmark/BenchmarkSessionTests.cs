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
    [InlineData("bench/all-no-providers", BenchProblem.Other)]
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
        Assert.Equal(problem == BenchProblem.ProviderNotRunning, s.Advice is not null);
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
        Assert.NotNull(session.State.Busy);
        await Wait.UntilAsync(() => session.State.Phase != BenchPhase.Running);
        Assert.Equal(BenchPhase.Done, session.State.Phase);
    }

    [Fact]
    public async Task Cancel_KillsTheTree_AndShowsCancelled()
    {
        // bench --json prints no live progress before cancellation.
        using var fake = new FakeEngine();
        fake.Scenario(new { log = fake.LogFile, spawn_child = true, steps = new object[] { new { hang = true } }, exit = 0 });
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
    public async Task Cancel_DuringColdVersionCheck_PreventsLaunch()
    {
        using var fake = new FakeEngine().VersionDelay(3000);
        fake.Scenario(new { log = fake.LogFile, steps = new object[] { new { hang = true } }, exit = 0 });
        using var host = fake.Host();
        var session = new BenchmarkSession(host);
        var startTask = session.StartAsync(new BenchmarkRequest { Model = "m" });
        await Wait.UntilAsync(() => session.State.Phase == BenchPhase.Running);
        session.Cancel();
        var start = await startTask;
        Assert.False(start.Started);
        Assert.Equal(BenchPhase.Cancelled, session.State.Phase);
        Assert.DoesNotContain(fake.LogLines(), l => l.Contains("bench", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DelayedEventsFromEarlierRun_DoNotOverwriteNextBenchmark()
    {
        var docPath = Path.Combine(TestPaths.ModelledFixtures, "bench", "success-ollama.stdout.json");
        using var fake = new FakeEngine().Scenario(new
        {
            steps = new object[]
            {
                new { sleep_ms = 200 },
                new { err = "Results saved locally\n" },
                new { out_file = docPath },
            },
            exit = 0,
        });
        using var host = fake.Host();
        var session = new BenchmarkSession(host);
        var barrierEntered = new ManualResetEventSlim(false);
        var releaseBarrier = new ManualResetEventSlim(false);

        var first = await session.StartAsync(new BenchmarkRequest { Model = "m1" });
        Assert.True(first.Started, first.Reason);
        // Stall the single-reader delivery loop on OutputLineEvent BEFORE EndedEvent reaches BenchmarkSession.OnEvent.
        first.Command!.Event += e =>
        {
            if (e is OutputLineEvent && !barrierEntered.IsSet)
            {
                barrierEntered.Set();
                releaseBarrier.Wait(TimeSpan.FromSeconds(10));
            }
        };
        await first.Command.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(barrierEntered.Wait(TimeSpan.FromSeconds(5)));

        fake.Scenario(new
        {
            steps = new object[]
            {
                new { sleep_ms = 400 },
                new { @out = "{\"model\":\"m2\",\"provider\":\"llamacpp\",\"verdict\":\"ok\",\"passed\":1,\"attempts\":[\"called\"]}\n" },
            },
            exit = 0,
        });
        var second = await session.StartAsync(new BenchmarkRequest { Mode = BenchMode.ToolCalls, Model = "m2" });
        Assert.True(second.Started, second.Reason);
        Assert.Equal(BenchPhase.Running, session.State.Phase);

        releaseBarrier.Set();
        await Task.Delay(100);
        Assert.Equal(BenchPhase.Running, session.State.Phase);

        await Wait.UntilAsync(() => session.State.Phase != BenchPhase.Running);
        Assert.Equal(BenchPhase.Done, session.State.Phase);
        Assert.Equal("m2", session.State.Document?.Model);
        Assert.Equal(["called"], session.State.Document?.Attempts);
        Assert.Equal("1", LlmNumber.Show(session.State.Document?.Passed));
    }

    [Fact]
    public async Task QualityAndRouting_ThroughFakeEngine_ParsesDocumentAndAssertsArgv()
    {
        var qualityJson = """
        {
          "quality_results": [
            {
              "model": "qwen2.5:7b",
              "provider": "ollama",
              "overall_quality": 8.6,
              "overall_speed": 42.3,
              "overall_composite": 8.4,
              "roles": [
                { "role": "coding", "quality": 8.6, "speed": 42.3, "composite": 8.4, "test_count": 2 }
              ],
              "test_results": [
                {
                  "test_name": "fizzbuzz_rust",
                  "role": "coding",
                  "quality": 9.0,
                  "tok_per_sec": 44.1,
                  "composite": 8.7,
                  "response_preview": "fn main() { for i in 1..=100 { ... } }",
                  "ttft_ms": 112.5,
                  "wall_time_sec": 1.8,
                  "eval_tokens": 79,
                  "error": null
                }
              ]
            }
          ],
          "routing": [
            { "role": "coding", "model": "qwen2.5:7b", "quality": 8.6, "speed": 42.3, "composite": 8.4 }
          ],
          "runner_ups": [
            { "role": "coding", "model": "llama3.2:3b", "quality": 7.5, "speed": 61.0, "composite": 7.8, "note": "faster fallback" }
          ]
        }
        """;
        using var fake = new FakeEngine();
        var log = Path.Combine(fake.Dir, "args.txt");
        fake.Scenario(new { log, steps = new object[] { new { @out = qualityJson + "\n" } }, exit = 0 });
        using var host = fake.Host();
        var s = await RunToEnd(new BenchmarkSession(host), new BenchmarkRequest
        {
            Mode = BenchMode.Quality,
            All = true,
            Routing = true,
            Roles = ["coding"],
            Skip = ["tiny"],
        });
        Assert.Equal(BenchPhase.Done, s.Phase);
        Assert.Single(s.Document!.QualityResults!);
        var qr = s.Document.QualityResults![0];
        Assert.Equal("8.6", LlmNumber.Show(qr.OverallQuality));
        Assert.Single(qr.TestResults!);
        var tr = qr.TestResults![0];
        Assert.Equal("fizzbuzz_rust", tr.TestName);
        Assert.Equal("coding", tr.Role);
        Assert.Equal("9.0", LlmNumber.Show(tr.Quality));
        Assert.Equal("44.1", LlmNumber.Show(tr.TokPerSec));
        Assert.Equal("79", LlmNumber.Show(tr.EvalTokens));
        Assert.Null(tr.Error);
        Assert.Single(s.Document.Routing!);
        Assert.Single(s.Document.RunnerUps!);
        var ru = s.Document.RunnerUps![0];
        Assert.Equal("coding", ru.Role);
        Assert.Equal("llama3.2:3b", ru.Model);
        Assert.Equal("faster fallback", ru.Note);
        Assert.Contains("ARGS --no-dashboard|bench|--all|--quality|--routing|--roles=coding|--skip=tiny|--json", File.ReadAllText(log));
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
    public async Task Runs_PassesFullU32Value_ToFakeEngine()
    {
        using var fake = new FakeEngine();
        var log = Path.Combine(fake.Dir, "args.txt");
        var doc = Path.Combine(TestPaths.ModelledFixtures, "bench", "success-ollama.stdout.json");
        fake.Scenario(new { log, steps = new object[] { new { out_file = doc } }, exit = 0 });
        using var host = fake.Host();
        var s = await RunToEnd(new BenchmarkSession(host), new BenchmarkRequest { Model = "m", RunsU32 = 3_000_000_000u });
        Assert.Equal(BenchPhase.Done, s.Phase);
        Assert.Contains("ARGS --no-dashboard|bench|--runs=3000000000|--json|--|m", File.ReadAllText(log));
    }

    [Fact]
    public void Request_MapsEveryOptionToLlmfitsFlag()
    {
        string Args(BenchmarkRequest r) => string.Join(' ', r.ToInvocation().ToArgumentList());

        Assert.Equal("--no-dashboard bench --json -- qwen", Args(new BenchmarkRequest { Model = "qwen", Provider = "auto" }));
        // Auto provider ignores --url, so the app omits it.
        Assert.Equal("--no-dashboard bench --json -- qwen", Args(new BenchmarkRequest { Model = "qwen", Provider = "auto", Url = "http://h:1" }));
        Assert.Equal("--no-dashboard bench --provider=lmstudio --url=http://h:1 --runs=2 --json -- q",
            Args(new BenchmarkRequest { Model = "q", Provider = "lmstudio", Url = "http://h:1", Runs = 2 }));
        // Throughput --all ignores --skip, --provider and --url.
        Assert.Equal("--no-dashboard bench --all --json",
            Args(new BenchmarkRequest { All = true, Model = "ignored", Provider = "ollama", Url = "http://h:1", Skip = ["big"] }));
        // Quality --all uses --skip and omits --provider, --url, --runs and LLMFIT_BENCH_STORE.
        var qualityAll = new BenchmarkRequest
        {
            Mode = BenchMode.Quality, All = true, Routing = true, Roles = ["coding", " chat "],
            QualityConfig = @"C:\q.yaml", Skip = ["big", "huge"],
            Provider = "ollama", Url = "http://h:1", Runs = 5, ResultsDir = @"D:\bench",
        };
        var qualityInv = qualityAll.ToInvocation();
        Assert.Equal("--no-dashboard bench --all --quality --routing --roles=coding,chat --quality-config=C:\\q.yaml --skip=big,huge --json",
            string.Join(' ', qualityInv.ToArgumentList()));
        Assert.False(qualityInv.Environment.ContainsKey("LLMFIT_BENCH_STORE"));
        Assert.Equal("--no-dashboard bench --quality --json -- q", Args(new BenchmarkRequest { Mode = BenchMode.Quality, Model = "q", Skip = ["x"] }));
        Assert.Equal("--no-dashboard bench --runs=4 --tool-calls --json -- q",
            Args(new BenchmarkRequest { Mode = BenchMode.ToolCalls, Model = "q", Runs = 4, All = true, Routing = true }));
        Assert.DoesNotContain("--share", Args(new BenchmarkRequest { All = true }));
    }

    [Fact]
    public void Classify_ModelDiscoveryErrors_AreNotMislabelledAsServerOutage()
    {
        Assert.Equal(BenchProblem.Other, BenchmarkSession.Classify(1, ["No providers or models found. Start Ollama, vLLM, Ferrum, LM Studio, MLX, or llama-server first."]));
        Assert.Equal(BenchProblem.Other, BenchmarkSession.Classify(1, ["Error: could not detect model from llama-server at http://localhost:8080. Use --model"]));
        // Nothing was looked up: the Model box is empty.
        Assert.Equal(BenchProblem.Other, BenchmarkSession.Classify(1, ["Error: model name required for Ollama"]));
    }

    [Fact]
    public async Task ToolCalls_WithoutModel_LetsLlmfitDetectTheServedModel()
    {
        using var fake = new FakeEngine();
        var log = Path.Combine(fake.Dir, "args.txt");
        fake.Scenario(new
        {
            log,
            steps = new object[]
            {
                new { @out = "{\"model\":\"qwen2.5-7b\",\"provider\":\"llamacpp\",\"verdict\":\"flaky\",\"passed\":1,\"attempts\":[\"called\",\"no_tool_call\",\"malformed\"]}\n" },
            },
            exit = 0,
        });
        using var host = fake.Host();
        var s = await RunToEnd(new BenchmarkSession(host), new BenchmarkRequest { Mode = BenchMode.ToolCalls, Provider = "llamacpp", Runs = 3 });
        Assert.Equal(BenchPhase.Done, s.Phase);
        Assert.Equal("flaky", s.Document?.Verdict);
        Assert.Equal("qwen2.5-7b", s.Document?.Model);
        Assert.Equal(["called", "no_tool_call", "malformed"], s.Document?.Attempts);
        Assert.Equal("1", LlmNumber.Show(s.Document?.Passed));
        Assert.Contains("ARGS --no-dashboard|bench|--provider=llamacpp|--runs=3|--tool-calls|--json", File.ReadAllText(log));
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
