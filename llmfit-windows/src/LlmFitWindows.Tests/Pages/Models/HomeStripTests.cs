using System.Text;
using System.Text.Json;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Compare;
using LlmFitWindows.Core.ViewState.Models;
using LlmFitWindows.Core.ViewState.Plan;
using LlmFitWindows.Core.ViewState.ThisPc;
using LlmFitWindows.Core.Wire;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.Models;

/// <summary>The line about this PC and the fit bar on top of Models.</summary>
public sealed class HomeStripTests
{
    private static FitDocument Doc(string json) => LlmFitParsers.ParseBytes(LlmFitParsers.Fit, Encoding.UTF8.GetBytes(json));

    private static SystemSpecs Specs(string json) => Doc("{\"system\":" + json + ",\"models\":[]}").System!;

    [Fact]
    public void The_bar_counts_llmfits_own_verdicts()
    {
        var rows = ModelsLoad.FitRows(Doc("""
            {"models":[
              {"name":"a","fit_level":"Perfect"},{"name":"b","fit_level":"Perfect"},{"name":"c","fit_level":"Good"},
              {"name":"d","fit_level":"Marginal"},{"name":"e","fit_level":"Too Tight"},
              {"name":"mlx","fit_level":"Too Tight","runtime":"unsupported"},{"name":"new","fit_level":"Something new"}]}
            """));
        var s = FitSummary.From(rows);
        Assert.Equal(new FitSummary(2, 1, 1, 1), s);
        Assert.Equal(5, s.Total);
    }

    [Fact]
    public void The_caption_says_what_the_bar_counts()
    {
        var every = new FitSummary(9659, 1732, 2345, 1551);
        var rows = ModelsLoad.FitRows(Doc("""
            {"models":[{"name":"a/one","fit_level":"Perfect"},{"name":"a/two","fit_level":"Good"},{"name":"b/three","fit_level":"Good"}]}
            """));
        // Every model was counted: that count stays, whatever the table shows.
        Assert.Equal(new FitBarView(every, "15,287 models checked for this PC", false), FitBarView.From(every, [], fitRunning: true));
        Assert.Equal("15,287 models checked for this PC, from all makers", FitBarView.From(every, [], fitRunning: false, someMakers: true).Caption);
        // Only a narrowed table: exactly the rows on screen, after the filters in the app too.
        var good = ModelsView.Build(ModelsQuery.Default with { Providers = ["x"], Filters = ModelsFilters.None with { Fit = FitFilter.Good } }, rows, null).Rows;
        Assert.Equal(new FitBarView(new FitSummary(0, 2, 0, 0), "2 models counted: only the ones in the table below, which is filtered", false),
            FitBarView.From(null, good, fitRunning: false));
        Assert.StartsWith("1 model counted", FitBarView.From(null, rows.Take(1).ToList(), false).Caption, StringComparison.Ordinal);
        Assert.StartsWith("0 models counted", FitBarView.From(null, [], false).Caption, StringComparison.Ordinal);
    }

    [Fact]
    public void Nothing_runnable_is_a_count_of_zero_and_not_a_wait()
    {
        var none = FitSummary.From(ModelsLoad.FitRows(Doc("""{"models":[]}""")));
        Assert.Equal(new FitBarView(new FitSummary(0, 0, 0, 0), "0 models checked for this PC", false), FitBarView.From(none, [], fitRunning: false));
        Assert.Equal(new FitBarView(null, "Checking every model for this PC...", true), FitBarView.From(null, null, fitRunning: true));
        Assert.Equal(new FitBarView(null, "The models have not been counted yet.", false), FitBarView.From(null, null, fitRunning: false));
    }

    [Fact]
    public void Only_a_fit_call_over_every_model_that_runs_here_fills_the_full_count()
    {
        Assert.True(ModelsQuery.Default.IsUnrestrictedFit);
        Assert.True((ModelsQuery.Default with { Sort = "tps", Search = "qwen" }).IsUnrestrictedFit);
        // It only adds rows this PC cannot run, and the count leaves those out.
        Assert.True((ModelsQuery.Default with { ShowIncompatible = true }).IsUnrestrictedFit);
        Assert.False((ModelsQuery.Default with { Providers = ["Meta"] }).IsUnrestrictedFit);
        Assert.False((ModelsQuery.Default with { ToolUse = true }).IsUnrestrictedFit);
        Assert.False((ModelsQuery.Default with { Limit = 10 }).IsUnrestrictedFit);
        Assert.False((ModelsQuery.Default with { Source = ModelsSource.Catalogue }).IsUnrestrictedFit);
    }

    [Fact]
    public void A_table_call_brings_its_picker_choices_and_counts_with_it()
    {
        var doc = Doc("""
            {"models":[
              {"name":"a","provider":"Meta","best_quant":"Q8_0","fit_level":"Good","gguf_sources":[{"repo":"x/a","provider":"unsloth"}]},
              {"name":"b","provider":"Meta","best_quant":"Q4_K_M","fit_level":"Good","installed":true},
              {"name":"c","provider":"Google","best_quant":"Q8_0","fit_level":"Perfect"}]}
            """);
        var rows = ModelsLoad.FitRows(doc);
        var facts = TableFacts.From(rows);
        Assert.Equal(["b"], facts.Installed); // Model detail's mark: llmfit info never looks for installed models
        // A call with a limit or chosen makers is newer for its own rows only.
        Assert.Equal(["b", "other"], facts.InstalledAfter(new HashSet<string> { "a", "other" }).Order());
        var view = ModelsView.Build(ModelsQuery.Default, rows, null);
        Assert.Equal(view.ProviderOptions, facts.ProviderOptions);
        Assert.Equal(view.QuantOptions, facts.QuantOptions);
        Assert.Equal(["Meta", "Google", "unsloth"], facts.ProviderOptions);
        Assert.Equal(new FitSummary(1, 2, 0, 0), facts.Summary);
        // The names Compare may suggest: never a row of "Show incompatible", which llmfit diff does not know.
        Assert.Equal(["a", "b", "c"], facts.Names.Order());
        var more = ModelsLoad.FitRows(Doc("""{"models":[{"name":"a","fit_level":"Good"},{"name":"mlx","fit_level":"Too Tight","runtime":"unsupported"}]}"""));
        Assert.Equal(["a"], TableFacts.From(more).Names);
    }

    [Fact]
    public void This_pc_shows_llmfits_numbers_as_printed()
    {
        var line = ThisPcLine.From(Specs("""
            {"cpu_name":"Intel(R) Core(TM) Ultra 7 258V","total_ram_gb":31.55,"has_gpu":true,"gpu_name":"Intel(R) Arc(TM) 140V GPU (16GB)",
             "gpu_vram_gb":17.98,"unified_memory":true,"gpus":[{"name":"Intel(R) Arc(TM) 140V GPU (16GB)","vram_gb":17.98,"count":1,"unified_memory":true}]}
            """));
        Assert.Equal("Intel(R) Core(TM) Ultra 7 258V", line.Processor);
        Assert.Equal("31.55 GB", line.Memory);
        Assert.Equal("Intel(R) Arc(TM) 140V GPU (16GB), 17.98 GB shared memory", line.Graphics);
    }

    [Theory]
    [InlineData("""{"has_gpu":false}""", "None that llmfit can use")]
    [InlineData("""{"has_gpu":true}""", "-")]
    [InlineData("""{"has_gpu":true,"gpu_name":"RTX 4090","gpu_vram_gb":23.99}""", "RTX 4090, 23.99 GB memory")]
    [InlineData("""{"has_gpu":true,"gpus":[{"name":"RTX 4090","vram_gb":24.0,"count":2}]}""", "2 x RTX 4090, 24.0 GB each")]
    [InlineData("""{"has_gpu":true,"gpus":[{"name":"RTX 4090","vram_gb":24.0,"count":1},{"name":"RTX 3060","vram_gb":12.0,"count":1}]}""", "RTX 4090, 24.0 GB memory, and 1 more")]
    public void Graphics_says_what_llmfit_found(string system, string shown) =>
        Assert.Equal(shown, ThisPcLine.From(Specs(system)).Graphics);

    [Fact]
    public void Compare_and_plan_say_the_same_about_missing_graphics()
    {
        var compare = CompareViewStateBuilder.SystemRows(new DiffSystem { HasGpu = false });
        Assert.Equal(ThisPcLine.NoGraphics, compare.Single(r => r.Label == "GPU").Value);
        var plan = WhatIfViewBuilder.FromDocument(new FitDocument { System = new SystemSpecs { HasGpu = false }, Models = [] }, WhatIfInput.None).View!;
        Assert.Equal(ThisPcLine.NoGraphics, plan.System.Single(l => l.Label == "GPU").Value);
    }

    [Theory]
    [InlineData("""{"has_gpu":true,"gpu_name":"RTX 4060","gpu_vram_gb":8.0,"gpu_count":2}""", "GPU memory (one card)")]
    [InlineData("""{"has_gpu":true,"gpu_name":"RTX 4060","gpu_vram_gb":8.0,"gpu_count":2,"unified_memory":true}""", "GPU memory")]
    [InlineData("""{"has_gpu":true,"gpu_name":"RTX 4060","gpu_vram_gb":8.0,"gpu_count":1}""", "GPU memory")]
    [InlineData("""{"has_gpu":true,"gpu_name":"RTX 4060","gpu_vram_gb":8.0}""", "GPU memory")]
    public void Plan_says_when_the_graphics_memory_is_for_one_card(string system, string label)
    {
        var plan = WhatIfViewBuilder.FromDocument(new FitDocument { System = Specs(system), Models = [] }, WhatIfInput.None).View!;
        Assert.Equal("8.0 GB", plan.System.Single(l => l.Label == label).Value);
        var specs = Specs(system);
        var compare = CompareViewStateBuilder.SystemRows(new DiffSystem { HasGpu = true, GpuVramGb = specs.GpuVramGb, GpuCount = specs.GpuCount, UnifiedMemory = specs.UnifiedMemory });
        Assert.Equal("8.00 GB", compare.Single(r => r.Label == label).Value);
    }

    [Fact]
    public void A_system_reading_is_shared_only_for_the_same_engine_and_settings()
    {
        var reading = new SystemReading();
        var specs = Specs("""{"cpu_name":"x"}""");
        Assert.Null(reading.For("a"));
        reading.Store("a", specs);
        Assert.Same(specs, reading.For("a"));
        Assert.Null(reading.For("b"));
        reading.Store("b", null);
        Assert.Same(specs, reading.For("a"));
    }

    /// <summary>The bar's numbers against llmfit's own output: every row of a real <c>fit --json</c>, counted from the raw
    /// JSON.</summary>
    [LiveEngineFact]
    public async Task The_bar_equals_a_count_of_llmfits_raw_output()
    {
        using var runner = new LlmFitRunner(LiveEngines.Require(), TimeSpan.FromMinutes(3));
        var r = await runner.RunAsync(LlmFitCommands.Fit(ModelsQuery.Default.ToFitOptions()), async (s, ct) =>
        {
            var ms = new MemoryStream();
            await s.CopyToAsync(ms, ct);
            return ms.ToArray();
        });
        Assert.True(r.IsOk, r.Message);
        using var raw = JsonDocument.Parse(r.Value!);
        var levels = raw.RootElement.GetProperty("models").EnumerateArray()
            .GroupBy(m => m.GetProperty("fit_level").GetString()!).ToDictionary(g => g.Key, g => g.Count());
        var s = FitSummary.From(ModelsLoad.FitRows(LlmFitParsers.ParseBytes(LlmFitParsers.Fit, r.Value!)));
        Assert.Equal(levels.GetValueOrDefault("Perfect"), s.Perfect);
        Assert.Equal(levels.GetValueOrDefault("Good"), s.Good);
        Assert.Equal(levels.GetValueOrDefault("Marginal"), s.Marginal);
        Assert.Equal(levels.GetValueOrDefault("Too Tight"), s.TooTight);
        Assert.Equal(raw.RootElement.GetProperty("models").GetArrayLength(), s.Total);
    }
}
