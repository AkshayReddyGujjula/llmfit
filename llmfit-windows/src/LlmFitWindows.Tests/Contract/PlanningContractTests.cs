using System.Text.Json;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.Wire;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Contract;

/// <summary>diff, plan, concurrency, storage and hf-search: details beyond the generic fixture contract.</summary>
public sealed class PlanningContractTests
{
    [Fact]
    public void Diff_UsesRustSpellings_AndNestsTheCatalogueEntry()
    {
        var d = LlmFitParsers.ParseBytes(LlmFitParsers.Diff, Fixtures.Bytes("diff-huge"));
        Assert.Equal("Qwen/Qwen2.5-7B-Instruct", d.Models![0].Model!.Name);
        Assert.Contains(d.Models, m => m.FitLevel == "TooTight" && m.Fit == FitLevel.TooTight);
        Assert.All(d.Models, m => Assert.Equal("LlamaCpp", m.Runtime));
        Assert.Equal("llama.cpp", LlmFitTerms.ShowRuntime(d.Models[0].Runtime));
        Assert.NotNull(d.System!.TotalGpuVramGb);
    }

    [Fact]
    public void Diff_KeepsUnroundedNumbersExactly()
    {
        var bytes = Fixtures.Bytes("diff-two");
        var d = LlmFitParsers.ParseBytes(LlmFitParsers.Diff, bytes);
        using var raw = JsonDocument.Parse(bytes);
        Assert.Equal(raw.RootElement.GetProperty("system").GetProperty("total_ram_gb").GetRawText(), d.System!.TotalRamGb!.Value.Text);
    }

    [Fact]
    public void Plan_ReadsRunPathsAndUpgradeSentences()
    {
        var p = LlmFitParsers.ParseBytes(LlmFitParsers.Plan, Fixtures.Bytes("plan"));
        Assert.Equal(["gpu", "cpu_offload", "cpu_only"], p.RunPaths!.Select(r => r.Path));
        Assert.Equal([RunMode.Gpu, RunMode.CpuOffload, RunMode.CpuOnly], p.RunPaths!.Select(r => r.Mode!.Value));
        var skipped = p.RunPaths![1];
        Assert.False(skipped.Feasible);
        Assert.Null(skipped.Minimum);
        Assert.Null(skipped.FitLevel);
        Assert.Equal("-", LlmNumber.Show(skipped.EstimatedTps));
        Assert.Equal("Gpu", p.Current!.RunMode);
        Assert.All(p.UpgradeDeltas!, u => Assert.False(string.IsNullOrWhiteSpace(u.Description)));
    }

    [Fact]
    public void Plan_TargetTpsIsEchoed()
    {
        var p = LlmFitParsers.ParseBytes(LlmFitParsers.Plan, Fixtures.Bytes("plan-target-tps"));
        Assert.Equal("5.0", p.TargetTps!.Value.Text);
    }

    [Fact]
    public void Plan_NoFeasiblePath_IsLlmFitsErrorDocument()
    {
        var f = Fixtures.Get("plan-infeasible");
        Assert.Equal(1, f.Exit);
        Assert.Equal(("plan", "No feasible run path found for this configuration"), LlmFitRunner.ReadErrorDocument(f.StdoutBytes));
    }

    [Fact]
    public void Concurrency_LadderAndTarget()
    {
        var all = LlmFitParsers.ParseBytes(LlmFitParsers.Concurrency, Fixtures.Bytes("concurrency"));
        Assert.Null(all.TargetUsers);
        Assert.True(all.Estimate!.Ladder!.Count > 1);
        Assert.Contains(all.Estimate.Ladder!, s => s.Clamped == true);
        var users = LlmFitParsers.ParseBytes(LlmFitParsers.Concurrency, Fixtures.Bytes("concurrency-users"));
        Assert.Equal("4", users.TargetUsers!.Value.Text);
        Assert.Equal("4096", users.MaxContextForTarget!.Value.Text);
        var huge = LlmFitParsers.ParseBytes(LlmFitParsers.Concurrency, Fixtures.Bytes("concurrency-huge"));
        Assert.Equal(FitLevel.TooTight, huge.Fit);
    }

    [Fact]
    public void Storage_NoMatches_GivesNullSsdSizes_AndAWarning()
    {
        var s = LlmFitParsers.ParseBytes(LlmFitParsers.Storage, Fixtures.Bytes("storage-none")).Storage!;
        Assert.Empty(s.Models!);
        Assert.Null(s.SuggestedSsdGb);
        Assert.Equal("-", LlmNumber.Show(s.MinimumSsdGb));
        Assert.NotEmpty(s.Warnings!);
    }

    [Fact]
    public void Storage_KeepAndSelection_AreEchoed()
    {
        var s = LlmFitParsers.ParseBytes(LlmFitParsers.Storage, Fixtures.Bytes("storage-keep5-largest")).Storage!;
        Assert.Equal("largest", s.Selection);
        Assert.Equal("5", s.KeepRequested!.Value.Text);
        Assert.Equal("auto", s.ScratchPolicy!.Mode);
    }

    [Fact]
    public void ScratchPolicy_Fixed_HasItsSize()
    {
        var d = LlmFitParsers.ParseBytes(LlmFitParsers.Storage,
            """{"storage": {"scratch_policy": {"mode": "fixed", "size_gb": 50.0}, "models": []}}"""u8.ToArray());
        Assert.Equal("fixed", d.Storage!.ScratchPolicy!.Mode);
        Assert.Equal("50.0", d.Storage.ScratchPolicy.SizeGb!.Value.Text);
    }

    public static TheoryData<string> HfSearchModelled => new() { "success", "no-results", "no-network", "http-error" };

    [Theory]
    [MemberData(nameof(HfSearchModelled))]
    public void HfSearch_ModelledCases(string name)
    {
        var path = Path.Combine(TestPaths.ModelledFixtures, "hf-search", name + ".stdout.txt");
        var r = LlmFitParsers.ParseBytes(LlmFitParsers.HfSearch, File.ReadAllBytes(path));
        StageThreeContract.HfSearch(r);
        Assert.Equal(name != "success", r.NoResults);
        if (name == "success")
        {
            Assert.Equal("qwen2.5 gguf", r.Query);
            Assert.Equal(6, r.Rows.Count);
            Assert.Equal(new HfSearchRow("bartowski/Qwen2.5-0.5B-Instruct-GGUF", "text-generation"), r.Rows[0]);
        }
    }

    [Fact]
    public void HfSearch_RealCapture()
    {
        var r = LlmFitParsers.ParseBytes(LlmFitParsers.HfSearch, Fixtures.Bytes("hf-search"));
        Assert.Equal("qwen", r.Query);
        Assert.InRange(r.Rows.Count, 1, 3);
        var none = LlmFitParsers.ParseBytes(LlmFitParsers.HfSearch, Fixtures.Bytes("hf-search-none"));
        Assert.True(none.NoResults);
    }

    [Fact]
    public void HfSearch_LongIdsAndOddText()
    {
        var id = "someone/" + new string('x', 60) + "-GGUF";
        var text = $"Searching HuggingFace for GGUF models matching 'x'...\n\nRepository{new string(' ', 41)}Type\n{new string('-', 65)}\n{id} text-generation\na/b{new string(' ', 47)} model\n\nTo download: llmfit download <repository>\n";
        var r = HfSearchResult.Parse(text);
        Assert.Equal([new HfSearchRow(id, "text-generation"), new HfSearchRow("a/b", "model")], r.Rows);
        Assert.Throws<LlmFitFormatException>(() => HfSearchResult.Parse("{\"models\": []}"));
        Assert.Throws<LlmFitFormatException>(() => HfSearchResult.Parse("Searching HuggingFace for GGUF models matching 'x'...\n\nsomething else\n"));
    }
}
