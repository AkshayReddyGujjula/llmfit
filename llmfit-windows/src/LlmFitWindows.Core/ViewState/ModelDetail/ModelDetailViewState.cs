using System.Text.Json;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.GetModels;
using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Core.ViewState.ModelDetail;

/// <summary>Which state the Model detail page is in.</summary>
public enum ModelDetailStateKind
{
    Loading,
    Ready,
    NoModelSelected,
    NotFound,
    Ambiguous,
    EngineMissing,
    EngineCrashed,
    BadOutput,
    Timeout,
    Cancelled,
    Error,
}

/// <summary>Immutable view state for the Model detail page. Every number and label comes from llmfit unchanged.</summary>
public sealed record ModelDetailViewState
{
    public required ModelDetailStateKind Kind { get; init; }
    public string RequestedModel { get; init; } = "";
    public string ErrorTitle { get; init; } = "";
    public string ErrorBody { get; init; } = "";
    public string? ErrorDetail { get; init; }
    public ModelDetailData? Model { get; init; }
    public string? SystemSummary { get; init; }

    public bool HasModel => Kind == ModelDetailStateKind.Ready && Model is not null;
}

/// <summary>One model's fields from <c>llmfit info --json</c>, kept with llmfit's own numbers and terms.</summary>
public sealed record ModelDetailData
{
    public required string Name { get; init; }
    public required string Provider { get; init; }
    public required string ParameterCount { get; init; }
    public required string ParamsBText { get; init; }
    public required string Category { get; init; }
    public required string UseCase { get; init; }
    public required string License { get; init; }
    public required string ReleaseDate { get; init; }
    public required string Format { get; init; }
    public required string OllamaName { get; init; }
    /// <summary><c>llmfit info</c> always says false: only <c>fit</c> looks for installed models, so the page takes the
    /// mark from the last fit. Null when there was none.</summary>
    public required bool? Installed { get; init; }
    public string InstalledText => Installed switch { true => "Yes", false => "No", _ => LlmNumber.Missing };
    public required bool? Runnable { get; init; }
    public required string RunnableText { get; init; }
    public required IReadOnlyList<string> Capabilities { get; init; }
    public required string CapabilitiesText { get; init; }

    // Fit & runtime
    public FitLevel? FitLevel { get; init; }
    public required string FitLabel { get; init; }
    public RunMode? RunMode { get; init; }
    public required string RunModeLabel { get; init; }
    public Runtime? Runtime { get; init; }
    public required string RuntimeLabel { get; init; }

    // Overall score and score components (exact LlmNumber.Text + double for plotting bars)
    public required string ScoreText { get; init; }
    public double? ScoreValue { get; init; }
    public required string QualityScoreText { get; init; }
    public double? QualityScoreValue { get; init; }
    public required string SpeedScoreText { get; init; }
    public double? SpeedScoreValue { get; init; }
    public required string FitScoreText { get; init; }
    public double? FitScoreValue { get; init; }
    public required string ContextScoreText { get; init; }
    public double? ContextScoreValue { get; init; }

    // Memory & quantization
    public required string MemoryRequiredGbText { get; init; }
    public double? MemoryRequiredGbValue { get; init; }
    public required string MemoryAvailableGbText { get; init; }
    public double? MemoryAvailableGbValue { get; init; }
    public required string TotalMemoryGbText { get; init; }
    public required string UtilizationPctText { get; init; }
    public double? UtilizationPctValue { get; init; }
    public required string DiskSizeGbText { get; init; }
    public required string BestQuantText { get; init; }
    public required string QuantizationText { get; init; }

    // Context
    public required string ContextLengthText { get; init; }
    public required string EffectiveContextLengthText { get; init; }
    public required string UsableContextText { get; init; }

    // Speed & estimate basis
    public required string EstimatedTpsText { get; init; }
    public double? EstimatedTpsValue { get; init; }
    public required string EstimateConfidenceLabel { get; init; }
    public required EstimateBasisView EstimateBasis { get; init; }
    public required string PrefillTpsText { get; init; }
    public required string TtftMsText { get; init; }
    public string? VerifyCommand { get; init; }
    public MeasuredTpsView? MeasuredTps { get; init; }
    public LayoutRefusalView? LayoutRefusal { get; init; }

    // MoE & parallelism
    public required bool IsMoe { get; init; }
    public required string MoeOffloadedGbText { get; init; }

    /// <summary>llmfit's "MoE Architecture" block lines, verbatim, from the text <c>info</c> call. Empty when
    /// llmfit printed no usable block: the card hides it rather than showing app words in its place.</summary>
    public required IReadOnlyList<string> MoeTextLines { get; init; }

    /// <summary>The MoE card's JSON memory rows, labelled by llmfit's own JSON fields (never Active VRAM or Full
    /// model, which exist only in llmfit's text output shown verbatim below).</summary>
    public IReadOnlyList<(string Label, string Value)> MoeMemoryRows =>
    [
        ("Memory required", LlmNumberText.WithUnit(MemoryRequiredGbText, " GB")),
        ("Required plus offloaded", LlmNumberText.WithUnit(TotalMemoryGbText, " GB")),
        ("Offloaded in RAM", LlmNumberText.WithUnit(MoeOffloadedGbText, " GB")),
    ];

    public required string SupportsTpText { get; init; }
    public required string TpSizeText { get; init; }
    public required string PpSizeText { get; init; }

    // Sources & notes
    public required IReadOnlyList<GgufSourceView> GgufSources { get; init; }
    public required IReadOnlyList<string> Notes { get; init; }

    // Actions supported by llmfit for this model
    public required bool CanDownload { get; init; }
    /// <summary>Why Get models may have no file of this model, shown with a button that searches for one. Null when
    /// llmfit knows a GGUF repository.</summary>
    public string? NoGgufNote { get; init; }
    public required bool CanRun { get; init; }
    public string? PreferredDownloadRepo { get; init; }
    public string? PreferredDownloadQuant { get; init; }
}

public sealed record EstimateBasisView
{
    public required string MethodCode { get; init; }
    public required string MethodDescription { get; init; }
    public required string GpuBandwidthGbpsText { get; init; }
    public required string DdrBandwidthGbpsText { get; init; }
    public required string EfficiencyText { get; init; }
    public required string AssumedContextText { get; init; }
    public required string LocalCalibrationText { get; init; }
}

public sealed record MeasuredTpsView
{
    public required string TokSText { get; init; }
    public required string SampleCountText { get; init; }
    public required string HardwareLabel { get; init; }
    public required string Source { get; init; }
    public string? MatchGrade { get; init; }
}

public sealed record LayoutRefusalView
{
    public required string Reason { get; init; }
    public required string TpSizeText { get; init; }
    public required string Requires { get; init; }
    public required string Message { get; init; }
}

public sealed record GgufSourceView
{
    public required string Provider { get; init; }
    public required string Repo { get; init; }
    public required string Url { get; init; }
    public string? DownloadCommand { get; init; }
}

/// <summary>Pure functions turning llmfit's <c>info</c> results or UI-state JSON into <see cref="ModelDetailViewState"/>.</summary>
public static class ModelDetailViewStateBuilder
{
    private const string Missing = LlmNumber.Missing;

    public static ModelDetailViewState Loading(string? requestedModel) => new()
    {
        Kind = ModelDetailStateKind.Loading,
        RequestedModel = requestedModel?.Trim() ?? "",
    };

    public static ModelDetailViewState NoModelSelected() => new()
    {
        Kind = ModelDetailStateKind.NoModelSelected,
        ErrorTitle = "No model selected",
        ErrorBody = "Choose a model on the Models page to see its fit, memory, speed and scores from llmfit.",
    };

    /// <summary>The app failed while running or reading the call (the exception is in the log, not shown). The page has
    /// Try again for it.</summary>
    public static ModelDetailViewState Unexpected(string modelName) => new()
    {
        Kind = ModelDetailStateKind.Error,
        RequestedModel = modelName,
        ErrorTitle = "Something went wrong in the app.",
        ErrorBody = "This model could not be loaded. The details are in the app's log. Try again.",
    };

    public static ModelDetailViewState FromResult(string? requestedModel, LlmFitResult<FitDocument> result,
        string? infoText = null)
    {
        var req = requestedModel?.Trim() ?? "";
        if (string.IsNullOrEmpty(req)) return NoModelSelected();

        switch (result.Status)
        {
            case LlmFitStatus.Ok:
                if (result.Value?.Models is not { Count: > 0 })
                {
                    return new ModelDetailViewState
                    {
                        Kind = ModelDetailStateKind.NotFound,
                        RequestedModel = req,
                        ErrorTitle = "Model not found",
                        ErrorBody = $"llmfit returned no model matching \"{req}\".",
                    };
                }
                return FromDocument(req, result.Value, infoText);

            case LlmFitStatus.EngineMissing:
                return new ModelDetailViewState
                {
                    Kind = ModelDetailStateKind.EngineMissing,
                    RequestedModel = req,
                    ErrorTitle = "llmfit engine not found",
                    ErrorBody = result.Message,
                };

            case LlmFitStatus.BadOutput:
                return new ModelDetailViewState
                {
                    Kind = ModelDetailStateKind.BadOutput,
                    RequestedModel = req,
                    ErrorTitle = "Could not read llmfit output",
                    ErrorBody = result.Message,
                };

            case LlmFitStatus.Timeout:
                return new ModelDetailViewState
                {
                    Kind = ModelDetailStateKind.Timeout,
                    RequestedModel = req,
                    ErrorTitle = "llmfit timed out",
                    ErrorBody = result.Message,
                };

            case LlmFitStatus.Cancelled:
                return new ModelDetailViewState
                {
                    Kind = ModelDetailStateKind.Cancelled,
                    RequestedModel = req,
                    ErrorTitle = "Cancelled",
                    ErrorBody = "Stopped before llmfit finished loading this model.",
                };

            case LlmFitStatus.StartFailed:
                return new ModelDetailViewState
                {
                    Kind = ModelDetailStateKind.EngineCrashed,
                    RequestedModel = req,
                    ErrorTitle = "llmfit could not start",
                    ErrorBody = result.Message,
                };

            case LlmFitStatus.Failed:
            default:
                if (string.Equals(result.ErrorKind, "model_not_found", StringComparison.OrdinalIgnoreCase))
                {
                    return new ModelDetailViewState
                    {
                        Kind = ModelDetailStateKind.NotFound,
                        RequestedModel = req,
                        ErrorTitle = "Model not found",
                        ErrorBody = result.EngineError ?? result.Message,
                    };
                }
                if (string.Equals(result.ErrorKind, "invalid_selector", StringComparison.OrdinalIgnoreCase))
                {
                    return new ModelDetailViewState
                    {
                        Kind = ModelDetailStateKind.Ambiguous,
                        RequestedModel = req,
                        ErrorTitle = "Multiple models matched",
                        ErrorBody = result.EngineError ?? result.Message,
                    };
                }
                if (result.ExitCode == 101)
                {
                    return new ModelDetailViewState
                    {
                        Kind = ModelDetailStateKind.EngineCrashed,
                        RequestedModel = req,
                        ErrorTitle = "llmfit stopped unexpectedly",
                        ErrorBody = result.Message,
                        ErrorDetail = string.IsNullOrWhiteSpace(result.Stderr) ? null : result.Stderr.Trim(),
                    };
                }
                return new ModelDetailViewState
                {
                    Kind = ModelDetailStateKind.Error,
                    RequestedModel = req,
                    ErrorTitle = "Could not load model details",
                    ErrorBody = result.Message,
                    ErrorDetail = string.IsNullOrWhiteSpace(result.Stderr) ? null : result.Stderr.Trim(),
                };
        }
    }

    public static ModelDetailViewState FromDocument(string requestedModel, FitDocument document, string? infoText = null)
    {
        if (document.Models is not { Count: > 0 })
        {
            return new ModelDetailViewState
            {
                Kind = ModelDetailStateKind.NotFound,
                RequestedModel = requestedModel,
                ErrorTitle = "Model not found",
                ErrorBody = $"llmfit returned no model matching \"{requestedModel}\".",
            };
        }

        return new ModelDetailViewState
        {
            Kind = ModelDetailStateKind.Ready,
            RequestedModel = requestedModel,
            Model = BuildModel(document.Models[0], infoText),
            SystemSummary = FormatSystemSummary(document.System),
        };
    }

    /// <summary>Builds a view state from a UI walk state file's <c>data</c> object (no llmfit process is run).</summary>
    public static ModelDetailViewState FromStateData(string? routeParameter, JsonElement? data)
    {
        var req = routeParameter?.Trim() ?? "";
        if (data is not { ValueKind: JsonValueKind.Object } obj)
        {
            // Shell stub state file (no data): render a clean empty state without running llmfit.
            return string.IsNullOrEmpty(req)
                ? NoModelSelected()
                : new ModelDetailViewState
                {
                    Kind = ModelDetailStateKind.NotFound,
                    RequestedModel = req,
                    ErrorTitle = "Model details unavailable",
                    ErrorBody = $"No fixture data was provided for \"{req}\" in this preview state.",
                };
        }

        if (obj.TryGetProperty("state", out var stateEl) && stateEl.ValueKind == JsonValueKind.String)
        {
            var msg = obj.TryGetProperty("message", out var msgEl) && msgEl.ValueKind == JsonValueKind.String
                ? msgEl.GetString()
                : null;
            var detail = obj.TryGetProperty("detail", out var detEl) && detEl.ValueKind == JsonValueKind.String
                ? detEl.GetString()
                : null;
            return stateEl.GetString()?.ToLowerInvariant() switch
            {
                "loading" => Loading(req),
                "no-model" => NoModelSelected(),
                "engine-missing" => new ModelDetailViewState
                {
                    Kind = ModelDetailStateKind.EngineMissing,
                    RequestedModel = req,
                    ErrorTitle = "llmfit engine not found",
                    ErrorBody = msg ?? "The llmfit engine was not found.",
                },
                "engine-crashed" => new ModelDetailViewState
                {
                    Kind = ModelDetailStateKind.EngineCrashed,
                    RequestedModel = req,
                    ErrorTitle = "llmfit stopped unexpectedly",
                    ErrorBody = msg ?? "llmfit stopped unexpectedly (exit code 101).",
                    ErrorDetail = detail,
                },
                "bad-json" => new ModelDetailViewState
                {
                    Kind = ModelDetailStateKind.BadOutput,
                    RequestedModel = req,
                    ErrorTitle = "Could not read llmfit output",
                    ErrorBody = msg ?? LlmFitMessages.BadJson,
                },
                "not-found" => new ModelDetailViewState
                {
                    Kind = ModelDetailStateKind.NotFound,
                    RequestedModel = req,
                    ErrorTitle = "Model not found",
                    ErrorBody = msg ?? $"No model found matching '{req}'",
                },
                "ambiguous" => new ModelDetailViewState
                {
                    Kind = ModelDetailStateKind.Ambiguous,
                    RequestedModel = req,
                    ErrorTitle = "Multiple models matched",
                    ErrorBody = msg ?? $"Multiple models match '{req}'. Please be more specific.",
                },
                _ => new ModelDetailViewState
                {
                    Kind = ModelDetailStateKind.Error,
                    RequestedModel = req,
                    ErrorTitle = "Could not load model details",
                    ErrorBody = msg ?? "llmfit reported an error.",
                    ErrorDetail = detail,
                },
            };
        }

        if (obj.TryGetProperty("info", out var infoEl) && infoEl.ValueKind == JsonValueKind.Object)
        {
            try
            {
                var doc = JsonSerializer.Deserialize<FitDocument>(infoEl.GetRawText(), LlmFitParsers.Options);
                if (doc is not null)
                {
                    var infoText = obj.TryGetProperty("infoText", out var textEl) && textEl.ValueKind == JsonValueKind.String
                        ? textEl.GetString()
                        : null;
                    return FromDocument(req, doc, infoText);
                }
            }
            catch (JsonException)
            {
                return new ModelDetailViewState
                {
                    Kind = ModelDetailStateKind.BadOutput,
                    RequestedModel = req,
                    ErrorTitle = "Could not read llmfit output",
                    ErrorBody = LlmFitMessages.BadJson,
                };
            }
        }

        return NoModelSelected();
    }

    /// <param name="infoText">llmfit's text <c>info</c> report for this model, when it was read: the numbers as
    /// llmfit prints them (<see cref="InfoPrintedNumbers"/>) and the MoE block. Without it the page shows the JSON
    /// values exactly as llmfit wrote them, never formatted again.</param>
    public static ModelDetailData BuildModel(FitModel m, string? infoText = null)
    {
        var printed = InfoPrintedNumbers.Parse(infoText, m.Name);
        var fitLevel = m.Fit;
        var fitLabel = !string.IsNullOrWhiteSpace(m.FitLabel)
            ? m.FitLabel
            : LlmFitTerms.ShowFitLevel(m.FitLevel);

        var runMode = m.Mode;
        var runModeLabel = !string.IsNullOrWhiteSpace(m.RunModeLabel)
            ? m.RunModeLabel
            : LlmFitTerms.ShowRunMode(m.RunMode);

        var runtime = m.RuntimeKind;
        var runtimeLabel = !string.IsNullOrWhiteSpace(m.RuntimeLabel)
            ? m.RuntimeLabel
            : LlmFitTerms.ShowRuntime(m.Runtime);

        var capabilities = (m.Capabilities ?? []).Where(c => !string.IsNullOrWhiteSpace(c)).ToList();
        var bestQuant = TextOrNull(m.BestQuant);
        var ggufSources = BuildGgufSources(m.GgufSources, bestQuant);
        var layoutRefusal = BuildLayoutRefusal(m.LayoutRefusal);
        var measured = BuildMeasuredTps(m.MeasuredTps);

        var isLlamaCpp = runtime == Runtime.LlamaCpp;
        var isGguf = string.Equals(m.Format, "gguf", StringComparison.OrdinalIgnoreCase);
        // Download resolves a GGUF repo independently of fit (main.rs:2766); only Run requires runnable.
        var canDownload = ggufSources.Count > 0 || (isLlamaCpp && isGguf && bestQuant is not null);
        var canRun = m.Runnable == true && isLlamaCpp && layoutRefusal is null;

        var estimatedTpsText = layoutRefusal is not null
            ? "- (layout refused)"
            : printed?.EstimatedTps ?? LlmNumber.Show(m.EstimatedTps);

        var supportsTpText = m.SupportsTp is { Count: > 0 }
            ? string.Join(", ", m.SupportsTp.Select(n => n.Text))
            : Missing;

        return new ModelDetailData
        {
            Name = TextOrMissing(m.Name),
            Provider = TextOrMissing(m.Provider),
            ParameterCount = TextOrMissing(m.ParameterCount),
            ParamsBText = LlmNumber.Show(m.ParamsB),
            Category = TextOrMissing(m.Category),
            UseCase = TextOrMissing(m.UseCase),
            License = TextOrMissing(m.License),
            ReleaseDate = TextOrMissing(m.ReleaseDate),
            Format = TextOrMissing(m.Format),
            OllamaName = TextOrMissing(m.OllamaName),
            Installed = m.Installed,
            Runnable = m.Runnable,
            RunnableText = m.Runnable switch
            {
                true => "Yes",
                false => "No",
                _ => Missing,
            },
            Capabilities = capabilities,
            CapabilitiesText = capabilities.Count > 0 ? string.Join(", ", capabilities) : Missing,

            FitLevel = fitLevel,
            FitLabel = fitLabel,
            RunMode = runMode,
            RunModeLabel = runModeLabel,
            Runtime = runtime,
            RuntimeLabel = runtimeLabel,

            // llmfit's printed number, else the JSON token unchanged: the JSON is already rounded, so formatting it
            // again could print a digit llmfit never printed.
            ScoreText = printed?.Score ?? LlmNumber.Show(m.Score),
            ScoreValue = m.Score?.Value,
            QualityScoreText = printed?.Quality ?? LlmNumber.Show(m.ScoreComponents?.Quality),
            QualityScoreValue = m.ScoreComponents?.Quality?.Value,
            SpeedScoreText = printed?.Speed ?? LlmNumber.Show(m.ScoreComponents?.Speed),
            SpeedScoreValue = m.ScoreComponents?.Speed?.Value,
            FitScoreText = printed?.Fit ?? LlmNumber.Show(m.ScoreComponents?.Fit),
            FitScoreValue = m.ScoreComponents?.Fit?.Value,
            ContextScoreText = printed?.Context ?? LlmNumber.Show(m.ScoreComponents?.Context),
            ContextScoreValue = m.ScoreComponents?.Context?.Value,

            MemoryRequiredGbText = printed?.MemoryRequiredGb ?? LlmNumber.Show(m.MemoryRequiredGb),
            MemoryRequiredGbValue = m.MemoryRequiredGb?.Value,
            MemoryAvailableGbText = printed?.MemoryAvailableGb ?? LlmNumber.Show(m.MemoryAvailableGb),
            MemoryAvailableGbValue = m.MemoryAvailableGb?.Value,
            // llmfit prints no total in its text report: the JSON token as written.
            TotalMemoryGbText = LlmNumber.Show(m.TotalMemoryGb),
            UtilizationPctText = printed?.UtilizationPct ?? LlmNumber.Show(m.UtilizationPct),
            UtilizationPctValue = m.UtilizationPct?.Value,
            DiskSizeGbText = printed?.DiskSizeGb ?? LlmNumber.Show(m.DiskSizeGb),
            BestQuantText = bestQuant ?? Missing,
            QuantizationText = TextOrMissing(m.Quantization),

            ContextLengthText = LlmNumber.Show(m.ContextLength),
            EffectiveContextLengthText = LlmNumber.Show(m.EffectiveContextLength),
            UsableContextText = LlmNumber.Show(m.UsableContext),

            EstimatedTpsText = estimatedTpsText,
            EstimatedTpsValue = layoutRefusal is not null ? null : m.EstimatedTps?.Value,
            EstimateConfidenceLabel = TextOrMissing(m.EstimateConfidenceLabel ?? m.EstimateConfidence),
            EstimateBasis = BuildEstimateBasis(m.EstimateBasis),
            PrefillTpsText = printed?.PrefillTps ?? LlmNumber.Show(m.PrefillTps),
            TtftMsText = printed?.TtftMs ?? LlmNumber.Show(m.TtftMs),
            VerifyCommand = TextOrNull(m.VerifyCommand),
            MeasuredTps = measured,
            LayoutRefusal = layoutRefusal,

            IsMoe = m.IsMoe == true,
            MoeOffloadedGbText = printed?.MoeOffloadedGb ?? LlmNumber.Show(m.MoeOffloadedGb),
            MoeTextLines = MoeArchitectureText.ParseLines(infoText),
            SupportsTpText = supportsTpText,
            TpSizeText = LlmNumber.Show(m.TpSize),
            PpSizeText = LlmNumber.Show(m.PpSize),

            GgufSources = ggufSources,
            Notes = (m.Notes ?? []).Where(n => !string.IsNullOrWhiteSpace(n)).ToList(),

            CanDownload = canDownload,
            NoGgufNote = BuildNoGgufNote(m.Name, runtime, ggufSources.Count > 0, canDownload),
            CanRun = canRun,
            PreferredDownloadRepo = ggufSources.FirstOrDefault()?.Repo ?? TextOrNull(m.Name),
            PreferredDownloadQuant = bestQuant,
        };
    }

    private static string? BuildNoGgufNote(string? name, Runtime? runtime, bool hasSource, bool canDownload)
    {
        if (hasSource || string.IsNullOrWhiteSpace(name)) return null;
        if (runtime == Runtime.Vllm)
            return "llmfit rates this model for vLLM. Get models runs only GGUF files with llama.cpp. A GGUF version of the same model may exist.";
        if (!canDownload) return "llmfit knows no GGUF file for this model. One may exist on Hugging Face.";
        // Download then asks the model's own repository, which is right when that is a GGUF repository.
        return GgufSearch.NamesGguf(name) ? null
            : "llmfit knows no GGUF file for this model, so Download may find nothing. One may exist on Hugging Face.";
    }

    private static EstimateBasisView BuildEstimateBasis(EstimateBasis? b)
    {
        var method = TextOrNull(b?.Method);
        var description = method switch
        {
            "gpu_bandwidth_roofline" => "GPU bandwidth roofline",
            "gpu_ddr_offload_roofline" => "GPU/RAM offload roofline",
            "backend_constant" => "Per-backend heuristic constant",
            "cpu_constant" => "CPU heuristic constant",
            "unsupported" => "Unsupported (no basis)",
            null => Missing,
            _ => method,
        };
        return new EstimateBasisView
        {
            MethodCode = method ?? Missing,
            MethodDescription = description,
            // estimate_basis is the raw struct in JSON (not rounded), so one {:.N} gives llmfit's printed text
            // (display.rs display_estimate_basis: "{:.0} GB/s x {:.2} efficiency", "Calibrated x{:.2}").
            GpuBandwidthGbpsText = LlmNumberText.Fixed(b?.GpuBandwidthGbps, 0),
            DdrBandwidthGbpsText = LlmNumberText.Fixed(b?.DdrBandwidthGbps, 0),
            EfficiencyText = LlmNumberText.Fixed(b?.Efficiency, 2),
            AssumedContextText = LlmNumber.Show(b?.AssumedContext),
            LocalCalibrationText = LlmNumberText.Fixed(b?.LocalCalibration, 2),
        };
    }

    private static MeasuredTpsView? BuildMeasuredTps(MeasuredTps? m)
    {
        if (m is null) return null;
        return new MeasuredTpsView
        {
            // measured_tps is the raw struct in JSON: one {:.1} as display.rs prints it.
            TokSText = LlmNumberText.Fixed(m.TokS, 1),
            SampleCountText = LlmNumber.Show(m.SampleCount),
            HardwareLabel = TextOrMissing(m.HardwareLabel),
            Source = TextOrMissing(m.Source),
            MatchGrade = TextOrNull(m.MatchGrade),
        };
    }

    private static LayoutRefusalView? BuildLayoutRefusal(LayoutRefusal? r)
    {
        if (r is null) return null;
        return new LayoutRefusalView
        {
            Reason = TextOrMissing(r.Reason),
            TpSizeText = LlmNumber.Show(r.TpSize),
            Requires = TextOrMissing(r.Requires),
            Message = TextOrMissing(r.Message),
        };
    }

    private static IReadOnlyList<GgufSourceView> BuildGgufSources(IReadOnlyList<GgufSource>? sources, string? bestQuant)
    {
        if (sources is not { Count: > 0 }) return [];
        var list = new List<GgufSourceView>(sources.Count);
        foreach (var s in sources)
        {
            var repo = TextOrNull(s.Repo);
            if (repo is null) continue;
            var cmd = bestQuant is not null
                ? $"llmfit download {repo} --quant {bestQuant}"
                : $"llmfit download {repo}";
            list.Add(new GgufSourceView
            {
                Provider = TextOrMissing(s.Provider),
                Repo = repo,
                Url = "https://huggingface.co/" + repo,
                DownloadCommand = cmd,
            });
        }
        return list;
    }

    private static string? FormatSystemSummary(SystemSpecs? sys)
    {
        if (sys is null) return null;
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(sys.CpuName))
        {
            parts.Add(sys.CpuCores is { } cores ? $"{sys.CpuName} ({LogicalCores.Text(cores)})" : sys.CpuName);
        }
        if (sys.TotalRamGb is { } ram)
        {
            parts.Add(sys.AvailableRamGb is { } avail
                ? $"RAM {avail.Text} / {ram.Text} GB"
                : $"RAM {ram.Text} GB");
        }
        if (sys.HasGpu == true && !string.IsNullOrWhiteSpace(sys.GpuName))
        {
            var primary = sys.Gpus is { Count: > 0 } gpus ? gpus[0] : null;
            parts.Add(LlmSystemText.GpuSummary(
                primary?.Name ?? sys.GpuName,
                primary?.VramGb ?? sys.GpuVramGb,
                primary?.Count ?? sys.GpuCount,
                primary?.Backend ?? sys.Backend,
                primary?.UnifiedMemory ?? sys.UnifiedMemory,
                sys.GpuAvailableGb,
                primary?.FreeVramGb));
        }
        else if (!string.IsNullOrWhiteSpace(sys.Backend))
        {
            parts.Add(sys.Backend);
        }
        return parts.Count > 0 ? string.Join(" | ", parts) : null;
    }

    private static string TextOrMissing(string? s) => string.IsNullOrWhiteSpace(s) ? Missing : s.Trim();
    private static string? TextOrNull(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
