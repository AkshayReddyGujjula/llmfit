using System.Text.Json;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Compare;
using LlmFitWindows.Core.ViewState.Plan;
using LlmFitWindows.Core.Wire;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.Plan;

public class PlanViewStateTests
{
    private static T Parse<T>(OutputParser<T> p, string fixture) => LlmFitParsers.ParseBytes(p, Fixtures.Bytes(fixture));

    [Fact]
    public void Plan_shows_llmfits_text_values()
    {
        var s = PlanViewBuilder.FromDocument(Parse(LlmFitParsers.Plan, "plan"));
        Assert.Equal(SectionKind.Ready, s.Kind);
        var v = s.View!;
        string H(string label) => v.Header.Single(l => l.Label == label).Value;
        Assert.Equal("Qwen/Qwen2.5-7B-Instruct", H("Model"));
        Assert.Equal("4096", H("Context"));
        Assert.Equal("4.42 GB (weights only)", H("Disk (est)"));
        Assert.Equal("fp16", H("KV cache"));
        Assert.DoesNotContain(v.Header, l => l.Label == "Target TPS");
        Assert.Equal(new HardwareNeedView("5.1 GB", "8.0 GB", "4"), v.Minimum);
        Assert.Equal(new HardwareNeedView("7.1 GB", "12.0 GB", "8"), v.Recommended);

        Assert.Equal(["GPU", "CPU offload", "CPU-only"], v.RunPaths.Select(p => p.Label));
        Assert.Equal("Yes", v.RunPaths[0].Feasible);
        Assert.Equal("VRAM=5.1 GB RAM=8.0 GB cores=4", v.RunPaths[0].Minimum);
        Assert.Equal("15.1 tok/s", v.RunPaths[0].Speed);
        Assert.Equal("No", v.RunPaths[1].Feasible);
        Assert.Null(v.RunPaths[1].Minimum);
        Assert.Null(v.RunPaths[1].Speed);
        Assert.Equal("-", v.RunPaths[1].FitText);
        Assert.Equal(["CPU offload is skipped on unified-memory systems"], v.RunPaths[1].Notes);
        // A CPU path's minimum has no VRAM: "n/a" in the path line, "Not required" in the summary.
        Assert.Equal("VRAM=n/a RAM=5.1 GB cores=4", v.RunPaths[2].Minimum);
        Assert.Equal("Marginal", v.RunPaths[2].FitText);

        Assert.Equal(["+0.0 GB VRAM -> Good", "+0.0 GB VRAM -> Perfect"], v.UpgradeDeltas);
        Assert.Equal("fp16", v.KvAlternatives[0].Label);
        Assert.Equal(("0.22", "5.14", "-"), (v.KvAlternatives[0].KvCacheGb, v.KvAlternatives[0].TotalGb, v.KvAlternatives[0].Savings));
        Assert.Equal(("0.11", "-50%"), (v.KvAlternatives[1].KvCacheGb, v.KvAlternatives[1].Savings));
        var tq = v.KvAlternatives.Single(a => a.Label.StartsWith("tq", StringComparison.Ordinal));
        Assert.Equal("tq (n/a)", tq.Label);
        Assert.False(tq.Supported);
        Assert.Equal("Perfect", v.Current[0].Value);
        Assert.Equal("GPU", v.Current[1].Value);
    }

    [Fact]
    public void Plan_with_target_and_quant_and_huge_model()
    {
        var t = PlanViewBuilder.FromDocument(Parse(LlmFitParsers.Plan, "plan-target-tps")).View!;
        Assert.Equal("5.0 tok/s", t.Header.Single(l => l.Label == "Target TPS").Value);
        var q = PlanViewBuilder.FromDocument(Parse(LlmFitParsers.Plan, "plan-quant")).View!;
        Assert.Equal("Q4_K_M", q.Header.Single(l => l.Label == "Quantization").Value);
        Assert.Equal("8192", q.Header.Single(l => l.Label == "Context").Value);
        var huge = PlanViewBuilder.FromDocument(Parse(LlmFitParsers.Plan, "plan-huge")).View!;
        Assert.NotEmpty(huge.UpgradeDeltas);
        Assert.Equal(FitLevel.TooTight, huge.CurrentFit);
        Assert.Equal("Too Tight", huge.Current[0].Value);
    }

    [Fact]
    public void Empty_upgrade_deltas_use_llmfits_sentence()
    {
        var doc = Parse(LlmFitParsers.Plan, "plan") with { UpgradeDeltas = [] };
        Assert.Equal([PlanViewBuilder.NoDeltas], PlanViewBuilder.FromDocument(doc).View!.UpgradeDeltas);
        Assert.Equal("None required for the selected target.", PlanViewBuilder.NoDeltas);
    }

    [Fact]
    public void Concurrency_ladder_follows_llmfits_table()
    {
        var v = ConcurrencyViewBuilder.FromDocument(Parse(LlmFitParsers.Concurrency, "concurrency")).View!;
        Assert.Equal("Concurrent-session capacity - Qwen/Qwen2.5-7B-Instruct", v.Title);
        Assert.Equal("18.0 GB", v.Pool.Single(l => l.Label == "Pool").Value);
        Assert.Equal("32k", v.Pool.Single(l => l.Label == "Native context").Value);
        Assert.Null(v.UsersLine);
        Assert.Equal("4k", v.Ladder[0].Context);
        Assert.Equal("0.22 GB", v.Ladder[0].KvPerSession);
        // Rungs above the native window clamp to it and repeat: llmfit prints each pair once.
        // The fixture's 64k to 256k rungs clamp to 32k with 5 sessions, the same pair as the 32k rung.
        Assert.Equal(["4k", "8k", "16k", "32k"], v.Ladder.Select(r => r.Context));
        Assert.Equal(["43", "21", "10", "5"], v.Ladder.Select(r => r.Sessions));
        Assert.Equal("Memory-capacity ceiling (sessions resident), not a throughput figure under load.", ConcurrencyView.Footer);
    }

    [Fact]
    public void Concurrency_users_line_uses_llmfits_sentences()
    {
        var doc = Parse(LlmFitParsers.Concurrency, "concurrency-users");
        var v = ConcurrencyViewBuilder.FromDocument(doc).View!;
        Assert.Equal("4 concurrent sessions fit up to a 4k context.", v.UsersLine);
        Assert.Equal("43", v.Ladder.Single().Sessions);
        var none = ConcurrencyViewBuilder.FromDocument(doc with { MaxContextForTarget = null }).View!;
        Assert.Equal("4 concurrent sessions do not fit at any listed context.", none.UsersLine);
    }

    [Fact]
    public void Concurrency_ladder_dedupes_only_repeats_in_a_row()
    {
        static ConcurrencySlot S(int ctx, int n) => new() { EffectiveContext = new LlmNumber(ctx.ToString()), MaxSessions = new LlmNumber(n.ToString()), PerSessionKvGb = new LlmNumber("0.5") };
        var rows = ConcurrencyViewBuilder.Ladder([S(4096, 2), S(4096, 2), S(8192, 1), S(4096, 2)]);
        Assert.Equal(["4k", "8k", "4k"], rows.Select(r => r.Context));
    }

    [Fact]
    public void Storage_shows_llmfits_table_and_totals()
    {
        var v = StorageViewBuilder.FromDocument(Parse(LlmFitParsers.Storage, "storage")).View!;
        Assert.Equal("Library: 3 of 3 requested models (13738 eligible; highest score)", v.LibraryLine);
        var m = v.Models[0];
        Assert.Equal(("divagr1925/Qwen3.5-4B-Qwenputer-Filesystem", "Q8_0", "Good", "llama.cpp", "89.4", "11.65"),
            (m.Model, m.Quant, m.Fit, m.Runtime, m.Score, m.DiskGb));
        string T(string label) => v.Totals.Single(l => l.Label == label).Value;
        Assert.Equal("28.85 GB", T("Library weights"));
        Assert.Equal("100.00 GB", T("OS/apps reserve"));
        Assert.Equal("11.65 GB", T("Scratch"));
        Assert.Equal("140.51 GB", T("Required"));
        Assert.Equal("165.30 GB", T("Capacity target (15% free)"));
        Assert.Equal("auto", T("Scratch policy"));
        Assert.Equal(("256 GB", "256 GB"), (v.MinimumSsd, v.SuggestedSsd));
        Assert.True(v.HasSuggestedSsd);
        Assert.Empty(v.Warnings);
    }

    [Fact]
    public void Storage_with_no_models_shows_llmfits_warning_and_no_recommendation()
    {
        var v = StorageViewBuilder.FromDocument(Parse(LlmFitParsers.Storage, "storage-none")).View!;
        Assert.Empty(v.Models);
        Assert.Equal("No recommendation", v.MinimumSsd);
        Assert.Equal("0.00 GB", v.Totals.Single(l => l.Label == "Library weights").Value); // llmfit's JSON says -0.0
        Assert.Equal(["Warning: No runnable models match the filters; no SSD recommendation was made"], v.Warnings);
        var largest = StorageViewBuilder.FromDocument(Parse(LlmFitParsers.Storage, "storage-keep5-largest")).View!;
        Assert.EndsWith("largest weight storage)", largest.LibraryLine);
        Assert.Equal(5, largest.Models.Count);
    }

    [Fact]
    public void What_if_fit_shows_values_as_llmfit_printed_them()
    {
        var input = new WhatIfInput { Memory = "8G" };
        var v = WhatIfViewBuilder.FromDocument(Parse(LlmFitParsers.Fit, "fit-memory-8g-n3"), input).View!;
        Assert.Equal("--memory=8G", v.Flags);
        Assert.Equal("8.0 GB", v.System.Single(l => l.Label == "GPU memory").Value);
        var m = v.Models[0];
        Assert.Equal(("Perfect", "GPU", "86.0", "28.2", "4.06 GB", "50.8%"), (m.FitText, m.RunMode, m.Score, m.Tps, m.MemoryGb, m.Utilization));
        Assert.Equal(3, v.Models.Count);
    }

    [Fact]
    public void Conflicts_are_llmfits_own()
    {
        Assert.Empty(new WhatIfInput { Memory = "8G", Ram = "16G", CpuCores = 4, MaxContext = 4096 }.Conflicts());
        Assert.Single(new WhatIfInput { Memory = "8G", MemoryPercent = 50 }.Conflicts());
        Assert.Single(new WhatIfInput { Ram = "8G", RamPercent = 50 }.Conflicts());
        Assert.Single(new WhatIfInput { Profile = "nvidia-rtx-4090", CpuCores = 4 }.Conflicts());
        Assert.Empty(new WhatIfInput { Profile = "nvidia-rtx-4090", MaxContext = 8192 }.Conflicts());
    }

    [Fact]
    public void The_applied_hardware_reads_in_plain_words_and_the_folded_boxes_know_when_they_are_set()
    {
        Assert.Equal("this PC", WhatIfInput.None.DescribePlainly());
        Assert.False(WhatIfInput.None.HasSingleValues);
        var profile = new WhatIfInput { Profile = "nvidia-rtx-4090" };
        Assert.Equal("nvidia-rtx-4090", profile.DescribePlainly());
        Assert.False(profile.HasSingleValues);
        Assert.Equal("nvidia-rtx-4090 with a longest context of 8192", (profile with { MaxContext = 8192 }).DescribePlainly());
        Assert.True((profile with { MaxContext = 8192 }).HasSingleValues);
        var all = new WhatIfInput { Memory = "16G", RamPercent = 87.5, CpuCores = 8, DdrBandwidth = "90", OllamaContextLength = "4096" };
        Assert.Equal("this PC with 16G of graphics memory, 87.5% of the RAM, 8 CPU cores, a RAM speed of 90 GB/s and an Ollama context of 4096",
            all.DescribePlainly());
        Assert.True((WhatIfInput.None with { DdrBandwidth = "90" }).HasSingleValues);
        Assert.DoesNotContain("--", all.DescribePlainly() + WhatIfInput.ProfileConflict);
    }

    [Fact]
    public void What_if_flags_and_environment_are_per_call()
    {
        var w = new WhatIfInput { Memory = "8G", RamPercent = 50, CpuCores = 4, MaxContext = 8192, OllamaContextLength = "4096", DdrBandwidth = "90" };
        Assert.Equal(["--memory=8G", "--ram-percent=50", "--cpu-cores=4", "--max-context=8192"], w.ToGlobals().ToArgs());
        var inv = w.Apply(LlmFitCommands.Fit(new FitOptions { Limit = 3 }, w.ToGlobals()));
        Assert.Equal("4096", inv.Environment["OLLAMA_CONTEXT_LENGTH"]);
        Assert.Equal("90", inv.Environment["LLMFIT_DDR_BANDWIDTH"]);
        Assert.True(EngineDefaults.IsAllowedVariable(WhatIfInput.OllamaContextLengthVariable));
        Assert.True(EngineDefaults.IsAllowedVariable(WhatIfInput.DdrBandwidthVariable));
        Assert.Same(LlmFitInvocation.NoEnvironment, WhatIfInput.None.ToEnvironment());
        Assert.True(WhatIfInput.None.IsEmpty);
        Assert.Equal("This PC as llmfit detects it", WhatIfInput.None.Describe());
    }

    [Fact]
    public void Plan_needs_a_model_and_context_before_it_runs()
    {
        Assert.Null(new PlanRequest { Model = "m" }.ToInvocation(GlobalOptions.None));
        Assert.Null(new PlanRequest { Context = 4096 }.ToInvocation(GlobalOptions.None));
        var o = new PlanRequest { Model = " m ", Context = 4096, Quant = " ", KvQuant = "q8_0", TargetTps = 5 }.ToInvocation(GlobalOptions.None)!;
        Assert.Equal(["m"], o.Positionals);
        Assert.Equal(["--context=4096", "--kv-quant=q8_0", "--target-tps=5"], o.Flags);
        Assert.Empty(new StorageRequest { Search = "  " }.ToInvocation(GlobalOptions.None).Flags);
    }

    [Fact]
    public void State_data_builds_each_section()
    {
        static string Raw(string f) => System.Text.Encoding.UTF8.GetString(Fixtures.Bytes(f));
        var json = $$"""
        { "model": "Qwen/Qwen2.5-7B-Instruct", "tab": "sessions",
          "whatIf": { "memory": "8G", "maxContext": 8192 },
          "planRequest": { "context": 4096 },
          "plan": {{Raw("plan")}}, "concurrency": {{Raw("concurrency-users")}},
          "storage": { "state": "loading" }, "fit": { "state": "invalid", "message": "m", "detail": "d" },
          "profiles": {{Raw("hardware-list")}} }
        """;
        var s = PlanLoader.FromStateData(JsonDocument.Parse(json).RootElement.Clone());
        Assert.Equal(PlanTab.Sessions, s.Tab);
        Assert.Equal("8G", s.WhatIf.Memory);
        Assert.Equal("4096", s.PlanRequest.Context?.Text);
        Assert.Equal(SectionKind.Ready, s.Plan.Kind);
        Assert.Equal(SectionKind.Ready, s.Sessions.Kind);
        Assert.Equal(SectionKind.Loading, s.Storage.Kind);
        Assert.Equal(ProblemKind.InvalidOptions, s.WhatIfModels.Problem!.Kind);
        Assert.Contains("apple-m3-max-128gb", s.Profiles);
        var empty = PlanLoader.FromStateData(null, "routed/model");
        Assert.Equal("routed/model", empty.Model);
        Assert.Equal(SectionKind.Idle, empty.Plan.Kind);
    }
}

[Collection(ProcessCollection.Name)]
public class PlanLoaderTests
{
    [Fact]
    public async Task Each_section_plays_its_fixture_through_the_client()
    {
        using var fake = new FakeEngine();
        using var host = fake.Host();
        var none = WhatIfInput.None;
        var plan = await PlanLoader.LoadPlanAsync(host.Client, new PlanRequest { Model = "Qwen/Qwen2.5-7B-Instruct", Context = 4096 }, none);
        Assert.Equal(SectionKind.Ready, plan.Kind);
        var sessions = await PlanLoader.LoadSessionsAsync(host.Client, new ConcurrencyRequest { Model = "Qwen/Qwen2.5-7B-Instruct", Context = 4096, Users = 4 }, none);
        Assert.Equal("4 concurrent sessions fit up to a 4k context.", sessions.View!.UsersLine);
        var storage = await PlanLoader.LoadStorageAsync(host.Client, new StorageRequest { Keep = 5, Selection = "largest" }, none);
        Assert.Equal(5, storage.View!.Models.Count);
        var whatIf = await PlanLoader.LoadWhatIfAsync(host.Client, new WhatIfInput { Memory = "8G" }, 3);
        Assert.Equal("8.0 GB", whatIf.View!.System.Single(l => l.Label == "GPU memory").Value);
        var profile = await PlanLoader.LoadWhatIfAsync(host.Client, new WhatIfInput { Profile = "nvidia-rtx-4090" }, 3);
        Assert.Equal(SectionKind.Ready, profile.Kind);
        var (names, problem) = await PlanLoader.LoadProfilesAsync(host.Client);
        Assert.Null(problem);
        Assert.Contains("nvidia-rtx-4090", names);
    }

    [Fact]
    public async Task Plan_without_context_runs_nothing()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { steps = new object[] { new { err = "should not run\n" } }, exit = 1 });
        using var host = fake.Host();
        var s = await PlanLoader.LoadPlanAsync(host.Client, new PlanRequest { Model = "m" }, WhatIfInput.None);
        Assert.Equal(SectionKind.Idle, s.Kind);
        Assert.Equal(PlanLoader.PlanIdleText, s.IdleText);
    }

    [Fact]
    public async Task Infeasible_plan_shows_llmfits_error_text()
    {
        using var fake = new FakeEngine();
        using var host = fake.Host();
        var s = await PlanLoader.LoadPlanAsync(host.Client, new PlanRequest { Model = "Qwen/Qwen2.5-7B-Instruct", Context = 8192, Quant = "Q4_K_M", TargetTps = 20 }, WhatIfInput.None);
        Assert.Equal(SectionKind.Problem, s.Kind);
        Assert.Equal("No feasible run path found for this configuration", s.Problem!.EngineText);
    }

    [Fact]
    public async Task Flag_conflict_and_bad_size_show_llmfits_usage_error()
    {
        using var fake = new FakeEngine();
        using var host = fake.Host();
        // llmfit's own refusal, played from the captured fixture: exit 2 with clap's text.
        var conflict = await PlanLoader.LoadWhatIfAsync(host.Client, new WhatIfInput { Memory = "8G", Profile = "nvidia-rtx-4090" }, 1);
        Assert.Equal(ProblemKind.InvalidOptions, conflict.Problem!.Kind);
        Assert.Contains("cannot be used with '--profile <NAME|PATH>'", conflict.Problem.Body);
        var bad = await PlanLoader.LoadWhatIfAsync(host.Client, new WhatIfInput { Memory = "lots" }, 1);
        Assert.Equal(ProblemKind.InvalidOptions, bad.Problem!.Kind);
        Assert.Contains("invalid value 'lots' for '--memory <SIZE>'", bad.Problem.Body);
    }

    [Fact]
    public async Task Environment_reaches_llmfits_process()
    {
        using var fake = new FakeEngine();
        var log = Path.Combine(fake.Dir, "env.log");
        fake.Scenario(new { steps = new object[] { new { out_file = Path.Combine(TestPaths.RealFixtures, "fit-memory-8g-n3.json") } }, exit = 0, log, log_env = new[] { "OLLAMA_CONTEXT_LENGTH", "LLMFIT_DDR_BANDWIDTH" } });
        using var host = fake.Host();
        var s = await PlanLoader.LoadWhatIfAsync(host.Client, new WhatIfInput { OllamaContextLength = "4096", DdrBandwidth = "90" }, 3);
        Assert.Equal(SectionKind.Ready, s.Kind);
        var lines = File.ReadAllLines(log);
        Assert.Contains(lines, l => l.Contains("OLLAMA_CONTEXT_LENGTH=4096", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.Contains("LLMFIT_DDR_BANDWIDTH=90", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Crash_bad_json_timeout_and_missing_engine()
    {
        using var fake = new FakeEngine();
        using var host = fake.Host();
        var req = new StorageRequest();
        fake.Scenario(new { steps = new object[] { new { err = "panicked\n" } }, exit = 101 });
        Assert.Equal(ProblemKind.EngineCrashed, (await PlanLoader.LoadStorageAsync(host.Client, req, WhatIfInput.None)).Problem!.Kind);
        fake.Scenario(new { steps = new object[] { new { @out = "{\"storage\": [" } }, exit = 0 });
        Assert.Equal(ProblemKind.BadOutput, (await PlanLoader.LoadStorageAsync(host.Client, req, WhatIfInput.None)).Problem!.Kind);
        using var missing = new EngineHost(() => Path.Combine(TestPaths.Scratch, "no-such-llmfit.exe"));
        Assert.Equal(ProblemKind.EngineMissing, (await PlanLoader.LoadStorageAsync(missing.Client, req, WhatIfInput.None)).Problem!.Kind);
        using var cts = new CancellationTokenSource();
        fake.Scenario(new { steps = new object[] { new { hang = true } }, exit = 0 });
        var t = PlanLoader.LoadStorageAsync(host.Client, req, WhatIfInput.None, cts.Token);
        cts.CancelAfter(300);
        Assert.Equal(ProblemKind.Cancelled, (await t).Problem!.Kind);
    }
}
