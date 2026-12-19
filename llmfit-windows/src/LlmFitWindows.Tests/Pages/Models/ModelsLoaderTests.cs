using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Models;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.Models;

/// <summary>The Models page's llmfit calls against the fake llmfit: every empty and error state the page shows.</summary>
[Collection(ProcessCollection.Name)]
public sealed class ModelsLoaderTests
{
    private static string Real(string name) => Path.Combine(TestPaths.RealFixtures, name);

    private static async Task<ModelsLoad> Fit(object scenario, ModelsQuery? q = null, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        using var fake = new FakeEngine();
        fake.Scenario(scenario);
        using var runner = fake.Runner(timeout);
        return await ModelsLoader.FitAsync(new LlmFitClient(runner), q ?? ModelsQuery.Default, GlobalOptions.None, ct);
    }

    [Fact]
    public async Task Fit_supplies_the_pc_line_without_a_parallel_system_call()
    {
        var cache = new ModelsVisitCache();
        var visit = cache.Begin("engine");
        Assert.False(cache.NeedsSystem(visit, ModelsQuery.Default, hasReading: false, alreadyRequested: false));
        var fit = await Fit(new { steps = new object[] { new { out_file = Real("fit-n5.json") } } });
        Assert.NotNull(fit.System);
        Assert.False(cache.NeedsSystem(visit, null, fit.System is not null, alreadyRequested: false));
    }

    [Theory]
    [InlineData(ModelsOutcome.NoEngine)]
    [InlineData(ModelsOutcome.EngineBroken)]
    [InlineData(ModelsOutcome.EngineTooOld)]
    public void No_system_call_after_the_engine_could_not_run(ModelsOutcome outcome)
    {
        var cache = new ModelsVisitCache();
        var visit = cache.Begin("engine");
        Assert.False(cache.NeedsSystem(visit, null, hasReading: false, alreadyRequested: false, outcome));
        // A catalogue table that is loading now still gets its one hardware call.
        Assert.True(cache.NeedsSystem(visit, ModelsQuery.Default with { Source = ModelsSource.Catalogue },
            hasReading: false, alreadyRequested: false, ModelsOutcome.Loading));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Failed_fit_falls_back_to_one_system_call_and_a_stopped_one_does_not(bool stop)
    {
        using var fake = new FakeEngine();
        fake.Scenario(new
        {
            by_command = new
            {
                fit = new { log = fake.LogFile, steps = stop ? new object[] { new { hang = true } } : [], exit = 2 },
                system = new { steps = new object[] { new { out_file = Real("system.json") } } },
            },
        });
        using var runner = fake.Runner();
        var client = new LlmFitClient(runner);
        var cache = new ModelsVisitCache();
        var visit = cache.Begin("engine");
        using var cts = new CancellationTokenSource();
        var task = ModelsLoader.FitAsync(client, ModelsQuery.Default, GlobalOptions.None, cts.Token);
        if (stop)
        {
            await Engine.LlmFitRunnerTests.WaitForAsync(() => fake.LoggedPids("PID").Count > 0);
            cts.Cancel();
        }
        var fit = await task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(stop ? ModelsOutcome.Cancelled : ModelsOutcome.Failed, fit.Outcome);
        // Stop means stop: it never starts another llmfit call.
        Assert.Equal(!stop, cache.NeedsSystem(visit, null, fit.System is not null, alreadyRequested: false, fit.Outcome));
        Assert.NotNull(await ModelsLoader.SystemAsync(client, GlobalOptions.None, default));
        Assert.False(cache.NeedsSystem(visit, null, hasReading: false, alreadyRequested: true, fit.Outcome));
    }

    [Fact]
    public async Task Leaving_during_system_cancels_it_and_back_can_use_fit()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { log = fake.LogFile, steps = new object[] { new { hang = true } } });
        using var runner = fake.Runner();
        var client = new LlmFitClient(runner);
        var cache = new ModelsVisitCache();
        var first = cache.Begin("engine");
        var fit = ModelsQuery.Default;
        Assert.True(cache.NeedsSystem(first, fit with { Source = ModelsSource.Catalogue }, false, false));
        Assert.True(cache.NeedsSystem(first, fit with { Providers = [] }, false, false));
        using var cts = new CancellationTokenSource();
        var pending = ModelsLoader.SystemAsync(client, GlobalOptions.None, cts.Token);
        await Engine.LlmFitRunnerTests.WaitForAsync(() => fake.LoggedPids("PID").Count > 0);
        cts.Cancel();
        cache.End(first);
        var back = cache.Begin("engine");
        Assert.Null(await pending.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.True(FakeEngine.WaitGone(Assert.Single(fake.LoggedPids("PID")), TimeSpan.FromSeconds(5)));
        Assert.False(cache.NeedsSystem(first, null, false, false));
        Assert.False(cache.NeedsSystem(back, fit, false, false));
        fake.Scenario(new { steps = new object[] { new { out_file = Real("fit-n5.json") } } });
        var load = await ModelsLoader.FitAsync(client, fit, GlobalOptions.None, default);
        Assert.True(cache.StoreTable(back, fit, load));
        Assert.NotNull(load.System);
        Assert.False(cache.NeedsSystem(back, null, load.System is not null, false));
    }

    [Fact]
    public async Task Fit_rows_load_in_llmfits_order()
    {
        var load = await Fit(new { steps = new object[] { new { out_file = Real("fit-n5.json") } }, exit = 0 });
        Assert.Equal(ModelsOutcome.Ready, load.Outcome);
        Assert.Equal(5, load.Rows.Count);
        Assert.NotNull(load.System);
        Assert.Equal("divagr1925/Qwen3.5-4B-Qwenputer-Filesystem", load.Rows[0].Name);
    }

    [Fact]
    public async Task No_engine_is_its_own_state()
    {
        using var runner = new LlmFitRunner(Path.Combine(TestPaths.Scratch, "no-such-folder", "llmfit.exe"));
        var load = await ModelsLoader.FitAsync(new LlmFitClient(runner), ModelsQuery.Default, GlobalOptions.None, default);
        Assert.Equal(ModelsOutcome.NoEngine, load.Outcome);
        Assert.Contains("not found", load.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_crash_is_its_own_state_with_llmfits_words()
    {
        var load = await Fit(new { steps = new object[] { new { err = "thread 'main' panicked at src/fit.rs:1:1:\nboom\n" } }, exit = 101 });
        Assert.Equal(ModelsOutcome.Crashed, load.Outcome);
        Assert.Contains("panicked", load.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Bad_json_is_its_own_state()
    {
        var load = await Fit(new { steps = new object[] { new { rubbish_bytes = 4000 } }, exit = 0 });
        Assert.Equal(ModelsOutcome.BadOutput, load.Outcome);
        Assert.NotEmpty(load.Message);
    }

    [Fact]
    public async Task A_cut_off_document_is_bad_output()
    {
        var load = await Fit(new { steps = new object[] { new { half_file = Real("fit-n5.json") } }, exit = 0 });
        Assert.Equal(ModelsOutcome.BadOutput, load.Outcome);
    }

    [Fact]
    public async Task An_llmfit_error_shows_llmfits_message()
    {
        var load = await Fit(new { steps = new object[] { new { err = "Error: invalid value 'zzz' for '--sort <SORT>'\n" } }, exit = 2 });
        Assert.Equal(ModelsOutcome.Failed, load.Outcome);
        Assert.Contains("invalid value", load.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Nothing_fits_is_ready_with_no_rows()
    {
        var load = await Fit(new { steps = new object[] { new { @out = "{\"system\":{\"total_ram_gb\":8.0},\"models\":[]}" } }, exit = 0 });
        Assert.Equal(ModelsOutcome.Ready, load.Outcome);
        var view = ModelsView.Build(ModelsQuery.Default, load.Rows, null);
        Assert.Equal(ModelsEmpty.NothingFits, view.Empty);
        Assert.Equal("No compatible models found for your system.", view.EmptyTitle);
    }

    [Fact]
    public async Task Cancel_stops_llmfit_and_says_so()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(600));
        var load = await Fit(new { steps = new object[] { new { hang = true } }, exit = 0 }, ct: cts.Token);
        Assert.Equal(ModelsOutcome.Cancelled, load.Outcome);
    }

    [Fact]
    public async Task A_timeout_is_its_own_state_with_the_runners_sentence()
    {
        var load = await Fit(new { steps = new object[] { new { hang = true } }, exit = 0 }, timeout: TimeSpan.FromSeconds(1));
        Assert.Equal(ModelsOutcome.TimedOut, load.Outcome);
        Assert.Contains("did not finish", load.Message, StringComparison.Ordinal);
        Assert.Equal("llmfit did not finish in time.", ModelsLoad.Title(load.Outcome));
    }

    [Fact]
    public async Task An_engine_file_that_will_not_start_is_not_called_missing()
    {
        var dir = Path.Combine(TestPaths.Scratch, "models-empty-engine-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var exe = Path.Combine(dir, "llmfit.exe");
        File.WriteAllBytes(exe, []);
        try
        {
            using var runner = new LlmFitRunner(exe);
            var load = await ModelsLoader.FitAsync(new LlmFitClient(runner), ModelsQuery.Default, GlobalOptions.None, default);
            Assert.Equal(ModelsOutcome.EngineBroken, load.Outcome);
            Assert.Equal("The llmfit engine could not be started.", ModelsLoad.Title(load.Outcome));
            Assert.DoesNotContain("missing", ModelsLoad.Title(load.Outcome), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    [Fact]
    public async Task List_gives_the_raw_parameter_counts_and_keeps_no_rows()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { steps = new object[] { new { out_file = Real("list.json") } }, exit = 0 });
        using var runner = fake.Runner();
        var (load, raw) = await ModelsLoader.RawParamsAsync(new LlmFitClient(runner), GlobalOptions.None, default);
        Assert.Equal(ModelsOutcome.Ready, load.Outcome);
        Assert.Empty(load.Rows);
        Assert.NotNull(raw);
        Assert.True(raw!.Count > 0);
    }

    [Fact]
    public async Task Search_with_no_results_gives_the_no_match_state()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { steps = new object[] { new { out_file = Real("search-none.json") } }, exit = 0 });
        using var runner = fake.Runner();
        var hits = await ModelsLoader.SearchAsync(new LlmFitClient(runner), "zzzz", GlobalOptions.None, default);
        Assert.Equal(ModelsOutcome.Ready, hits.Outcome);
        Assert.Empty(hits.Rows);
        var fit = ModelsLoad.FitRows(Core.Wire.LlmFitParsers.ParseBytes(Core.Wire.LlmFitParsers.Fit, File.ReadAllBytes(Real("fit-n5.json"))));
        var view = ModelsView.Build(ModelsQuery.Default with { Search = "zzzz" }, fit, hits.Rows);
        Assert.Equal(ModelsEmpty.NoSearchMatch, view.Empty);
        Assert.Equal("No models found matching 'zzzz'", view.EmptyTitle);
    }

    [Fact]
    public async Task A_cancelled_search_is_not_a_result_to_keep()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { steps = new object[] { new { hang = true } }, exit = 0 });
        using var runner = fake.Runner();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(600));
        var hits = await ModelsLoader.SearchAsync(new LlmFitClient(runner), "mlx", GlobalOptions.None, cts.Token);
        Assert.Equal(ModelsOutcome.Cancelled, hits.Outcome);
        // The page keeps a search, table or picks load for its next visit only when it is Ready: Back runs it again.
        var cache = new ModelsVisitCache();
        var visit = cache.Begin("engine");
        Assert.False(cache.StoreHits(visit, "mlx", hits));
        cache.End(visit);
        cache.Begin("engine");
        Assert.Null(cache.HitsMatching("mlx"));
    }

    [Fact]
    public async Task Search_and_list_and_recommend_read_their_fixtures()
    {
        using var fake = new FakeEngine();
        var client = new LlmFitClient(fake.Runner());
        fake.Scenario(new { steps = new object[] { new { out_file = Real("search-qwen.json") } }, exit = 0 });
        var hits = await ModelsLoader.SearchAsync(client, "qwen", GlobalOptions.None, default);
        Assert.Equal(55, hits.Rows.Count);
        Assert.All(hits.Rows, r => Assert.False(r.HasFit));

        fake.Scenario(new { steps = new object[] { new { out_file = Real("list.json") } }, exit = 0 });
        var list = await ModelsLoader.CatalogueAsync(client, ModelsQuery.Default with { Source = ModelsSource.Catalogue }, GlobalOptions.None, default);
        Assert.Equal(20, list.Rows.Count);

        fake.Scenario(new { steps = new object[] { new { out_file = Real("recommend-coding.json") } }, exit = 0 });
        var picks = await ModelsLoader.PicksAsync(client, new PicksQuery { UseCase = "coding" }, GlobalOptions.None, default);
        Assert.True(picks.Load.IsReady);
        Assert.Equal(3, picks.Load.Rows.Count);
        ((IDisposable)client.Runner).Dispose();
    }

    [Fact]
    public async Task The_fake_sees_llmfits_own_flags()
    {
        using var fake = new FakeEngine();
        var log = Path.Combine(fake.Dir, "args.txt");
        fake.Scenario(new { log, steps = new object[] { new { out_file = Real("fit-n5.json") } }, exit = 0 });
        using var runner = fake.Runner();
        var q = ModelsQuery.Default with { Filters = new ModelsFilters { Fit = FitFilter.Perfect }, Sort = "tps", Providers = ["Qwen"], Limit = 50 };
        await ModelsLoader.FitAsync(new LlmFitClient(runner), q, GlobalOptions.None, default);
        var args = File.ReadAllLines(log).First(l => l.StartsWith("ARGS ", StringComparison.Ordinal));
        Assert.Contains("--perfect", args, StringComparison.Ordinal);
        Assert.Contains("--no-dashboard", args, StringComparison.Ordinal);
        Assert.Contains("--json", args, StringComparison.Ordinal);
        Assert.Contains("tps", args, StringComparison.Ordinal);
        Assert.Contains("Qwen", args, StringComparison.Ordinal);
    }
}
