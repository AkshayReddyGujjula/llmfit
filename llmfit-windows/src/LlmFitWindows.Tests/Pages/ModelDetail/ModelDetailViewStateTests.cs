using System.Text.Json;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.ModelDetail;
using LlmFitWindows.Core.Wire;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.ModelDetail;

[Collection(ProcessCollection.Name)]
public sealed class ModelDetailViewStateTests
{
    [Fact]
    public async Task Real_info_fixture_preserves_every_llmfit_value()
    {
        var path = Path.Combine(TestPaths.RealFixtures, "info.json");
        var doc = await LlmFitParsers.ParseFileAsync(LlmFitParsers.Fit, path);
        var state = ModelDetailViewStateBuilder.FromDocument("Qwen/Qwen2.5-7B-Instruct", doc);

        Assert.Equal(ModelDetailStateKind.Ready, state.Kind);
        Assert.True(state.HasModel);
        var m = state.Model!;
        Assert.Equal("Qwen/Qwen2.5-7B-Instruct", m.Name);
        Assert.Equal("Alibaba", m.Provider);
        Assert.Equal("7.6B", m.ParameterCount);
        Assert.Equal("7.62", m.ParamsBText);
        Assert.Equal("Chat", m.Category);
        Assert.Equal("Instruction following, chat", m.UseCase);
        Assert.Equal("apache-2.0", m.License);
        Assert.Equal("2025-12-09", m.ReleaseDate);
        Assert.Equal("gguf", m.Format);
        Assert.Equal("qwen2.5:7b", m.OllamaName);
        Assert.Equal(FitLevel.Perfect, m.FitLevel);
        Assert.Equal("Perfect", m.FitLabel);
        Assert.Equal(RunMode.Gpu, m.RunMode);
        Assert.Equal("GPU", m.RunModeLabel);
        Assert.Equal(Runtime.LlamaCpp, m.Runtime);
        Assert.Equal("llama.cpp", m.RuntimeLabel);
        Assert.Equal("67.7", m.ScoreText);
        Assert.Equal("81.5", m.QualityScoreText);
        Assert.Equal("28.9", m.SpeedScoreText);
        Assert.Equal("100.0", m.FitScoreText);
        Assert.Equal("100.0", m.ContextScoreText);
        Assert.Equal("8.93", m.MemoryRequiredGbText);
        Assert.Equal("17.98", m.MemoryAvailableGbText);
        Assert.Equal("8.93", m.TotalMemoryGbText);
        Assert.Equal("49.7", m.UtilizationPctText);
        Assert.Equal("8.0", m.DiskSizeGbText);
        Assert.Equal("Q8_0", m.BestQuantText);
        Assert.Equal("Q4_K_M", m.QuantizationText);
        Assert.Equal("32768", m.ContextLengthText);
        Assert.Equal("8192", m.EffectiveContextLengthText);
        Assert.Equal("32768", m.UsableContextText);
        Assert.Equal("11.6", m.EstimatedTpsText);
        Assert.Equal("estimated", m.EstimateConfidenceLabel);
        Assert.Equal("Per-backend heuristic constant", m.EstimateBasis.MethodDescription);
        Assert.Equal("0.55", m.EstimateBasis.EfficiencyText);
        Assert.Equal("8192", m.EstimateBasis.AssumedContextText);
        Assert.Equal("-", m.PrefillTpsText);
        Assert.Equal("-", m.TtftMsText);
        Assert.Equal("llama-bench -m <path-to-Q8_0-gguf> -ngl 99 -p 512 -n 128", m.VerifyCommand);
        Assert.Equal("1, 2, 4", m.SupportsTpText);
        Assert.Equal(["Tool Use"], m.Capabilities);
        Assert.Equal(2, m.GgufSources.Count);
        Assert.Equal("bartowski", m.GgufSources[0].Provider);
        Assert.Equal("https://huggingface.co/bartowski/Qwen2.5-7B-Instruct-GGUF", m.GgufSources[0].Url);
        Assert.Equal(4, m.Notes.Count);
        Assert.True(m.CanDownload);
        Assert.True(m.CanRun);
        Assert.Contains("Intel(R) Core(TM) Ultra 7 258V", state.SystemSummary);
    }

    [Fact]
    public async Task Real_info_huge_fixture_shows_too_tight_and_disables_download_and_run()
    {
        var path = Path.Combine(TestPaths.RealFixtures, "info-huge.json");
        var doc = await LlmFitParsers.ParseFileAsync(LlmFitParsers.Fit, path);
        var state = ModelDetailViewStateBuilder.FromDocument("meta-llama/Llama-3.1-405B-Instruct", doc);

        Assert.Equal(ModelDetailStateKind.Ready, state.Kind);
        var m = state.Model!;
        Assert.Equal("meta-llama/Llama-3.1-405B-Instruct", m.Name);
        Assert.Equal(FitLevel.TooTight, m.FitLevel);
        Assert.Equal("Too Tight", m.FitLabel);
        Assert.Equal("239.83", m.MemoryRequiredGbText);
        Assert.Equal("1333.7", m.UtilizationPctText);
        Assert.Equal("0", m.UsableContextText);
        Assert.False(m.Runnable);
        Assert.False(m.CanDownload);
        Assert.False(m.CanRun);
    }

    [Fact]
    public async Task Real_info_codes_fixture_maps_codes_to_display_labels()
    {
        var path = Path.Combine(TestPaths.RealFixtures, "info-codes.json");
        var doc = await LlmFitParsers.ParseFileAsync(LlmFitParsers.Fit, path);
        var state = ModelDetailViewStateBuilder.FromDocument("Qwen/Qwen2.5-7B-Instruct", doc);

        Assert.Equal(ModelDetailStateKind.Ready, state.Kind);
        var m = state.Model!;
        Assert.Equal(FitLevel.Perfect, m.FitLevel);
        Assert.Equal("Perfect", m.FitLabel);
        Assert.Equal(RunMode.Gpu, m.RunMode);
        Assert.Equal("GPU", m.RunModeLabel);
        Assert.Equal(Runtime.LlamaCpp, m.Runtime);
        Assert.Equal("llama.cpp", m.RuntimeLabel);
    }

    [Fact]
    public void Missing_fields_show_as_dash_and_layout_refusal_hides_speed_and_run()
    {
        var model = new FitModel
        {
            Name = "example/refused-moe",
            IsMoe = true,
            MoeOffloadedGb = new LlmNumber("12.50"),
            TotalMemoryGb = new LlmNumber("28.00"),
            MemoryRequiredGb = new LlmNumber("15.50"),
            Runtime = "llama.cpp",
            Runnable = true,
            BestQuant = null,
            EstimatedTps = new LlmNumber("0.0"),
            LayoutRefusal = new LayoutRefusal
            {
                Reason = "tp_unsupported",
                TpSize = new LlmNumber("4"),
                Requires = "NVLink",
                Message = "Tensor parallel layout refused on this interconnect.",
            },
            MeasuredTps = new MeasuredTps
            {
                TokS = new LlmNumber("42.5"),
                SampleCount = new LlmNumber("3"),
                HardwareLabel = "Test GPU",
                Source = "local",
                MatchGrade = "exact",
            },
        };

        var data = ModelDetailViewStateBuilder.BuildModel(model);
        Assert.Equal("-", data.Provider);
        Assert.Equal("-", data.License);
        Assert.Equal("-", data.ReleaseDate);
        Assert.Equal("-", data.BestQuantText);
        Assert.Equal("-", data.PrefillTpsText);
        Assert.Equal("-", data.TtftMsText);
        Assert.Equal("- (layout refused)", data.EstimatedTpsText);
        Assert.Null(data.EstimatedTpsValue);
        Assert.False(data.CanRun);
        Assert.True(data.IsMoe);
        Assert.Equal("12.50", data.MoeOffloadedGbText);
        Assert.NotNull(data.MeasuredTps);
        Assert.Equal("42.5", data.MeasuredTps!.TokSText);
        Assert.Equal("exact", data.MeasuredTps.MatchGrade);
        Assert.Equal("Tensor parallel layout refused on this interconnect.", data.LayoutRefusal!.Message);
    }

    [Fact]
    public async Task Fake_engine_handles_not_found_crashed_bad_json_and_missing_engine()
    {
        // Engine missing
        using var missingRunner = new LlmFitRunner(Path.Combine(TestPaths.Scratch, "does-not-exist", "llmfit.exe"));
        var missingState = await ModelDetailLoader.LoadAsync(new LlmFitClient(missingRunner), "Qwen/Qwen2.5-7B-Instruct");
        Assert.Equal(ModelDetailStateKind.EngineMissing, missingState.Kind);
        Assert.False(string.IsNullOrWhiteSpace(missingState.ErrorBody));

        // Empty model name
        var emptyState = await ModelDetailLoader.LoadAsync(new LlmFitClient(missingRunner), "  ");
        Assert.Equal(ModelDetailStateKind.NoModelSelected, emptyState.Kind);

        using var fake = new FakeEngine();
        using var runner = fake.Runner();
        var client = new LlmFitClient(runner);

        // Model not found (from real info-unknown.json fixture via fake)
        fake.Scenario(new
        {
            steps = new object[]
            {
                new { out_file = Path.Combine(TestPaths.RealFixtures, "info-unknown.json") },
            },
            exit = 1,
        });
        var notFound = await ModelDetailLoader.LoadAsync(client, "zzzz-no-such-model-zzzz");
        Assert.Equal(ModelDetailStateKind.NotFound, notFound.Kind);
        Assert.Contains("No model found matching 'zzzz-no-such-model-zzzz'", notFound.ErrorBody);

        // Ambiguous selector
        fake.Scenario(new
        {
            steps = new object[]
            {
                new { @out = """{"error":{"kind":"invalid_selector","message":"Multiple models match 'qwen'. Please be more specific."}}""" },
            },
            exit = 1,
        });
        var ambiguous = await ModelDetailLoader.LoadAsync(client, "qwen");
        Assert.Equal(ModelDetailStateKind.Ambiguous, ambiguous.Kind);
        Assert.Contains("Multiple models match 'qwen'", ambiguous.ErrorBody);

        // Engine crashed (exit 101)
        fake.Scenario(new
        {
            steps = new object[]
            {
                new { err = "thread 'main' panicked at src/main.rs:1:1\n" },
            },
            exit = 101,
        });
        var crashed = await ModelDetailLoader.LoadAsync(client, "Qwen/Qwen2.5-7B-Instruct");
        Assert.Equal(ModelDetailStateKind.EngineCrashed, crashed.Kind);
        Assert.Contains("panicked", crashed.ErrorDetail);

        // Bad JSON
        fake.Scenario(new
        {
            steps = new object[]
            {
                new { @out = "{not-valid-json" },
            },
            exit = 0,
        });
        var badJson = await ModelDetailLoader.LoadAsync(client, "Qwen/Qwen2.5-7B-Instruct");
        Assert.Equal(ModelDetailStateKind.BadOutput, badJson.Kind);
        Assert.Contains("bad JSON", badJson.ErrorBody);
    }

    [Fact]
    public void State_data_builder_handles_stub_errors_and_embedded_info()
    {
        var stub = ModelDetailViewStateBuilder.FromStateData("meta-llama/Llama-3.1-8B-Instruct", null);
        Assert.Equal(ModelDetailStateKind.NotFound, stub.Kind);

        using var crashDoc = JsonDocument.Parse("""{"state":"engine-crashed","message":"crashed"}""");
        var crashed = ModelDetailViewStateBuilder.FromStateData("x", crashDoc.RootElement);
        Assert.Equal(ModelDetailStateKind.EngineCrashed, crashed.Kind);

        var infoJson = File.ReadAllText(Path.Combine(TestPaths.RealFixtures, "info.json"));
        using var filledDoc = JsonDocument.Parse($"{{\"info\":{infoJson}}}");
        var filled = ModelDetailViewStateBuilder.FromStateData("Qwen/Qwen2.5-7B-Instruct", filledDoc.RootElement);
        Assert.Equal(ModelDetailStateKind.Ready, filled.Kind);
        Assert.Equal("Qwen/Qwen2.5-7B-Instruct", filled.Model!.Name);
    }

    [Fact]
    public void Handoff_stores_and_clears_pending_request()
    {
        ModelDetailHandoff.Set(new ModelHandoffRequest("Qwen/Qwen2.5-7B-Instruct", ModelHandoffAction.Download,
            "bartowski/Qwen2.5-7B-Instruct-GGUF", "Q8_0"));
        var peeked = ModelDetailHandoff.Peek();
        Assert.NotNull(peeked);
        Assert.Equal(ModelHandoffAction.Download, peeked!.Action);

        var taken = ModelDetailHandoff.Take();
        Assert.Equal(peeked, taken);
        Assert.Null(ModelDetailHandoff.Peek());
    }
}
