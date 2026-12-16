using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState;
using LlmFitWindows.Core.ViewState.Benchmark;
using LlmFitWindows.Core.ViewState.Compare;
using LlmFitWindows.Core.ViewState.Models;
using LlmFitWindows.Core.ViewState.ModelDetail;
using LlmFitWindows.Core.ViewState.Plan;
using LlmFitWindows.Core.ViewState.ThisPc;
using LlmFitWindows.Core.Wire;
using LlmFitWindows.Tests.TestSupport;
using SortKey = LlmFitWindows.Core.ViewState.Models.SortKey;

namespace LlmFitWindows.Tests.Contract;

/// <summary>
/// Engine answers that changed in strange ways: every field of every real JSON answer is set to null, left out, set
/// to the wrong type, emptied, made negative, made very large or given "NaN" as text. Each changed answer goes
/// through the real parser and the view states of every page that reads it. A test fails on an exception that
/// escapes into a view state, a hang, or a false or senseless sentence on a page.
/// </summary>
public sealed class EngineMutationTests
{
    private static LlmFitResult<T> Ok<T>(T value) => new() { Status = LlmFitStatus.Ok, Value = value };

    private static string Real(string name) => Path.Combine(TestPaths.RealFixtures, name);

    private static void Finish(MutationReport report, string kind)
    {
        var path = report.WriteReport();
        Assert.True(report.Faults.Count == 0, report.FailureMessage(path));
    }

    [Fact]
    public void CultureSwitch_IsAppliedToTheTestRun()
    {
        var name = Environment.GetEnvironmentVariable("LLMFIT_TEST_CULTURE");
        if (string.IsNullOrWhiteSpace(name)) return;
        Assert.Equal(name.Trim(), CultureInfo.CurrentCulture.Name);
        Assert.Equal(name.Trim(), CultureInfo.CurrentUICulture.Name);
    }

    // ----- system -----

    [Fact]
    public void System_EveryFieldChanged_AllPagesStayOpenAndTrue()
    {
        var report = new MutationReport("System");
        AnswerMutations.Run(report, Real("system.json"), LlmFitParsers.System, DriveSystem);
        Finish(report, "System");
    }

    internal static void DriveSystem(PageDriver d, SystemDocument doc)
    {
        var result = Ok(doc);
        d.Try("ThisPc", () => new object?[]
        {
            ThisPcViewStateBuilder.FromSystemResult(result),
            ThisPcViewStateBuilder.BuildSystem(doc),
            ThisPcViewStateBuilder.BuildProfiles(
                Ok(new HardwareListDocument { Profiles = [], Errors = [] }),
                Ok(new HardwarePathDocument { Path = "C:\\profiles", Exists = true })),
            ThisPcViewStateBuilder.BuildDoctor(Ok(new DoctorReport("# llmfit doctor report"))),
        });
        d.Try("HomeStrip", () => new object?[]
        {
            doc.System is null ? null : ThisPcLine.From(doc.System),
            FitBarView.From(null, null, fitRunning: false),
            FitBarView.From(null, [], fitRunning: false),
        });
        var fit = new FitDocument { System = doc.System, Models = [new FitModel { Name = "m" }] };
        d.Try("Models", () =>
        {
            var rows = ModelsLoad.FitRows(fit);
            return new object?[]
            {
                ModelsView.Build(ModelsQuery.Default, rows, null),
                FitBarView.From(FitSummary.From(rows), rows, false),
                TableFacts.From(rows),
            };
        });
        d.Try("ModelDetail", () => ModelDetailViewStateBuilder.FromDocument("m", fit));
        d.Try("Plan", () => WhatIfViewBuilder.FromDocument(fit, WhatIfInput.None));
    }

    // ----- fit, info, recommend -----

    [Fact]
    public void System_UnifiedMemoryWithoutVram_AllPagesStayOpenAndTrue()
    {
        var report = new MutationReport("SystemUnifiedNoVram");
        var node = JsonNode.Parse(File.ReadAllBytes(Real("system.json")))!.AsObject();
        var system = node["system"]!.AsObject();
        system["gpu_vram_gb"] = null;
        system["gpus"]!.AsArray()[0]!.AsObject()["vram_gb"] = null;
        var bytes = Encoding.UTF8.GetBytes(node.ToJsonString());
        AnswerMutations.CheckOne(report, "unified memory with no VRAM figure", bytes, LlmFitParsers.System, DriveSystem);
        Finish(report, "SystemUnifiedNoVram");
    }

    [Fact]
    public void Fit_EveryFieldChanged_AllPagesStayOpenAndTrue()
    {
        var report = new MutationReport("Fit");
        AnswerMutations.Run(report, Real("fit-n5.json"), LlmFitParsers.Fit, DriveFit);
        Finish(report, "Fit");
    }

    [Fact]
    public void FitCodes_EveryFieldChanged_AllPagesStayOpenAndTrue()
    {
        var report = new MutationReport("FitCodes");
        AnswerMutations.Run(report, Real("fit-n5-codes.json"), LlmFitParsers.Fit, DriveFit);
        Finish(report, "FitCodes");
    }

    [Fact]
    public void Info_EveryFieldChanged_AllPagesStayOpenAndTrue()
    {
        var report = new MutationReport("Info");
        AnswerMutations.Run(report, Real("info.json"), LlmFitParsers.Fit, (d, doc) =>
        {
            DriveFit(d, doc);
            d.Try("ModelDetailInfo", () => ModelDetailViewStateBuilder.FromResult("Qwen/Qwen2.5-7B-Instruct", Ok(doc)));
            d.Try("ModelDetailInfoName", () => ModelDetailViewStateBuilder.FromResult(doc.Models?.FirstOrDefault()?.Name ?? "m", Ok(doc)));
        });
        Finish(report, "Info");
    }

    [Fact]
    public void Recommend_EveryFieldChanged_AllPagesStayOpenAndTrue()
    {
        var report = new MutationReport("Recommend");
        AnswerMutations.Run(report, Real("recommend.json"), LlmFitParsers.Fit, (d, doc) =>
        {
            DriveFit(d, doc);
            d.Try("PicksProviders", () => PicksFromFit.KeepProviders(doc, PicksQuery.Default with { Providers = new[] { "Meta" } }));
        });
        Finish(report, "Recommend");
    }

    internal static void DriveFit(PageDriver d, FitDocument doc)
    {
        var result = Ok(doc);
        d.Try("Models", () =>
        {
            var load = ModelsLoad.From(result, ModelsLoad.FitRows, x => x.System);
            var rows = load.Rows;
            var raw = RawParams.From(rows);
            var views = new List<object?>
            {
                load with { Facts = TableFacts.From(rows) },
                ModelsView.Build(ModelsQuery.Default, rows, null),
                FitBarView.From(FitSummary.From(rows), rows, false),
                FitBarView.From(null, rows, false),
                FitBarView.From(null, [], false),
                KnownMakers.From(load),
                raw,
            };
            // Build every order and filter to catch an exception there; scan the default view's text only.
            _ = ModelsView.Build(ModelsQuery.Default with { ShowIncompatible = true }, rows, null);
            _ = ModelsView.Build(ModelsQuery.Default with { InstalledFirst = true }, rows, null);
            _ = ModelsView.Build(ModelsQuery.Default with { Providers = [] }, rows, null);
            _ = ModelsView.Build(ModelsQuery.Default with { Search = "qwen" }, rows, rows.Take(1).ToList());
            _ = ModelsView.Build(ModelsQuery.Default with { Search = "zzz" }, rows, []);
            foreach (var key in SortKey.All)
            {
                _ = ModelsView.Build(ModelsQuery.Default with { Sort = key.Value }, rows, null);
                _ = ModelsView.Build(ModelsQuery.Default with { Sort = key.Value, Reversed = true }, rows, null);
                _ = ModelsView.Build(ModelsQuery.Default with { Sort = key.Value, Reversed = true }, rows, null, raw);
            }
            foreach (var fit in new[] { FitFilter.All, FitFilter.Runnable, FitFilter.Perfect, FitFilter.Good, FitFilter.Marginal, FitFilter.TooTight })
                _ = ModelsView.Build(ModelsQuery.Default with { Filters = ModelsFilters.None with { Fit = fit } }, rows, null);
            foreach (var availability in new[] { AvailabilityFilter.All, AvailabilityFilter.HasGguf, AvailabilityFilter.Installed })
                _ = ModelsView.Build(ModelsQuery.Default with { Filters = ModelsFilters.None with { Availability = availability } }, rows, null);
            foreach (var tp in new[] { TpFilter.All, TpFilter.Tp2, TpFilter.Tp3, TpFilter.Tp4 })
                _ = ModelsView.Build(ModelsQuery.Default with { Filters = ModelsFilters.None with { Tp = tp } }, rows, null);
            return views;
        });
        d.Try("Picks", () =>
        {
            var picks = PicksLoad.From(result);
            return new object?[]
            {
                picks,
                picks.Load.Rows.Select(PickCardView.From).ToList(),
                PicksFromFit.Read(PicksQuery.Default, picks.Load),
                PicksFromFit.Read(PicksQuery.Default with { UseCase = "Chat" }, picks.Load),
            };
        });
        d.Try("ModelDetail", () => new object?[]
        {
            ModelDetailViewStateBuilder.FromResult("requested", result),
            ModelDetailViewStateBuilder.FromDocument("requested", doc),
        });
        d.Try("ModelDetailEach", () => (doc.Models ?? []).Where(m => m is not null)
            .Select(m => ModelDetailViewStateBuilder.BuildModel(m!)).ToList());
        d.Try("Plan", () => WhatIfViewBuilder.FromDocument(doc, WhatIfInput.None));
    }

    // ----- list and search (the catalogue) -----

    [Fact]
    public void List_EveryFieldChanged_AllPagesStayOpenAndTrue()
    {
        var report = new MutationReport("List");
        AnswerMutations.Run(report, Real("list.json"), LlmFitParsers.Catalog, DriveCatalog);
        Finish(report, "List");
    }

    [Fact]
    public void Search_EveryFieldChanged_AllPagesStayOpenAndTrue()
    {
        var report = new MutationReport("Search");
        AnswerMutations.Run(report, Real("search-qwen.json"), LlmFitParsers.Catalog, DriveCatalog);
        Finish(report, "Search");
    }

    internal static void DriveCatalog(PageDriver d, IReadOnlyList<CatalogModel> rows)
    {
        var result = Ok(rows);
        d.Try("Models", () =>
        {
            var load = ModelsLoad.From(result, ModelsLoad.CatalogRows);
            var raw = RawParams.From(rows);
            var views = new List<object?>
            {
                load,
                raw,
                ModelsView.Build(ModelsQuery.Default with { Source = ModelsSource.Catalogue }, load.Rows, null),
                TableFacts.From(load.Rows),
            };
            _ = ModelsView.Build(ModelsQuery.Default with { Source = ModelsSource.Catalogue, Search = "qwen" }, load.Rows, load.Rows);
            _ = ModelsView.Build(ModelsQuery.Default with { Source = ModelsSource.Catalogue, Search = "zzz" }, load.Rows, []);
            foreach (var key in SortKey.All)
            {
                _ = ModelsView.Build(ModelsQuery.Default with { Source = ModelsSource.Catalogue, Sort = key.Value }, load.Rows, null);
                _ = ModelsView.Build(ModelsQuery.Default with { Source = ModelsSource.Catalogue, Sort = key.Value, Reversed = true }, load.Rows, null, raw);
            }
            return views;
        });
        d.Try("Compare", () => new object?[]
        {
            ModelPicker.FromCatalog("qwen", rows),
            ModelPicker.FromResult("qwen", result),
            ModelPicker.FromCatalog("q", rows, new HashSet<string>(StringComparer.Ordinal) { rows.FirstOrDefault()?.Name ?? "" }),
            ModelPicker.FromCatalog("q", rows, new HashSet<string>(StringComparer.Ordinal)),
        });
    }

    // ----- diff -----

    [Fact]
    public void Diff_EveryFieldChanged_AllPagesStayOpenAndTrue()
    {
        var report = new MutationReport("Diff");
        AnswerMutations.Run(report, Real("diff-two.json"), LlmFitParsers.Diff, DriveDiff);
        Finish(report, "Diff");
    }

    [Fact]
    public void DiffHuge_EveryFieldChanged_AllPagesStayOpenAndTrue()
    {
        var report = new MutationReport("DiffHuge");
        AnswerMutations.Run(report, Real("diff-huge.json"), LlmFitParsers.Diff, DriveDiff);
        Finish(report, "DiffHuge");
    }

    internal static void DriveDiff(PageDriver d, DiffDocument doc)
    {
        var result = Ok(doc);
        var named = new CompareRequest { ModelA = "Qwen/Qwen2.5-7B-Instruct", ModelB = "meta-llama/Llama-3.2-1B-Instruct" };
        d.Try("Compare", () =>
        {
            _ = CompareViewStateBuilder.FromResult(result, new CompareRequest { Auto = true, Limit = 3 });
            _ = CompareViewStateBuilder.FromDocument(doc, named);
            return CompareViewStateBuilder.FromResult(result, named);
        });
    }

    // ----- plan, concurrency, storage -----

    [Fact]
    public void Plan_EveryFieldChanged_AllPagesStayOpenAndTrue()
    {
        var report = new MutationReport("Plan");
        AnswerMutations.Run(report, Real("plan.json"), LlmFitParsers.Plan, DrivePlan);
        Finish(report, "Plan");
    }

    [Fact]
    public void PlanTargetTps_EveryFieldChanged_AllPagesStayOpenAndTrue()
    {
        var report = new MutationReport("PlanTargetTps");
        AnswerMutations.Run(report, Real("plan-target-tps.json"), LlmFitParsers.Plan, DrivePlan);
        Finish(report, "PlanTargetTps");
    }

    internal static void DrivePlan(PageDriver d, PlanDocument doc) =>
        d.Try("Plan", () => PlanViewBuilder.FromResult(Ok(doc)));

    [Fact]
    public void Concurrency_EveryFieldChanged_AllPagesStayOpenAndTrue()
    {
        var report = new MutationReport("Concurrency");
        AnswerMutations.Run(report, Real("concurrency.json"), LlmFitParsers.Concurrency, DriveConcurrency);
        Finish(report, "Concurrency");
    }

    [Fact]
    public void ConcurrencyUsers_EveryFieldChanged_AllPagesStayOpenAndTrue()
    {
        var report = new MutationReport("ConcurrencyUsers");
        AnswerMutations.Run(report, Real("concurrency-users.json"), LlmFitParsers.Concurrency, DriveConcurrency);
        Finish(report, "ConcurrencyUsers");
    }

    internal static void DriveConcurrency(PageDriver d, ConcurrencyDocument doc) =>
        d.Try("Plan", () => ConcurrencyViewBuilder.FromResult(Ok(doc)));

    [Fact]
    public void Storage_EveryFieldChanged_AllPagesStayOpenAndTrue()
    {
        var report = new MutationReport("Storage");
        AnswerMutations.Run(report, Real("storage.json"), LlmFitParsers.Storage, DriveStorage);
        Finish(report, "Storage");
    }

    [Fact]
    public void StorageNone_EveryFieldChanged_AllPagesStayOpenAndTrue()
    {
        var report = new MutationReport("StorageNone");
        AnswerMutations.Run(report, Real("storage-none.json"), LlmFitParsers.Storage, DriveStorage);
        Finish(report, "StorageNone");
    }

    internal static void DriveStorage(PageDriver d, StorageDocument doc)
    {
        d.Try("Plan", () => StorageViewBuilder.FromResult(Ok(doc)));
        d.Try("ThisPc", () => ThisPcViewStateBuilder.BuildSystem(new SystemDocument { System = doc.System }));
        d.Try("Models", () => WhatIfViewBuilder.FromDocument(new FitDocument { System = doc.System, Models = [] }, WhatIfInput.None));
    }

    // ----- hardware -----

    [Fact]
    public void HardwareList_EveryFieldChanged_AllPagesStayOpenAndTrue()
    {
        var report = new MutationReport("HardwareList");
        AnswerMutations.Run(report, Real("hardware-list.json"), LlmFitParsers.HardwareList, DriveHardwareList);
        Finish(report, "HardwareList");
    }

    internal static void DriveHardwareList(PageDriver d, HardwareListDocument doc)
    {
        d.Try("ThisPc", () => new object?[]
        {
            ThisPcViewStateBuilder.BuildProfilesFromDocuments(doc, "C:\\profiles", true),
            ThisPcViewStateBuilder.BuildProfiles(Ok(doc), Ok(new HardwarePathDocument { Path = "C:\\profiles", Exists = true }), "C:\\env"),
            ThisPcViewStateBuilder.BuildProfiles(Ok(doc), null, null),
            new HardwareProfilesView { State = ThisPcSectionState.Error, ErrorMessage = "m", Profiles = [], LoadErrors = [] },
        });
    }

    [Fact]
    public void HardwareShow_EveryFieldChanged_AllPagesStayOpenAndTrue()
    {
        var report = new MutationReport("HardwareShow");
        AnswerMutations.Run(report, Real("hardware-show.json"), LlmFitParsers.HardwareShow, DriveHardwareShow);
        Finish(report, "HardwareShow");
    }

    internal static void DriveHardwareShow(PageDriver d, HardwareShowDocument doc)
    {
        d.Try("ThisPc", () => new object?[]
        {
            ThisPcViewStateBuilder.BuildProfileDetailFromDocument(doc),
            ThisPcViewStateBuilder.BuildProfilesFromDocuments(
                new HardwareListDocument { Profiles = [], Errors = [] }, "C:\\profiles", true, null, doc),
        });
    }

    [Fact]
    public void HardwarePath_EveryFieldChanged_AllPagesStayOpenAndTrue()
    {
        var report = new MutationReport("HardwarePath");
        AnswerMutations.Run(report, Real("hardware-path.json"), LlmFitParsers.HardwarePath, DriveHardwarePath);
        Finish(report, "HardwarePath");
    }

    internal static void DriveHardwarePath(PageDriver d, HardwarePathDocument doc) =>
        d.Try("ThisPc", () => ThisPcViewStateBuilder.BuildProfiles(
            Ok(new HardwareListDocument { Profiles = [], Errors = [] }), Ok(doc), "C:\\env"));

    // ----- benchmark (bench --json) -----

    /// <summary>The same checks LongCommandRunner.ReadBench makes on the bench document.</summary>
    internal static readonly OutputParser<BenchDocument> BenchParser = async (stream, ct) =>
    {
        using var reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true,
            4096, leaveOpen: true);
        var text = await reader.ReadToEndAsync(ct).ConfigureAwait(false);
        var doc = JsonSerializer.Deserialize<BenchDocument>(text, LlmFitParsers.Options);
        var empty = doc is { HasContent: true } ? NullRows.Find(doc) : "$";
        if (empty is not null)
            throw new LlmFitFormatException(empty == "$" ? "the benchmark result is empty" : $"the output holds an empty entry at {empty}");
        return doc!;
    };

    [Fact]
    public void Bench_EveryFieldChanged_AllPagesStayOpenAndTrue()
    {
        var report = new MutationReport("Bench");
        AnswerMutations.Run(report, Path.Combine(TestPaths.ModelledFixtures, "bench", "success-llamacpp.stdout.json"),
            BenchParser, DriveBench);
        Finish(report, "Bench");
    }

    [Fact]
    public void BenchOllama_EveryFieldChanged_AllPagesStayOpenAndTrue()
    {
        var report = new MutationReport("BenchOllama");
        AnswerMutations.Run(report, Path.Combine(TestPaths.ModelledFixtures, "bench", "success-ollama.stdout.json"),
            BenchParser, DriveBench);
        Finish(report, "BenchOllama");
    }

    internal static void DriveBench(PageDriver d, BenchDocument doc)
    {
        d.Try("Benchmark", () => new object?[]
        {
            doc,
            BenchmarkSession.Finish(new BenchmarkViewState(), new LongCommandOutcome
            {
                State = LongCommandState.Done,
                ExitCode = 0,
                Bench = doc,
            }),
        });
    }
}
