using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.Wire;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Contract;

/// <summary>The typed client against the fake, which replays the real fixtures by matching the app's own
/// arguments. This proves the app builds exactly the command lines the fixtures were captured with.</summary>
[Collection(ProcessCollection.Name)]
public sealed class ClientPlaybackTests
{
    [Fact]
    public async Task EveryQuickCommand_ReachesItsFixture()
    {
        using var fake = new FakeEngine().Fixtures();
        using var runner = fake.Runner();
        var c = new LlmFitClient(runner);

        var sys = await c.SystemAsync();
        Assert.True(sys.IsOk, sys.Message);
        Assert.Equal("Intel(R) Core(TM) Ultra 7 258V", sys.Value!.System!.CpuName);

        var mem = await c.SystemAsync(new GlobalOptions { Memory = "8G" });
        Assert.True(mem.IsOk, mem.Message);

        var fit = await c.FitAsync(new FitOptions { Limit = 5 });
        Assert.True(fit.IsOk, fit.Message);
        Assert.Equal(5, fit.Value!.Models!.Count);

        Assert.True((await c.FitAsync(new FitOptions { Limit = 5, Codes = true })).IsOk);
        Assert.True((await c.FitAsync(new FitOptions { Perfect = true, Limit = 3 })).IsOk);
        Assert.True((await c.FitAsync(new FitOptions { Limit = 3 }, new GlobalOptions { Memory = "8G" })).IsOk);
        Assert.True((await c.FitAsync(new FitOptions { Limit = 3 }, new GlobalOptions { Profile = "nvidia-rtx-4090" })).IsOk);
        Assert.True((await c.FitAsync(new FitOptions { ShowIncompatible = true, Limit = 3, Sort = "tps" })).IsOk);
        Assert.True((await c.FitAsync(new FitOptions { Providers = ["unsloth", "bartowski"], Limit = 2 })).IsOk);
        Assert.True((await c.HardwareListAsync()).IsOk);
        Assert.True((await c.HardwareShowAsync("nvidia-rtx-4090")).IsOk);
        Assert.True((await c.HardwarePathAsync()).IsOk);
        Assert.True((await c.DoctorAsync()).IsOk);
        Assert.True((await c.InfoAsync("Qwen/Qwen2.5-7B-Instruct")).IsOk);
        Assert.True((await c.InfoAsync("Qwen/Qwen2.5-7B-Instruct", codes: true)).IsOk);
        Assert.True((await c.RecommendAsync(new RecommendOptions { Limit = 5 })).IsOk);
        Assert.True((await c.RecommendAsync(new RecommendOptions { Limit = 3, UseCase = "coding", MinFit = "good" })).IsOk);
        Assert.True((await c.RecommendAsync(new RecommendOptions { Limit = 2, OutputLlamaCpp = true })).IsOk);
        var list = await c.ListAsync();
        Assert.True(list.IsOk, list.Message);
        Assert.Equal(20, list.Value!.Count);
        var search = await c.SearchAsync("Qwen2.5-7B");
        Assert.True(search.IsOk, search.Message);
        Assert.NotEmpty(search.Value!);

        const string m1 = "Qwen/Qwen2.5-7B-Instruct";
        Assert.True((await c.DiffAsync(new DiffOptions { ModelA = m1, ModelB = "meta-llama/Llama-3.2-1B-Instruct" })).IsOk);
        Assert.True((await c.DiffAsync(new DiffOptions { Limit = 3 })).IsOk);
        Assert.True((await c.PlanAsync(new PlanOptions { Model = m1, Context = 4096 })).IsOk);
        Assert.True((await c.PlanAsync(new PlanOptions { Model = m1, Context = 8192, Quant = "Q4_K_M" })).IsOk);
        Assert.True((await c.PlanAsync(new PlanOptions { Model = m1, Context = 4096, TargetTps = 5 })).IsOk);
        Assert.True((await c.ConcurrencyAsync(new ConcurrencyOptions { Model = m1 })).IsOk);
        Assert.True((await c.ConcurrencyAsync(new ConcurrencyOptions { Model = m1, Context = 4096, Users = 4 })).IsOk);
        Assert.True((await c.StorageAsync()).IsOk);
        Assert.True((await c.StorageAsync(new StorageOptions { Keep = 5, Selection = "largest" })).IsOk);
        var hf = await c.HfSearchAsync("qwen", 3);
        Assert.True(hf.IsOk, hf.Message);
        Assert.NotEmpty(hf.Value!.Rows);

        var infeasible = await c.PlanAsync(new PlanOptions { Model = m1, Context = 8192, Quant = "Q4_K_M", TargetTps = 20 });
        Assert.Equal("plan", infeasible.ErrorKind);
    }

    [Theory]
    [InlineData("hf-search/no-network")]
    [InlineData("hf-search/no-results")]
    public async Task HfSearch_OfflineAndEmpty_AreOkWithNoResults(string caseId)
    {
        using var fake = new FakeEngine().Fixtures().Case(caseId);
        using var runner = fake.Runner();
        var r = await new LlmFitClient(runner).HfSearchAsync("qwen2.5 gguf");
        Assert.True(r.IsOk, r.Message);
        Assert.True(r.Value!.NoResults);
    }

    [Fact]
    public async Task Failures_ComeBackAsResults()
    {
        using var fake = new FakeEngine().Fixtures();
        using var runner = fake.Runner();
        var c = new LlmFitClient(runner);

        var unknown = await c.InfoAsync("zzzz-no-such-model-zzzz");
        Assert.Equal(LlmFitStatus.Failed, unknown.Status);
        Assert.Equal("model_not_found", unknown.ErrorKind);
        Assert.Equal("No model found matching 'zzzz-no-such-model-zzzz'", unknown.EngineError);

        var bad = await c.RecommendAsync(new RecommendOptions { UseCase = "nonsense" });
        Assert.Equal(LlmFitStatus.Failed, bad.Status);
        Assert.Contains("Valid options: general, coding", bad.Message);

        var conflict = await c.FitAsync(new FitOptions { Limit = 1 }, new GlobalOptions { Memory = "8G", Profile = "nvidia-rtx-4090" });
        Assert.Equal(2, conflict.ExitCode);

        var profile = await c.HardwareShowAsync("no-such-profile");
        Assert.Equal(LlmFitStatus.Failed, profile.Status);
        Assert.Contains("Available: apple-m3-max-128gb", profile.Message);
    }

    [Fact]
    public async Task TheFakeReportsAMissingFixture_AsAFailure()
    {
        using var fake = new FakeEngine().Fixtures();
        using var runner = fake.Runner();
        var r = await new LlmFitClient(runner).SearchAsync("a query nobody captured");
        Assert.Equal(LlmFitStatus.Failed, r.Status);
        Assert.Contains("no fixture", r.Message);
    }
}
