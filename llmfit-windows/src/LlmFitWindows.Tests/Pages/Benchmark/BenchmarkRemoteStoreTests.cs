using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Benchmark;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.Benchmark;

[Collection(ProcessCollection.Name)]
public sealed class BenchmarkRemoteStoreTests
{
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
            },
        });
        if (typed == "this-pc") typed = Environment.MachineName + ":8080";
        var request = new BenchmarkRequest
        {
            Url = typed,
            Provider = typed is null ? null : "llamacpp",
            All = ferrum is not null,
            ResultsDir = typed is null ? null : normalStore,
        };

        var start = await new BenchmarkSession(host).StartAsync(request);
        Assert.True(start.Started, start.Reason);
        var command = start.Command!;
        await command.Completion.WaitAsync(TimeSpan.FromSeconds(20));
        var store = command.Invocation.Environment["LLMFIT_BENCH_STORE"]!;
        if (isolated)
            Assert.StartsWith(Path.Combine(normalStore, "remote-benchmarks") + Path.DirectorySeparatorChar, store);
        else
            Assert.Equal(normalStore, store);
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

            var start = await new BenchmarkSession(host).StartAsync(new BenchmarkRequest { Model = "qwen2.5:0.5b" });
            Assert.True(start.Started, start.Reason);
            var command = start.Command!;
            await command.Completion.WaitAsync(TimeSpan.FromSeconds(20));
            var store = command.Invocation.Environment["LLMFIT_BENCH_STORE"]!;
            Assert.StartsWith(Path.Combine(ownStore, "remote-benchmarks") + Path.DirectorySeparatorChar, store);
        }
        finally
        {
            Environment.SetEnvironmentVariable("OLLAMA_HOST", oldOllama);
            Environment.SetEnvironmentVariable("LLMFIT_BENCH_STORE", oldStore);
        }
    }
}
