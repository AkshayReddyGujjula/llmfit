using System.Text.Json;
using System.Text.Json.Serialization;

namespace LlmFitWindows.Core.Wire;

// llmfit's JSON, field for field, with llmfit's own key names. Every field is optional: a key llmfit leaves out,
// or prints as null, stays null, and a page shows "-" for it. Unknown keys are ignored. Numbers are LlmNumber
// (the text llmfit printed). Nothing here computes, rounds or corrects anything.

/// <summary>The <c>system</c> object printed by <c>system</c>, <c>fit</c>, <c>info</c>, <c>recommend</c> and
/// <c>storage</c> (llmfit's <c>system_json</c>). Memory figures are binary GiB, rounded by llmfit.</summary>
public sealed record SystemSpecs
{
    [JsonPropertyName("total_ram_gb")] public LlmNumber? TotalRamGb { get; init; }
    [JsonPropertyName("available_ram_gb")] public LlmNumber? AvailableRamGb { get; init; }
    [JsonPropertyName("cpu_cores")] public LlmNumber? CpuCores { get; init; }
    [JsonPropertyName("cpu_name")] public string? CpuName { get; init; }
    [JsonPropertyName("has_gpu")] public bool? HasGpu { get; init; }
    [JsonPropertyName("gpu_vram_gb")] public LlmNumber? GpuVramGb { get; init; }
    [JsonPropertyName("gpu_available_gb")] public LlmNumber? GpuAvailableGb { get; init; }
    [JsonPropertyName("gpu_name")] public string? GpuName { get; init; }
    [JsonPropertyName("gpu_count")] public LlmNumber? GpuCount { get; init; }
    [JsonPropertyName("unified_memory")] public bool? UnifiedMemory { get; init; }
    /// <summary>CUDA, Metal, ROCm, Vulkan, SYCL, CPU (ARM), CPU (x86), NPU (Ascend).</summary>
    [JsonPropertyName("backend")] public string? Backend { get; init; }
    [JsonPropertyName("gpus")] public IReadOnlyList<GpuGroup>? Gpus { get; init; }
}

/// <summary>One <c>system.gpus[]</c> entry: a group of identical cards.</summary>
public sealed record GpuGroup
{
    [JsonPropertyName("name")] public string? Name { get; init; }
    /// <summary>Per-card VRAM. Multiply by <see cref="Count"/> for the group (llmfit's note; the app does not).</summary>
    [JsonPropertyName("vram_gb")] public LlmNumber? VramGb { get; init; }
    [JsonPropertyName("backend")] public string? Backend { get; init; }
    [JsonPropertyName("count")] public LlmNumber? Count { get; init; }
    [JsonPropertyName("unified_memory")] public bool? UnifiedMemory { get; init; }
    [JsonPropertyName("free_vram_gb")] public LlmNumber? FreeVramGb { get; init; }
    [JsonPropertyName("memory_bandwidth_gbps")] public LlmNumber? MemoryBandwidthGbps { get; init; }
    [JsonPropertyName("pcie_links")] public IReadOnlyList<PcieLink>? PcieLinks { get; init; }
}

/// <summary>One negotiated PCIe link.</summary>
public sealed record PcieLink
{
    [JsonPropertyName("index")] public LlmNumber? Index { get; init; }
    [JsonPropertyName("generation")] public LlmNumber? Generation { get; init; }
    [JsonPropertyName("width")] public LlmNumber? Width { get; init; }
    [JsonPropertyName("max_generation")] public LlmNumber? MaxGeneration { get; init; }
    [JsonPropertyName("max_width")] public LlmNumber? MaxWidth { get; init; }
}

/// <summary><c>llmfit system --json</c>: the system object and the llama.cpp provider status.</summary>
public sealed record SystemDocument
{
    [JsonPropertyName("system")] public SystemSpecs? System { get; init; }
    /// <summary>Keyed by provider name; today only <c>llama.cpp</c>.</summary>
    [JsonPropertyName("providers")] public IReadOnlyDictionary<string, ProviderStatus>? Providers { get; init; }
}

/// <summary>A provider's detection status from <c>system --json</c>.</summary>
public sealed record ProviderStatus
{
    [JsonPropertyName("available")] public bool? Available { get; init; }
    [JsonPropertyName("binary_style")] public string? BinaryStyle { get; init; }
    /// <summary>llmfit's own hint, for example "not in PATH, set LLAMA_CPP_PATH".</summary>
    [JsonPropertyName("detection_hint")] public string? DetectionHint { get; init; }
    [JsonPropertyName("llama_cli_path")] public string? LlamaCliPath { get; init; }
    [JsonPropertyName("llama_server_path")] public string? LlamaServerPath { get; init; }
    [JsonPropertyName("server_running")] public bool? ServerRunning { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Other { get; init; }
}

/// <summary><c>hardware list --json</c>.</summary>
public sealed record HardwareListDocument
{
    [JsonPropertyName("profiles")] public IReadOnlyList<HardwareProfileRow>? Profiles { get; init; }
    /// <summary>Profile files llmfit could not read.</summary>
    [JsonPropertyName("errors")] public IReadOnlyList<HardwareProfileError>? Errors { get; init; }
}

public sealed record HardwareProfileRow
{
    [JsonPropertyName("name")] public string? Name { get; init; }
    /// <summary>bundled or user.</summary>
    [JsonPropertyName("origin")] public string? Origin { get; init; }
    [JsonPropertyName("total_ram_gb")] public LlmNumber? TotalRamGb { get; init; }
    [JsonPropertyName("unified_memory")] public bool? UnifiedMemory { get; init; }
    [JsonPropertyName("gpu_memory_bandwidth_gbps")] public LlmNumber? GpuMemoryBandwidthGbps { get; init; }
    [JsonPropertyName("ddr_bandwidth_gbps")] public LlmNumber? DdrBandwidthGbps { get; init; }
    [JsonPropertyName("gpu_compute_tflops_fp16")] public LlmNumber? GpuComputeTflopsFp16 { get; init; }
    [JsonPropertyName("calibration_entries")] public LlmNumber? CalibrationEntries { get; init; }
}

public sealed record HardwareProfileError
{
    [JsonPropertyName("path")] public string? Path { get; init; }
    [JsonPropertyName("error")] public string? Error { get; init; }
}

/// <summary><c>hardware show &lt;name&gt; --json</c>: the profile as llmfit read it, and what it would change here.</summary>
public sealed record HardwareShowDocument
{
    [JsonPropertyName("profile")] public HardwareProfile? Profile { get; init; }
    [JsonPropertyName("origin")] public string? Origin { get; init; }
    [JsonPropertyName("effective")] public HardwareEffective? Effective { get; init; }
    [JsonPropertyName("calibration_applied")] public bool? CalibrationApplied { get; init; }
}

/// <summary>A hardware profile (llmfit's schema v1). Fields this app does not name are kept in
/// <see cref="Other"/> so a page can still list them.</summary>
public sealed record HardwareProfile
{
    [JsonPropertyName("name")] public string? Name { get; init; }
    [JsonPropertyName("schema_version")] public LlmNumber? SchemaVersion { get; init; }
    [JsonPropertyName("description")] public string? Description { get; init; }
    [JsonPropertyName("hardware")] public IReadOnlyDictionary<string, JsonElement>? Hardware { get; init; }
    [JsonPropertyName("match")] public IReadOnlyDictionary<string, JsonElement>? Match { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Other { get; init; }
}

public sealed record HardwareEffective
{
    [JsonPropertyName("total_ram_gb")] public LlmNumber? TotalRamGb { get; init; }
    [JsonPropertyName("unified_memory")] public bool? UnifiedMemory { get; init; }
    [JsonPropertyName("gpu_vram_gb")] public LlmNumber? GpuVramGb { get; init; }
    [JsonPropertyName("gpu_bandwidth_gbps")] public LlmNumber? GpuBandwidthGbps { get; init; }
    [JsonPropertyName("efficiency")] public LlmNumber? Efficiency { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Other { get; init; }
}

/// <summary><c>hardware path --json</c>: where llmfit looks for user profiles.</summary>
public sealed record HardwarePathDocument
{
    [JsonPropertyName("path")] public string? Path { get; init; }
    [JsonPropertyName("exists")] public bool? Exists { get; init; }
}

/// <summary><c>doctor</c>: llmfit prints a Markdown report even with --json. Kept exactly as printed.</summary>
public sealed record DoctorReport(string Markdown);

/// <summary>llmfit's structured failure: <c>{"error":{"kind","message"}}</c> on stdout with exit code 1.</summary>
public sealed record ErrorDocument
{
    [JsonPropertyName("error")] public ErrorInfo? Error { get; init; }
}

public sealed record ErrorInfo
{
    [JsonPropertyName("kind")] public string? Kind { get; init; }
    [JsonPropertyName("message")] public string? Message { get; init; }
}
