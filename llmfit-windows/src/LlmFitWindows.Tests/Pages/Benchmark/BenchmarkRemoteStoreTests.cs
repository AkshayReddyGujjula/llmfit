using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Benchmark;
using LlmFitWindows.Tests.Pages.GetModels;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.Benchmark;

[Collection(ProcessCollection.Name)]
public sealed class BenchmarkRemoteStoreTests
{
    private const string TypedNote =
        "This server is on another PC, so its speed does not change the speeds on Models.";
    private const string EnvNote =
        "An address of another PC is set, so these results do not change the speeds on Models.";

    [Theory]
    [InlineData("lab.invalid:8080", null, null, true)]
    [InlineData(null, "lab.invalid:11434", null, true)]
    [InlineData(null, null, "http://lab.invalid:12434", true)]
    [InlineData(null, null, null, false)]
    [InlineData(null, "127.0.0.1:11434", null, false)]
    [InlineData("127.0.0.2:8080", "lab.invalid:11434", null, false)]
    [InlineData("[::1]:8080", null, null, false)]
    [InlineData("0.0.0.0:8080", null, null, false)]
    [InlineData("this-pc", null, null, false)]
    [InlineData("this-pc.local", null, null, false)]
    [InlineData("http://localhost:8080", null, null, false)]
    public async Task ThroughputKeepsPossibleRemoteRunsOutOfTheModelsStore(
        string? typed, string? ollama, string? ferrum, bool isolated)
    {
        using var fake = new FakeEngine().Fixtures().Case("bench/success-ollama");
        using var host = fake.Host();
        var normalStore = Path.Combine(fake.Dir, "bench");
        host.UseDefaults(() => new EngineDefaults
        {
            Environment = new Dictionary<string, string?>
            {
                ["LLMFIT_BENCH_STORE"] = normalStore,
                ["OLLAMA_HOST"] = ollama,
                ["FERRUM_HOST"] = ferrum,
                ["LLAMA_SERVER_HOST"] = null,
                ["LMSTUDIO_HOST"] = null,
                ["MLX_LM_HOST"] = null,
                ["VLLM_HOST"] = null,
                ["RAMALAMA_HOST"] = null,
                ["DOCKER_MODEL_RUNNER_HOST"] = null,
            },
        });
        if (typed?.StartsWith("this-pc") == true) typed = typed.Replace("this-pc", Environment.MachineName) + ":8080";
        var request = new BenchmarkRequest
        {
            Url = typed,
            Provider = typed is null ? null : "llamacpp",
            All = ferrum is not null,
            ResultsDir = typed is null ? null : normalStore,
        };

        var session = new BenchmarkSession(host);
        var start = await session.StartAsync(request);
        Assert.True(start.Started, start.Reason);
        var command = start.Command!;
        await command.Completion.WaitAsync(TimeSpan.FromSeconds(20));
        await Wait.UntilAsync(() => session.State.Phase != BenchPhase.Running);
        var store = command.Invocation.Environment["LLMFIT_BENCH_STORE"]!;
        if (isolated)
        {
            Assert.Equal(Path.Combine(normalStore, "remote-benchmarks"), store);
            Assert.Equal(typed is null ? EnvNote : TypedNote, session.State.SavedNote);
        }
        else
        {
            Assert.Equal(normalStore, store);
            Assert.StartsWith("Results saved locally", session.State.SavedNote);
        }
    }

    [Fact]
    public async Task RemoteRunWithAnotherTypedResultsFolderKeepsItExactly()
    {
        using var fake = new FakeEngine().Fixtures().Case("bench/success-ollama");
        using var host = fake.Host();
        var modelsStore = Path.Combine(fake.Dir, "models-bench");
        var typedResults = Path.Combine(fake.Dir, "my-results") + Path.DirectorySeparatorChar;
        host.UseDefaults(() => new EngineDefaults
        {
            Environment = new Dictionary<string, string?>
            {
                ["LLMFIT_BENCH_STORE"] = modelsStore,
                ["OLLAMA_HOST"] = null,
                ["FERRUM_HOST"] = null,
                ["LLAMA_SERVER_HOST"] = null,
                ["LMSTUDIO_HOST"] = null,
                ["MLX_LM_HOST"] = null,
                ["VLLM_HOST"] = null,
                ["RAMALAMA_HOST"] = null,
                ["DOCKER_MODEL_RUNNER_HOST"] = null,
            },
        });
        var session = new BenchmarkSession(host);
        var start = await session.StartAsync(new BenchmarkRequest
        {
            Model = "m",
            Provider = "llamacpp",
            Url = "lab.invalid:8080",
            ResultsDir = typedResults,
        });
        Assert.True(start.Started, start.Reason);
        var command = start.Command!;
        await command.Completion.WaitAsync(TimeSpan.FromSeconds(20));
        await Wait.UntilAsync(() => session.State.Phase != BenchPhase.Running);
        Assert.Equal(typedResults, command.Invocation.Environment["LLMFIT_BENCH_STORE"]);
        Assert.Equal(TypedNote, session.State.SavedNote);
    }

    [Fact]
    public async Task ProcessEnvironmentRemoteHostAndOwnStoreAlsoIsolate()
    {
        var oldOllama = Environment.GetEnvironmentVariable("OLLAMA_HOST");
        var oldStore = Environment.GetEnvironmentVariable("LLMFIT_BENCH_STORE");
        try
        {
            using var fake = new FakeEngine().Fixtures().Case("bench/success-ollama");
            var ownStore = Path.Combine(fake.Dir, "own-bench");
            Environment.SetEnvironmentVariable("OLLAMA_HOST", "lab.invalid:11434");
            Environment.SetEnvironmentVariable("LLMFIT_BENCH_STORE", ownStore);
            using var host = fake.Host();
            host.UseDefaults(() => new EngineDefaults
            {
                Environment = new Dictionary<string, string?>
                {
                    ["FERRUM_HOST"] = null,
                    ["LLAMA_SERVER_HOST"] = null,
                    ["LMSTUDIO_HOST"] = null,
                    ["MLX_LM_HOST"] = null,
                    ["VLLM_HOST"] = null,
                    ["RAMALAMA_HOST"] = null,
                    ["DOCKER_MODEL_RUNNER_HOST"] = null,
                },
            });

            var session = new BenchmarkSession(host);
            var start = await session.StartAsync(new BenchmarkRequest { Model = "qwen2.5:0.5b" });
            Assert.True(start.Started, start.Reason);
            var command = start.Command!;
            await command.Completion.WaitAsync(TimeSpan.FromSeconds(20));
            await Wait.UntilAsync(() => session.State.Phase != BenchPhase.Running);
            var store = command.Invocation.Environment["LLMFIT_BENCH_STORE"]!;
            Assert.Equal(Path.Combine(ownStore, "remote-benchmarks"), store);
            Assert.Equal(EnvNote, session.State.SavedNote);
        }
        finally
        {
            Environment.SetEnvironmentVariable("OLLAMA_HOST", oldOllama);
            Environment.SetEnvironmentVariable("LLMFIT_BENCH_STORE", oldStore);
        }
    }

    [Fact]
    public async Task VllmHostOfAnotherPcLeavesALocalVllmRunInTheNormalStore()
    {
        using var fake = new FakeEngine().Fixtures().Case("bench/success-ollama");
        using var host = fake.Host();
        var normalStore = Path.Combine(fake.Dir, "bench");
        host.UseDefaults(() => new EngineDefaults
        {
            Environment = new Dictionary<string, string?>
            {
                ["LLMFIT_BENCH_STORE"] = normalStore,
                ["VLLM_HOST"] = "http://lab.invalid:8000",
                ["RAMALAMA_HOST"] = "http://lab.invalid:8080",
                ["DOCKER_MODEL_RUNNER_HOST"] = "http://lab.invalid:12434",
                ["OLLAMA_HOST"] = null,
                ["FERRUM_HOST"] = null,
                ["LLAMA_SERVER_HOST"] = null,
                ["LMSTUDIO_HOST"] = null,
                ["MLX_LM_HOST"] = null,
            },
        });
        var session = new BenchmarkSession(host);
        var start = await session.StartAsync(new BenchmarkRequest { Provider = "vllm", Model = "m" });
        Assert.True(start.Started, start.Reason);
        var command = start.Command!;
        await command.Completion.WaitAsync(TimeSpan.FromSeconds(20));
        await Wait.UntilAsync(() => session.State.Phase != BenchPhase.Running);
        Assert.Equal(normalStore, command.Invocation.Environment["LLMFIT_BENCH_STORE"]);
        Assert.StartsWith("Results saved locally", session.State.SavedNote);
    }

    [Fact]
    public async Task RemoteRunKeepsLlmfitsCouldNotSaveWarning()
    {
        const string warning = "Warning: could not save results locally: access denied";
        var doc = Path.Combine(TestPaths.ModelledFixtures, "bench", "success-ollama.stdout.json");
        using var fake = new FakeEngine().Scenario(new
        {
            steps = new object[] { new { out_file = doc }, new { err = warning + "\n" } },
            exit = 0,
        });
        using var host = fake.Host();
        var session = new BenchmarkSession(host);
        var start = await session.StartAsync(new BenchmarkRequest
        {
            Model = "m",
            Provider = "llamacpp",
            Url = "lab.invalid:8080",
        });
        Assert.True(start.Started, start.Reason);
        await start.Command!.Completion.WaitAsync(TimeSpan.FromSeconds(20));
        await Wait.UntilAsync(() => session.State.Phase != BenchPhase.Running);
        Assert.Equal(warning, session.State.SavedNote);
    }
}
