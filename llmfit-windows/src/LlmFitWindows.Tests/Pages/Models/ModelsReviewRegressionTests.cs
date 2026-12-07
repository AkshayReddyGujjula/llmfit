using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Models;
using LlmFitWindows.Core.Wire;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.Models;

/// <summary>Regression tests for the Models review fixes: Catalogue order, the visit cache, the picker options, the
/// no-provider state and the top picks section.</summary>
[Collection(ProcessCollection.Name)]
public sealed partial class ModelsReviewRegressionTests
{
    private static string Real(string name) => Path.Combine(TestPaths.RealFixtures, name);

    // ----- Catalogue order (list and search print the catalogue unsorted) -----

    /// <summary>Deliberately unsorted <c>list --json</c> output, read through the app's own parser.</summary>
    private static IReadOnlyList<ModelRowView> Unsorted() => ModelsLoad.CatalogRows(LlmFitParsers.ParseBytes(LlmFitParsers.Catalog,
        Encoding.UTF8.GetBytes("""
        [
          {"name":"u1","parameters_raw":7000000000,"context_length":8192,"min_ram_gb":5.0,"min_vram_gb":4.0},
          {"name":"old","release_date":"2024-01-01","parameters_raw":1000000000,"context_length":131072,"min_ram_gb":1.0},
          {"name":"new","release_date":"2026-03-01","parameters_raw":70000000000,"context_length":4096,"min_ram_gb":50.0,"min_vram_gb":40.0},
          {"name":"mid","release_date":"2025-06-01","context_length":8192,"min_ram_gb":9.0},
          {"name":"u2","parameters_raw":7000000000,"context_length":32768,"min_ram_gb":6.0}
        ]
        """)));

    private static string Names(ModelsView v) => string.Join(",", v.Rows.Select(r => r.Name));

    [Theory]
    [InlineData("date", false, "new,mid,old,u1,u2")]
    [InlineData("date", true, "old,mid,new,u1,u2")]
    // A missing parameter count is 0 (display.rs:64-67); ties keep llmfit's order in both directions.
    [InlineData("params", false, "new,u1,u2,old,mid")]
    [InlineData("params", true, "mid,old,u1,u2,new")]
    [InlineData("ctx", false, "old,u2,u1,mid,new")]
    [InlineData("ctx", true, "new,u1,mid,u2,old")]
    // min_vram_gb, else min_ram_gb (display.rs:76-77): new 40, mid 9, u2 6, u1 4, old 1.
    [InlineData("mem", false, "new,mid,u2,u1,old")]
    [InlineData("mem", true, "old,u1,u2,mid,new")]
    // list sorts by date when it gets no key it honours (main.rs: list --sort defaults to date).
    [InlineData("tps", false, "new,mid,old,u1,u2")]
    public void Catalogue_rows_take_lists_sort_in_both_directions(string sort, bool reversed, string expected)
    {
        var q = ModelsQuery.Default with { Source = ModelsSource.Catalogue, Sort = sort, Reversed = reversed };
        Assert.Equal(expected, Names(ModelsView.Build(q, Unsorted(), null)));
    }

    [Fact]
    public void Catalogue_search_hits_are_sorted_like_the_list()
    {
        var q = ModelsQuery.Default with { Source = ModelsSource.Catalogue, Sort = "date", Search = "x" };
        Assert.Equal("new,mid,old,u1,u2", Names(ModelsView.Build(q, [], Unsorted())));
        Assert.Equal("old,mid,new,u1,u2", Names(ModelsView.Build(q with { Reversed = true }, [], Unsorted())));
    }

    // ----- Visit cache (Back from Model detail, and a page that has left) -----

    [Fact]
    public async Task A_cancelled_search_is_not_reused_on_the_next_visit_and_a_finished_one_is()
    {
        var cache = new ModelsVisitCache();
        using var fake = new FakeEngine();
        using var runner = fake.Runner();
        var client = new LlmFitClient(runner);

        var first = cache.Begin("engine-a");
        fake.Scenario(new { steps = new object[] { new { hang = true } }, exit = 0 });
        using (var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(600)))
        {
            var cancelled = await ModelsLoader.SearchAsync(client, "qwen", GlobalOptions.None, cts.Token);
            Assert.Equal(ModelsOutcome.Cancelled, cancelled.Outcome);
            Assert.False(cache.StoreHits(first, "qwen", cancelled));
        }
        cache.End(first);

        // Back: nothing kept, so the page runs llmfit search again.
        var second = cache.Begin("engine-a");
        Assert.Null(cache.HitsMatching("qwen"));
        fake.Scenario(new { steps = new object[] { new { out_file = Real("search-qwen.json") } }, exit = 0 });
        var ready = await ModelsLoader.SearchAsync(client, "qwen", GlobalOptions.None, default);
        Assert.True(cache.StoreHits(second, "qwen", ready));
        cache.End(second);

        // Back again: the finished hits are reused, for the same words only.
        cache.Begin("engine-a");
        Assert.Same(ready, cache.HitsMatching(" qwen "));
        Assert.Null(cache.HitsMatching("llama"));
    }

    [Fact]
    public async Task A_departed_visit_cannot_write_into_a_later_visit()
    {
        var cache = new ModelsVisitCache();
        using var fake = new FakeEngine();
        fake.Scenario(new { steps = new object[] { new { sleep_ms = 800 }, new { out_file = Real("fit-n5.json") } }, exit = 0 });
        using var runner = fake.Runner();

        var old = cache.Begin("engine-a");
        var pending = ModelsLoader.FitAsync(new LlmFitClient(runner), ModelsQuery.Default, GlobalOptions.None, default);
        cache.End(old);
        // The user comes back after changing the engine in Settings.
        var current = cache.Begin("engine-b");
        var late = await pending;
        Assert.True(late.IsReady);

        Assert.False(cache.StoreTable(old, ModelsQuery.Default, late));
        Assert.False(cache.StoreRawParams(old, RawParams.From(Array.Empty<CatalogModel>())));
        Assert.Null(cache.TableMatching(ModelsQuery.Default));
        Assert.Null(cache.RawParams);
        Assert.True(cache.IsActive(current));
        Assert.False(cache.IsActive(old));
    }

    [Fact]
    public void A_new_engine_forgets_every_result()
    {
        var cache = new ModelsVisitCache();
        var v = cache.Begin("engine-a");
        var load = new ModelsLoad { Outcome = ModelsOutcome.Ready, Rows = [] };
        Assert.True(cache.StoreTable(v, ModelsQuery.Default, load));
        Assert.True(cache.StorePicks(v, PicksQuery.Default, new PicksLoad { Load = load }));
        cache.End(v);
        cache.Begin("engine-a");
        Assert.NotNull(cache.TableMatching(ModelsQuery.Default));
        cache.Begin("engine-b");
        Assert.Null(cache.TableMatching(ModelsQuery.Default));
        Assert.Null(cache.PicksMatching(PicksQuery.Default));
    }

    // ----- Picker options and the no-provider state -----

    [Fact]
    public void Only_an_unrestricted_fit_supplies_the_picker_options()
    {
        Assert.True(ModelsQuery.Default.IsUnrestrictedFit);
        Assert.True((ModelsQuery.Default with { Sort = "tps", ShowIncompatible = true, Reversed = true }).IsUnrestrictedFit);
        Assert.False((ModelsQuery.Default with { Limit = 1 }).IsUnrestrictedFit);
        Assert.False((ModelsQuery.Default with { ToolUse = true }).IsUnrestrictedFit);
        Assert.False((ModelsQuery.Default with { Providers = ["Qwen"] }).IsUnrestrictedFit);
        Assert.False((ModelsQuery.Default with { Filters = new ModelsFilters { Fit = FitFilter.Perfect } }).IsUnrestrictedFit);
        Assert.False((ModelsQuery.Default with { Source = ModelsSource.Catalogue }).IsUnrestrictedFit);
    }

    [Fact]
    public void No_providers_never_runs_fit_and_the_next_query_is_compared_with_the_rows_on_screen()
    {
        var one = ModelsQuery.Default with { Providers = ["Qwen"] };
        var none = ModelsQuery.Default with { Providers = [] };
        // One provider applied, then none: no llmfit call (it would be an unrestricted fit).
        Assert.False(none.NeedsNewCall(one));
        Assert.False(none.NeedsNewCall(ModelsQuery.Default));
        Assert.False(none.NeedsNewCall(null));
        // Back to the provider behind the rows on screen: still no call. Another provider: a call.
        Assert.False(one.NeedsNewCall(one));
        Assert.True((ModelsQuery.Default with { Providers = ["meta-llama"] }).NeedsNewCall(one));
        Assert.True(ModelsQuery.Default.NeedsNewCall(one));
        // The catalogue has no providers flag, so an empty selection there still lists.
        Assert.True((none with { Source = ModelsSource.Catalogue }).NeedsNewCall(one));
    }

    // ----- Top picks section -----

    [Fact]
    public void The_top_picks_section_shows_only_for_picks_data_that_is_not_an_engine_problem()
    {
        static PicksLoad? Picks(string json)
        {
            using var doc = JsonDocument.Parse(json);
            return ModelsStateData.Parse(doc.RootElement.Clone()).Picks;
        }
        Assert.False(PicksLoad.ShowsSection(Picks("""{"fit":{"models":[]}}""")));
        Assert.True(PicksLoad.ShowsSection(Picks("""{"fit":{"models":[]},"picksOutcome":"ready"}""")));
        Assert.False(PicksLoad.ShowsSection(new PicksLoad { Load = new ModelsLoad { Outcome = ModelsOutcome.NoEngine, Rows = [] } }));
        Assert.True(PicksLoad.ShowsSection(new PicksLoad { Load = new ModelsLoad { Outcome = ModelsOutcome.Cancelled, Rows = [] } }));
        Assert.True(PicksLoad.ShowsSection(PicksLoad.Loading));
    }

    // ----- Gate 4: Catalogue order equals llmfit's own list table -----

    [RealEngineTheory]
    [InlineData("date")]
    [InlineData("params")]
    [InlineData("ctx")]
    [InlineData("mem")]
    public async Task Catalogue_order_equals_llmfits_list_table(string sort)
    {
        var exe = ModelsParityTests.FindRealEngine()!;
        using var runner = new LlmFitRunner(exe, TimeSpan.FromMinutes(3));
        var q = ModelsQuery.Default with { Source = ModelsSource.Catalogue, Sort = sort };
        var load = await ModelsLoader.CatalogueAsync(new LlmFitClient(runner), q, GlobalOptions.None, default);
        Assert.True(load.IsReady, load.Message);
        var app = ModelsView.Build(q, load.Rows, null).Rows.Select(r => r.Name).ToList();

        var text = await TextAsync(exe, "--no-dashboard", "list", "--sort", sort);
        var cli = text.Split('\n').Select(l => l.TrimEnd('\r'))
            .Where(l => l.StartsWith('│'))
            .Select(l => l.Split('│')[2].Trim())
            .Skip(1) // the header row
            .ToList();
        Assert.True(cli.Count > 100, "llmfit list prints the whole catalogue");
        Assert.Equal(cli, app);
    }

    private static async Task<string> TextAsync(string exe, params string[] args)
    {
        var psi = new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["NO_COLOR"] = "1";
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();
        Assert.True(p.ExitCode == 0, await stderr);
        return Ansi().Replace(await stdout, "");
    }

    [GeneratedRegex("\u001b\\[[0-9;]*m")]
    private static partial Regex Ansi();
}

public sealed class RealEngineTheoryAttribute : TheoryAttribute
{
    public RealEngineTheoryAttribute()
    {
        if (ModelsParityTests.FindRealEngine() is null)
            Skip = $"No real llmfit engine on this machine (set {EngineLocator.OverrideVariable}, or put llmfit.exe in engine\\ or build it), so gate 4 did not run.";
    }
}
