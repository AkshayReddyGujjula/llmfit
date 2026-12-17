using System.Text;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Models;
using LlmFitWindows.Core.Wire;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.Models;

/// <summary>The "What do you want it for?" buttons and the "Well-known makers" switch: which llmfit call they make, when
/// the picks are read from the table, and that the answer is the one llmfit itself gives.</summary>
[Collection(ProcessCollection.Name)]
public sealed class PicksAndMakersTests
{
    private static readonly ModelsQuery Makers = ModelsQuery.Default with { Providers = KnownMakers.Providers };
    private static readonly PicksQuery MakersPicks = PicksQuery.Default with { Providers = KnownMakers.Providers };

    private static ModelsLoad Table(string json)
    {
        var rows = ModelsLoad.FitRows(LlmFitParsers.ParseBytes(LlmFitParsers.Fit, Encoding.UTF8.GetBytes(json)));
        return new ModelsLoad { Outcome = ModelsOutcome.Ready, Rows = rows, Facts = TableFacts.From(rows) };
    }

    private static IReadOnlyList<string> Names(PicksLoad p) => p.Load.Rows.Select(r => r.Name).ToList();

    // ----- the calls -----

    [Fact]
    public void Each_button_is_llmfits_own_use_case()
    {
        Assert.Equal(["Everything", "General", "Coding", "Reasoning", "Chat", "Images", "Search"], PicksQuery.Purposes.Select(p => p.Label));
        Assert.Equal(PicksQuery.UseCases, PicksQuery.Purposes.Skip(1).Select(p => p.UseCase!));
        Assert.Equal("--no-dashboard recommend --json", Args(PicksQuery.Default));
        foreach (var (_, useCase, _) in PicksQuery.Purposes.Skip(1))
            Assert.Contains("--use-case=" + useCase, Args(PicksQuery.Default with { UseCase = useCase }), StringComparison.Ordinal);
        static string Args(PicksQuery q) => string.Join(' ', LlmFitCommands.Recommend(q.ToRecommendOptions()).ToArgumentList());
    }

    [Fact]
    public void The_switch_is_a_ready_made_choice_of_llmfits_provider_flag()
    {
        var args = LlmFitCommands.Fit(Makers.ToFitOptions()).ToArgumentList();
        Assert.Contains(args, a => a.Contains("DeepSeek,Microsoft,Google,Meta,Alibaba,Mistral AI,nvidia,ibm-granite,OpenAI", StringComparison.Ordinal));
        Assert.True(KnownMakers.IsChoice(Makers.Providers));
        Assert.True(KnownMakers.IsChoice([.. KnownMakers.Providers.Reverse()]));
        Assert.False(KnownMakers.IsChoice(null));
        Assert.False(KnownMakers.IsChoice([]));
        Assert.False(KnownMakers.IsChoice([.. KnownMakers.Providers.Skip(1)]));
        Assert.False(KnownMakers.IsChoice([.. KnownMakers.Providers.Skip(1), "unsloth"]));
    }

    [Fact]
    public void The_picks_key_holds_the_switch_and_the_number_of_picks()
    {
        Assert.False(MakersPicks.SameCall(PicksQuery.Default));
        Assert.False(PicksQuery.Default.SameCall(MakersPicks));
        Assert.True(MakersPicks.SameCall(MakersPicks with { }));
        Assert.False(MakersPicks.SameCall(MakersPicks with { Limit = 3 }));
        Assert.False(MakersPicks.SameCall(MakersPicks with { UseCase = "coding" }));
        Assert.False(MakersPicks.IsCustom);
    }

    [Fact]
    public void The_sentence_over_the_picks_is_plain_and_the_tooltip_has_the_command()
    {
        Assert.Equal("Picked by llmfit for this PC", PicksQuery.Default.Sentence());
        Assert.Equal("Picked by llmfit for this PC, for coding, from well-known makers", (MakersPicks with { UseCase = "coding" }).Sentence());
        Assert.Equal("The same as: llmfit recommend --use-case=coding", (PicksQuery.Default with { UseCase = "coding" }).CommandText());
        Assert.DoesNotContain("1000000", MakersPicks.CommandText(), StringComparison.Ordinal);
    }

    // ----- llmfit's provider rule -----

    [Fact]
    public void Makers_match_as_llmfit_matches_them()
    {
        static FitModel M(string json) => LlmFitParsers.ParseBytes(LlmFitParsers.Fit, Encoding.UTF8.GetBytes("{\"models\":[" + json + "]}")).Models![0];
        Assert.True(KnownMakers.Matches(M("""{"name":"a","provider":"openai"}"""), KnownMakers.Providers));
        Assert.True(KnownMakers.Matches(M("""{"name":"a","provider":"NVIDIA"}"""), KnownMakers.Providers));
        Assert.True(KnownMakers.Matches(M("""{"name":"a","provider":"x","gguf_sources":[{"repo":"r","provider":"google"}]}"""), KnownMakers.Providers));
        Assert.False(KnownMakers.Matches(M("""{"name":"a","provider":"openai-community"}"""), KnownMakers.Providers));
        Assert.False(KnownMakers.Matches(M("""{"name":"a","provider":"alibaba-nlp"}"""), KnownMakers.Providers));
        Assert.False(KnownMakers.Matches(M("""{"name":"a"}"""), KnownMakers.Providers));
    }

    // ----- picks from the table -----

    private const string Rows = """
        {"models":[
          {"name":"a/one","fit_level":"Good","category":"Coding"},
          {"name":"a/two-MLX-4bit","fit_level":"Perfect","category":"Coding"},
          {"name":"a/three","fit_level":"Marginal","category":"Coding"},
          {"name":"a/four","fit_level":"Perfect","category":"Chat"},
          {"name":"a/five","fit_level":"Too Tight","category":"Coding"}]}
        """;

    [Fact]
    public void Picks_read_from_the_table_pass_recommends_own_checks()
    {
        var t = Table(Rows);
        Assert.Equal(["a/one", "a/three", "a/four"], Names(PicksFromFit.Read(PicksQuery.Default, t)));
        Assert.Equal(["a/one", "a/three"], Names(PicksFromFit.Read(PicksQuery.Default with { UseCase = "coding" }, t)));
        Assert.Equal(["a/one", "a/four"], Names(PicksFromFit.Read(PicksQuery.Default with { MinFit = "good" }, t)));
        Assert.Equal(["a/four"], Names(PicksFromFit.Read(PicksQuery.Default with { MinFit = "perfect" }, t)));
        Assert.Equal(["a/one"], Names(PicksFromFit.Read(PicksQuery.Default with { Limit = 1 }, t)));
    }

    /// <summary>On a PC with an NVIDIA card llmfit rates models in AWQ and GPTQ format for vLLM. Get models runs only
    /// llama.cpp, so the page starts with llmfit's own --runtime llamacpp. Any brings the others back.</summary>
    [Fact]
    public void The_first_picks_are_models_for_llama_cpp()
    {
        Assert.Equal("llamacpp", PicksQuery.Start.Runtime);
        Assert.Equal(PicksQuery.Default, PicksQuery.Start with { Runtime = null, Providers = null, Capabilities = PicksQuery.Default.Capabilities, Licenses = PicksQuery.Default.Licenses });
        Assert.Contains("--runtime=llamacpp", LlmFitCommands.Recommend(PicksQuery.Start.ToRecommendOptions()).ToArgumentList());
        Assert.Equal("Picked by llmfit for this PC, estimated for llama.cpp", (PicksQuery.Start with { Providers = null }).Sentence());
        Assert.Equal("Picked by llmfit for this PC, for coding, from well-known makers, estimated for llama.cpp",
            (PicksQuery.Start with { UseCase = "coding", Providers = KnownMakers.Providers }).Sentence());
        Assert.Equal("The same as: llmfit recommend --runtime=llamacpp", (PicksQuery.Start with { Providers = null }).CommandText());

        var t = Table("""
            {"models":[
              {"name":"a/coder-AWQ","fit_level":"Perfect","category":"Coding","runtime":"vLLM"},
              {"name":"a/coder-bitnet","fit_level":"Perfect","category":"Coding","runtime":"bitnet.cpp"},
              {"name":"a/coder","fit_level":"Good","category":"Coding","runtime":"llama.cpp"},
              {"name":"a/chat","fit_level":"Good","category":"Chat","runtime":"llama.cpp"}]}
            """);
        var start = PicksQuery.Start with { Providers = null };
        Assert.Equal(["a/coder", "a/chat"], Names(PicksFromFit.Read(start, t)));
        Assert.Equal(["a/coder"], Names(PicksFromFit.Read(start with { UseCase = "coding" }, t)));
        Assert.Equal(["a/coder-AWQ", "a/coder-bitnet", "a/coder", "a/chat"], Names(PicksFromFit.Read(start with { Runtime = null }, t)));
        // With Any chosen, a pick that needs something else than llama.cpp says so on its face.
        Assert.Equal(["a · Coding · Needs vLLM", "a · Coding · Needs bitnet.cpp", "a · Coding", "a · Chat"], t.Rows.Select(r => PickCardView.From(r).SubLine));
        Assert.EndsWith("Needs vLLM", PickCardView.From(t.Rows[0]).AccessibleName, StringComparison.Ordinal);
    }

    [Fact]
    public void Only_a_whole_table_in_score_order_can_answer_and_only_for_plain_options()
    {
        var q = PicksQuery.Default;
        var t = ModelsQuery.Default;
        Assert.True(PicksFromFit.CanAnswer(q, t));
        Assert.True(PicksFromFit.CanAnswer(q with { UseCase = "chat", MinFit = "good", Limit = 9 }, t with { Search = "x", Reversed = true }));
        Assert.True(PicksFromFit.CanAnswer(MakersPicks, Makers));

        Assert.False(PicksFromFit.CanAnswer(q, null));
        Assert.False(PicksFromFit.CanAnswer(q, Makers));
        Assert.False(PicksFromFit.CanAnswer(MakersPicks, t));
        Assert.False(PicksFromFit.CanAnswer(q, t with { Source = ModelsSource.Catalogue }));
        Assert.False(PicksFromFit.CanAnswer(q, t with { Sort = "tps" }));
        Assert.False(PicksFromFit.CanAnswer(q, t with { Limit = 50 }));
        Assert.False(PicksFromFit.CanAnswer(q, t with { ToolUse = true }));
        Assert.True(PicksFromFit.CanAnswer(q, t with { Filters = ModelsFilters.None with { Fit = FitFilter.Perfect } }));
        Assert.True(PicksFromFit.CanAnswer(PicksQuery.Start, ModelsQuery.Start)); // the first picks come from the one fit call
        Assert.False(PicksFromFit.CanAnswer(q with { Runtime = "vllm" }, t));
        Assert.False(PicksFromFit.CanAnswer(q with { ForceRuntime = "vllm" }, t));
        Assert.False(PicksFromFit.CanAnswer(q with { Capabilities = ["vision"] }, t));
        Assert.False(PicksFromFit.CanAnswer(q with { Licenses = ["mit"] }, t));
        Assert.False(PicksFromFit.CanAnswer(q with { OutputLlamaCpp = true }, t));
    }

    // ----- the two kept tables -----

    [Fact]
    public void The_table_for_everyone_and_the_one_for_the_makers_are_kept_side_by_side()
    {
        var cache = new ModelsVisitCache();
        var visit = cache.Begin("x");
        var every = Table(Rows);
        var makers = Table("""{"models":[{"name":"m"}]}""");
        cache.StoreTable(visit, ModelsQuery.Default, every);
        cache.StoreTable(visit, Makers, makers);
        Assert.Same(makers, cache.TableMatching(Makers));
        Assert.Same(every, cache.TableMatching(ModelsQuery.Default));
        Assert.Null(cache.TableMatching(ModelsQuery.Default with { Sort = "tps" }));
        Assert.Null(cache.TableMatching(ModelsQuery.Default with { Providers = ["Meta"] }));

        cache.StorePicks(visit, new PicksQuery(), new PicksLoad { Load = every });
        Assert.NotNull(cache.PicksMatching(new PicksQuery()));
        cache.ForgetTablesAndPicks(); // Refresh
        Assert.Null(cache.PicksMatching(new PicksQuery()));
        Assert.Null(cache.TableMatching(ModelsQuery.Default));
        Assert.Null(cache.TableMatching(Makers));
        Assert.Null(cache.Table);

        // Any other table replaces both, so two big ones are never held at once.
        cache.StoreTable(visit, ModelsQuery.Default, every);
        cache.StoreTable(visit, ModelsQuery.Default with { ToolUse = true }, makers);
        Assert.Null(cache.TableMatching(ModelsQuery.Default));

        cache.StoreTable(visit, ModelsQuery.Default, every);
        cache.Begin("another engine");
        Assert.Null(cache.TableMatching(ModelsQuery.Default));
    }

    [Fact]
    public void The_makers_table_is_read_from_the_table_for_everyone()
    {
        var cache = new ModelsVisitCache();
        var visit = cache.Begin("x");
        Assert.Null(cache.TableMatching(Makers));
        cache.StoreTable(visit, ModelsQuery.Default, Table("""
            {"models":[
              {"name":"z","provider":"someone","fit_level":"Perfect","best_quant":"Q8_0"},
              {"name":"m","provider":"meta","fit_level":"Good","best_quant":"Q4_K_M"},
              {"name":"g","provider":"someone","fit_level":"Marginal","best_quant":"Q8_0","gguf_sources":[{"repo":"r","provider":"Google"}]}]}
            """));
        var makers = cache.TableMatching(Makers)!;
        Assert.Equal(["m", "g"], makers.Rows.Select(r => r.Name));
        Assert.Equal(new FitSummary(0, 1, 1, 0), makers.Facts!.Summary);
        Assert.Same(makers, cache.TableMatching(Makers)); // made once
        Assert.Equal(3, cache.TableMatching(ModelsQuery.Default)!.Rows.Count);
        Assert.Null(cache.TableMatching(Makers with { ToolUse = true }));
        Assert.Null(cache.TableMatching(Makers with { Providers = ["Meta"] }));
    }

    // ----- the switch is on at the start -----

    [Fact]
    public void The_page_starts_with_the_well_known_makers()
    {
        Assert.True(KnownMakers.IsChoice(ModelsQuery.Start.Providers));
        Assert.True(KnownMakers.IsChoice(PicksQuery.Start.Providers));
        Assert.True(ModelsQuery.Start.SameCall(Makers));
        // Turning it off leaves llmfit's plain table.
        Assert.True((ModelsQuery.Start with { Providers = null }).SameCall(ModelsQuery.Default));
    }

    /// <summary>The first call is the same plain fit as before the switch was on: it gives the makers' rows, the counts of
    /// all models, and the table for the switch off.</summary>
    [Fact]
    public void The_switch_alone_asks_llmfit_for_every_model()
    {
        Assert.Equal("--no-dashboard fit --json", string.Join(' ', LlmFitCommands.Fit(KnownMakers.CallFor(ModelsQuery.Start).ToFitOptions()).ToArgumentList()));
        Assert.True(KnownMakers.CallFor(ModelsQuery.Start).IsUnrestrictedFit);
        // With another flag, another order or a hand-made choice llmfit is asked for exactly that.
        foreach (var q in new[]
                 {
                     ModelsQuery.Default, Makers with { Sort = "tps" }, Makers with { ToolUse = true }, Makers with { Limit = 5 },
                     Makers with { ShowIncompatible = true }, Makers with { Source = ModelsSource.Catalogue }, Makers with { Providers = ["Meta"] },
                     Makers with { Providers = [] },
                 })
            Assert.Same(q, KnownMakers.CallFor(q));
        Assert.Equal("tiny", KnownMakers.CallFor(Makers with { Search = "tiny" }).Search);
    }

    [Fact]
    public void The_table_says_that_the_switch_is_on()
    {
        Assert.Equal("Well-known makers is on. The table has 794 of 16,858 models.", KnownMakers.TableLine(Makers, 794, 16858));
        Assert.Equal("Well-known makers is on. The table has only their models.", KnownMakers.TableLine(Makers, 794, null));
        Assert.Equal("Well-known makers is on. The table has only their models.", KnownMakers.TableLine(Makers with { Limit = 5 }, 5, 16858));
        Assert.Equal("Well-known makers is on. The table has only their models.", KnownMakers.TableLine(Makers with { Search = "qwen" }, 794, 16858));
        Assert.Null(KnownMakers.TableLine(ModelsQuery.Default, 16858, 16858));
        Assert.Null(KnownMakers.TableLine(Makers with { Source = ModelsSource.Catalogue }, 3, 3));
        Assert.Null(KnownMakers.TableLine(Makers with { Providers = ["Meta"] }, 3, 16858));
        Assert.Equal("llmfit found no model for this choice that fits this PC.", PicksQuery.Default.NoPicks());
        Assert.EndsWith("Well-known makers is on. Turn it off to see models from everyone.", PicksQuery.Start.NoPicks(), StringComparison.Ordinal);
    }

    /// <summary>A search for a model of somebody else finds nothing in the table while the switch is on. The page says so and
    /// offers all models. A search without any hit in llmfit is not the switch's doing.</summary>
    [Fact]
    public void A_search_that_the_switch_hides_says_so()
    {
        static IReadOnlyList<ModelRowView> Hits(params string[] names) => names.Select(n => new ModelRowView { Name = n }).ToList();
        var rows = Table("""{"models":[{"name":"meta/a","provider":"Meta","fit_level":"Good"}]}""").Rows;
        var search = Makers with { Search = "tinyllama" };

        var hidden = ModelsView.Build(search, rows, Hits("TinyLlama/x", "other/y"));
        Assert.Equal(ModelsEmpty.SearchNotByMakers, hidden.Empty);
        Assert.Equal("No model in this table matches 'tinyllama'", hidden.EmptyTitle);
        Assert.Equal("Well-known makers is on, so the table has only their models. llmfit search found 2 model(s) for these words in its whole catalogue.", hidden.EmptyBody);

        Assert.Equal(ModelsEmpty.NoSearchMatch, ModelsView.Build(search, rows, []).Empty);
        Assert.Equal(ModelsEmpty.SearchNotInFit, ModelsView.Build(search with { Providers = null }, rows, Hits("other/y")).Empty);
        Assert.Equal(ModelsEmpty.None, ModelsView.Build(search, rows, Hits("meta/a", "other/y")).Empty);
    }

    // ----- against the engine -----

    /// <summary>The makers table read from the table for everyone holds exactly the rows, in the order and with the
    /// values, that <c>fit --providers</c> prints.</summary>
    [LiveEngineFact]
    public async Task The_makers_table_equals_llmfit_fit_providers()
    {
        using var runner = new LlmFitRunner(LiveEngines.Require(), TimeSpan.FromMinutes(3));
        var client = new LlmFitClient(runner);
        var every = await ModelsLoader.FitAsync(client, ModelsQuery.Default, null, default);
        var asked = await ModelsLoader.FitAsync(client, Makers, null, default);
        Assert.True(every.IsReady && asked.IsReady, every.Message + asked.Message);
        var read = KnownMakers.From(every);
        Assert.NotEmpty(asked.Rows);
        Assert.Equal(asked.Rows.Select(Line), read.Rows.Select(Line));
        Assert.Equal(asked.Facts!.Summary, read.Facts!.Summary);
    }

    /// <summary>Every plain value of the row as the table shows it. A row llmfit plans in this PC's RAM holds the RAM that was
    /// free at that moment, which differs between any two calls: its name and level are compared.</summary>
    private static string Line(ModelRowView r) => r.Mode != "GPU" ? r.Name + " | " + r.FitText
        : string.Join(" | ", typeof(ModelRowView).GetProperties()
            .Where(p => p.PropertyType.IsValueType || p.PropertyType == typeof(string))
            .Where(p => p.GetMethod is { IsStatic: false }).Select(p => p.Name + "=" + p.GetValue(r)));

    /// <summary>For every button, the picks read from <c>fit</c> are exactly what <c>recommend --use-case</c> prints.</summary>
    [LiveEngineFact]
    public async Task Picks_from_the_table_equal_llmfit_recommend_for_every_button()
    {
        using var runner = new LlmFitRunner(LiveEngines.Require(), TimeSpan.FromMinutes(3));
        var client = new LlmFitClient(runner);
        var table = await ModelsLoader.FitAsync(client, ModelsQuery.Default, null, default);
        Assert.True(table.IsReady, table.Message);
        foreach (var (label, useCase, _) in PicksQuery.Purposes)
        {
            foreach (var start in new[] { PicksQuery.Default, PicksQuery.Start with { Providers = null } })
            {
                // Ten instead of five, so a difference further down shows too.
                var q = start with { UseCase = useCase, Limit = 10 };
                var asked = await ModelsLoader.PicksAsync(client, q, null, default);
                Assert.True(asked.Load.IsReady, asked.Load.Message);
                Assert.NotEmpty(asked.Load.Rows);
                Assert.True(asked.Load.Rows.Select(Line).SequenceEqual(PicksFromFit.Read(q, table).Load.Rows.Select(Line)), label + " " + q.Runtime);
            }
        }
    }

    /// <summary>With the switch on, the picks read from <c>fit --providers</c> are the first models of those makers in
    /// recommend's own whole ranking, and each maker's name is one llmfit knows.</summary>
    [LiveEngineFact]
    public async Task Makers_picks_are_the_first_ones_in_llmfits_ranking()
    {
        using var runner = new LlmFitRunner(LiveEngines.Require(), TimeSpan.FromMinutes(3));
        var client = new LlmFitClient(runner);
        var table = await ModelsLoader.FitAsync(client, Makers, null, default);
        Assert.True(table.IsReady, table.Message);
        Assert.All(table.Rows, r => Assert.True(KnownMakers.Matches(r.Source!, KnownMakers.Providers), r.Name));
        foreach (var maker in KnownMakers.Providers)
            Assert.Contains(table.Rows, r => string.Equals(r.Provider, maker, StringComparison.OrdinalIgnoreCase));
        foreach (var useCase in new[] { null, "coding" })
        {
            var q = MakersPicks with { UseCase = useCase };
            var asked = await ModelsLoader.PicksAsync(client, q, null, default);
            Assert.Equal(PicksQuery.DefaultLimit, asked.Load.Rows.Count);
            Assert.Equal(Names(asked), Names(PicksFromFit.Read(q, table)));
        }
    }
}
