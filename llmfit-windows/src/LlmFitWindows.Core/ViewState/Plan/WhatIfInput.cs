using System.Globalization;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Compare;
using LlmFitWindows.Core.ViewState.GetModels;

namespace LlmFitWindows.Core.ViewState.Plan;

/// <summary>
/// The Plan page's what-if: llmfit's own hardware overrides and profile. The context cap applies to concurrency,
/// storage and the what-if <c>fit</c>. Values are passed as typed, except the RAM speed, which is read as a
/// plain number here (llmfit's variable takes a point and silently ignores the rest);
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
    public CliInteger? CpuCores { get; init; }
    /// <summary><c>--profile</c>: a name from <c>hardware list</c>, or a path to a profile JSON.</summary>
    public string? Profile { get; init; }
    /// <summary><c>--max-context</c>.</summary>
    public CliInteger? MaxContext { get; init; }
    /// <summary><c>OLLAMA_CONTEXT_LENGTH</c> for llmfit's process (llmfit reads it when <c>--max-context</c> is absent).</summary>
    public string? OllamaContextLength { get; init; }
    /// <summary><c>LLMFIT_DDR_BANDWIDTH</c> for llmfit's process (GB/s).</summary>
    public string? DdrBandwidth { get; init; }

    public const string OllamaContextLengthVariable = "OLLAMA_CONTEXT_LENGTH";
    public const string DdrBandwidthVariable = "LLMFIT_DDR_BANDWIDTH";

    /// <summary>The sentence shown at the RAM speed box for text that is not a plain number above 0.</summary>
    public const string DdrBandwidthRefusal = "RAM speed (GB/s): enter a number above 0, for example 90.5.";

    /// <summary>The RAM speed as llmfit reads it: a point decimal, whatever Windows language it was typed in.
    /// Blank stays null; other text throws <see cref="FormatException"/> with <see cref="DdrBandwidthRefusal"/>,
    /// because llmfit would silently plan with another speed while the page says this one.</summary>
    public static string? NormalizeDdrBandwidth(string? text)
    {
        if (Blank(text) is not { } entered) return null;
        return CliNumber.TryReadDouble(entered, out var value) && double.IsFinite(value) && value > 0
            ? value.ToString(CultureInfo.InvariantCulture)
            : throw new FormatException(DdrBandwidthRefusal);
    }

    /// <summary><see cref="DdrBandwidth"/> normalized for llmfit and for the page's own line about it.</summary>
    public string? NormalizedDdrBandwidth => NormalizeDdrBandwidth(DdrBandwidth);

    public bool HasProfile => !string.IsNullOrWhiteSpace(Profile);

    public bool HasSizing => !string.IsNullOrWhiteSpace(Memory) || MemoryPercent is not null ||
                             !string.IsNullOrWhiteSpace(Ram) || RamPercent is not null || CpuCores is not null;

    /// <summary>True when one of the single values is set, beside or instead of a profile.</summary>
    public bool HasSingleValues => !(this with { Profile = null }).IsEmpty;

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
        "llmfit does not take a chosen machine together with your own graphics memory, RAM or CPU cores.";

    /// <summary>Hardware plan uses its own required context (main.rs, Commands::Plan).</summary>
    public WhatIfInput ForTab(PlanTab tab) =>
        tab == PlanTab.Plan ? this with { MaxContext = null, OllamaContextLength = null } : this;

    /// <summary>Global flags representable by the shared command builder. Apply adds wider or noncanonical integers.</summary>
    public GlobalOptions ToGlobals() => new()
    {
        Memory = Blank(Memory),
        MemoryPercent = MemoryPercent,
        Ram = Blank(Ram),
        RamPercent = RamPercent,
        CpuCores = CpuCores?.ExactInt32,
        Profile = Blank(Profile),
        MaxContext = MaxContext?.ExactInt32,
    };

    /// <summary>The two environment variables for llmfit's process, only those set.</summary>
    public IReadOnlyDictionary<string, string?> ToEnvironment()
    {
        var env = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (Blank(OllamaContextLength) is { } o) env[OllamaContextLengthVariable] = o;
        if (NormalizedDdrBandwidth is { } d) env[DdrBandwidthVariable] = d;
        return env.Count == 0 ? LlmFitInvocation.NoEnvironment : env;
    }

    /// <summary>The invocation with this what-if's environment added (the typed client methods cannot set it).</summary>
    public LlmFitInvocation Apply(LlmFitInvocation invocation)
    {
        // Clap accepts these global flags after the subcommand as well.
        if (CpuCores?.ExactInt32 is null) invocation = CliInteger.WithFlag(invocation, "--cpu-cores", CpuCores);
        if (MaxContext?.ExactInt32 is null) invocation = CliInteger.WithFlag(invocation, "--max-context", MaxContext);

        var env = ToEnvironment();
        if (invocation.Kind == LlmFitCommandKind.Plan)
        {
            // Also suppress a cap inherited from Settings or from the app's environment.
            env = new Dictionary<string, string?>(env, StringComparer.OrdinalIgnoreCase) { [OllamaContextLengthVariable] = null };
        }
        return env.Count == 0 ? invocation : invocation with { Environment = env };
    }

    /// <summary>What the page shows as "what llmfit is told": the flags and variables, or "This PC as detected".</summary>
    public string Describe()
    {
        if (IsEmpty) return "This PC as llmfit detects it";
        var parts = new List<string>(ToGlobals().ToArgs());
        if (CpuCores is { ExactInt32: null } cores) parts.Add("--cpu-cores=" + cores.Text);
        if (MaxContext is { ExactInt32: null } cap) parts.Add("--max-context=" + cap.Text);
        foreach (var (k, v) in ToEnvironment()) parts.Add($"{k}={v}");
        return string.Join(" ", parts);
    }

    /// <summary>The same as <see cref="Describe"/> in plain words, the values as typed: "16G of graphics memory and 8 CPU cores".</summary>
    public string DescribePlainly()
    {
        static string Number(double v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var parts = new List<string>();
        if (Blank(Memory) is { } memory) parts.Add(memory + " of graphics memory");
        if (MemoryPercent is { } mp) parts.Add(Number(mp) + "% of the graphics memory");
        if (Blank(Ram) is { } ram) parts.Add(ram + " of RAM");
        if (RamPercent is { } rp) parts.Add(Number(rp) + "% of the RAM");
        if (CpuCores is { } cores) parts.Add(cores.Text + " CPU cores");
        if (NormalizedDdrBandwidth is { } ddr) parts.Add($"a RAM speed of {ddr} GB/s");
        if (MaxContext is { } cap) parts.Add($"a longest context of {cap.Text}");
        if (Blank(OllamaContextLength) is { } ollama) parts.Add($"an Ollama context of {ollama}");
        var machine = Blank(Profile) ?? "this PC";
        return parts.Count switch
        {
            0 => machine,
            1 => $"{machine} with {parts[0]}",
            _ => $"{machine} with {string.Join(", ", parts.Take(parts.Count - 1))} and {parts[^1]}",
        };
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
