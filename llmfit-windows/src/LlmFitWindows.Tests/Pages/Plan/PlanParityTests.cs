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

    [BuiltPlanEngineTheory]
    [InlineData(4096, null, null, null)]
    [InlineData(8192, "Q4_K_M", "q8_0", 5.0)]
    [InlineData(32768, null, "q4_0", null)]
    public async Task Plan_values_equal_llmfits_plan_text(int context, string? quant, string? kv, double? tps)
    {
        var exe = LiveEngines.Require("built");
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

        Assert.Equal(v.Header.Select(h => $"{h.Label}: {h.Value}").Append($"Note: {v.Notice}"),
            ReadBlock(lines, "=== Hardware Planning Estimate ==="));
        Assert.Equal([$"  VRAM: {v.Minimum.Vram}", $"  RAM: {v.Minimum.Ram}", $"  CPU Cores: {v.Minimum.CpuCores}"],
            ReadBlock(lines, "Minimum Hardware:"));
        Assert.Equal([$"  VRAM: {v.Recommended.Vram}", $"  RAM: {v.Recommended.Ram}", $"  CPU Cores: {v.Recommended.CpuCores}"],
            ReadBlock(lines, "Recommended Hardware:"));
        var paths = new List<string>();
        foreach (var p in v.RunPaths)
        {
            paths.Add($"  {p.Label}: {p.Feasible}");
            if (p.Minimum is not null) paths.Add($"    min: {p.Minimum}");
            if (p.Speed is not null) paths.Add($"    est speed: {p.Speed}");
        }
        Assert.NotEmpty(paths);
        Assert.Equal(paths, ReadBlock(lines, "Feasible Run Paths:"));
        Assert.Equal(v.UpgradeDeltas.Select(delta => "  " + delta), ReadBlock(lines, "Upgrade Deltas:"));
        var kvRows = ReadBlock(lines, "KV Cache Alternatives:").Skip(1);
        Assert.Equal(v.KvAlternatives.Select(a =>
            string.Format(CultureInfo.InvariantCulture, "  {0,-8} {1,10} {2,10} {3,10}  {4}",
                a.Label, a.KvCacheGb, a.TotalGb, a.Savings, a.Note).TrimEnd()), kvRows);
    }

    [BuiltPlanEngineTheory]
    [InlineData(null, null, null)]
    [InlineData(4096, 4, "q8_0")]
    [InlineData(null, 200, null)]
    public async Task Sessions_values_equal_llmfits_concurrency_text(int? context, int? users, string? kv)
    {
        var exe = LiveEngines.Require("built");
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
        var usersLines = lines.Where(line => line.Contains(" concurrent sessions ", StringComparison.Ordinal)).ToArray();
        if (users is null)
        {
            Assert.Empty(usersLines);
            Assert.Null(v.UsersLine);
        }
        else
        {
            Assert.NotNull(v.UsersLine);
            Assert.Equal("  " + v.UsersLine, Assert.Single(usersLines));
        }
        Assert.Contains("  " + ConcurrencyView.Footer, lines);
    }

    [BuiltPlanEngineTheory]
    [InlineData(null, null, false, null)]
    [InlineData(5, "largest", false, "1TiB")]
    [InlineData(2, null, true, null)]
    public async Task Storage_values_equal_llmfits_storage_text(int? keep, string? selection, bool perfect, string? scratch)
    {
        var exe = LiveEngines.Require("built");
        var request = new StorageRequest { Keep = keep, Selection = selection, Perfect = perfect, OsReserve = "64G", Headroom = 20, Scratch = scratch };
        var args = new List<string>(RealEngine.PinnedArgs) { "storage", "--os-reserve=64G", "--headroom=20" };
        if (keep is int k) args.Add("--keep=" + k);
        if (selection is not null) args.Add("--selection=" + selection);
        if (perfect) args.Add("--perfect");
        if (scratch is not null) args.Add("--scratch=" + scratch);

        // Run again once if the two runs disagree (llmfit re-detects the machine on each run), as the Compare
        // parity test does.
        Exception? last = null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var lines = RealEngine.Lines(await RealEngine.TextAsync(exe, [.. args]));
            using var runner = new LlmFitRunner(exe);
            var s = await PlanLoader.LoadStorageAsync(new LlmFitClient(runner), request, Pinned);
            try
            {
                CheckStorage(lines, s, scratch);
                return;
            }
            catch (Exception ex) when (attempt == 0)
            {
                last = ex;
            }
        }
        throw last!;
    }

    private static void CheckStorage(IReadOnlyList<string> lines, SectionState<StorageView> s, string? scratch)
    {
        Assert.Equal(SectionKind.Ready, s.Kind);
        var v = s.View!;
        Assert.Contains(v.LibraryLine, lines);
        var totals = lines.SkipWhile(line => !line.StartsWith("Library weights:", StringComparison.Ordinal))
            .TakeWhile(line => !line.StartsWith("Minimum SSD:", StringComparison.Ordinal));
        Assert.Equal(v.Totals.Where(t => t.Label != "Scratch policy").Select(t => $"{t.Label}: {t.Value}"), totals);
        Assert.Equal(scratch is null ? "auto" : "fixed", v.Totals.Single(t => t.Label == "Scratch policy").Value);
        Assert.Contains($"Minimum SSD: {v.MinimumSsd}", lines);
        Assert.Contains($"Suggested SSD: {v.SuggestedSsd}", lines);
        Assert.Contains(v.Notice, lines);
        Assert.Equal(v.Warnings, lines.Where(line => line.StartsWith("Warning: ", StringComparison.Ordinal)));
        var storageRows = lines.Where(line => line.StartsWith("\u2502", StringComparison.Ordinal)).Skip(1).ToArray();
        Assert.Equal(storageRows.Length, v.Models.Count);
        for (var i = 0; i < storageRows.Length; i++)
        {
            var m = v.Models[i];
            var row = storageRows[i];
            var cells = row.Split('│', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            Assert.Equal([m.Model, m.Quant, m.Fit, m.Runtime, m.Score, m.DiskGb], cells);
        }
    }

    [LiveEngineFact("built")]
    public async Task What_if_models_equal_fit_json_with_the_same_flags()
    {
        var exe = LiveEngines.Require("built");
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

    [LiveEngineFact("built")]
    public async Task TurboQuant_kv_shows_llmfits_own_answer()
    {
        var exe = LiveEngines.Require("built");
        using var runner = new LlmFitRunner(exe);
        var s = await PlanLoader.LoadPlanAsync(new LlmFitClient(runner), new PlanRequest { Model = Model, Context = 8192, KvQuant = "tq" }, Pinned);
        // llmfit allows tq only on vLLM + CUDA; elsewhere it refuses with its own text (main.rs:3296-3303).
        if (s.Kind == SectionKind.Problem) Assert.Contains("TurboQuant", s.Problem!.EngineText);
        else Assert.Equal("tq", s.View!.Header.Single(l => l.Label == "KV cache").Value);
    }

    [LiveEngineFact("built")]
    public async Task Profile_with_a_sizing_flag_is_refused_by_llmfit_with_its_own_text()
    {
        var exe = LiveEngines.Require("built");
        using var runner = new LlmFitRunner(exe);
        var s = await PlanLoader.LoadWhatIfAsync(new LlmFitClient(runner), new WhatIfInput { Profile = "nvidia-rtx-4090", CpuCores = 4 }, 1);
        Assert.Equal(SectionKind.Problem, s.Kind);
        Assert.Contains("cannot be used with", s.Problem!.Body);
        var ok = await PlanLoader.LoadWhatIfAsync(new LlmFitClient(runner), new WhatIfInput { Profile = "nvidia-rtx-4090", MaxContext = 8192 }, 2);
        Assert.Equal(SectionKind.Ready, ok.Kind);
    }

    private static IEnumerable<string> ReadBlock(IReadOnlyList<string> lines, string header)
    {
        var i = lines.ToList().IndexOf(header);
        Assert.True(i >= 0, $"llmfit's output has no line \"{header}\"");
        return lines.Skip(i + 1).TakeWhile(line => line.Length > 0);
    }
}

public sealed class BuiltPlanEngineTheoryAttribute : TheoryAttribute
{
    public BuiltPlanEngineTheoryAttribute()
    {
        if (LiveEngines.SkipReason("built") is { } reason) Skip = reason;
    }
}
