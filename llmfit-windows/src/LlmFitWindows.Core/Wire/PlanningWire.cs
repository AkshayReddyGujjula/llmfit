using System.Text.Json;
using System.Text.Json.Serialization;

namespace LlmFitWindows.Core.Wire;

// diff, plan, concurrency and storage. These print llmfit's Rust structures directly, so enumerated words use
// Rust variant names ("Gpu", "TooTight", "LlamaCpp") and numbers are often unrounded. Read the words with
// LlmFitTerms; show numbers as printed.

/// <summary><c>diff --json</c>: two models side by side, or llmfit's auto-compare of the top N.</summary>
public sealed record DiffDocument
{
    [JsonPropertyName("system")] public DiffSystem? System { get; init; }
    [JsonPropertyName("models")] public IReadOnlyList<DiffModel>? Models { get; init; }
}

/// <summary>The <c>system</c> object of <c>diff</c>: llmfit's SystemSpecs with Rust field names and unrounded values.</summary>
public sealed record DiffSystem
{
    [JsonPropertyName("total_ram_gb")] public LlmNumber? TotalRamGb { get; init; }
    [JsonPropertyName("available_ram_gb")] public LlmNumber? AvailableRamGb { get; init; }
    [JsonPropertyName("total_cpu_cores")] public LlmNumber? TotalCpuCores { get; init; }
    [JsonPropertyName("cpu_name")] public string? CpuName { get; init; }
    [JsonPropertyName("has_gpu")] public bool? HasGpu { get; init; }
    [JsonPropertyName("gpu_vram_gb")] public LlmNumber? GpuVramGb { get; init; }
    [JsonPropertyName("total_gpu_vram_gb")] public LlmNumber? TotalGpuVramGb { get; init; }
    [JsonPropertyName("gpu_available_gb")] public LlmNumber? GpuAvailableGb { get; init; }
    [JsonPropertyName("gpu_name")] public string? GpuName { get; init; }
    [JsonPropertyName("gpu_count")] public LlmNumber? GpuCount { get; init; }
    [JsonPropertyName("unified_memory")] public bool? UnifiedMemory { get; init; }
    /// <summary>Rust variant name, for example "Sycl" or "Cuda".</summary>
    [JsonPropertyName("backend")] public string? Backend { get; init; }
    [JsonPropertyName("gpus")] public IReadOnlyList<DiffGpu>? Gpus { get; init; }
    [JsonPropertyName("cluster_mode")] public bool? ClusterMode { get; init; }
    [JsonPropertyName("cluster_node_count")] public LlmNumber? ClusterNodeCount { get; init; }
    [JsonPropertyName("cluster_node_gpu_counts")] public IReadOnlyList<LlmNumber>? ClusterNodeGpuCounts { get; init; }
}

public sealed record DiffGpu
{
    [JsonPropertyName("name")] public string? Name { get; init; }
    [JsonPropertyName("vram_gb")] public LlmNumber? VramGb { get; init; }
    [JsonPropertyName("backend")] public string? Backend { get; init; }
    [JsonPropertyName("count")] public LlmNumber? Count { get; init; }
    [JsonPropertyName("unified_memory")] public bool? UnifiedMemory { get; init; }
    [JsonPropertyName("free_vram_gb")] public LlmNumber? FreeVramGb { get; init; }
    [JsonPropertyName("pcie_links")] public IReadOnlyList<PcieLink>? PcieLinks { get; init; }
}

/// <summary>One model in <c>diff</c>: llmfit's ModelFit with the catalogue entry under <c>model</c>.</summary>
public sealed record DiffModel
{
    [JsonPropertyName("model")] public CatalogModel? Model { get; init; }
    [JsonPropertyName("fit_level")] public string? FitLevel { get; init; }
    [JsonPropertyName("run_mode")] public string? RunMode { get; init; }
    [JsonPropertyName("memory_required_gb")] public LlmNumber? MemoryRequiredGb { get; init; }
    [JsonPropertyName("memory_available_gb")] public LlmNumber? MemoryAvailableGb { get; init; }
    [JsonPropertyName("utilization_pct")] public LlmNumber? UtilizationPct { get; init; }
    [JsonPropertyName("notes")] public IReadOnlyList<string>? Notes { get; init; }
    [JsonPropertyName("moe_offloaded_gb")] public LlmNumber? MoeOffloadedGb { get; init; }
    [JsonPropertyName("score")] public LlmNumber? Score { get; init; }
    [JsonPropertyName("score_components")] public ScoreComponents? ScoreComponents { get; init; }
    [JsonPropertyName("estimated_tps")] public LlmNumber? EstimatedTps { get; init; }
    [JsonPropertyName("best_quant")] public string? BestQuant { get; init; }
    [JsonPropertyName("use_case")] public string? UseCase { get; init; }
    [JsonPropertyName("runtime")] public string? Runtime { get; init; }
    [JsonPropertyName("installed")] public bool? Installed { get; init; }
    [JsonPropertyName("fits_with_turboquant")] public bool? FitsWithTurboquant { get; init; }
    [JsonPropertyName("effective_context_length")] public LlmNumber? EffectiveContextLength { get; init; }
    [JsonPropertyName("usable_context")] public LlmNumber? UsableContext { get; init; }
    [JsonPropertyName("estimate_basis")] public EstimateBasis? EstimateBasis { get; init; }
    [JsonPropertyName("measured_tps")] public MeasuredTps? MeasuredTps { get; init; }
    [JsonPropertyName("tp_size")] public LlmNumber? TpSize { get; init; }
    [JsonPropertyName("pp_size")] public LlmNumber? PpSize { get; init; }
    [JsonPropertyName("layout_refusal")] public LayoutRefusal? LayoutRefusal { get; init; }
    [JsonPropertyName("estimate_confidence")] public string? EstimateConfidence { get; init; }
    [JsonPropertyName("prefill_tps")] public LlmNumber? PrefillTps { get; init; }
    [JsonPropertyName("ttft_ms")] public LlmNumber? TtftMs { get; init; }

    [JsonIgnore] public FitLevel? Fit => LlmFitTerms.ParseFitLevel(FitLevel);
    [JsonIgnore] public RunMode? Mode => LlmFitTerms.ParseRunMode(RunMode);
    [JsonIgnore] public Runtime? RuntimeKind => LlmFitTerms.ParseRuntime(Runtime);
}

/// <summary><c>plan --json</c>: the hardware a model setup needs (llmfit's PlanEstimate).</summary>
public sealed record PlanDocument
{
    [JsonPropertyName("estimate_notice")] public string? EstimateNotice { get; init; }
    [JsonPropertyName("model_name")] public string? ModelName { get; init; }
    [JsonPropertyName("provider")] public string? Provider { get; init; }
    [JsonPropertyName("context")] public LlmNumber? Context { get; init; }
    [JsonPropertyName("quantization")] public string? Quantization { get; init; }
    [JsonPropertyName("disk_size_gb")] public LlmNumber? DiskSizeGb { get; init; }
    [JsonPropertyName("kv_quant")] public string? KvQuant { get; init; }
    [JsonPropertyName("target_tps")] public LlmNumber? TargetTps { get; init; }
    [JsonPropertyName("minimum")] public HardwareNeed? Minimum { get; init; }
    [JsonPropertyName("recommended")] public HardwareNeed? Recommended { get; init; }
    [JsonPropertyName("run_paths")] public IReadOnlyList<RunPathPlan>? RunPaths { get; init; }
    [JsonPropertyName("current")] public CurrentFit? Current { get; init; }
    [JsonPropertyName("upgrade_deltas")] public IReadOnlyList<UpgradeDelta>? UpgradeDeltas { get; init; }
    [JsonPropertyName("kv_alternatives")] public IReadOnlyList<KvAlternative>? KvAlternatives { get; init; }
}

public sealed record HardwareNeed
{
    [JsonPropertyName("vram_gb")] public LlmNumber? VramGb { get; init; }
    [JsonPropertyName("ram_gb")] public LlmNumber? RamGb { get; init; }
    [JsonPropertyName("cpu_cores")] public LlmNumber? CpuCores { get; init; }
}

public sealed record RunPathPlan
{
    /// <summary>gpu, cpu_offload, cpu_only (and other run paths).</summary>
    [JsonPropertyName("path")] public string? Path { get; init; }
    [JsonPropertyName("feasible")] public bool? Feasible { get; init; }
    [JsonPropertyName("minimum")] public HardwareNeed? Minimum { get; init; }
    [JsonPropertyName("recommended")] public HardwareNeed? Recommended { get; init; }
    [JsonPropertyName("estimated_tps")] public LlmNumber? EstimatedTps { get; init; }
    [JsonPropertyName("fit_level")] public string? FitLevel { get; init; }
    [JsonPropertyName("notes")] public IReadOnlyList<string>? Notes { get; init; }

    [JsonIgnore] public FitLevel? Fit => LlmFitTerms.ParseFitLevel(FitLevel);
    [JsonIgnore] public RunMode? Mode => LlmFitTerms.ParseRunMode(Path);
}

public sealed record CurrentFit
{
    [JsonPropertyName("fit_level")] public string? FitLevel { get; init; }
    [JsonPropertyName("run_mode")] public string? RunMode { get; init; }
    [JsonPropertyName("estimated_tps")] public LlmNumber? EstimatedTps { get; init; }

    [JsonIgnore] public FitLevel? Fit => LlmFitTerms.ParseFitLevel(FitLevel);
    [JsonIgnore] public RunMode? Mode => LlmFitTerms.ParseRunMode(RunMode);
}

public sealed record UpgradeDelta
{
    [JsonPropertyName("resource")] public string? Resource { get; init; }
    [JsonPropertyName("add_gb")] public LlmNumber? AddGb { get; init; }
    [JsonPropertyName("add_cores")] public LlmNumber? AddCores { get; init; }
    [JsonPropertyName("target_fit")] public string? TargetFit { get; init; }
    [JsonPropertyName("path")] public string? Path { get; init; }
    /// <summary>llmfit's own sentence, for example "+0.0 GB VRAM -> Good".</summary>
    [JsonPropertyName("description")] public string? Description { get; init; }
}

public sealed record KvAlternative
{
    [JsonPropertyName("kv_quant")] public string? KvQuant { get; init; }
    [JsonPropertyName("memory_required_gb")] public LlmNumber? MemoryRequiredGb { get; init; }
    [JsonPropertyName("kv_cache_gb")] public LlmNumber? KvCacheGb { get; init; }
    [JsonPropertyName("savings_fraction")] public LlmNumber? SavingsFraction { get; init; }
    [JsonPropertyName("note")] public string? Note { get; init; }
    [JsonPropertyName("supported")] public bool? Supported { get; init; }
}

/// <summary><c>concurrency --json</c>: how many sessions fit, per context length.</summary>
public sealed record ConcurrencyDocument
{
    [JsonPropertyName("model")] public string? Model { get; init; }
    /// <summary>Rust variant name, for example "Gpu".</summary>
    [JsonPropertyName("run_mode")] public string? RunMode { get; init; }
    /// <summary>Rust variant name, for example "Perfect" or "TooTight".</summary>
    [JsonPropertyName("fit_level")] public string? FitLevel { get; init; }
    [JsonPropertyName("target_users")] public LlmNumber? TargetUsers { get; init; }
    [JsonPropertyName("max_context_for_target")] public LlmNumber? MaxContextForTarget { get; init; }
    [JsonPropertyName("estimate")] public ConcurrencyEstimate? Estimate { get; init; }

    [JsonIgnore] public FitLevel? Fit => LlmFitTerms.ParseFitLevel(FitLevel);
    [JsonIgnore] public RunMode? Mode => LlmFitTerms.ParseRunMode(RunMode);
}

public sealed record ConcurrencyEstimate
{
    [JsonPropertyName("pool_gb")] public LlmNumber? PoolGb { get; init; }
    [JsonPropertyName("weights_resident_gb")] public LlmNumber? WeightsResidentGb { get; init; }
    [JsonPropertyName("kv_budget_gb")] public LlmNumber? KvBudgetGb { get; init; }
    [JsonPropertyName("per_session_recurrent_gb")] public LlmNumber? PerSessionRecurrentGb { get; init; }
    [JsonPropertyName("quant")] public string? Quant { get; init; }
    [JsonPropertyName("kv_quant")] public string? KvQuant { get; init; }
    [JsonPropertyName("native_context")] public LlmNumber? NativeContext { get; init; }
    [JsonPropertyName("ladder")] public IReadOnlyList<ConcurrencySlot>? Ladder { get; init; }
}

public sealed record ConcurrencySlot
{
    [JsonPropertyName("requested_context")] public LlmNumber? RequestedContext { get; init; }
    [JsonPropertyName("effective_context")] public LlmNumber? EffectiveContext { get; init; }
    [JsonPropertyName("clamped")] public bool? Clamped { get; init; }
    [JsonPropertyName("per_session_kv_gb")] public LlmNumber? PerSessionKvGb { get; init; }
    [JsonPropertyName("max_sessions")] public LlmNumber? MaxSessions { get; init; }
}

/// <summary><c>storage --json</c>: the SSD size for a library of runnable models.</summary>
public sealed record StorageDocument
{
    [JsonPropertyName("system")] public SystemSpecs? System { get; init; }
    [JsonPropertyName("storage")] public StorageEstimate? Storage { get; init; }
}

public sealed record StorageEstimate
{
    [JsonPropertyName("selection")] public string? Selection { get; init; }
    [JsonPropertyName("keep_requested")] public LlmNumber? KeepRequested { get; init; }
    [JsonPropertyName("selected_count")] public LlmNumber? SelectedCount { get; init; }
    [JsonPropertyName("eligible_count")] public LlmNumber? EligibleCount { get; init; }
    [JsonPropertyName("perfect")] public bool? Perfect { get; init; }
    [JsonPropertyName("models")] public IReadOnlyList<StorageModel>? Models { get; init; }
    [JsonPropertyName("library_gb")] public LlmNumber? LibraryGb { get; init; }
    [JsonPropertyName("os_reserve_gb")] public LlmNumber? OsReserveGb { get; init; }
    [JsonPropertyName("scratch_policy")] public ScratchPolicy? ScratchPolicy { get; init; }
    [JsonPropertyName("download_scratch_gb")] public LlmNumber? DownloadScratchGb { get; init; }
    [JsonPropertyName("headroom_percent")] public LlmNumber? HeadroomPercent { get; init; }
    [JsonPropertyName("need_gb")] public LlmNumber? NeedGb { get; init; }
    [JsonPropertyName("target_capacity_gb")] public LlmNumber? TargetCapacityGb { get; init; }
    /// <summary>Null when no models match or no SSD tier is large enough.</summary>
    [JsonPropertyName("minimum_ssd_gb")] public LlmNumber? MinimumSsdGb { get; init; }
    [JsonPropertyName("suggested_ssd_gb")] public LlmNumber? SuggestedSsdGb { get; init; }
    [JsonPropertyName("estimate_notice")] public string? EstimateNotice { get; init; }
    [JsonPropertyName("warnings")] public IReadOnlyList<string>? Warnings { get; init; }
}

public sealed record StorageModel
{
    [JsonPropertyName("name")] public string? Name { get; init; }
    [JsonPropertyName("best_quant")] public string? BestQuant { get; init; }
    [JsonPropertyName("fit_level")] public string? FitLevel { get; init; }
    [JsonPropertyName("runtime")] public string? Runtime { get; init; }
    [JsonPropertyName("score")] public LlmNumber? Score { get; init; }
    [JsonPropertyName("disk_size_gb")] public LlmNumber? DiskSizeGb { get; init; }
    [JsonPropertyName("effective_context_length")] public LlmNumber? EffectiveContextLength { get; init; }

    [JsonIgnore] public FitLevel? Fit => LlmFitTerms.ParseFitLevel(FitLevel);
    [JsonIgnore] public Runtime? RuntimeKind => LlmFitTerms.ParseRuntime(Runtime);
}

/// <summary>llmfit's scratch policy: <c>{"mode":"auto"}</c> or <c>{"mode":"fixed","size_gb":N}</c>.</summary>
public sealed record ScratchPolicy
{
    [JsonPropertyName("mode")] public string? Mode { get; init; }
    [JsonPropertyName("size_gb")] public LlmNumber? SizeGb { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Other { get; init; }
}
