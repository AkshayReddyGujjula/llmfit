using System.Globalization;
using LlmFitWindows.Core.Engine;

namespace LlmFitWindows.Core.ViewState.Plan;

/// <summary>
/// The Plan page's what-if: llmfit's own hardware overrides, profile and context cap, passed to every Plan call
/// (plan, concurrency, storage and the what-if <c>fit</c>) and to no other page. Values are passed as typed;
/// llmfit checks them and its own error text is shown. The only rule enforced here is llmfit's own flag conflicts
/// (<c>main.rs:244-270</c>): <c>--profile</c> with any sizing flag, <c>--memory</c> with <c>--memory-percent</c>, and
/// <c>--ram</c> with <c>--ram-percent</c>.
/// </summary>
public sealed record WhatIfInput
{
    public static readonly WhatIfInput None = new();

    /// <summary><c>--memory</c>: GPU VRAM in llmfit's size syntax ("8G", "24000M", "1.5T").</summary>
    public string? Memory { get; init; }
    /// <summary><c>--memory-percent</c>.</summary>
    public double? MemoryPercent { get; init; }
    /// <summary><c>--ram</c>: system RAM in llmfit's size syntax.</summary>
    public string? Ram { get; init; }
    /// <summary><c>--ram-percent</c>.</summary>
    public double? RamPercent { get; init; }
    /// <summary><c>--cpu-cores</c>.</summary>
    public int? CpuCores { get; init; }
    /// <summary><c>--profile</c>: a name from <c>hardware list</c>, or a path to a profile JSON.</summary>
    public string? Profile { get; init; }
    /// <summary><c>--max-context</c>.</summary>
    public int? MaxContext { get; init; }
    /// <summary><c>OLLAMA_CONTEXT_LENGTH</c> for llmfit's process (llmfit reads it when <c>--max-context</c> is absent).</summary>
    public string? OllamaContextLength { get; init; }
    /// <summary><c>LLMFIT_DDR_BANDWIDTH</c> for llmfit's process (GB/s).</summary>
    public string? DdrBandwidth { get; init; }

    public const string OllamaContextLengthVariable = "OLLAMA_CONTEXT_LENGTH";
    public const string DdrBandwidthVariable = "LLMFIT_DDR_BANDWIDTH";

    public bool HasProfile => !string.IsNullOrWhiteSpace(Profile);

    public bool HasSizing => !string.IsNullOrWhiteSpace(Memory) || MemoryPercent is not null ||
                             !string.IsNullOrWhiteSpace(Ram) || RamPercent is not null || CpuCores is not null;

    /// <summary>True when nothing is set: llmfit uses this PC as detected.</summary>
    public bool IsEmpty => !HasProfile && !HasSizing && MaxContext is null &&
                           string.IsNullOrWhiteSpace(OllamaContextLength) && string.IsNullOrWhiteSpace(DdrBandwidth);

    /// <summary>llmfit's flag conflicts (<c>main.rs:244</c>, <c>254</c>, <c>270</c>) in the current input, as plain
    /// sentences. Empty when llmfit would accept the combination.</summary>
    public IReadOnlyList<string> Conflicts()
    {
        var c = new List<string>();
        if (!string.IsNullOrWhiteSpace(Memory) && MemoryPercent is not null)
            c.Add("llmfit does not allow --memory with --memory-percent. Choose one.");
        if (!string.IsNullOrWhiteSpace(Ram) && RamPercent is not null)
            c.Add("llmfit does not allow --ram with --ram-percent. Choose one.");
        if (HasProfile && HasSizing)
            c.Add(ProfileConflict);
        return c;
    }

    /// <summary>Why the sizing fields are off while a profile is chosen (<c>main.rs:270</c>).</summary>
    public const string ProfileConflict =
        "A hardware profile sets the hardware itself. llmfit does not allow --profile with --memory, --memory-percent, --ram, --ram-percent or --cpu-cores.";

    /// <summary>The global flags for every Plan call.</summary>
    public GlobalOptions ToGlobals() => new()
    {
        Memory = Blank(Memory),
        MemoryPercent = MemoryPercent,
        Ram = Blank(Ram),
        RamPercent = RamPercent,
        CpuCores = CpuCores,
        Profile = Blank(Profile),
        MaxContext = MaxContext,
    };

    /// <summary>The two environment variables for llmfit's process, only those set.</summary>
    public IReadOnlyDictionary<string, string?> ToEnvironment()
    {
        var env = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (Blank(OllamaContextLength) is { } o) env[OllamaContextLengthVariable] = o;
        if (Blank(DdrBandwidth) is { } d) env[DdrBandwidthVariable] = d;
        return env.Count == 0 ? LlmFitInvocation.NoEnvironment : env;
    }

    /// <summary>The invocation with this what-if's environment added (the typed client methods cannot set it).</summary>
    public LlmFitInvocation Apply(LlmFitInvocation invocation)
    {
        var env = ToEnvironment();
        return env.Count == 0 ? invocation : invocation with { Environment = env };
    }

    /// <summary>What the page shows as "what llmfit is told": the flags and variables, or "This PC as detected".</summary>
    public string Describe()
    {
        if (IsEmpty) return "This PC as llmfit detects it";
        var parts = new List<string>(ToGlobals().ToArgs());
        foreach (var (k, v) in ToEnvironment()) parts.Add($"{k}={v}");
        return string.Join(" ", parts);
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    internal static string Num(double v) => v.ToString("R", CultureInfo.InvariantCulture);
}
