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

    [Fact]
    public void An_empty_selection_means_none_and_null_means_all()
    {
        // tui_app.rs:2036-2088: an all-false selection is an active filter that no row passes.
        Assert.Equal("", Names(View(Mixed, new ModelsFilters { Quants = new HashSet<string>() })));
        Assert.Equal("", Names(View(Mixed, new ModelsFilters { RunModes = new HashSet<string>() })));
        Assert.Equal("", Names(View(Mixed, new ModelsFilters { ParamsBuckets = new HashSet<int>() })));
        Assert.Equal("p,g,m,t", Names(View(Mixed, new ModelsFilters { Quants = null, RunModes = null, ParamsBuckets = null })));
        foreach (var f in new[] { new ModelsFilters { Quants = new HashSet<string>() }, new ModelsFilters { RunModes = new HashSet<string>() },
                     new ModelsFilters { ParamsBuckets = new HashSet<int>() } })
        {
            Assert.True(f.HasAdvanced);
            var v = View(Mixed, f);
            Assert.Equal(ModelsEmpty.NoFilterMatch, v.Empty);
            Assert.Equal("No models match current filters.", v.EmptyTitle);
        }
        Assert.False(ModelsFilters.None.IsActive);
    }

    [Fact]
    public void No_provider_selected_shows_no_rows_and_does_not_run_fit_without_the_flag()
    {
        var none = ModelsQuery.Default with { Providers = [] };
        Assert.True(none.NoProviders);
        var v = ModelsView.Build(none, Mixed, null);
        Assert.Empty(v.Rows);
        Assert.Equal(ModelsEmpty.NoFilterMatch, v.Empty);
        Assert.Equal("No models match current filters.", v.EmptyTitle);
        Assert.Equal("No provider is selected.", v.EmptyBody);
        // The same llmfit call as "all": the rows already loaded are kept, nothing runs again.
        Assert.True(ModelsQuery.Default.SameCall(none));
        Assert.Equal("--no-dashboard fit --json", Args(none));
        Assert.Equal(4, ModelsView.Build(ModelsQuery.Default with { Providers = null }, Mixed, null).Rows.Count);
    }

    [Fact]
    public void The_provider_picker_lists_gguf_source_providers_too()
    {
        var rows = new[]
        {
            Row("""{"name":"a","provider":"Qwen","gguf_sources":[{"repo":"bartowski/a-GGUF","provider":"bartowski"}]}"""),
            Row("""{"name":"b","provider":"Qwen","gguf_sources":[{"repo":"mradermacher/b-GGUF","provider":"mradermacher"}]}"""),
        };
        var options = ModelsView.Build(ModelsQuery.Default, rows, null).ProviderOptions;
        Assert.Equal(["Qwen", "bartowski", "mradermacher"], options);
    }

    // ----- llmfit's unrounded parameter count -----

    private static readonly CatalogModel[] RawList =
    [
        new() { Name = "EvanOLeary/laguna-xs2-dense-k8-cuda-sft", ParametersRaw = new LlmNumber("2996678656") },
        new() { Name = "named/Repack-30B-NVFP4", ParametersRaw = new LlmNumber("11000000000") },
    ];

    [Fact]
    public void Size_buckets_use_llmfits_raw_count_when_the_list_gives_it()
    {
        // fit --json prints params_b 3.0 (round2); llmfit's params_b() is 2.996678656, the <3B bucket.
        var row = Row("""{"name":"EvanOLeary/laguna-xs2-dense-k8-cuda-sft","fit_level":"Perfect","params_b":3.0}""");
        var under3 = new ModelsFilters { ParamsBuckets = new HashSet<int> { 0 } };
        var from3 = new ModelsFilters { ParamsBuckets = new HashSet<int> { 1 } };
        var raw = RawParams.From(RawList);
        Assert.Equal(2.996678656, raw.ParamsB(row.Source!));
        Assert.True(under3.Matches(row, raw));
        Assert.False(from3.Matches(row, raw));

        var withRaw = ModelsView.Build(ModelsQuery.Default with { Filters = under3 }, [row], null, raw);
        Assert.Single(withRaw.Rows);
        Assert.False(withRaw.ParamsFromJson);
        // Without the list the page falls back to the printed value and says so.
        var withoutRaw = ModelsView.Build(ModelsQuery.Default with { Filters = under3 }, [row], null);
        Assert.Empty(withoutRaw.Rows);
        Assert.True(withoutRaw.ParamsFromJson);
    }

    [Fact]
    public void A_size_llmfit_took_from_the_name_keeps_the_printed_value()
    {
        // models.rs:1440-1458: a repack whose raw count is far below its name is sized from the name; the raw count
        // does not round to the printed params_b, so the printed value is llmfit's.
        var row = Row("""{"name":"named/Repack-30B-NVFP4","params_b":30.0}""");
        Assert.Equal(30.0, RawParams.From(RawList).ParamsB(row.Source!));
        Assert.Equal(3.0, RawParams.Round2(2.996678656));
    }

    // ----- order -----

    private static ModelsView Ordered(IReadOnlyList<ModelRowView> rows, string sort, bool reversed) =>
        ModelsView.Build(ModelsQuery.Default with { Sort = sort, Reversed = reversed }, rows, null);

    [Fact]
    public void Reverse_keeps_too_tight_rows_last()
    {
        var rows = new[]
        {
            Row("""{"name":"a","fit_level":"Perfect","score":90.0}"""),
            Row("""{"name":"b","fit_level":"Good","score":80.0}"""),
            Row("""{"name":"c","fit_level":"Too Tight","score":95.0}"""),
            Row("""{"name":"d","fit_level":"Too Tight","score":10.0}"""),
        };
        Assert.Equal("a,b,c,d", Names(Ordered(rows, "score", false)));
        Assert.Equal("b,a,d,c", Names(Ordered(rows, "score", true)));
    }

    [Fact]
    public void A_score_tie_stays_a_to_z_in_both_directions()
    {
        // fit.rs:2173-2177: the name tiebreak does not depend on the direction.
        var desc = new[]
        {
            Row("""{"name":"top","fit_level":"Perfect","score":70.0}"""),
            Row("""{"name":"alpha","fit_level":"Perfect","score":67.7}"""),
            Row("""{"name":"beta","fit_level":"Perfect","score":67.7}"""),
            Row("""{"name":"gamma","fit_level":"Perfect","score":67.7}"""),
            Row("""{"name":"low","fit_level":"Perfect","score":12.0}"""),
        };
        Assert.Equal("top,alpha,beta,gamma,low", Names(Ordered(desc, "score", false)));
        Assert.Equal("low,alpha,beta,gamma,top", Names(Ordered(desc, "score", true)));
    }

    [Fact]
    public void Rows_with_no_date_stay_last_in_both_directions()
    {
        // fit.rs:2120-2144: newest first; no date last; dateless rows by score, then name.
        var desc = new[]
        {
            Row("""{"name":"new","fit_level":"Good","release_date":"2026-05-01","score":50.0}"""),
            Row("""{"name":"mid","fit_level":"Good","release_date":"2025-01-01","score":60.0}"""),
            Row("""{"name":"old","fit_level":"Good","release_date":"2024-01-01","score":70.0}"""),
            Row("""{"name":"x-high","fit_level":"Good","score":80.0}"""),
            Row("""{"name":"a-low","fit_level":"Good","release_date":null,"score":20.0}"""),
            Row("""{"name":"tight","fit_level":"Too Tight","release_date":"2026-06-01","score":1.0}"""),
        };
        Assert.Equal("new,mid,old,x-high,a-low,tight", Names(Ordered(desc, "date", false)));
        Assert.Equal("old,mid,new,a-low,x-high,tight", Names(Ordered(desc, "date", true)));
    }

    [Fact]
    public void Provider_and_use_flip_only_the_column_key()
    {
        var desc = new[]
        {
            Row("""{"name":"a1","provider":"alpha","category":"Chat","score":90.0}"""),
            Row("""{"name":"a2","provider":"Alpha","category":"Chat","score":80.0}"""),
            Row("""{"name":"z1","provider":"zeta","category":"Coding","score":99.0}"""),
        };
        // Ascending: Z to A on the column, and a tie by score from the lowest (fit.rs:2145-2171).
        Assert.Equal("z1,a2,a1", Names(Ordered(desc, "provider", true)));
        Assert.Equal("z1,a2,a1", Names(Ordered(desc, "use", true)));
    }

    [Fact]
    public void Rounded_keys_flip_in_blocks_that_keep_the_a_to_z_tiebreak()
    {
        // tok/s is printed rounded, so llmfit's sequence is flipped block by block: rows with the same printed tok/s
        // and score in A to Z order are one tie and keep their order.
        var desc = new[]
        {
            Row("""{"name":"fast","fit_level":"Good","estimated_tps":90.1,"score":50.0}"""),
            Row("""{"name":"m-a","fit_level":"Good","estimated_tps":45.2,"score":40.0}"""),
            Row("""{"name":"m-b","fit_level":"Good","estimated_tps":45.2,"score":40.0}"""),
            Row("""{"name":"slow","fit_level":"Good","estimated_tps":3.0,"score":30.0}"""),
        };
        Assert.Equal("slow,m-a,m-b,fast", Names(Ordered(desc, "tps", true)));
        Assert.Equal("fast,m-a,m-b,slow", Names(Ordered(desc, "tps", false)));
    }

    [Fact]
    public void Ascending_params_uses_the_raw_count_when_given()
    {
        // Both print 3.0 B. The larger raw count is first alphabetically, so the name tiebreak alone would give the
        // opposite order: only the raw counts put "beta" first.
        var desc = new[]
        {
            Row("""{"name":"Alpha","params_b":3.0}"""),
            Row("""{"name":"beta","params_b":3.0}"""),
        };
        var q = ModelsQuery.Default with { Sort = "params", Reversed = true };
        Assert.True(q.NeedsRawParams);
        var raw = RawParams.From(new CatalogModel[]
        {
            new() { Name = "Alpha", ParametersRaw = new LlmNumber("3004000000") },
            new() { Name = "beta", ParametersRaw = new LlmNumber("2996000000") },
        });
        Assert.Equal("beta,Alpha", Names(ModelsView.Build(q, desc, null, raw)));
        Assert.Equal("Alpha,beta", Names(ModelsView.Build(q, desc, null, null)));
    }

    [Fact]
    public void Catalogue_reverse_flips_the_list_key_and_keeps_undated_rows_last()
    {
        var rows = new[]
        {
            ModelRowView.FromCatalog(new CatalogModel { Name = "n", ReleaseDate = "2026-01-01" }),
            ModelRowView.FromCatalog(new CatalogModel { Name = "o", ReleaseDate = "2024-01-01" }),
            ModelRowView.FromCatalog(new CatalogModel { Name = "u1" }),
            ModelRowView.FromCatalog(new CatalogModel { Name = "u2" }),
        };
        var q = ModelsQuery.Default with { Source = ModelsSource.Catalogue, Sort = "date", Reversed = true };
        Assert.Equal("o,n,u1,u2", Names(ModelsView.Build(q, rows, null)));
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
    public void Fit_search_keeps_llmfits_order_and_only_fit_rows()
    {
        var q = ModelsQuery.Default with { Search = "q" };
        var v = ModelsView.Build(q, Mixed, [Hit("m"), Hit("zz-mlx-only"), Hit("p")]);
        Assert.Equal("p,m", Names(v));
        Assert.All(v.Rows, r => Assert.True(r.HasFit));
    }

    [Fact]
    public void Hits_that_are_not_in_the_fit_rows_use_the_tuis_words()
    {
        var v = ModelsView.Build(ModelsQuery.Default with { Search = "mlx" }, Mixed, [Hit("mlx-a"), Hit("mlx-b")]);
        Assert.Empty(v.Rows);
        Assert.Equal(ModelsEmpty.SearchNotInFit, v.Empty);
        Assert.Equal("No models match current filters.", v.EmptyTitle);
        Assert.Contains("found 2 model(s)", v.EmptyBody, StringComparison.Ordinal);
        Assert.DoesNotContain("No models found matching", v.EmptyTitle, StringComparison.Ordinal);
        // In the Catalogue tab the hits are the rows.
        var cat = ModelsView.Build(ModelsQuery.Default with { Search = "mlx", Source = ModelsSource.Catalogue }, [], [Hit("mlx-a")]);
        Assert.Single(cat.Rows);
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
        // Perfect needs a new call only with a limit, where llmfit must pick other rows.
        Assert.True(a.SameCall(a with { Filters = new ModelsFilters { Fit = FitFilter.Perfect } }));
        Assert.False((a with { Limit = 5 }).SameCall(a with { Limit = 5, Filters = new ModelsFilters { Fit = FitFilter.Perfect } }));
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
    [InlineData(LlmFitStatus.EngineMissing, null, null, ModelsOutcome.NoEngine)]
    [InlineData(LlmFitStatus.StartFailed, null, null, ModelsOutcome.EngineBroken)]
    [InlineData(LlmFitStatus.StartFailed, null, "engine-broken", ModelsOutcome.EngineBroken)]
    [InlineData(LlmFitStatus.StartFailed, null, "engine-too-old", ModelsOutcome.EngineTooOld)]
    [InlineData(LlmFitStatus.Failed, 101, null, ModelsOutcome.Crashed)]
    [InlineData(LlmFitStatus.Failed, 1, null, ModelsOutcome.Failed)]
    [InlineData(LlmFitStatus.Timeout, null, null, ModelsOutcome.TimedOut)]
    [InlineData(LlmFitStatus.BadOutput, null, null, ModelsOutcome.BadOutput)]
    [InlineData(LlmFitStatus.Cancelled, null, null, ModelsOutcome.Cancelled)]
    public void Runner_status_maps_to_the_page_outcome(LlmFitStatus status, int? exit, string? kind, ModelsOutcome expected)
    {
        var r = new LlmFitResult<FitDocument> { Status = status, ExitCode = exit, ErrorKind = kind, Message = "msg" };
        var load = ModelsLoad.From(r, ModelsLoad.FitRows);
        Assert.Equal(expected, load.Outcome);
        Assert.Equal("msg", load.Message);
        Assert.Empty(load.Rows);
        Assert.NotEqual("", ModelsLoad.Title(expected));
        if (expected != ModelsOutcome.NoEngine) Assert.DoesNotContain("missing", ModelsLoad.Title(expected), StringComparison.Ordinal);
        if (expected == ModelsOutcome.TimedOut) Assert.DoesNotContain("reported an error", ModelsLoad.Title(expected), StringComparison.Ordinal);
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
            "models-engine-broken" => (ModelsOutcome.EngineBroken, null),
            "models-timed-out" => (ModelsOutcome.TimedOut, null),
            "models-search-not-in-fit" => (ModelsOutcome.Ready, ModelsEmpty.SearchNotInFit),
            "models-known-makers-search-none" => (ModelsOutcome.Ready, ModelsEmpty.SearchNotByMakers),
            "models-provider-none" => (ModelsOutcome.Ready, ModelsEmpty.NoFilterMatch),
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
        // The fit table never shows a row without llmfit fit's verdict.
        if (data.Query.Source == ModelsSource.Fit) Assert.All(view.Rows, r => Assert.True(r.HasFit, r.Name));
    }

    [Fact]
    public void The_search_state_shows_only_fit_rows_and_leaves_out_an_mlx_only_hit()
    {
        var data = State("models-search");
        Assert.NotEmpty(data.View.Rows);
        Assert.All(data.View.Rows, r => Assert.True(r.HasFit && r.FitText != "-", r.Name));
        var hitNames = data.SearchHits!.Select(h => h.Name).ToHashSet(StringComparer.Ordinal);
        Assert.Contains(hitNames, n => !data.Returned.Any(r => r.Name == n));
        Assert.All(data.View.Rows, r => Assert.Contains(r.Name, hitNames));
    }

    [Fact]
    public void The_size_state_buckets_on_llmfits_raw_count()
    {
        var data = State("models-size-raw");
        Assert.NotNull(data.RawParams);
        Assert.False(data.View.ParamsFromJson);
        // Rows printed as params_b 3.0 whose raw count is under 3e9 are in the <3B bucket, as in the terminal UI.
        Assert.Contains(data.View.Rows, r => r.Source!.ParamsB!.Value.Text == "3.0");
        Assert.All(data.View.Rows, r => Assert.Equal(0, ModelsFilters.BucketOf(data.RawParams!.ParamsB(r.Source!)!.Value)));
    }

    [Fact]
    public void The_reversed_date_state_keeps_undated_rows_last()
    {
        var data = State("models-reversed-date");
        Assert.True(data.Query.Reversed);
        var rows = data.View.Rows.Where(r => r.Fit != FitLevel.TooTight).ToList();
        var firstUndated = rows.FindIndex(r => r.Date == "-");
        Assert.True(firstUndated > 0);
        Assert.All(rows.Skip(firstUndated), r => Assert.Equal("-", r.Date));
        var dates = rows.Take(firstUndated).Select(r => r.Date).ToList();
        Assert.Equal(dates.Order(StringComparer.Ordinal), dates);
    }

    [Fact]
    public void A_state_with_fit_and_no_picks_shows_no_picks_section()
    {
        using var doc = JsonDocument.Parse("""{"fit":{"models":[]}}""");
        Assert.Null(ModelsStateData.Parse(doc.RootElement.Clone()).Picks);
        using var ready = JsonDocument.Parse("""{"fit":{"models":[]},"picksOutcome":"ready"}""");
        var picks = ModelsStateData.Parse(ready.RootElement.Clone()).Picks;
        Assert.NotNull(picks);
        Assert.Equal(ModelsOutcome.Ready, picks!.Load.Outcome);
    }

    private static ModelsStateData State(string name)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ui-states", name + ".json")));
        return ModelsStateData.Parse(doc.RootElement.GetProperty("data").Clone());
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
        Assert.Equal(ModelsOutcome.Loading, data.Picks!.Load.Outcome);
    }
}
