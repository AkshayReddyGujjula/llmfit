using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Benchmark;
using LlmFitWindows.Core.ViewState.GetModels;
using LlmFitWindows.Tests.Pages.GetModels;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.Benchmark;

/// <summary>A benchmark of the server the app itself started on Get models, against the fake llmfit only.</summary>
[Collection(ProcessCollection.Name)]
public sealed class BenchmarkServerTests
{
    [Theory]
    [InlineData(BenchPhase.Idle, BenchProblem.None, true)]
    [InlineData(BenchPhase.Running, BenchProblem.None, false)] // on Ollama, for example
    [InlineData(BenchPhase.Done, BenchProblem.None, false)]
    [InlineData(BenchPhase.Done, BenchProblem.NoResults, true)]
    [InlineData(BenchPhase.Failed, BenchProblem.ProviderNotRunning, true)]
    [InlineData(BenchPhase.Cancelled, BenchProblem.None, true)]
    public void TheServerNote_GoesAway_WhenABenchmarkRunsOrHasAResultOnAnotherServer(BenchPhase phase, BenchProblem problem, bool shown) =>
        Assert.Equal(shown, new BenchmarkViewState { Phase = phase, Problem = problem }.ShowServerNote);

    private const string Url = "http://127.0.0.1:8085";
    private static readonly string Doc = Path.Combine(TestPaths.ModelledFixtures, "bench", "success-llamacpp.stdout.json");

    private static async Task<(GetModelsSession Models, BenchmarkSession Bench)> WithServer(EngineHost host)
    {
        var models = new GetModelsSession(host, new TestNetwork(), new RecordingTerminal());
        var bench = new BenchmarkSession(host);
        await Wait.Started(models.StartServerAsync(new RunRequest { Model = "a.gguf", Port = 8085 }));
        await Wait.UntilAsync(() => models.State.Server.Phase == ServerPhase.Running && bench.State.Server is { Ready: true });
        return (models, bench);
    }

    [Fact]
    public async Task ServerFromGetModels_IsFilledIn_AndBenchmarked_WhileItKeepsRunning()
    {
        using var fake = new FakeEngine();
        fake.ServerAndBench(new { log = fake.LogFile, steps = new object[] { new { sleep_ms = 800 }, new { out_file = Doc } }, exit = 0 }, 8085);
        using var host = fake.Host();
        var (models, bench) = await WithServer(host);

        Assert.Equal(new BenchServer { Ready = true, Port = "8085", Url = Url }, bench.State.Server);
        Assert.Null(bench.State.Busy);
        Assert.NotNull(models.State.Busy); // everything on Get models stays one at a time
        var form = bench.FormFor("Qwen/Qwen2.5-7B-Instruct");
        Assert.Equal(("llamacpp", Url, null), (form.Provider, form.Url, form.Model));

        await Wait.Started(bench.StartAsync(form));
        Assert.True(models.State.BenchmarkRunning);
        Assert.True(models.State.ServerRunning);
        Assert.False((await models.StartServerAsync(new RunRequest { Model = "b.gguf" })).Started);
        Assert.Equal(ServerPhase.Running, models.State.Server.Phase); // the refused start left the running server shown
        Assert.False((await models.StartDownloadAsync(new DownloadRequest { Model = "a/b" })).Started);

        await Wait.UntilAsync(() => bench.State.Phase != BenchPhase.Running);
        Assert.Equal(BenchPhase.Done, bench.State.Phase);
        Assert.Contains(fake.LogLines(), l => l == $"ARGS --no-dashboard|bench|--provider=llamacpp|--url={Url}|--json");
        Assert.Equal(ServerPhase.Running, models.State.Server.Phase);
        Assert.False(models.State.BenchmarkRunning);
        Assert.Null(bench.State.Busy);

        // Back on the page: the last choice stays while the same server runs, and goes when it ends.
        Assert.Equal(Url, bench.FormFor("x").Url);
        models.StopServer();
        await Wait.UntilAsync(() => bench.State.Server is null);
        Assert.Equal((null, null, "x"), (bench.FormFor("x").Provider, bench.FormFor("x").Url, bench.FormFor("x").Model));
        Assert.Equal(BenchPhase.Done, bench.State.Phase); // the finished result stays
        foreach (var pid in fake.LoggedPids("PID").Concat(fake.LoggedPids("CHILD")))
            Assert.True(FakeEngine.WaitGone(pid, TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task StoppingTheServer_DuringABenchmark_EndsItWithAPlainMessage()
    {
        using var fake = new FakeEngine();
        fake.ServerAndBench(new { log = fake.LogFile, spawn_child = true, steps = new object[] { new { hang = true } }, exit = 0 }, 8085);
        using var host = fake.Host();
        var (models, bench) = await WithServer(host);
        await Wait.Started(bench.StartAsync(bench.FormFor(null)));
        await Wait.UntilAsync(() => fake.LoggedPids("CHILD").Count == 2);

        models.StopServer();
        await Wait.UntilAsync(() => bench.State.Phase != BenchPhase.Running);
        Assert.Equal((BenchPhase.Failed, BenchProblem.ServerStopped), (bench.State.Phase, bench.State.Problem));
        Assert.Equal(BenchmarkSession.ServerStoppedMessage, bench.State.Message);
        await Wait.UntilAsync(() => models.State.Server.Phase == ServerPhase.Stopped);
        Assert.Null(host.Long.BusyKind);
        foreach (var pid in fake.LoggedPids("PID").Concat(fake.LoggedPids("CHILD")))
            Assert.True(FakeEngine.WaitGone(pid, TimeSpan.FromSeconds(5)), $"process {pid} was left running");
    }

    [Fact]
    public async Task ServerThatCrashes_WhileLlmfitNoticesFirst_IsStillSaidPlainly_WithLlmfitsError()
    {
        const string error = "Error: http://127.0.0.1:8085/v1/chat/completions request failed: io: connection reset";
        using var fake = new FakeEngine();
        // The bench fails at about the same time as the server ends, as with a real lost connection.
        fake.ServerAndBench(new { steps = new object[] { new { sleep_ms = 700 }, new { err = error + "\n" } }, exit = 1 }, 8085, serverEndsAfterMs: 1800);
        using var host = fake.Host();
        var (models, bench) = await WithServer(host);
        await Task.Delay(400);
        await Wait.Started(bench.StartAsync(new BenchmarkRequest { Provider = "auto" }));
        await Wait.UntilAsync(() => bench.State.Phase != BenchPhase.Running);
        Assert.Equal(BenchProblem.ServerStopped, bench.State.Problem);
        Assert.Equal([error], bench.State.ErrorLines);
        await Wait.UntilAsync(() => models.State.Server.Phase == ServerPhase.Failed);
    }

    [Theory]
    [InlineData("llama.cpp", null, false, BenchPhase.Failed)] // llmfit picked the app's server by itself
    [InlineData("Ollama", null, false, BenchPhase.Done)]
    [InlineData("llama.cpp", "http://192.168.1.5:9000", false, BenchPhase.Done)] // another llama.cpp server
    [InlineData("llama.cpp", null, true, BenchPhase.Failed)]
    [InlineData("llama.cpp,Ollama", null, true, BenchPhase.Done)] // what the other server answered stays
    public async Task AQualityRunThatPickedItsServerItself_IsNotAResult_WhenTheAppsServerEnded(string picked, string? url, bool all, BenchPhase expected)
    {
        var results = string.Join(", ", picked.Split(',').Select(p => $$"""
            { "model": "m", "provider": "{{p}}", "overall_quality": 0, "roles": [],
              "test_results": [ { "role": "coding", "error": {{(p == "Ollama" && all ? "null" : "\"connection refused\"")}} } ] }
            """));
        var doc = $$"""
            { "quality_results": [ {{results}} ] }
            """;
        using var fake = new FakeEngine();
        fake.ServerAndBench(new { steps = new object[] { new { sleep_ms = 2000 }, new { @out = doc + "\n" } }, exit = 0 }, 8085);
        using var host = fake.Host();
        var (models, bench) = await WithServer(host);
        await Wait.Started(bench.StartAsync(new BenchmarkRequest { Mode = BenchMode.Quality, All = all, Provider = url is null ? null : "llamacpp", Url = url }));
        models.StopServer();
        await Wait.UntilAsync(() => bench.State.Phase != BenchPhase.Running);
        Assert.Equal(expected, bench.State.Phase);
        Assert.Equal(expected == BenchPhase.Failed, bench.State.Problem == BenchProblem.ServerStopped);
    }

    [Fact]
    public async Task ABenchmarkOfAnotherServer_GoesOnWhenTheAppsServerStops()
    {
        using var fake = new FakeEngine();
        fake.ServerAndBench(new { steps = new object[] { new { sleep_ms = 2000 }, new { out_file = Doc } }, exit = 0 }, 8085);
        using var host = fake.Host();
        var (models, bench) = await WithServer(host);
        await Wait.Started(bench.StartAsync(new BenchmarkRequest { Provider = "ollama", Model = "qwen2.5:0.5b" }));
        models.StopServer();
        await Wait.UntilAsync(() => models.State.Server.Phase == ServerPhase.Stopped);
        Assert.Equal(BenchPhase.Running, bench.State.Phase);
        await Wait.UntilAsync(() => bench.State.Phase != BenchPhase.Running);
        Assert.Equal(BenchPhase.Done, bench.State.Phase);
        Assert.Equal("ollama", bench.FormFor(null).Provider);
    }

    [Fact]
    public async Task TheBoxes_HoldWhatTheyHeld_UnlessTheAppsServerStartedMeanwhile()
    {
        using var fake = new FakeEngine();
        fake.ServerAndBench(new { steps = new object[] { new { out_file = Doc } }, exit = 0 }, 8085);
        using var host = fake.Host();
        var early = new BenchmarkSession(host);
        early.KeepForm(new BenchmarkRequest { Provider = "ollama", Model = "qwen2.5:7b", RunsU32 = 5 });
        Assert.Equal(("ollama", "qwen2.5:7b", 5u), (early.FormFor("x").Provider, early.FormFor("x").Model, early.FormFor("x").RunsU32));

        var (_, bench) = await WithServer(host);
        Assert.Equal(("llamacpp", Url, 5u), (early.FormFor("x").Provider, early.FormFor("x").Url, early.FormFor("x").RunsU32));

        // Left while the server runs: another choice stays, and the server's own address is not kept for later.
        bench.KeepForm(new BenchmarkRequest { Provider = "ollama", Model = "qwen2.5:7b" });
        Assert.Equal("ollama", bench.FormFor("x").Provider);
        bench.KeepForm(new BenchmarkRequest { Provider = "llamacpp", Url = Url, Model = "" });
        Assert.Equal((null, null, "x"), (bench.FormFor("x").Provider, bench.FormFor("x").Url, bench.FormFor("x").Model));
    }

    [Fact]
    public async Task Cancel_StopsOnlyTheBenchmark()
    {
        using var fake = new FakeEngine();
        fake.ServerAndBench(new { steps = new object[] { new { hang = true } } }, 8085);
        using var host = fake.Host();
        var (models, bench) = await WithServer(host);
        await Wait.Started(bench.StartAsync(bench.FormFor(null)));
        bench.Cancel();
        await Wait.UntilAsync(() => bench.State.Phase != BenchPhase.Running);
        Assert.Equal(BenchPhase.Cancelled, bench.State.Phase);
        Assert.Equal(ServerPhase.Running, models.State.Server.Phase);
        Assert.Equal(ServerStage.Ready, host.Long.ServerStage);
    }

    [Fact]
    public async Task WhileTheServerStarts_TheBenchmarkWaits_AndSaysWhy()
    {
        using var fake = new FakeEngine();
        fake.ServerAndBench(new { steps = new object[] { new { hang = true } } }, 8085, listenAfterMs: 1500);
        using var host = fake.Host();
        var models = new GetModelsSession(host, new TestNetwork(), new RecordingTerminal());
        var bench = new BenchmarkSession(host);
        await Wait.Started(models.StartServerAsync(new RunRequest { Model = "a.gguf", Port = 8085 }));
        Assert.Equal(new BenchServer(), bench.State.Server);
        Assert.Equal(BenchmarkSession.ServerStartingMessage, bench.State.Busy);
        Assert.Equal(BenchmarkSession.ServerStartingMessage, (await bench.StartAsync(new BenchmarkRequest())).Reason);
        await Wait.UntilAsync(() => bench.State.Busy is null);
        Assert.True(bench.State.Server!.Ready);
    }

    [Theory]
    [InlineData("main: server is listening on http://127.0.0.1:8080 - starting the main loop", "8080", "http://127.0.0.1:8080")]
    [InlineData("srv  main: server is listening on http://0.0.0.0:9000", "9000", "http://127.0.0.1:9000")]
    [InlineData("server is listening on http://192.168.1.5:8081", "8081", "http://192.168.1.5:8081")]
    [InlineData("server is listening on http://[::1]:8081", "8081", "http://[::1]:8081")]
    [InlineData("HTTP server listening on port 8080", "8080", "http://127.0.0.1:8080")]
    public void Address_ComesFromTheListeningLine_ElseTheStartLinesPort(string line, string port, string url)
    {
        var s = BenchServer.From(new RunInfo(true, "8080", "a.gguf", "") { ListeningLine = line });
        Assert.Equal((port, url), (s.Port, s.Url));
    }

    [Theory]
    [InlineData("llamacpp", "http://127.0.0.1:8085", false, true)]
    [InlineData("llamacpp", "http://localhost:8085/", false, true)]
    [InlineData("llamacpp", "http://127.0.0.1:8080", false, false)]
    [InlineData("llamacpp", null, false, false)]
    [InlineData("ollama", "http://127.0.0.1:8085", false, false)]
    [InlineData("llamacpp", "http://127.0.0.1:8085", true, false)]
    public void IsUsedBy_NeedsLlamaCppAndTheSameAddress(string provider, string? url, bool all, bool expected) =>
        Assert.Equal(expected, new BenchServer { Ready = true, Port = "8085", Url = Url }
            .IsUsedBy(new BenchmarkRequest { Provider = provider, Url = url, All = all }));
}
