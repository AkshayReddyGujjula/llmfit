using System.Text.Json;
using System.Text.Json.Serialization;

namespace LlmFitWindows.Core.Wire;

/// <summary><c>fit --json</c>, <c>info --json</c> and <c>recommend --json</c>: the system and the scored models,
/// best first in llmfit's order.</summary>
public sealed record FitDocument
{
    [JsonPropertyName("system")] public SystemSpecs? System { get; init; }
    [JsonPropertyName("models")] public IReadOnlyList<FitModel>? Models { get; init; }
}

/// <summary>
/// One scored model from <c>fit</c>, <c>info</c> or <c>recommend</c> (docs/json-output.md, "models[]").
/// <c>fit_level</c>, <c>run_mode</c>, <c>runtime</c> and <c>capabilities</c> are llmfit's display strings by default
/// and machine codes with <c>--codes</c>; <see cref="LlmFitTerms"/> reads both.
/// </summary>
public sealed record FitModel
{
    [JsonPropertyName("name")] public string? Name { get; init; }
    [JsonPropertyName("provider")] public string? Provider { get; init; }
    /// <summary>Display size such as "8B". Text, not a number.</summary>
    [JsonPropertyName("parameter_count")] public string? ParameterCount { get; init; }
    [JsonPropertyName("params_b")] public LlmNumber? ParamsB { get; init; }
    [JsonPropertyName("context_length")] public LlmNumber? ContextLength { get; init; }
    [JsonPropertyName("usable_context")] public LlmNumber? UsableContext { get; init; }
    [JsonPropertyName("effective_context_length")] public LlmNumber? EffectiveContextLength { get; init; }
    [JsonPropertyName("use_case")] public string? UseCase { get; init; }
    /// <summary>General, Coding, Reasoning, Chat, Multimodal, Embedding.</summary>
    [JsonPropertyName("category")] public string? Category { get; init; }
    [JsonPropertyName("release_date")] public string? ReleaseDate { get; init; }
    [JsonPropertyName("is_moe")] public bool? IsMoe { get; init; }
    [JsonPropertyName("fit_level")] public string? FitLevel { get; init; }
    [JsonPropertyName("fit_label")] public string? FitLabel { get; init; }
    [JsonPropertyName("run_mode")] public string? RunMode { get; init; }
    [JsonPropertyName("run_mode_label")] public string? RunModeLabel { get; init; }
    [JsonPropertyName("score")] public LlmNumber? Score { get; init; }
    [JsonPropertyName("score_components")] public ScoreComponents? ScoreComponents { get; init; }
    [JsonPropertyName("estimated_tps")] public LlmNumber? EstimatedTps { get; init; }
    [JsonPropertyName("runtime")] public string? Runtime { get; init; }
    [JsonPropertyName("runtime_label")] public string? RuntimeLabel { get; init; }
    [JsonPropertyName("best_quant")] public string? BestQuant { get; init; }
    [JsonPropertyName("quantization")] public string? Quantization { get; init; }
    [JsonPropertyName("format")] public string? Format { get; init; }
    [JsonPropertyName("memory_required_gb")] public LlmNumber? MemoryRequiredGb { get; init; }
    [JsonPropertyName("memory_available_gb")] public LlmNumber? MemoryAvailableGb { get; init; }
    [JsonPropertyName("moe_offloaded_gb")] public LlmNumber? MoeOffloadedGb { get; init; }
    [JsonPropertyName("total_memory_gb")] public LlmNumber? TotalMemoryGb { get; init; }
    [JsonPropertyName("utilization_pct")] public LlmNumber? UtilizationPct { get; init; }
    [JsonPropertyName("notes")] public IReadOnlyList<string>? Notes { get; init; }
    [JsonPropertyName("gguf_sources")] public IReadOnlyList<GgufSource>? GgufSources { get; init; }
    [JsonPropertyName("capabilities")] public IReadOnlyList<string>? Capabilities { get; init; }
    /// <summary>Stable codes: vision, tool_use, audio, tts.</summary>
    [JsonPropertyName("capability_ids")] public IReadOnlyList<string>? CapabilityIds { get; init; }
    [JsonPropertyName("license")] public string? License { get; init; }
    [JsonPropertyName("supports_tp")] public IReadOnlyList<LlmNumber>? SupportsTp { get; init; }
    [JsonPropertyName("installed")] public bool? Installed { get; init; }
    [JsonPropertyName("disk_size_gb")] public LlmNumber? DiskSizeGb { get; init; }
    [JsonPropertyName("ollama_name")] public string? OllamaName { get; init; }
    [JsonPropertyName("estimate_basis")] public EstimateBasis? EstimateBasis { get; init; }
    /// <summary>measured_local, measured_community, calibrated, estimated, unsupported.</summary>
    [JsonPropertyName("estimate_confidence")] public string? EstimateConfidence { get; init; }
    [JsonPropertyName("estimate_confidence_label")] public string? EstimateConfidenceLabel { get; init; }
    [JsonPropertyName("verify_command")] public string? VerifyCommand { get; init; }
    [JsonPropertyName("measured_tps")] public MeasuredTps? MeasuredTps { get; init; }
    [JsonPropertyName("prefill_tps")] public LlmNumber? PrefillTps { get; init; }
    [JsonPropertyName("ttft_ms")] public LlmNumber? TtftMs { get; init; }
    [JsonPropertyName("tp_size")] public LlmNumber? TpSize { get; init; }
    [JsonPropertyName("pp_size")] public LlmNumber? PpSize { get; init; }
    [JsonPropertyName("layout_refusal")] public LayoutRefusal? LayoutRefusal { get; init; }
    [JsonPropertyName("runnable")] public bool? Runnable { get; init; }
    /// <summary>Only with <c>recommend --output-llamacpp</c>, and only when llmfit has a command.</summary>
    [JsonPropertyName("llamacpp_command")] public string? LlamaCppCommand { get; init; }

    /// <summary>The fit level, read from either vocabulary. Null when llmfit gave none or a word this app does not know.</summary>
    [JsonIgnore] public FitLevel? Fit => LlmFitTerms.ParseFitLevel(FitLevel);

    [JsonIgnore] public RunMode? Mode => LlmFitTerms.ParseRunMode(RunMode);

    [JsonIgnore] public Runtime? RuntimeKind => LlmFitTerms.ParseRuntime(Runtime);
}

public sealed record ScoreComponents
{
    [JsonPropertyName("quality")] public LlmNumber? Quality { get; init; }
    [JsonPropertyName("speed")] public LlmNumber? Speed { get; init; }
    [JsonPropertyName("fit")] public LlmNumber? Fit { get; init; }
    [JsonPropertyName("context")] public LlmNumber? Context { get; init; }
}

public sealed record GgufSource
{
    [JsonPropertyName("repo")] public string? Repo { get; init; }
    [JsonPropertyName("provider")] public string? Provider { get; init; }
}

/// <summary>The inputs behind <c>estimated_tps</c>, as llmfit reports them.</summary>
public sealed record EstimateBasis
{
    [JsonPropertyName("method")] public string? Method { get; init; }
    [JsonPropertyName("gpu_bandwidth_gbps")] public LlmNumber? GpuBandwidthGbps { get; init; }
    [JsonPropertyName("ddr_bandwidth_gbps")] public LlmNumber? DdrBandwidthGbps { get; init; }
    [JsonPropertyName("efficiency")] public LlmNumber? Efficiency { get; init; }
    [JsonPropertyName("assumed_context")] public LlmNumber? AssumedContext { get; init; }
    [JsonPropertyName("local_calibration")] public LlmNumber? LocalCalibration { get; init; }
}

public sealed record MeasuredTps
{
    [JsonPropertyName("tok_s")] public LlmNumber? TokS { get; init; }
    [JsonPropertyName("sample_count")] public LlmNumber? SampleCount { get; init; }
    [JsonPropertyName("hardware_label")] public string? HardwareLabel { get; init; }
    [JsonPropertyName("source")] public string? Source { get; init; }
    [JsonPropertyName("match_grade")] public string? MatchGrade { get; init; }
}

public sealed record LayoutRefusal
{
    [JsonPropertyName("reason")] public string? Reason { get; init; }
    [JsonPropertyName("tp_size")] public LlmNumber? TpSize { get; init; }
    [JsonPropertyName("requires")] public string? Requires { get; init; }
    [JsonPropertyName("message")] public string? Message { get; init; }
}

/// <summary>
/// One catalogue entry, as printed by <c>list --json</c> and <c>search --json</c> (a bare array of these), and
/// nested under <c>model</c> in <c>diff --json</c>. These are catalogue facts, not scores for this PC.
/// </summary>
public sealed record CatalogModel
{
    [JsonPropertyName("name")] public string? Name { get; init; }
    [JsonPropertyName("provider")] public string? Provider { get; init; }
    [JsonPropertyName("parameter_count")] public string? ParameterCount { get; init; }
    [JsonPropertyName("parameters_raw")] public LlmNumber? ParametersRaw { get; init; }
    [JsonPropertyName("min_ram_gb")] public LlmNumber? MinRamGb { get; init; }
    [JsonPropertyName("recommended_ram_gb")] public LlmNumber? RecommendedRamGb { get; init; }
    [JsonPropertyName("min_vram_gb")] public LlmNumber? MinVramGb { get; init; }
    [JsonPropertyName("quantization")] public string? Quantization { get; init; }
    [JsonPropertyName("context_length")] public LlmNumber? ContextLength { get; init; }
    [JsonPropertyName("use_case")] public string? UseCase { get; init; }
    [JsonPropertyName("is_moe")] public bool? IsMoe { get; init; }
    [JsonPropertyName("num_experts")] public LlmNumber? NumExperts { get; init; }
    [JsonPropertyName("active_experts")] public LlmNumber? ActiveExperts { get; init; }
    [JsonPropertyName("active_parameters")] public LlmNumber? ActiveParameters { get; init; }
    [JsonPropertyName("release_date")] public string? ReleaseDate { get; init; }
    [JsonPropertyName("gguf_sources")] public IReadOnlyList<GgufSource>? GgufSources { get; init; }
    [JsonPropertyName("capabilities")] public IReadOnlyList<string>? Capabilities { get; init; }
    [JsonPropertyName("format")] public string? Format { get; init; }
    [JsonPropertyName("num_attention_heads")] public LlmNumber? NumAttentionHeads { get; init; }
    [JsonPropertyName("num_key_value_heads")] public LlmNumber? NumKeyValueHeads { get; init; }
    [JsonPropertyName("num_hidden_layers")] public LlmNumber? NumHiddenLayers { get; init; }
    [JsonPropertyName("head_dim")] public LlmNumber? HeadDim { get; init; }
    /// <summary>Kept as llmfit printed it (null on every entry seen so far).</summary>
    [JsonPropertyName("attention_layout")] public JsonElement? AttentionLayout { get; init; }
    [JsonPropertyName("license")] public string? License { get; init; }
    [JsonPropertyName("hidden_size")] public LlmNumber? HiddenSize { get; init; }
    [JsonPropertyName("moe_intermediate_size")] public LlmNumber? MoeIntermediateSize { get; init; }
    [JsonPropertyName("vocab_size")] public LlmNumber? VocabSize { get; init; }
    [JsonPropertyName("shared_expert_intermediate_size")] public LlmNumber? SharedExpertIntermediateSize { get; init; }
    [JsonPropertyName("architecture")] public string? Architecture { get; init; }
    [JsonPropertyName("languages")] public IReadOnlyList<string>? Languages { get; init; }
}
