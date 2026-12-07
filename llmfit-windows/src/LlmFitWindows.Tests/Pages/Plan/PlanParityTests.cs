using System.Globalization;
using System.Text.Json;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Plan;
using LlmFitWindows.Tests.Pages.Compare;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.Plan;

/// <summary>"Same numbers as llmfit": every value the Plan page shows equals the text llmfit's own plan,
/// concurrency and storage print for the same machine (pinned with llmfit's overrides), and the what-if models
/// equal fit --json with the same flags.</summary>
[Collection(ProcessCollection.Name)]
public class PlanParityTests
{
    private const string Model = "Qwen/Qwen2.5-7B-Instruct";

    private static readonly WhatIfInput Pinned = new() { Memory = "16G", Ram = "32G", CpuCores = 8 };

    [Theory]
    [InlineData(4096, null, null, null)]
    [InlineData(8192, "Q4_K_M", "q8_0", 5.0)]
    [InlineData(32768, null, "q4_0", null)]
    public async Task Plan_values_equal_llmfits_plan_text(int context, string? quant, string? kv, double? tps)
    {
        var exe = RealEngine.Find();
        if (exe is null) return; // Skip cleanly when no real engine is present on this machine.
        var request = new PlanRequest { Model = Model, Context = context, Quant = quant, KvQuant = kv, TargetTps = tps };
        var args = new List<string>(RealEngine.PinnedArgs) { "plan", "--context=" + context };
        if (quant is not null) args.Add("--quant=" + quant);
        if (kv is not null) args.Add("--kv-quant=" + kv);
        if (tps is double t) args.Add("--target-tps=" + t.ToString(CultureInfo.InvariantCulture));
        args.AddRange(["--", Model]);

        var lines = RealEngine.Lines(await RealEngine.TextAsync(exe, [.. args]));
        using var runner = new LlmFitRunner(exe);
        var s = await PlanLoader.LoadPlanAsync(new LlmFitClient(runner), request, Pinned);
        Assert.Equal(SectionKind.Ready, s.Kind);
        var v = s.View!;

        foreach (var h in v.Header) Assert.Contains($"{h.Label}: {h.Value}", lines);
        Assert.Contains($"Note: {v.Notice}", lines);
        AssertBlock(lines, "Minimum Hardware:", [$"  VRAM: {v.Minimum.Vram}", $"  RAM: {v.Minimum.Ram}", $"  CPU Cores: {v.Minimum.CpuCores}"]);
        AssertBlock(lines, "Recommended Hardware:", [$"  VRAM: {v.Recommended.Vram}", $"  RAM: {v.Recommended.Ram}", $"  CPU Cores: {v.Recommended.CpuCores}"]);
        foreach (var p in v.RunPaths)
        {
            var block = new List<string> { $"  {p.Label}: {p.Feasible}" };
            if (p.Minimum is not null) block.Add($"    min: {p.Minimum}");
            if (p.Speed is not null) block.Add($"    est speed: {p.Speed}");
            AssertBlock(lines, block[0], block.Skip(1).ToArray());
        }
        foreach (var d in v.UpgradeDeltas) Assert.Contains($"  {d}", lines);
        foreach (var a in v.KvAlternatives)
        {
            var row = string.Format(CultureInfo.InvariantCulture, "  {0,-8} {1,10} {2,10} {3,10}  {4}", a.Label, a.KvCacheGb, a.TotalGb, a.Savings, a.Note).TrimEnd();
            Assert.Contains(row, lines);
        }
    }

    [Theory]
    [InlineData(null, null, null)]
    [InlineData(4096, 4, "q8_0")]
    [InlineData(null, 200, null)]
    public async Task Sessions_values_equal_llmfits_concurrency_text(int? context, int? users, string? kv)
    {
        var exe = RealEngine.Find();
        if (exe is null) return; // Skip cleanly when no real engine is present on this machine.
        var request = new ConcurrencyRequest { Model = Model, Context = context, Users = users, KvQuant = kv };
        var args = new List<string>(RealEngine.PinnedArgs) { "concurrency" };
        if (context is int c) args.Add("--context=" + c);
        if (users is int u) args.Add("--users=" + u);
        if (kv is not null) args.Add("--kv-quant=" + kv);
        args.AddRange(["--", Model]);

        var lines = RealEngine.Lines(await RealEngine.TextAsync(exe, [.. args]));
        using var runner = new LlmFitRunner(exe);
        var s = await PlanLoader.LoadSessionsAsync(new LlmFitClient(runner), request, Pinned);
        Assert.Equal(SectionKind.Ready, s.Kind);
        var v = s.View!;
        string P(string label) => v.Pool.Single(l => l.Label == label).Value;
        Assert.Contains(v.Title, lines);
        Assert.Contains($"  pool {P("Pool")} | weights+overhead {P("Weights and overhead (resident)")} resident | {P("For KV")} for KV | quant {P("Quant")} | KV {P("KV")}", lines);
        Assert.Contains($"  native context {P("Native context")}", lines);
        var table = lines.SkipWhile(l => !l.Contains("KV/session", StringComparison.Ordinal)).Skip(1).TakeWhile(l => l.Length > 0).ToList();
        Assert.Equal(v.Ladder.Select(r => string.Format(CultureInfo.InvariantCulture, "  {0,9}  {1,5}  {2,13}  {3,8}", r.Context, r.Clamp, r.KvPerSession, r.Sessions)), table);
        if (v.UsersLine is not null) Assert.Contains("  " + v.UsersLine, lines);
        Assert.Contains("  " + ConcurrencyView.Footer, lines);
    }

    [Theory]
    [InlineData(null, null, false)]
    [InlineData(5, "largest", false)]
    [InlineData(2, null, true)]
    public async Task Storage_values_equal_llmfits_storage_text(int? keep, string? selection, bool perfect)
    {
        var exe = RealEngine.Find();
        if (exe is null) return; // Skip cleanly when no real engine is present on this machine.
        var request = new StorageRequest { Keep = keep, Selection = selection, Perfect = perfect, OsReserve = "64G", Headroom = 20 };
        var args = new List<string>(RealEngine.PinnedArgs) { "storage", "--os-reserve=64G", "--headroom=20" };
        if (keep is int k) args.Add("--keep=" + k);
        if (selection is not null) args.Add("--selection=" + selection);
        if (perfect) args.Add("--perfect");

        var lines = RealEngine.Lines(await RealEngine.TextAsync(exe, [.. args]));
        using var runner = new LlmFitRunner(exe);
        var s = await PlanLoader.LoadStorageAsync(new LlmFitClient(runner), request, Pinned);
        Assert.Equal(SectionKind.Ready, s.Kind);
        var v = s.View!;
        Assert.Contains(v.LibraryLine, lines);
        foreach (var t in v.Totals.Where(t => t.Label != "Scratch policy")) Assert.Contains($"{t.Label}: {t.Value}", lines);
        Assert.Contains($"Minimum SSD: {v.MinimumSsd}", lines);
        Assert.Contains($"Suggested SSD: {v.SuggestedSsd}", lines);
        Assert.Contains(v.Notice, lines);
        foreach (var w in v.Warnings) Assert.Contains(w, lines);
        foreach (var m in v.Models)
        {
            var row = lines.Single(l => l.Contains(" " + m.Model + " ", StringComparison.Ordinal));
            var cells = row.Split('│', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            Assert.Equal([m.Model, m.Quant, m.Fit, m.Runtime, m.Score, m.DiskGb], cells);
        }
    }

    [Fact]
    public async Task What_if_models_equal_fit_json_with_the_same_flags()
    {
        var exe = RealEngine.Find();
        if (exe is null) return; // Skip cleanly when no real engine is present on this machine.
        var input = new WhatIfInput { Memory = "8G", Ram = "16G", CpuCores = 4, MaxContext = 8192 };
        var json = await RealEngine.TextAsync(exe, [.. input.ToGlobals().ToArgs(), "fit", "--limit=5", "--json"]);
        using var raw = JsonDocument.Parse(json);
        using var runner = new LlmFitRunner(exe);
        var s = await PlanLoader.LoadWhatIfAsync(new LlmFitClient(runner), input, 5);
        Assert.Equal(SectionKind.Ready, s.Kind);
        var models = raw.RootElement.GetProperty("models");
        Assert.Equal(models.GetArrayLength(), s.View!.Models.Count);
        for (var i = 0; i < models.GetArrayLength(); i++)
        {
            var m = models[i];
            var row = s.View.Models[i];
            Assert.Equal(m.GetProperty("name").GetString(), row.Name);
            Assert.Equal(m.GetProperty("fit_level").GetString(), row.FitText);
            Assert.Equal(m.GetProperty("run_mode").GetString(), row.RunMode);
            Assert.Equal(m.GetProperty("score").GetRawText(), row.Score);
            Assert.Equal(m.GetProperty("estimated_tps").GetRawText(), row.Tps);
            Assert.Equal(m.GetProperty("memory_required_gb").GetRawText() + " GB", row.MemoryGb);
            Assert.Equal(m.GetProperty("utilization_pct").GetRawText() + "%", row.Utilization);
        }
        var sys = raw.RootElement.GetProperty("system");
        Assert.Equal(sys.GetProperty("gpu_vram_gb").GetRawText() + " GB", s.View.System.Single(l => l.Label == "GPU memory").Value);
        Assert.Equal(sys.GetProperty("total_ram_gb").GetRawText() + " GB", s.View.System.Single(l => l.Label == "Total RAM").Value);
    }

    [Fact]
    public async Task TurboQuant_kv_shows_llmfits_own_answer()
    {
        var exe = RealEngine.Find();
        if (exe is null) return; // Skip cleanly when no real engine is present on this machine.
        using var runner = new LlmFitRunner(exe);
        var s = await PlanLoader.LoadPlanAsync(new LlmFitClient(runner), new PlanRequest { Model = Model, Context = 8192, KvQuant = "tq" }, Pinned);
        // llmfit allows tq only on vLLM + CUDA; elsewhere it refuses with its own text (main.rs:3296-3303).
        if (s.Kind == SectionKind.Problem) Assert.Contains("TurboQuant", s.Problem!.EngineText);
        else Assert.Equal("tq", s.View!.Header.Single(l => l.Label == "KV cache").Value);
    }

    [Fact]
    public async Task Profile_with_a_sizing_flag_is_refused_by_llmfit_with_its_own_text()
    {
        var exe = RealEngine.Find();
        if (exe is null) return; // Skip cleanly when no real engine is present on this machine.
        using var runner = new LlmFitRunner(exe);
        var s = await PlanLoader.LoadWhatIfAsync(new LlmFitClient(runner), new WhatIfInput { Profile = "nvidia-rtx-4090", CpuCores = 4 }, 1);
        Assert.Equal(SectionKind.Problem, s.Kind);
        Assert.Contains("cannot be used with", s.Problem!.Body);
        var ok = await PlanLoader.LoadWhatIfAsync(new LlmFitClient(runner), new WhatIfInput { Profile = "nvidia-rtx-4090", MaxContext = 8192 }, 2);
        Assert.Equal(SectionKind.Ready, ok.Kind);
    }

    /// <summary>The header line exists and is followed by these lines, in order.</summary>
    private static void AssertBlock(IReadOnlyList<string> lines, string header, string[] following)
    {
        var i = lines.ToList().IndexOf(header);
        Assert.True(i >= 0, $"llmfit's output has no line \"{header}\"");
        Assert.Equal(following, lines.Skip(i + 1).Take(following.Length));
    }
}
