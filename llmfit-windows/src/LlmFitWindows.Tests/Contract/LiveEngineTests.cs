using System.Text.Json;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.Wire;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Contract;

/// <summary>
/// Gates 2 and 5 against the real engine, the exe the app ships (see <see cref="LiveEngines"/>): every command the
/// app uses must print what the parsers read, with every key kept and every number exact.
/// Only commands that are safe to run on this laptop are used (see <see cref="Safe"/>).
/// </summary>
[Collection(ProcessCollection.Name)]
public sealed class LiveEngineTests
{
    private static readonly HashSet<LlmFitCommandKind> SafeKinds =
    [
        LlmFitCommandKind.System, LlmFitCommandKind.HardwareList, LlmFitCommandKind.HardwareShow, LlmFitCommandKind.HardwarePath,
        LlmFitCommandKind.Doctor, LlmFitCommandKind.Fit, LlmFitCommandKind.List, LlmFitCommandKind.Search, LlmFitCommandKind.Info,
        LlmFitCommandKind.Recommend, LlmFitCommandKind.Diff, LlmFitCommandKind.Plan, LlmFitCommandKind.Concurrency,
        LlmFitCommandKind.Storage, LlmFitCommandKind.HfSearch,
    ];

    /// <summary>The laptop guard for live runs: only the safe commands may reach a real engine.</summary>
    internal sealed class Safe(string exe) : ILlmFitRunner, IDisposable
    {
        private readonly LlmFitRunner _inner = new(exe, TimeSpan.FromMinutes(3));

        public string ExePath => _inner.ExePath;

        public Task<LlmFitResult<T>> RunAsync<T>(LlmFitInvocation invocation, OutputParser<T> parse, CancellationToken ct = default)
        {
            if (!SafeKinds.Contains(invocation.Kind) || invocation.IsLong)
                throw new InvalidOperationException($"{invocation.Kind} must never run against a real engine on this laptop.");
            return _inner.RunAsync(invocation, parse, ct);
        }

        public void Dispose() => _inner.Dispose();
    }

    private static readonly OutputParser<byte[]> Bytes = async (s, ct) =>
    {
        var ms = new MemoryStream();
        await s.CopyToAsync(ms, ct);
        return ms.ToArray();
    };

    /// <summary>Runs a command live, then checks the parse against the raw bytes (every key kept, every number exact).</summary>
    private static async Task<T> RunMirrored<T>(Safe runner, LlmFitInvocation inv, OutputParser<T> parser)
    {
        var r = await runner.RunAsync(inv, Bytes);
        Assert.True(r.IsOk, $"{inv}: {r.Status} {r.Message}");
        return FixtureContractTests.Mirror(parser, r.Value!);
    }

    [LiveEngineFact]
    public async Task VersionGate_SaysReady()
    {
        var exe = LiveEngines.Require();
        var s = await EngineProbe.CheckAsync(exe);
        Assert.Equal(EngineState.Ready, s.State);
        Assert.Equal(LiveEngines.Manifest.Version, s.Version!.ToString());
    }

    [LiveEngineFact]
    public async Task QuickCommands_KeepTheContract()
    {
        var exe = LiveEngines.Require();
        using var runner = new Safe(exe);
        ContractChecks.System(await RunMirrored(runner, LlmFitCommands.System(), LlmFitParsers.System));
        ContractChecks.System(await RunMirrored(runner, LlmFitCommands.System(new GlobalOptions { Memory = "8G" }), LlmFitParsers.System));
        ContractChecks.HardwareList(await RunMirrored(runner, LlmFitCommands.HardwareList(), LlmFitParsers.HardwareList));
        ContractChecks.HardwareShow(await RunMirrored(runner, LlmFitCommands.HardwareShow("nvidia-rtx-4090"), LlmFitParsers.HardwareShow));
        ContractChecks.HardwarePath(await RunMirrored(runner, LlmFitCommands.HardwarePath(), LlmFitParsers.HardwarePath));
        ContractChecks.Fit(await RunMirrored(runner, LlmFitCommands.Fit(new FitOptions { Limit = 5 }), LlmFitParsers.Fit), 5);
        ContractChecks.Fit(await RunMirrored(runner, LlmFitCommands.Fit(new FitOptions { Limit = 5, Codes = true }), LlmFitParsers.Fit), 5);
        ContractChecks.Fit(await RunMirrored(runner, LlmFitCommands.Fit(new FitOptions { Limit = 3, Perfect = true, Sort = "tps" },
            new GlobalOptions { Profile = "nvidia-rtx-4090" }), LlmFitParsers.Fit), 3);
        ContractChecks.Fit(await RunMirrored(runner, LlmFitCommands.Fit(new FitOptions { Limit = 3, ShowIncompatible = true, ToolUse = true }),
            LlmFitParsers.Fit), 3);
        ContractChecks.Fit(await RunMirrored(runner, LlmFitCommands.Info("Qwen/Qwen2.5-7B-Instruct"), LlmFitParsers.Fit), 1);
        ContractChecks.Fit(await RunMirrored(runner, LlmFitCommands.Recommend(new RecommendOptions { Limit = 3, UseCase = "coding" }),
            LlmFitParsers.Fit), 3);
        ContractChecks.Catalog(await RunMirrored(runner, LlmFitCommands.Search("Qwen2.5-7B"), LlmFitParsers.Catalog));

        var client = new LlmFitClient(runner);
        var doctor = await client.DoctorAsync();
        Assert.True(doctor.IsOk, doctor.Message);
        ContractChecks.Doctor(doctor.Value!);
    }

    [LiveEngineFact]
    public async Task PlanningCommands_KeepTheContract()
    {
        var exe = LiveEngines.Require();
        using var runner = new Safe(exe);
        const string m1 = "Qwen/Qwen2.5-7B-Instruct";
        StageThreeContract.Diff(await RunMirrored(runner,
            LlmFitCommands.Diff(new DiffOptions { ModelA = m1, ModelB = "meta-llama/Llama-3.2-1B-Instruct" }), LlmFitParsers.Diff));
        StageThreeContract.Diff(await RunMirrored(runner, LlmFitCommands.Diff(new DiffOptions { Limit = 3 }), LlmFitParsers.Diff));
        StageThreeContract.Diff(await RunMirrored(runner,
            LlmFitCommands.Diff(new DiffOptions { ModelA = m1, ModelB = "meta-llama/Llama-3.1-405B-Instruct" }), LlmFitParsers.Diff));
        StageThreeContract.Plan(await RunMirrored(runner, LlmFitCommands.Plan(new PlanOptions { Model = m1, Context = 4096 }), LlmFitParsers.Plan));
        StageThreeContract.Plan(await RunMirrored(runner,
            LlmFitCommands.Plan(new PlanOptions { Model = m1, Context = 8192, Quant = "Q4_K_M", KvQuant = "q8_0" }), LlmFitParsers.Plan));
        StageThreeContract.Concurrency(await RunMirrored(runner,
            LlmFitCommands.Concurrency(new ConcurrencyOptions { Model = m1 }), LlmFitParsers.Concurrency));
        StageThreeContract.Concurrency(await RunMirrored(runner,
            LlmFitCommands.Concurrency(new ConcurrencyOptions { Model = m1, Users = 4, Context = 4096 }), LlmFitParsers.Concurrency));
        StageThreeContract.Storage(await RunMirrored(runner, LlmFitCommands.Storage(), LlmFitParsers.Storage));
        StageThreeContract.Storage(await RunMirrored(runner,
            LlmFitCommands.Storage(new StorageOptions { Keep = 5, Selection = "largest", Scratch = "20G" }), LlmFitParsers.Storage));

        var client = new LlmFitClient(runner);
        var infeasible = await client.PlanAsync(new PlanOptions { Model = m1, Context = 8192, Quant = "Q4_K_M", TargetTps = 20 });
        Assert.Equal(LlmFitStatus.Failed, infeasible.Status);
        Assert.Equal("plan", infeasible.ErrorKind);

        // hf-search needs the network; llmfit exits 0 and prints its text either way.
        var hf = await client.HfSearchAsync("qwen", 3);
        Assert.True(hf.IsOk, hf.Message);
        StageThreeContract.HfSearch(hf.Value!);
    }

    [LiveEngineFact]
    public async Task FullList_StreamsFromTheRealPipe()
    {
        var exe = LiveEngines.Require();
        using var runner = new Safe(exe);
        var r = await new LlmFitClient(runner).ListAsync();
        Assert.True(r.IsOk, r.Message);
        Assert.True(r.Value!.Count > 10_000, $"{r.Value.Count} entries");
        ContractChecks.Catalog(r.Value.Take(200).ToList());
    }

    [LiveEngineFact]
    public async Task Failures_GiveLlmfitsOwnMessages()
    {
        var exe = LiveEngines.Require();
        using var runner = new Safe(exe);
        var client = new LlmFitClient(runner);

        var unknown = await client.InfoAsync("zzzz-no-such-model-zzzz");
        Assert.Equal(LlmFitStatus.Failed, unknown.Status);
        Assert.Equal(1, unknown.ExitCode);
        Assert.Equal("model_not_found", unknown.ErrorKind);
        Assert.Contains("zzzz-no-such-model-zzzz", unknown.Message);

        var badUseCase = await client.RecommendAsync(new RecommendOptions { UseCase = "nonsense" });
        Assert.Equal(LlmFitStatus.Failed, badUseCase.Status);
        Assert.Contains("Unknown --use-case 'nonsense'", badUseCase.Message);

        var conflict = await client.FitAsync(new FitOptions { Limit = 1 }, new GlobalOptions { Memory = "8G", Profile = "nvidia-rtx-4090" });
        Assert.Equal(LlmFitStatus.Failed, conflict.Status);
        Assert.Equal(2, conflict.ExitCode);
        Assert.StartsWith("llmfit did not accept these options:", conflict.Message);

        var badSize = await client.SystemAsync(new GlobalOptions { Memory = "lots" });
        Assert.Equal(2, badSize.ExitCode);
        Assert.Contains("expected a size like", badSize.Message);

        var unknownProfile = await client.HardwareShowAsync("no-such-profile");
        Assert.Equal(LlmFitStatus.Failed, unknownProfile.Status);
        Assert.Contains("unknown hardware profile 'no-such-profile'", unknownProfile.Message);

        var none = await client.SearchAsync("zzzz-no-such-model-zzzz");
        Assert.True(none.IsOk, none.Message);
        Assert.Empty(none.Value!);
    }
}
