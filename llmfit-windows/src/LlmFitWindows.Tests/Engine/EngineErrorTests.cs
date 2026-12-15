using System.Diagnostics;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.Wire;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Engine;

/// <summary>Tester 3's engine-error findings (tests\test3-engine-errors.md), checked against HEAD through
/// <see cref="EngineHost"/>, the path every page load takes.</summary>
[Collection(ProcessCollection.Name)]
public sealed class EngineErrorTests
{
    // H1: an engine answering "llmfit 1.1.22" is refused on every call path.
    [Fact]
    public async Task H1_ATooOldEngine_IsRefusedForEveryPageLoad()
    {
        using var fake = new FakeEngine().Fixtures().Version("llmfit 1.1.22").Log();
        using var host = fake.Host();
        var c = host.Client;
        var results = new (string Page, LlmFitStatus Status, string? Kind, string Message)[]
        {
            await Shape("Models fit", c.FitAsync(new FitOptions { Limit = 50 })),
            await Shape("Models search", c.SearchAsync("qwen")),
            await Shape("Models top picks", c.RecommendAsync(new RecommendOptions { Limit = 5 })),
            await Shape("This PC system", c.SystemAsync()),
            await Shape("This PC profiles", c.HardwareListAsync()),
            await Shape("This PC doctor", c.DoctorAsync()),
            await Shape("Model detail", c.InfoAsync("Qwen/Qwen2.5-7B-Instruct")),
            await Shape("Plan", c.PlanAsync(new PlanOptions { Model = "Qwen/Qwen2.5-7B-Instruct", Context = 4096 })),
            await Shape("Compare", c.DiffAsync(new DiffOptions { Limit = 3 })),
            await Shape("Get models search", c.HfSearchAsync("qwen")),
        };
        foreach (var r in results)
        {
            Assert.True(r.Status == LlmFitStatus.StartFailed && r.Kind == "engine-too-old", $"{r.Page}: {r.Status} {r.Kind} {r.Message}");
            Assert.Contains("1.1.22", r.Message);
        }
        Assert.False(host.Long.TryStart(LlmFitCommands.Update(), out _, out var why));
        Assert.Contains("1.1.22", why);
        Assert.False((await host.Long.TryStartAsync(LlmFitCommands.Update())).Started);
        Assert.DoesNotContain(fake.LogLines(), l => l.StartsWith("ARGS ", StringComparison.Ordinal)); // only --version ran
    }

    private static async Task<(string, LlmFitStatus, string?, string)> Shape<T>(string page, Task<LlmFitResult<T>> call)
    {
        var r = await call;
        return (page, r.Status, r.ErrorKind, r.Message);
    }

    // M1: an override of only quotes never throws and never leaves a load running.
    [Theory]
    [InlineData("\"\"")]
    [InlineData("\\\"\\\"")]
    [InlineData("  \"\"  ")]
    [InlineData("\"")]
    public async Task M1_AnOverrideOfOnlyQuotes_IsMissing_Promptly(string value)
    {
        var old = Environment.GetEnvironmentVariable(EngineLocator.OverrideVariable);
        try
        {
            Environment.SetEnvironmentVariable(EngineLocator.OverrideVariable, value);
            var sw = Stopwatch.StartNew();
            var probe = await EngineProbe.CheckAsync();
            Assert.Equal(EngineState.Missing, probe.State);
            using var host = new EngineHost();
            Assert.Equal(EngineState.Missing, (await host.CheckEngineAsync()).State);
            var load = await host.Client.SystemAsync();
            Assert.Equal(LlmFitStatus.EngineMissing, load.Status);
            Assert.False(string.IsNullOrWhiteSpace(load.Message));
            Assert.Equal(0, host.Runner.RunningCount);
            Assert.False(host.Long.IsBusy);
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"took {sw.Elapsed}");
        }
        finally
        {
            Environment.SetEnvironmentVariable(EngineLocator.OverrideVariable, old);
        }
    }

    // M3: "helper diagnostic 9.9.9" is not a version.
    [Fact]
    public async Task M3_AHelpersDottedNumber_IsNotAVersion()
    {
        Assert.Null(EngineVersion.TryParseEngineOutput("helper diagnostic 9.9.9"));
        using var fake = new FakeEngine().Fixtures().Version("helper diagnostic 9.9.9");
        using var host = fake.Host();
        Assert.Equal(EngineState.Broken, (await host.CheckEngineAsync()).State);
        var fit = await host.Client.FitAsync(new FitOptions { Limit = 5 });
        Assert.Equal(LlmFitStatus.StartFailed, fit.Status);
        Assert.Equal("engine-broken", fit.ErrorKind);
    }

    // L2: bad-JSON messages are plain; the serializer's own text goes to the log.
    [Theory]
    [InlineData("{\"models\": [ {\"name\": ")]
    [InlineData("{\"models\": \"not a list\"}")]
    [InlineData("not json at all")]
    public async Task L2_BadJson_IsAPlainMessage_WithTheDetailLogged(string stdout)
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { steps = new object[] { new { @out = stdout } }, exit = 0 });
        using var host = fake.Host();
        var logged = new List<string>();
        void OnDetail(string line) { lock (logged) logged.Add(line); }
        EngineDiagnostics.Detail += OnDetail;
        try
        {
            var r = await host.Client.FitAsync(new FitOptions { Limit = 5 });
            Assert.Equal(LlmFitStatus.BadOutput, r.Status);
            Assert.Equal(LlmFitMessages.BadJson, r.Message);
            foreach (var internals in new[] { "Path:", "LineNumber", "BytePositionInLine", "System.", "JsonException" })
                Assert.DoesNotContain(internals, r.Message);
            Assert.False(string.IsNullOrWhiteSpace(r.Detail));
            lock (logged) Assert.Contains(logged, l => l.Contains(r.Detail!, StringComparison.Ordinal));
        }
        finally
        {
            EngineDiagnostics.Detail -= OnDetail;
        }
    }

    [Fact]
    public async Task L2_BadBenchJson_IsAPlainMessage_WithTheDetailKept()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { steps = new object[] { new { @out = "{\"result\": {\"model\": " } }, exit = 0 });
        using var runner = fake.LongRunner();
        Assert.True(runner.TryStart(LlmFitCommands.Bench(), out var cmd, out var why), why);
        var outcome = await cmd!.Completion.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(LongCommandState.Failed, outcome.State);
        Assert.Equal(LlmFitMessages.BadJson, outcome.Message);
        Assert.DoesNotContain("LineNumber", outcome.Message);
        Assert.Contains("LineNumber", outcome.Detail);
    }

    [Theory]
    [InlineData("""{"results":[null]}""", "$.results[0]")]
    [InlineData("""{"quality_results":[{"model":"m","roles":[null]}]}""", "$.quality_results[0].roles[0]")]
    public async Task ABenchResultWithAnEmptyEntry_IsBadOutput_NotAResult(string json, string at)
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { steps = new object[] { new { @out = json + "\n" } }, exit = 0 });
        using var runner = fake.LongRunner();
        Assert.True(runner.TryStart(LlmFitCommands.Bench(), out var cmd, out var why), why);
        var outcome = await cmd!.Completion.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(LongCommandState.Failed, outcome.State);
        Assert.Contains(at, outcome.Message);
    }
}
