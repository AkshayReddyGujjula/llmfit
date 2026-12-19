using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Models;
using LlmFitWindows.Core.Wire;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.Models;

/// <summary>A download that finished makes the Installed marks read before it old. In the process collection because the
/// revision is shared by the whole run and the download tests move it.</summary>
[Collection(ProcessCollection.Name)]
public sealed class InstalledAfterDownloadTests
{
    private static object FitAnswer(bool installed) => new
    {
        steps = new object[]
        {
            new { @out = $$"""{"models":[{"name":"m/new","provider":"m","fit_level":"Good","installed":{{(installed ? "true" : "false")}}},{"name":"m/other","provider":"m","fit_level":"Good","installed":false}]}""" },
        },
    };

    [Fact]
    public async Task The_next_visit_asks_again_after_a_download_and_only_then()
    {
        using var fake = new FakeEngine();
        using var runner = fake.Runner();
        var client = new LlmFitClient(runner);
        var cache = new ModelsVisitCache();
        var names = new InstalledNames();

        fake.Scenario(FitAnswer(installed: false));
        var before = await ModelsLoader.FitAsync(client, ModelsQuery.Default, null, default);
        Assert.True(before.IsReady, before.Message);
        var visit = cache.Begin("x");
        cache.StoreTable(visit, ModelsQuery.Default, before);
        cache.StorePicks(visit, PicksQuery.Default, PicksFromFit.Read(PicksQuery.Default, before));
        names.Take(before.Facts!, before.InstalledAt!.Value, everyModel: true);

        (bool, bool) Next() => ModelsCallRules.ToRead(cache.TableMatching(ModelsQuery.Default), cache.PicksMatching(PicksQuery.Default));
        Assert.Equal((false, false), Next());
        Assert.False(names.Has("m/new"));
        Assert.False(names.NeedsAsking("m/new"));

        InstalledRevision.Advance();
        Assert.Equal((true, true), Next());
        Assert.NotNull(cache.TableMatching(ModelsQuery.Default)); // the old rows can stay on screen meanwhile
        Assert.Null(names.Has("m/new")); // the old set no longer says "not installed"
        Assert.True(names.NeedsAsking("m/new"));

        fake.Scenario(FitAnswer(installed: true));
        var after = await ModelsLoader.FitAsync(client, ModelsQuery.Default, null, default);
        cache.StoreTable(visit, ModelsQuery.Default, after);
        cache.StorePicks(visit, PicksQuery.Default, PicksFromFit.Read(PicksQuery.Default, after));
        names.Take(after.Facts!, after.InstalledAt!.Value, everyModel: true);
        Assert.Equal((false, false), Next());
        Assert.True(names.Has("m/new"));
        Assert.False(names.Has("m/other"));
        Assert.False(names.NeedsAsking("m/other"));
    }

    [Fact]
    public async Task A_call_that_was_running_when_the_download_ended_is_asked_again()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { log = fake.LogFile, steps = new object[] { new { sleep_ms = 1500 }, new { @out = """{"models":[{"name":"m/new","fit_level":"Good","installed":false}]}""" } } });
        using var runner = fake.Runner();
        var running = ModelsLoader.FitAsync(new LlmFitClient(runner), ModelsQuery.Default, null, default);
        await Engine.LlmFitRunnerTests.WaitForAsync(() => fake.LoggedPids("PID").Count > 0);
        InstalledRevision.Advance();
        var load = await running;
        Assert.True(load.IsReady, load.Message);
        Assert.True(load.IsBeforeDownload);
        Assert.Equal((true, false), ModelsCallRules.ToRead(load, new PicksLoad { Load = load with { InstalledAt = InstalledRevision.Current } }));
        // A list has no Installed marks, so a download never makes it old.
        Assert.False((load with { InstalledAt = null }).IsBeforeDownload);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task One_more_download_during_the_question_takes_back_only_a_not_installed(bool installed)
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { log = fake.LogFile, steps = new object[] { new { sleep_ms = 1500 }, new { @out = $$"""{"models":[{"name":"m/new","provider":"m","fit_level":"Good","installed":{{(installed ? "true" : "false")}}}]}""" } } });
        using var runner = fake.Runner();
        var asked = ModelsLoader.InstalledAsync(new LlmFitClient(runner), "m/new", "m", null, default);
        await Engine.LlmFitRunnerTests.WaitForAsync(() => fake.LoggedPids("PID").Count > 0);
        InstalledRevision.Advance();
        Assert.Equal(installed ? true : null, (await asked)?.Installed);
    }

    [Fact]
    public async Task A_model_page_opened_after_the_download_gets_llmfits_own_answer()
    {
        var names = new InstalledNames();
        var old = TableFacts.From([ModelRowView.FromFit(new FitModel { Name = "m/new", Installed = false }), ModelRowView.FromFit(new FitModel { Name = "m/had", Installed = true })]);
        names.Take(old, InstalledRevision.Current, everyModel: true);
        var before = InstalledRevision.Current;
        InstalledRevision.Advance();
        Assert.True(names.Has("m/had")); // a download takes nothing away
        Assert.False(names.NeedsAsking("m/had"));

        using var fake = new FakeEngine();
        fake.Scenario(FitAnswer(installed: true));
        using var runner = fake.Runner();
        var answer = await ModelsLoader.InstalledAsync(new LlmFitClient(runner), "m/new", "m", null, default);
        Assert.Equal((true, InstalledRevision.Current), answer);
        names.Take("m/new", answer!.Value.Installed, answer.Value.At);
        names.Take("m/other", false, answer.Value.At);
        Assert.True(names.Has("m/new"));
        Assert.False(names.Has("m/other")); // asked once, not on every visit

        names.Take(old, before, everyModel: true); // a table that started before the download comes in late
        Assert.True(names.Has("m/new"));
    }
}
