using System.Text.Json;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Models;
using LlmFitWindows.Core.Wire;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.Models;

/// <summary>The Models page view state over the committed real fixtures and hand-made rows in llmfit's shape.</summary>
public sealed class ModelsViewStateTests
{
    private static FitDocument Fit(string fixture) =>
        LlmFitParsers.ParseBytes(LlmFitParsers.Fit, File.ReadAllBytes(Path.Combine(TestPaths.RealFixtures, fixture)));

    private static IReadOnlyList<CatalogModel> Catalog(string fixture) =>
        LlmFitParsers.ParseBytes(LlmFitParsers.Catalog, File.ReadAllBytes(Path.Combine(TestPaths.RealFixtures, fixture)));

    private static FitModel Model(string json) => LlmFitParsers.ParseBytes(LlmFitParsers.Fit,
        System.Text.Encoding.UTF8.GetBytes("{\"models\":[" + json + "]}")).Models![0];

    private static ModelRowView Row(string json) => ModelRowView.FromFit(Model(json));

    // ----- rows -----

    [Fact]
    public void Fit_rows_carry_llmfits_printed_values_exactly()
    {
        var bytes = File.ReadAllBytes(Path.Combine(TestPaths.RealFixtures, "fit-n5.json"));
        using var raw = JsonDocument.Parse(bytes);
        var rows = ModelsLoad.FitRows(LlmFitParsers.ParseBytes(LlmFitParsers.Fit, bytes));
        var rawModels = raw.RootElement.GetProperty("models").EnumerateArray().ToList();
        Assert.Equal(rawModels.Count, rows.Count);
        for (var i = 0; i < rows.Count; i++)
        {
            var m = rawModels[i];
            var r = rows[i];
            Assert.Equal(m.GetProperty("name").GetString(), r.Name);
            Assert.Equal(m.GetProperty("provider").GetString(), r.Provider);
            Assert.Equal(m.GetProperty("parameter_count").GetString(), r.Params);
            Assert.Equal(m.GetProperty("fit_label").GetString(), r.FitText);
            Assert.Equal(m.GetProperty("score").GetRawText(), r.Score);
            Assert.Equal(m.GetProperty("estimated_tps").GetRawText(), r.Tps);
            Assert.Equal(m.GetProperty("utilization_pct").GetRawText(), r.MemPct);
            Assert.Equal(m.GetProperty("memory_required_gb").GetRawText(), r.MemoryGb);
            Assert.Equal(m.GetProperty("memory_available_gb").GetRawText(), r.AvailableGb);
            Assert.Equal(m.GetProperty("run_mode_label").GetString(), r.Mode);
            Assert.Equal(m.GetProperty("best_quant").GetString(), r.Quant);
            Assert.Equal(m.GetProperty("category").GetString(), r.UseCase);
            Assert.Equal(m.GetProperty("installed").GetBoolean(), r.Installed);
        }
    }

    [Fact]
    public void Score_keeps_the_decimal_llmfit_printed()
    {
        var r = Row("""{"name":"a","score":100.0,"estimated_tps":7.0,"utilization_pct":56.9,"memory_required_gb":10.0}""");
        Assert.Equal("100.0", r.Score);
        Assert.Equal("7.0", r.Tps);
        Assert.Equal("10.0", r.MemoryGb);
    }

    [Fact]
    public void Missing_values_show_a_dash()
    {
        var r = Row("""{"name":"a"}""");
        foreach (var v in new[] { r.Provider, r.Params, r.UseCase, r.Date, r.Score, r.Tps, r.Quant, r.Mode, r.MemPct, r.MemoryGb, r.Context, r.Confidence })
            Assert.Equal("-", v);
        Assert.Null(r.Fit);
    }

    [Fact]
    public void Speed_cell_follows_display_rs_tps_cell()
    {
        // Measured: llmfit's tok_s, marked.
        var measured = Row("""{"name":"a","estimated_tps":7.9,"measured_tps":{"tok_s":9.4,"sample_count":3,"hardware_label":"x","source":"local","match_grade":"exact"}}""");
        Assert.Equal("9.4", measured.Tps);
        Assert.True(measured.TpsMeasured);
        // A refused layout reports no speed.
        var refused = Row("""{"name":"a","estimated_tps":0.0,"layout_refusal":{"reason":"heads","tp_size":3,"requires":"x","message":"m"}}""");
        Assert.Equal("-", refused.Tps);
        Assert.False(refused.TpsMeasured);
        // Otherwise the estimate, even 0.0.
        Assert.Equal("0.0", Row("""{"name":"a","estimated_tps":0.0}""").Tps);
    }

    [Theory]
    [InlineData(262144, 8192, "262k→8k")]
    [InlineData(131072, 62056, "131k→62k")]
    [InlineData(4096, 4096, "4k")]
    [InlineData(4096, 8192, "4k")]
    [InlineData(512, 256, "512→256")]
    [InlineData(1000, 999, "1k→999")]
    public void Context_follows_fit_rs_context_display(long native, long usable, string expected) =>
        Assert.Equal(expected, Row($$"""{"name":"a","context_length":{{native}},"usable_context":{{usable}}}""").Context);

    // A real fit --show-incompatible row from this laptop (main.rs:2178-2222 shape), trimmed to the fields used.
    private const string Unsupported = """{"name":"0bserverx/RVN-Qwen3.8-Flash-Next-Abliterated-Uncensored-NVFP4","runtime":"unsupported","runtime_label":"unsupported","fit_level":"Too Tight","fit_label":"Too Tight","run_mode":"CPU","run_mode_label":"CPU","score":0.0,"estimated_tps":0.0,"utilization_pct":0.0,"runnable":false,"best_quant":null}""";

    [Fact]
    public void Backend_incompatible_rows_say_non_runnable_and_have_no_mode()
    {
        var r = Row(Unsupported);
        Assert.True(r.NonRunnable);
        Assert.Equal("Non-runnable", r.FitText);
        Assert.Equal("-", r.Mode);
        Assert.Equal("-", r.Quant);
        Assert.Equal("0.0", r.Score);
        Assert.Equal("unsupported", r.Runtime);
    }

    [Fact]
    public void Too_tight_rows_keep_their_fit_word_even_though_not_runnable()
    {
        var r = Row("""{"name":"a","fit_level":"Too Tight","fit_label":"Too Tight","runtime":"llama.cpp","run_mode":"GPU","run_mode_label":"GPU","runnable":false}""");
        Assert.False(r.NonRunnable);
        Assert.Equal("Too Tight", r.FitText);
        Assert.Equal("GPU", r.Mode);
        Assert.Equal(FitLevel.TooTight, r.Fit);
    }

    [Fact]
    public void Catalogue_rows_have_no_fit_values()
    {
        var rows = ModelsLoad.CatalogRows(Catalog("list.json"));
        Assert.Equal(20, rows.Count);
        Assert.All(rows, r =>
        {
            Assert.False(r.HasFit);
            Assert.Equal("-", r.Score);
            Assert.Equal("-", r.Tps);
            Assert.Equal("-", r.FitText);
            Assert.Equal("-", r.Mode);
            Assert.Equal("-", r.MemPct);
            Assert.False(r.Installed);
        });
        Assert.Equal("4k", rows[0].Context);
        Assert.Equal("Q4_K_M", rows[0].Quant);
    }

    // ----- the terminal UI's filters -----

    private static ModelsView View(IReadOnlyList<ModelRowView> rows, ModelsFilters f) =>
        ModelsView.Build(ModelsQuery.Default with { Filters = f }, rows, null);

    private static readonly IReadOnlyList<ModelRowView> Mixed =
    [
        Row("""{"name":"p","fit_level":"Perfect","best_quant":"Q8_0","run_mode_label":"GPU","params_b":2.99,"utilization_pct":10.0,"supports_tp":[1,2,4,8],"gguf_sources":[{"repo":"r","provider":"x"}],"installed":true}"""),
        Row("""{"name":"g","fit_level":"Good","best_quant":"Q4_K_M","run_mode_label":"CPU+GPU","params_b":3.0,"utilization_pct":50.0,"supports_tp":[1,2,3],"gguf_sources":[]}"""),
        Row("""{"name":"m","fit_level":"Marginal","best_quant":"Q4_K_M","run_mode_label":"TP+PP","params_b":14.0,"utilization_pct":90.0,"supports_tp":[1]}"""),
        Row("""{"name":"t","fit_level":"Too Tight","best_quant":"Q2_K","run_mode_label":"CPU","params_b":70.0,"utilization_pct":150.5,"supports_tp":[]}"""),
    ];

    private static string Names(ModelsView v) => string.Join(",", v.Rows.Select(r => r.Name));

    [Theory]
    [InlineData(FitFilter.All, "p,g,m,t")]
    [InlineData(FitFilter.Runnable, "p,g,m")]
    [InlineData(FitFilter.Perfect, "p")]
    [InlineData(FitFilter.Good, "g")]
    [InlineData(FitFilter.Marginal, "m")]
    [InlineData(FitFilter.TooTight, "t")]
    public void Fit_filter_matches_tui_app_rs(FitFilter f, string expected) =>
        Assert.Equal(expected, Names(View(Mixed, new ModelsFilters { Fit = f })));

    [Theory]
    [InlineData(AvailabilityFilter.All, "p,g,m,t")]
    [InlineData(AvailabilityFilter.HasGguf, "p")]
    [InlineData(AvailabilityFilter.Installed, "p")]
    public void Availability_filter_matches_tui_app_rs(AvailabilityFilter a, string expected) =>
        Assert.Equal(expected, Names(View(Mixed, new ModelsFilters { Availability = a })));

    [Theory]
    [InlineData(TpFilter.Tp2, "p,g")]
    [InlineData(TpFilter.Tp3, "g")]
    [InlineData(TpFilter.Tp4, "p")]
    public void Tp_filter_reads_supports_tp(TpFilter t, string expected) =>
        Assert.Equal(expected, Names(View(Mixed, new ModelsFilters { Tp = t })));

    [Fact]
    public void Quant_and_run_mode_filters_compare_llmfits_words()
    {
        Assert.Equal("g,m", Names(View(Mixed, new ModelsFilters { Quants = new HashSet<string> { "Q4_K_M" } })));
        Assert.Equal("m", Names(View(Mixed, new ModelsFilters { RunModes = new HashSet<string> { "TP+PP" } })));
        Assert.Equal("p,t", Names(View(Mixed, new ModelsFilters { RunModes = new HashSet<string> { "GPU", "CPU" } })));
    }

    [Fact]
    public void Params_buckets_use_the_tui_edges()
    {
        Assert.Equal(0, ModelsFilters.BucketOf(2.99));
        Assert.Equal(1, ModelsFilters.BucketOf(3.0));
        Assert.Equal(2, ModelsFilters.BucketOf(7.0));
        Assert.Equal(3, ModelsFilters.BucketOf(14.0));
        Assert.Equal(4, ModelsFilters.BucketOf(30.0));
        Assert.Equal(5, ModelsFilters.BucketOf(70.0));
        Assert.Equal("p", Names(View(Mixed, new ModelsFilters { ParamsBuckets = new HashSet<int> { 0 } })));
        Assert.Equal("g,t", Names(View(Mixed, new ModelsFilters { ParamsBuckets = new HashSet<int> { 1, 5 } })));
    }

    [Fact]
    public void Ranges_follow_the_tui_parse_rules()
    {
        Assert.Equal("g,m", Names(View(Mixed, new ModelsFilters { ParamsMin = "3", ParamsMax = "14" })));
        Assert.Equal("m,t", Names(View(Mixed, new ModelsFilters { MemPctMin = "90" })));
        // A bound that does not parse becomes 0 (min) or the largest number (max), as in tui_app.rs.
        Assert.Equal("p,g,m,t", Names(View(Mixed, new ModelsFilters { ParamsMin = "abc", MemPctMax = "x" })));
        var f = new ModelsFilters { ParamsMin = "7", ParamsMax = "30", MemPctMin = "50" };
        Assert.Equal(["7–30B", "mem≥50%"], f.RangeLabels());
        Assert.Equal(["≤2B"], new ModelsFilters { ParamsMax = "2" }.RangeLabels());
    }

    // ----- order -----

    [Fact]
    public void Reverse_keeps_too_tight_rows_last()
    {
        var v = ModelsView.Build(ModelsQuery.Default with { Reversed = true }, Mixed, null);
        Assert.Equal("m,g,p,t", Names(v));
    }

    [Fact]
    public void Installed_first_is_a_stable_move_to_the_top()
    {
        var rows = new[] { Row("""{"name":"a"}"""), Row("""{"name":"b","installed":true}"""), Row("""{"name":"c"}"""), Row("""{"name":"d","installed":true}""") };
        Assert.Equal("b,d,a,c", Names(ModelsView.Build(ModelsQuery.Default with { InstalledFirst = true }, rows, null)));
        Assert.Equal("a,b,c,d", Names(ModelsView.Build(ModelsQuery.Default, rows, null)));
    }

    // ----- search -----

    private static ModelRowView Hit(string name) => ModelRowView.FromCatalog(new CatalogModel { Name = name, Provider = "x" });

    [Fact]
    public void Search_keeps_llmfits_order_and_adds_catalogue_only_hits_last()
    {
        var q = ModelsQuery.Default with { Search = "q" };
        var v = ModelsView.Build(q, Mixed, [Hit("m"), Hit("zz"), Hit("p")]);
        Assert.Equal("p,m,zz", Names(v));
        Assert.False(v.Rows[2].HasFit);
    }

    [Fact]
    public void Search_never_lets_a_flag_or_filter_hidden_model_back_in()
    {
        var perfect = ModelsQuery.Default with { Search = "q", Filters = new ModelsFilters { Fit = FitFilter.Perfect } };
        Assert.Equal("p", Names(ModelsView.Build(perfect, Mixed, [Hit("p"), Hit("zz")])));
        var runnable = ModelsQuery.Default with { Search = "q", Filters = new ModelsFilters { Fit = FitFilter.Runnable } };
        Assert.Equal("", Names(ModelsView.Build(runnable, Mixed, [Hit("t"), Hit("zz")])));
    }

    // ----- empty states -----

    [Fact]
    public void Empty_states_use_llmfits_words()
    {
        var nothing = ModelsView.Build(ModelsQuery.Default, [], null);
        Assert.Equal(ModelsEmpty.NothingFits, nothing.Empty);
        Assert.Equal("No compatible models found for your system.", nothing.EmptyTitle);

        var noHit = ModelsView.Build(ModelsQuery.Default with { Search = " zzz " }, Mixed, []);
        Assert.Equal(ModelsEmpty.NoSearchMatch, noHit.Empty);
        Assert.Equal("No models found matching 'zzz'", noHit.EmptyTitle);

        var fitOnly = View([Mixed[3]], new ModelsFilters { Fit = FitFilter.Runnable });
        Assert.Equal(ModelsEmpty.NoFilterMatch, fitOnly.Empty);
        Assert.Equal("No models match the selected fit level.", fitOnly.EmptyTitle);

        var advanced = View(Mixed, new ModelsFilters { Quants = new HashSet<string> { "Q5_K_M" } });
        Assert.Equal("No models match current filters.", advanced.EmptyTitle);

        var range = View(Mixed, new ModelsFilters { ParamsMin = "500" });
        Assert.Equal("No models match current filters. Active range filter: ≥500B.", range.EmptyTitle);
    }

    [Fact]
    public void Count_line_is_llmfits_header()
    {
        Assert.Equal("Found 4 compatible model(s)", ModelsView.Build(ModelsQuery.Default, Mixed, null).ReturnedLine());
        var rows = ModelsLoad.FitRows(Fit("fit-incompatible-n3.json")).Append(Row(Unsupported)).ToList();
        Assert.Equal("Found 4 model(s), including 1 backend-incompatible (non-runnable)",
            ModelsView.Build(ModelsQuery.Default, rows, null).ReturnedLine());
        Assert.Equal("Total models: 20", ModelsView.Build(ModelsQuery.Default with { Source = ModelsSource.Catalogue },
            ModelsLoad.CatalogRows(Catalog("list.json")), null).ReturnedLine());
    }

    // ----- the llmfit command lines -----

    private static string Args(ModelsQuery q) => string.Join(' ', LlmFitCommands.Fit(q.ToFitOptions()).ToArgumentList());

    [Fact]
    public void Default_query_is_plain_fit_json()
    {
        Assert.Equal("--no-dashboard fit --json", Args(ModelsQuery.Default));
    }

    [Fact]
    public void Flags_map_to_llmfits_own_fit_flags()
    {
        var q = ModelsQuery.Default with
        {
            Filters = new ModelsFilters { Fit = FitFilter.Perfect },
            ToolUse = true,
            ShowIncompatible = true,
            Providers = ["Qwen", "unsloth"],
            Limit = 50,
            Sort = "tps",
        };
        var args = Args(q);
        foreach (var part in new[] { "--perfect", "--tool-use", "--show-incompatible", "--providers", "Qwen,unsloth", "50", "--sort", "tps" })
            Assert.Contains(part, args, StringComparison.Ordinal);
    }

    [Fact]
    public void In_app_filters_and_order_do_not_run_llmfit_again()
    {
        var a = ModelsQuery.Default;
        Assert.True(a.SameCall(a with { Reversed = true, InstalledFirst = true, Search = "x", Filters = new ModelsFilters { Fit = FitFilter.Good, Tp = TpFilter.Tp2 } }));
        Assert.False(a.SameCall(a with { Filters = new ModelsFilters { Fit = FitFilter.Perfect } }));
        Assert.False(a.SameCall(a with { Sort = "mem" }));
        Assert.False(a.SameCall(a with { Source = ModelsSource.Catalogue }));
        Assert.False(a.SameCall(a with { Providers = ["x"] }));
    }

    [Fact]
    public void Catalogue_sort_passes_only_keys_list_honours()
    {
        Assert.Equal("ctx", (ModelsQuery.Default with { Sort = "ctx" }).ToListSort());
        Assert.Null((ModelsQuery.Default with { Sort = "tps" }).ToListSort());
    }

    [Fact]
    public void Picks_map_to_recommend_flags()
    {
        Assert.Equal("--no-dashboard recommend --json", string.Join(' ', LlmFitCommands.Recommend(PicksQuery.Default.ToRecommendOptions()).ToArgumentList()));
        var q = new PicksQuery { UseCase = "coding", MinFit = "good", Runtime = "llamacpp", Capabilities = ["vision", "tool_use"], Licenses = ["mit"], Limit = 3, OutputLlamaCpp = true };
        var args = string.Join(' ', LlmFitCommands.Recommend(q.ToRecommendOptions()).ToArgumentList());
        foreach (var part in new[] { "--use-case", "coding", "--min-fit", "good", "--runtime", "llamacpp", "--capability", "vision,tool_use", "--license", "mit", "--output-llamacpp" })
            Assert.Contains(part, args, StringComparison.Ordinal);
        Assert.True(q.SameCall(q with { Capabilities = ["vision", "tool_use"] }));
        Assert.False(q.SameCall(q with { Limit = 4 }));
    }

    [Fact]
    public void Picks_keep_the_llama_cpp_command_by_row()
    {
        var doc = Fit("recommend.json");
        var r = new LlmFitResult<FitDocument> { Status = LlmFitStatus.Ok, Value = doc };
        var picks = PicksLoad.From(r);
        Assert.True(picks.Load.IsReady);
        Assert.Equal(doc.Models!.Count, picks.Load.Rows.Count);
        Assert.Equal(doc.Models.Count, picks.LlamaCppCommands.Count);
    }

    // ----- runner outcomes -----

    [Theory]
    [InlineData(LlmFitStatus.EngineMissing, null, ModelsOutcome.NoEngine)]
    [InlineData(LlmFitStatus.StartFailed, null, ModelsOutcome.NoEngine)]
    [InlineData(LlmFitStatus.Failed, 101, ModelsOutcome.Crashed)]
    [InlineData(LlmFitStatus.Failed, 1, ModelsOutcome.Failed)]
    [InlineData(LlmFitStatus.Timeout, null, ModelsOutcome.Failed)]
    [InlineData(LlmFitStatus.BadOutput, null, ModelsOutcome.BadOutput)]
    [InlineData(LlmFitStatus.Cancelled, null, ModelsOutcome.Cancelled)]
    public void Runner_status_maps_to_the_page_outcome(LlmFitStatus status, int? exit, ModelsOutcome expected)
    {
        var r = new LlmFitResult<FitDocument> { Status = status, ExitCode = exit, Message = "msg" };
        var load = ModelsLoad.From(r, ModelsLoad.FitRows);
        Assert.Equal(expected, load.Outcome);
        Assert.Equal("msg", load.Message);
        Assert.Empty(load.Rows);
    }

    // ----- the UI walk states -----

    public static TheoryData<string> StateFiles()
    {
        var d = new TheoryData<string>();
        foreach (var f in Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "ui-states"), "models-*.json").Order())
            d.Add(Path.GetFileNameWithoutExtension(f));
        return d;
    }

    [Theory]
    [MemberData(nameof(StateFiles))]
    public void Every_models_ui_state_reads_through_the_page_pipeline(string name)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ui-states", name + ".json")));
        Assert.Equal("Models", doc.RootElement.GetProperty("page").GetString());
        var data = ModelsStateData.Parse(doc.RootElement.TryGetProperty("data", out var d) ? d.Clone() : null);
        var view = data.View;
        var expected = name switch
        {
            "models-no-engine" => (ModelsOutcome.NoEngine, (ModelsEmpty?)null),
            "models-engine-crashed" => (ModelsOutcome.Crashed, null),
            "models-bad-json" => (ModelsOutcome.BadOutput, null),
            "models-loading" => (ModelsOutcome.Loading, null),
            "models-nothing-fits" => (ModelsOutcome.Ready, ModelsEmpty.NothingFits),
            "models-search-none" => (ModelsOutcome.Ready, ModelsEmpty.NoSearchMatch),
            "models-no-filter-match" => (ModelsOutcome.Ready, ModelsEmpty.NoFilterMatch),
            _ => (ModelsOutcome.Ready, ModelsEmpty.None),
        };
        Assert.Equal(expected.Item1, data.Outcome);
        if (expected.Item2 is { } empty) Assert.Equal(empty, view.Empty);
        if (data.Outcome == ModelsOutcome.Ready && expected.Item2 is null) Assert.NotEmpty(view.Rows);
        if (data.Outcome is not ModelsOutcome.Ready and not ModelsOutcome.Loading) Assert.NotEmpty(data.Message);
    }

    [Fact]
    public void The_filled_state_holds_the_longest_real_name()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ui-states", "models-filled.json")));
        var data = ModelsStateData.Parse(doc.RootElement.GetProperty("data").Clone());
        Assert.True(data.View.Rows.Max(r => r.Name.Length) >= 100);
        Assert.Contains(data.View.Rows, r => r.Fit == FitLevel.TooTight);
        Assert.Contains(data.View.Rows, r => r.TpsMeasured);
        Assert.Contains(data.View.Rows, r => r.Installed);
    }

    [Fact]
    public void The_incompatible_state_holds_real_non_runnable_rows()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ui-states", "models-incompatible.json")));
        var data = ModelsStateData.Parse(doc.RootElement.GetProperty("data").Clone());
        Assert.Contains(data.View.Rows, r => r.NonRunnable && r.FitText == "Non-runnable" && r.Mode == "-");
        Assert.Contains("backend-incompatible", data.View.ReturnedLine(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_state_with_no_data_draws_the_loading_state()
    {
        var data = ModelsStateData.Parse(null);
        Assert.Equal(ModelsOutcome.Loading, data.Outcome);
        Assert.Equal(ModelsOutcome.Loading, data.Picks.Load.Outcome);
    }
}
