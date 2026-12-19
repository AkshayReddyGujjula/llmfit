using System.Text.Json;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Compare;
using LlmFitWindows.Core.Wire;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.Compare;

public class LlmFitCliFormatTests
{
    // Values from a Rust program built on this laptop: format!("{:.0}|{:.1}|{:.2}", v) breaks exact ties to even.
    [Theory]
    [InlineData(0.25, 1, "0.2")]
    [InlineData(0.35, 1, "0.3")]
    [InlineData(0.375, 2, "0.38")]
    [InlineData(0.125, 2, "0.12")]
    [InlineData(1.125, 2, "1.12")]
    [InlineData(0.5625, 2, "0.56")]
    [InlineData(0.5625, 1, "0.6")]
    [InlineData(2.675, 2, "2.67")]
    [InlineData(0.5, 0, "0")]
    [InlineData(1.5, 0, "2")]
    [InlineData(2.5, 0, "2")]
    [InlineData(-0.25, 1, "-0.2")]
    [InlineData(-0.25, 0, "-0")]
    [InlineData(0.05, 1, "0.1")]
    [InlineData(123456789.125, 2, "123456789.12")]
    [InlineData(84.0, 1, "84.0")]
    [InlineData(17.98202751159668, 2, "17.98")]
    [InlineData(10.743846081238791, 1, "10.7")]
    public void Fixed_matches_rusts_format(double v, int decimals, string expected) =>
        Assert.Equal(expected, LlmFitCliFormat.Fixed(v, decimals));

    [Theory]
    [InlineData(1.0, "(+1.0)")]
    [InlineData(-2.8, "(-2.8)")]
    [InlineData(0.05, "(+0.1)")]
    [InlineData(0.049, null)]
    [InlineData(-0.04, null)]
    public void Delta_follows_format_with_delta(double delta, string? expected) =>
        Assert.Equal(expected, LlmFitCliFormat.DeltaText(delta));

    [Theory]
    [InlineData(4096, "4k")]
    [InlineData(262144, "256k")]
    [InlineData(5000, "5000")]
    public void Context_short_follows_fmt_context_short(long tokens, string expected) =>
        Assert.Equal(expected, LlmFitCliFormat.ContextShort(tokens));

    [Theory]
    [InlineData(0.21875, "0.22 GB")]
    [InlineData(0.01, "0.01 GB")]
    [InlineData(0.0078125, "8.0 MiB")]
    public void Per_session_follows_fmt_gb_per_session(double gb, string expected) =>
        Assert.Equal(expected, LlmFitCliFormat.GbPerSession(gb));

    [Theory]
    [InlineData("LlamaCpp", "llama.cpp")]
    [InlineData("BitNet", "bitnet.cpp")]
    [InlineData("Vllm", "vLLM")]
    [InlineData(null, "-")]
    public void Runtime_uses_llmfits_label_for_every_spelling(string? raw, string expected) =>
        Assert.Equal(expected, LlmFitCliFormat.Runtime(raw));

    [Theory]
    [InlineData(28.888009218077602, 1, "28.9")]
    [InlineData(100.0, 1, "100.0")]
    [InlineData(8.933897337600001, 2, "8.93")]
    [InlineData(0.25, 1, "0.3")] // serve_shared round1 uses f64::round: half away from zero.
    public void Rounded_follows_serve_shared(double v, int d, string expected) =>
        Assert.Equal(expected, LlmFitCliFormat.Rounded(v, d));
}

public class CompareViewStateTests
{
    private static DiffDocument Diff(string name) => LlmFitParsers.ParseBytes(LlmFitParsers.Diff, Fixtures.Bytes(name));

    private static CompareRequest Named(string a, string b) => new() { ModelA = a, ModelB = b };

    [Fact]
    public void Named_pair_shows_llmfits_diff_text()
    {
        var s = CompareViewStateBuilder.FromDocument(Diff("diff-two"), Named("Qwen/Qwen2.5-7B-Instruct", "meta-llama/Llama-3.2-1B-Instruct"));
        Assert.Equal(CompareStateKind.Ready, s.Kind);
        Assert.Equal("Comparing 2 model(s) (in the order named; deltas are against M1)", s.Summary);
        Assert.Equal(["M1", "M2"], s.Columns.Select(c => c.Key));
        Assert.Equal("Qwen/Qwen2.5-7B-Instruct", s.Columns[0].Name);

        string[] Row(string label) => s.Rows.Single(r => r.Label == label).Cells.Select(c => c.CliText).ToArray();
        // The same text llmfit 1.1.22 printed for this pair on this laptop.
        Assert.Equal(["67.7", "81.4 (+13.7)"], Row("Score"));
        Assert.Equal(["11.6", "58.7 (+47.2)"], Row("Baseline tok/s"));
        Assert.Equal(["Perfect", "Perfect"], Row("Fit"));
        Assert.Equal(["GPU", "GPU"], Row("Run Mode"));
        Assert.Equal(["llama.cpp", "llama.cpp"], Row("Runtime"));
        Assert.Equal(["49.7%", "12.9% (-36.8)"], Row("Memory %"));
        Assert.Equal(["7.6B", "1.5B"], Row("Params"));
        Assert.Equal(["32768 tokens", "262144 tokens"], Row("Context"));
        Assert.Equal(["Q8_0", "Q8_0"], Row("Best Quant"));
        Assert.Equal(["Alibaba", "Meta"], Row("Provider"));
        Assert.Equal(["Score", "Baseline tok/s", "Fit", "Run Mode", "Runtime", "Memory %", "Params", "Context", "Best Quant", "Provider"],
            s.Rows.Select(r => r.Label));
    }

    [Fact]
    public void Successful_run_keeps_llmfits_stderr_warning()
    {
        const string warning = "Warning: OLLAMA_CONTEXT_LENGTH='abc' is not a valid number; ignoring.\n";
        var request = Named("Qwen/Qwen2.5-7B-Instruct", "meta-llama/Llama-3.2-1B-Instruct");
        var ok = CompareViewStateBuilder.FromResult(new LlmFitResult<DiffDocument> { Status = LlmFitStatus.Ok, Value = Diff("diff-two"), Stderr = warning }, request);
        Assert.Equal(CompareStateKind.Ready, ok.Kind);
        Assert.Equal(warning, ok.Stderr);

        var quiet = CompareViewStateBuilder.FromResult(new LlmFitResult<DiffDocument> { Status = LlmFitStatus.Ok, Value = Diff("diff-two") }, request);
        Assert.Equal("", quiet.Stderr);
    }

    [Fact]
    public void Delta_hints_follow_the_terminal_compare_view()
    {
        var s = CompareViewStateBuilder.FromDocument(Diff("diff-two"), Named("Qwen/Qwen2.5-7B-Instruct", "meta-llama/Llama-3.2-1B-Instruct"));
        CompareCell Cell(string label, int i) => s.Rows.Single(r => r.Label == label).Cells[i];
        Assert.Equal(DeltaHint.None, Cell("Score", 0).Hint);
        Assert.Equal((DeltaHint.Up, DeltaTone.Good), (Cell("Score", 1).Hint, Cell("Score", 1).Tone));
        // Mem%: lower is better.
        Assert.Equal((DeltaHint.Down, DeltaTone.Good), (Cell("Memory %", 1).Hint, Cell("Memory %", 1).Tone));
        Assert.Equal((DeltaHint.Up, DeltaTone.Good), (Cell("Context", 1).Hint, Cell("Context", 1).Tone));
        Assert.Null(Cell("Context", 1).Delta);
    }

    [Fact]
    public void Too_tight_model_keeps_llmfits_spelling_and_order()
    {
        var s = CompareViewStateBuilder.FromDocument(Diff("diff-huge"), Named("Qwen/Qwen2.5-7B-Instruct", "meta-llama/Llama-3.1-405B-Instruct"));
        Assert.Equal("Too Tight", s.Columns[1].FitText);
        Assert.Equal(FitLevel.TooTight, s.Columns[1].Fit);
        Assert.False(s.OrderChanged);
        var mem = s.Rows.Single(r => r.Label == "Memory %").Cells[1];
        Assert.Equal("1333.7%", mem.Text);
        Assert.Equal(DeltaTone.Warning, mem.Tone);
    }

    [Fact]
    public void Order_change_is_detected_when_llmfit_moves_the_baseline()
    {
        // llmfit puts a model that can run first (main.rs:2398-2415); diff-huge names Qwen first, so swap the request.
        // It also takes a part of a name that fits one model.
        foreach (var first in new[] { "meta-llama/Llama-3.1-405B-Instruct", "Llama-3.1-405B-Ins" })
            Assert.True(CompareViewStateBuilder.FromDocument(Diff("diff-huge"), Named(first, "Qwen/Qwen2.5-7B-Instruct")).OrderChanged);
        Assert.False(CompareViewStateBuilder.FromDocument(Diff("diff-huge"), Named("Qwen2.5-7B", "meta-llama/Llama-3.1-405B-Instruct")).OrderChanged);
    }

    [Fact]
    public void Auto_compare_has_n_columns_and_a_sort_label()
    {
        var s = CompareViewStateBuilder.FromDocument(Diff("diff-top3"), new CompareRequest { Auto = true, Limit = 3 });
        Assert.Equal(3, s.Columns.Count);
        Assert.Equal("Comparing 3 model(s) (sorted by Score)", s.Summary);
        Assert.All(s.Rows, r => Assert.Equal(3, r.Cells.Count));
        Assert.All(s.DetailRows, r => Assert.Equal(3, r.Cells.Count));
    }

    [Theory]
    [InlineData("tps", "tok/s")]
    [InlineData("mem", "Mem%")]
    [InlineData("ctx", "Ctx")]
    [InlineData(null, "Score")]
    public void Sort_labels_are_llmfits(string? sort, string label) => Assert.Equal(label, CompareRequest.SortLabel(sort));

    [Fact]
    public void Detail_rows_use_llmfits_fit_rounding_and_dash_for_missing()
    {
        var s = CompareViewStateBuilder.FromDocument(Diff("diff-two"), Named("Qwen/Qwen2.5-7B-Instruct", "meta-llama/Llama-3.2-1B-Instruct"));
        string Cell(string label, int i) => s.DetailRows.Single(r => r.Label == label).Cells[i].Text;
        Assert.Equal("8.93 GB", Cell("Memory required", 0));
        Assert.Equal("81.5", Cell("Quality score", 0));
        Assert.Equal("28.9", Cell("Speed score", 0));
        Assert.Equal("-", Cell("MoE offloaded", 0));
        Assert.Equal("-", Cell("Measured tok/s", 0));
        Assert.Equal("8192 tokens", Cell("Effective context", 0));
        Assert.Equal("Chat", Cell("Use", 0));
        Assert.Contains(s.System, l => l.Label == "Total RAM" && l.Value == "31.55 GB");
        Assert.Contains(s.System, l => l.Label == "CPU" && l.Value == "Intel(R) Core(TM) Ultra 7 258V (8 logical cores)");
    }

    [Fact]
    public void Refused_layout_shows_no_speed()
    {
        var doc = Diff("diff-two");
        var refused = doc with { Models = [doc.Models![0], doc.Models[1] with { LayoutRefusal = new LayoutRefusal { Reason = "x", Message = "refused" } }] };
        var s = CompareViewStateBuilder.FromDocument(refused, Named("a", "b"));
        var tps = s.Rows.Single(r => r.Label == "Baseline tok/s").Cells;
        Assert.Equal("-", tps[1].CliText);
        var baseRefused = doc with { Models = [doc.Models[0] with { LayoutRefusal = new LayoutRefusal { Reason = "x" } }, doc.Models[1]] };
        var t2 = CompareViewStateBuilder.FromDocument(baseRefused, Named("a", "b")).Rows.Single(r => r.Label == "Baseline tok/s").Cells;
        Assert.Equal(["-", "58.7"], t2.Select(c => c.CliText));
    }

    [Fact]
    public void Fewer_than_two_models_uses_llmfits_sentence()
    {
        var doc = Diff("diff-two");
        var s = CompareViewStateBuilder.FromDocument(doc with { Models = [doc.Models![0]] }, Named("a", "b"));
        Assert.Equal(CompareStateKind.Problem, s.Kind);
        Assert.Equal("Need at least 2 models to compare.", s.Problem!.Body);
    }

    [Theory]
    [InlineData(null, null, null)]
    [InlineData("A", "A", null)]
    [InlineData("A|B", "A", "B")]
    [InlineData("org/a-1|org/b-2", "org/a-1", "org/b-2")]
    [InlineData("|B", null, "B")]
    public void Route_parameter_joins_two_names_with_a_bar(string? p, string? a, string? b)
    {
        var r = CompareRequest.FromRouteParameter(p);
        Assert.Equal(a, r.ModelA);
        Assert.Equal(b, r.ModelB);
        if (a is not null && b is not null) Assert.Equal(p, CompareRequest.ToRouteParameter(a, b));
    }

    [Fact]
    public void Named_request_passes_only_the_names()
    {
        var named = new CompareRequest { ModelA = " a ", ModelB = "b", Fit = "perfect", Limit = 5 }.ToInvocation();
        Assert.Equal(["a", "b"], named.Positionals);
        Assert.Empty(named.Flags);
        var auto = new CompareRequest { Auto = true, Limit = 3, Fit = "good", Sort = "tps" }.ToInvocation();
        Assert.Empty(auto.Positionals);
        Assert.Equal(["--sort=tps", "--fit=good", "--limit=3"], auto.Flags);
        Assert.False(new CompareRequest { ModelA = "a" }.IsComplete);
    }

    [Fact]
    public void State_data_builds_every_state()
    {
        static JsonElement J(string json) => JsonDocument.Parse(json).RootElement.Clone();
        Assert.Equal(CompareStateKind.Idle, CompareLoader.FromStateData(null).Kind);
        Assert.Equal(CompareStateKind.Loading, CompareLoader.FromStateData(J("""{"state":"loading","request":{"modelA":"a","modelB":"b"}}""")).Kind);
        var bad = CompareLoader.FromStateData(J("""{"state":"bad-json","message":"m"}"""));
        Assert.Equal(ProblemKind.BadOutput, bad.Problem!.Kind);
        Assert.Equal(ProblemKind.NotFound, CompareLoader.FromStateData(J("""{"state":"not-found","message":"m"}""")).Problem!.Kind);
        var raw = System.Text.Encoding.UTF8.GetString(Fixtures.Bytes("diff-two"));
        var ready = CompareLoader.FromStateData(J($$"""{"request":{"modelA":"Qwen/Qwen2.5-7B-Instruct","modelB":"meta-llama/Llama-3.2-1B-Instruct"},"diff":{{raw}}}"""));
        Assert.Equal(CompareStateKind.Ready, ready.Kind);
        Assert.Equal("81.4 (+13.7)", ready.Rows[0].Cells[1].CliText);
    }

    [Fact]
    public void Search_suggestions_keep_llmfits_order()
    {
        var rows = LlmFitParsers.ParseBytes(LlmFitParsers.Catalog, Fixtures.Bytes("search-qwen"));
        var v = ModelPicker.FromCatalog("Qwen2.5-7B", rows);
        Assert.Equal(rows.Count, v.MatchCount);
        Assert.Equal(rows[0].Name, v.Items[0].Name);
        Assert.True(v.Items.Count <= ModelPicker.MaxShown);
        Assert.Empty(ModelPicker.FromCatalog("x", LlmFitParsers.ParseBytes(LlmFitParsers.Catalog, Fixtures.Bytes("search-none"))).Items);
    }
}

[Collection(ProcessCollection.Name)]
public class CompareLoaderTests
{
    [Fact]
    public async Task Diff_fixture_plays_through_the_client()
    {
        using var fake = new FakeEngine();
        using var host = fake.Host();
        var s = await CompareLoader.LoadAsync(host.Client, new CompareRequest { ModelA = "Qwen/Qwen2.5-7B-Instruct", ModelB = "meta-llama/Llama-3.2-1B-Instruct" });
        Assert.Equal(CompareStateKind.Ready, s.Kind);
        var top = await CompareLoader.LoadAsync(host.Client, new CompareRequest { Auto = true, Limit = 3 });
        Assert.Equal(3, top.Columns.Count);
    }

    [Fact]
    public async Task Incomplete_request_runs_nothing()
    {
        using var fake = new FakeEngine();
        using var host = fake.Host();
        var s = await CompareLoader.LoadAsync(host.Client, new CompareRequest { ModelA = "only-one" });
        Assert.Equal(CompareStateKind.Idle, s.Kind);
    }

    [Fact]
    public async Task Model_not_found_shows_llmfits_own_message()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { steps = new object[] { new { @out = """{"error":{"kind":"model_not_found","message":"No model found matching 'zzz'"}}""" + "\n" } }, exit = 1 });
        using var host = fake.Host();
        var s = await CompareLoader.LoadAsync(host.Client, new CompareRequest { ModelA = "zzz", ModelB = "Qwen/Qwen2.5-7B-Instruct" });
        Assert.Equal(ProblemKind.NotFound, s.Problem!.Kind);
        Assert.Equal("No model found matching 'zzz'", s.Problem.EngineText);
        Assert.Contains("No model found matching 'zzz'", s.Problem.Body);
        Assert.Equal("Model not found", s.Problem.Title);
    }

    [Fact]
    public async Task A_name_that_fits_several_models_is_not_called_not_found()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { steps = new object[] { new { @out = """{"error":{"kind":"invalid_selector","message":"Multiple models match 'qwen'. Please be more specific."}}""" + "\n" } }, exit = 1 });
        using var host = fake.Host();
        var s = await CompareLoader.LoadAsync(host.Client, new CompareRequest { ModelA = "qwen", ModelB = "llama" });
        Assert.Equal("Multiple models matched", s.Problem!.Title);
    }

    [Fact]
    public async Task Same_model_twice_and_bad_limit_show_llmfits_stderr()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { steps = new object[] { new { err = "Error: both selectors resolved to the same model\n" } }, exit = 1 });
        using var host = fake.Host();
        var s = await CompareLoader.LoadAsync(host.Client, new CompareRequest { ModelA = "a", ModelB = "a" });
        Assert.Equal(ProblemKind.Error, s.Problem!.Kind);
        Assert.Contains("both selectors resolved to the same model", s.Problem.Body);
    }

    [Fact]
    public async Task Crash_bad_json_and_missing_engine_have_their_own_states()
    {
        using var fake = new FakeEngine();
        using var host = fake.Host();
        var req = new CompareRequest { ModelA = "a", ModelB = "b" };

        fake.Scenario(new { steps = new object[] { new { err = "thread 'main' panicked\n" } }, exit = 101 });
        Assert.Equal(ProblemKind.EngineCrashed, (await CompareLoader.LoadAsync(host.Client, req)).Problem!.Kind);

        fake.Scenario(new { steps = new object[] { new { @out = "{broken json" } }, exit = 0 });
        Assert.Equal(ProblemKind.BadOutput, (await CompareLoader.LoadAsync(host.Client, req)).Problem!.Kind);

        using var missing = new EngineHost(() => Path.Combine(TestPaths.Scratch, "no-such-llmfit.exe"));
        Assert.Equal(ProblemKind.EngineMissing, (await CompareLoader.LoadAsync(missing.Client, req)).Problem!.Kind);
    }

    [Fact]
    public async Task Picker_search_uses_llmfit_search()
    {
        using var fake = new FakeEngine();
        using var host = fake.Host();
        var v = await ModelPicker.SearchAsync(host.Client, "Qwen2.5-7B");
        Assert.Null(v.Problem);
        Assert.NotEmpty(v.Items);
        // Compare offers only the models llmfit can score on this PC: diff knows no others.
        var one = v.Items[^1].Name;
        var only = await ModelPicker.SearchAsync(host.Client, "Qwen2.5-7B", only: new HashSet<string> { one });
        Assert.Equal([one], only.Items.Select(i => i.Name));
        Assert.Empty((await ModelPicker.SearchAsync(host.Client, "zzzz-no-such-model-zzzz")).Items);
        Assert.Empty((await ModelPicker.SearchAsync(host.Client, "  ")).Items);
    }

    [Fact]
    public void EmptyPage_SpeaksOfTheChoiceAtTheTop()
    {
        Assert.Equal("Choose two models", CompareViewState.IdleText(topModels: false).Title);
        var (title, body) = CompareViewState.IdleText(topModels: true);
        Assert.Equal("llmfit's top models", title);
        Assert.Contains("differ from the top picks on Models", body);
        Assert.DoesNotContain("two models", body);
    }
}
