using System.Text.Json;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState;
using LlmFitWindows.Core.ViewState.ModelDetail;
using LlmFitWindows.Core.ViewState.Plan;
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
    public async Task Real_info_huge_fixture_shows_too_tight_allows_gguf_download_and_disables_run()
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
        // Download resolves a llama.cpp GGUF repo independently of fit; only Run requires runnable.
        Assert.True(m.CanDownload);
        Assert.False(m.CanRun);
    }

    [Fact]
    public void Download_is_disabled_without_gguf_sources_when_not_gguf_or_no_best_quant()
    {
        var nonGguf = ModelDetailViewStateBuilder.BuildModel(new FitModel
        {
            Name = "example/mlx-only",
            Runtime = "mlx",
            Format = "mlx",
            BestQuant = "mlx-4bit",
            Runnable = false,
            GgufSources = [],
        });
        Assert.False(nonGguf.CanDownload);
        Assert.False(nonGguf.CanRun);

        var noQuant = ModelDetailViewStateBuilder.BuildModel(new FitModel
        {
            Name = "example/no-quant",
            Runtime = "llama.cpp",
            Format = "gguf",
            BestQuant = null,
            Runnable = false,
            GgufSources = [],
        });
        Assert.False(noQuant.CanDownload);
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
        Assert.Equal("15.50", data.MemoryRequiredGbText);
        Assert.Equal("28.00", data.TotalMemoryGbText);
        Assert.Equal("12.50", data.MoeOffloadedGbText);
        Assert.Empty(data.MoeTextLines);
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
        Assert.Equal(LlmFitMessages.BadJson, badJson.ErrorBody);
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

    [Theory]
    [InlineData("info-text-moe-mixtral-7bx4.txt", "Experts: 2 active / 4 total per token",
        "Active VRAM: 7.5 GB (vs 12.4 GB full model)")]
    [InlineData("info-text-moe-tiny-mixtral.txt", "Experts: 2 active / 8 total per token",
        "Active VRAM: 0.5 GB (vs 0.5 GB full model)")]
    public async Task Real_info_text_moe_block_parses_line_for_line(string fixture, string experts, string activeVram)
    {
        var text = await File.ReadAllTextAsync(Path.Combine(TestPaths.RealFixtures, fixture));
        var lines = MoeArchitectureText.ParseLines(text);

        Assert.Equal(new[] { experts, activeVram }, lines);
    }

    [Fact]
    public void Moe_block_is_hidden_when_it_is_missing_or_unreadable()
    {
        Assert.Empty(MoeArchitectureText.ParseLines(null));
        Assert.Empty(MoeArchitectureText.ParseLines("Fit Analysis:\n  Status: Perfect\n"));
        Assert.Empty(MoeArchitectureText.ParseLines("MoE Architecture:\n\nFit Analysis:\n"));

        // ANSI escapes (a colour terminal) must not stop the block from being read, and the lines stay verbatim.
        var coloured = "\u001b[1mMoE Architecture:\u001b[0m\n  Experts: 2 active / 2 total per token\n\n";
        Assert.Equal(new[] { "Experts: 2 active / 2 total per token" }, MoeArchitectureText.ParseLines(coloured));
    }

    [Fact]
    public async Task Moe_info_json_labels_its_own_fields_and_carries_the_text_block()
    {
        var doc = await LlmFitParsers.ParseFileAsync(LlmFitParsers.Fit,
            Path.Combine(TestPaths.RealFixtures, "info-moe-mixtral-7bx4.json"));
        var text = await File.ReadAllTextAsync(Path.Combine(TestPaths.RealFixtures, "info-text-moe-mixtral-7bx4.txt"));
        var state = ModelDetailViewStateBuilder.FromDocument("cloudyu/Mixtral_7Bx4_MOE_DPO", doc, text);

        var m = state.Model!;
        Assert.True(m.IsMoe);
        Assert.Equal("15.51", m.MemoryRequiredGbText);
        Assert.Equal("15.51", m.TotalMemoryGbText);
        Assert.Equal("-", m.MoeOffloadedGbText);
        Assert.Equal(
            [
                ("Memory required", "15.51 GB"),
                ("Required plus offloaded", "15.51 GB"),
                ("Offloaded in RAM", "-"),
            ],
            m.MoeMemoryRows);
        Assert.Equal(new[] { "Experts: 2 active / 4 total per token", "Active VRAM: 7.5 GB (vs 12.4 GB full model)" },
            m.MoeTextLines);
    }

    [Fact]
    public void Multi_gpu_system_summary_says_each_and_total_never_a_bare_pool()
    {
        var doc = new FitDocument
        {
            System = new SystemSpecs
            {
                CpuName = "Test CPU",
                CpuCores = new LlmNumber("16"),
                TotalRamGb = new LlmNumber("128.00"),
                AvailableRamGb = new LlmNumber("120.00"),
                Backend = "CUDA",
                HasGpu = true,
                GpuName = "Test GPU",
                GpuVramGb = new LlmNumber("24.00"),
                GpuCount = new LlmNumber("2"),
                UnifiedMemory = false,
                Gpus =
                [
                    new GpuGroup
                    {
                        Name = "Test GPU",
                        Backend = "CUDA",
                        Count = new LlmNumber("2"),
                        VramGb = new LlmNumber("24.00"),
                        UnifiedMemory = false,
                    },
                ],
            },
            Models = [new FitModel { Name = "example/model" }],
        };

        var state = ModelDetailViewStateBuilder.FromDocument("example/model", doc);
        Assert.Contains("Test GPU x2 (24.00 GB VRAM each = 48 GB total, CUDA)", state.SystemSummary);
    }

    [Theory]
    [InlineData("Qwen/Qwen2.5-7B-Instruct", "plan:Qwen/Qwen2.5-7B-Instruct")]
    [InlineData("  meta-llama/Llama-3.1-8B-Instruct  ", "plan:meta-llama/Llama-3.1-8B-Instruct")]
    [InlineData("org/model:Q4_K_M", "plan:org/model:Q4_K_M")]
    public void Plan_button_route_prefills_plan_page_including_colons(string model, string route)
    {
        // Confirm the XAML button and click handler wire directly through ModelDetailRoutes.Plan.
        var appPages = Path.Combine(TestPaths.AppRoot, "src", "LlmFitWindows.App", "Pages");
        var xaml = File.ReadAllText(Path.Combine(appPages, "ModelDetailPage.xaml"));
        var code = File.ReadAllText(Path.Combine(appPages, "ModelDetailPage.xaml.cs"));
        Assert.Contains("Click=\"PlanButton_Click\"", xaml);
        Assert.Contains("ModelDetailRoutes.Plan(model.Name)", code);

        Assert.Equal(route, ModelDetailRoutes.Plan(model));

        // Routes.TryParse splits at the first ':' only, then PlanPage passes that parameter into PlanLoader.FromStateData.
        var colon = route.IndexOf(':');
        Assert.Equal("plan", route[..colon]);
        var routeModel = route[(colon + 1)..];
        var planState = PlanLoader.FromStateData(null, routeModel);
        Assert.Equal(model.Trim(), planState.Model);
        Assert.Equal(model.Trim(), planState.PlanRequest.Model);
        Assert.Equal(model.Trim(), planState.SessionsRequest.Model);
    }

    [Fact]
    public async Task Json_numbers_are_never_rerounded_across_a_midpoint()
    {
        var doc = await LlmFitParsers.ParseFileAsync(LlmFitParsers.Fit,
            Path.Combine(TestPaths.RealFixtures, "info.json"));
        var m = ModelDetailViewStateBuilder.BuildModel(doc.Models![0]);

        // llmfit info --json prints quality 81.5, memory_required_gb 8.93, memory_available_gb 17.98.
        Assert.Equal("67.7", m.ScoreText);
        Assert.Equal("81.5", m.QualityScoreText);
        Assert.Equal("8.93", m.MemoryRequiredGbText);
        Assert.Equal("17.98", m.MemoryAvailableGbText);
        Assert.Equal("0.55", m.EstimateBasis.EfficiencyText);

        // Values on a rounding midpoint (for example raw 81.49 -> JSON 81.5, raw 8.949 -> JSON 8.95, raw 4.649 -> JSON 4.65)
        // must keep their JSON text verbatim and never double-round to 82, 9.0 or 4.6/4.7.
        var midpoint = ModelDetailViewStateBuilder.BuildModel(new FitModel
        {
            Name = "example/midpoint",
            Score = new LlmNumber("67.5"),
            ScoreComponents = new ScoreComponents
            {
                Quality = new LlmNumber("81.5"),
                Speed = new LlmNumber("28.5"),
                Fit = new LlmNumber("99.5"),
                Context = new LlmNumber("50.5"),
            },
            MemoryRequiredGb = new LlmNumber("8.95"),
            MemoryAvailableGb = new LlmNumber("17.95"),
            TotalMemoryGb = new LlmNumber("8.95"),
            DiskSizeGb = new LlmNumber("4.65"),
            UtilizationPct = new LlmNumber("49.5"),
            EstimatedTps = new LlmNumber("11.5"),
        });
        Assert.Equal("81.5", midpoint.QualityScoreText);
        Assert.Equal("28.5", midpoint.SpeedScoreText);
        Assert.Equal("99.5", midpoint.FitScoreText);
        Assert.Equal("50.5", midpoint.ContextScoreText);
        Assert.Equal("8.95", midpoint.MemoryRequiredGbText);
        Assert.Equal("17.95", midpoint.MemoryAvailableGbText);
        Assert.Equal("4.65", midpoint.DiskSizeGbText);

        // LlmNumberText helpers used by hardware profile tables still follow Rust's {:.N} half-to-even rounding.
        Assert.Equal("17.98", LlmNumberText.Fixed(new LlmNumber("17.98202751159668"), 2));
        Assert.Equal("90", LlmNumberText.Fixed(new LlmNumber("89.6"), 0));
        Assert.Equal("82", LlmNumberText.Fixed(new LlmNumber("81.5"), 0));
        Assert.Equal("28", LlmNumberText.Fixed(new LlmNumber("28.5"), 0));
        Assert.Equal("8.0", LlmNumberText.Fixed(new LlmNumber("8"), 1));
        Assert.Equal("-", LlmNumberText.Fixed(null, 2));
        Assert.Equal("-", LlmNumberText.WithUnit(LlmNumber.Missing, " GB"));
        Assert.Equal("32768 tokens", LlmNumberText.WithUnit("32768", " tokens"));
    }

    [Fact]
    public async Task Moe_text_call_honours_cancellation_and_runner_shutdown()
    {
        using var fake = new FakeEngine().Log();
        fake.Scenario(new
        {
            steps = new object[] { new { @out = "MoE Architecture:\n  Experts: 2 active / 4 total per token\n" } },
            exit = 0,
        });

        using var runner = fake.Runner();
        var client = new LlmFitClient(runner);

        // Pre-cancelled page token never launches the child process.
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        var cancelledResult = await ModelDetailText.InfoAsync(client, "cloudyu/Mixtral_7Bx4_MOE_DPO", null, EngineDefaults.None, cancelled.Token);
        Assert.Null(cancelledResult);
        Assert.Empty(fake.LogLines());

        // Runner shutdown (Dispose) prevents launching the child process.
        runner.Dispose();
        var closedResult = await ModelDetailText.InfoAsync(client, "cloudyu/Mixtral_7Bx4_MOE_DPO", null, EngineDefaults.None);
        Assert.Null(closedResult);
        Assert.Empty(fake.LogLines());
    }
}
