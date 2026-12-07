using System.Text.Json.Serialization;

namespace LlmFitWindows.Core.Wire;

/// <summary>
/// <c>bench --json</c>: one JSON document at the end of the run (docs/json-output.md, "llmfit bench --json").
/// Which keys are set depends on the flags: <c>result</c> (one target), <c>results</c> (<c>--all</c>),
/// <c>quality_results</c> (with <c>routing</c> and <c>runner_ups</c> for <c>--routing</c>), or the tool-probe
/// fields at the top level (<c>--tool-calls</c>).
/// </summary>
public sealed record BenchDocument
{
    [JsonPropertyName("result")] public BenchResult? Result { get; init; }
    [JsonPropertyName("results")] public IReadOnlyList<BenchResult>? Results { get; init; }
    [JsonPropertyName("quality_results")] public IReadOnlyList<QualityResult>? QualityResults { get; init; }
    [JsonPropertyName("routing")] public IReadOnlyList<RoutingPick>? Routing { get; init; }
    [JsonPropertyName("runner_ups")] public IReadOnlyList<RoutingPick>? RunnerUps { get; init; }

    // --tool-calls prints the probe object itself, with no wrapper.
    [JsonPropertyName("model")] public string? Model { get; init; }
    [JsonPropertyName("provider")] public string? Provider { get; init; }
    /// <summary>called, no_tool_call or malformed, one per attempt.</summary>
    [JsonPropertyName("attempts")] public IReadOnlyList<string>? Attempts { get; init; }
    [JsonPropertyName("passed")] public LlmNumber? Passed { get; init; }
    /// <summary>ok, flaky or broken.</summary>
    [JsonPropertyName("verdict")] public string? Verdict { get; init; }

    /// <summary>True when the document holds any of the shapes above.</summary>
    [JsonIgnore]
    public bool HasContent => Result is not null || Results is not null || QualityResults is not null || Verdict is not null;
}

public sealed record BenchResult
{
    [JsonPropertyName("model")] public string? Model { get; init; }
    [JsonPropertyName("provider")] public string? Provider { get; init; }
    [JsonPropertyName("runs")] public IReadOnlyList<BenchRun>? Runs { get; init; }
    [JsonPropertyName("summary")] public BenchSummary? Summary { get; init; }
}

public sealed record BenchRun
{
    [JsonPropertyName("ttft_ms")] public LlmNumber? TtftMs { get; init; }
    [JsonPropertyName("tps")] public LlmNumber? Tps { get; init; }
    [JsonPropertyName("total_ms")] public LlmNumber? TotalMs { get; init; }
    [JsonPropertyName("prompt_tokens")] public LlmNumber? PromptTokens { get; init; }
    [JsonPropertyName("output_tokens")] public LlmNumber? OutputTokens { get; init; }
}

public sealed record BenchSummary
{
    [JsonPropertyName("num_runs")] public LlmNumber? NumRuns { get; init; }
    [JsonPropertyName("avg_ttft_ms")] public LlmNumber? AvgTtftMs { get; init; }
    [JsonPropertyName("avg_tps")] public LlmNumber? AvgTps { get; init; }
    [JsonPropertyName("min_tps")] public LlmNumber? MinTps { get; init; }
    [JsonPropertyName("max_tps")] public LlmNumber? MaxTps { get; init; }
    [JsonPropertyName("avg_total_ms")] public LlmNumber? AvgTotalMs { get; init; }
    [JsonPropertyName("avg_output_tokens")] public LlmNumber? AvgOutputTokens { get; init; }
}

public sealed record QualityResult
{
    [JsonPropertyName("model")] public string? Model { get; init; }
    [JsonPropertyName("provider")] public string? Provider { get; init; }
    [JsonPropertyName("roles")] public IReadOnlyList<QualityRole>? Roles { get; init; }
    [JsonPropertyName("test_results")] public IReadOnlyList<QualityTest>? TestResults { get; init; }
    [JsonPropertyName("overall_quality")] public LlmNumber? OverallQuality { get; init; }
    [JsonPropertyName("overall_speed")] public LlmNumber? OverallSpeed { get; init; }
    [JsonPropertyName("overall_composite")] public LlmNumber? OverallComposite { get; init; }
}

public sealed record QualityRole
{
    [JsonPropertyName("role")] public string? Role { get; init; }
    [JsonPropertyName("quality")] public LlmNumber? Quality { get; init; }
    [JsonPropertyName("speed")] public LlmNumber? Speed { get; init; }
    [JsonPropertyName("composite")] public LlmNumber? Composite { get; init; }
    [JsonPropertyName("test_count")] public LlmNumber? TestCount { get; init; }
}

public sealed record QualityTest
{
    [JsonPropertyName("test_name")] public string? TestName { get; init; }
    [JsonPropertyName("role")] public string? Role { get; init; }
    [JsonPropertyName("quality")] public LlmNumber? Quality { get; init; }
    [JsonPropertyName("tok_per_sec")] public LlmNumber? TokPerSec { get; init; }
    [JsonPropertyName("composite")] public LlmNumber? Composite { get; init; }
    [JsonPropertyName("response_preview")] public string? ResponsePreview { get; init; }
    [JsonPropertyName("ttft_ms")] public LlmNumber? TtftMs { get; init; }
    [JsonPropertyName("wall_time_sec")] public LlmNumber? WallTimeSec { get; init; }
    [JsonPropertyName("eval_tokens")] public LlmNumber? EvalTokens { get; init; }
    [JsonPropertyName("error")] public string? Error { get; init; }
}

/// <summary>A <c>routing[]</c> or <c>runner_ups[]</c> entry. <c>note</c> is set on runner-ups only.</summary>
public sealed record RoutingPick
{
    [JsonPropertyName("role")] public string? Role { get; init; }
    [JsonPropertyName("model")] public string? Model { get; init; }
    [JsonPropertyName("quality")] public LlmNumber? Quality { get; init; }
    [JsonPropertyName("speed")] public LlmNumber? Speed { get; init; }
    [JsonPropertyName("composite")] public LlmNumber? Composite { get; init; }
    [JsonPropertyName("note")] public string? Note { get; init; }
}
