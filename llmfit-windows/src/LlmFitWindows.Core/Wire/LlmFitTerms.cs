namespace LlmFitWindows.Core.Wire;

/// <summary>llmfit's fit levels, best first.</summary>
public enum FitLevel { Perfect, Good, Marginal, TooTight }

/// <summary>llmfit's five run paths.</summary>
public enum RunMode { Gpu, TensorParallel, MoeOffload, CpuOffload, CpuOnly }

/// <summary>llmfit's inference runtimes.</summary>
public enum Runtime { LlamaCpp, Mlx, Vllm, BitnetCpp, Unsupported }

/// <summary>
/// Reads llmfit's enumerated words in all three spellings it prints, and gives back llmfit's own CLI display
/// string. llmfit prints:
/// <list type="bullet">
/// <item>display strings on <c>fit</c>, <c>info</c> and <c>recommend</c> by default ("Too Tight", "CPU+GPU", "llama.cpp");</item>
/// <item>machine codes with <c>--codes</c> ("too_tight", "cpu_offload", "llamacpp");</item>
/// <item>Rust variant names on <c>diff</c>, <c>plan</c>, <c>concurrency</c> and <c>storage</c> ("TooTight", "CpuOffload", "LlamaCpp").</item>
/// </list>
/// Pages show the text llmfit printed; these helpers are for badges, colours, sorting and grouping only.
/// </summary>
public static class LlmFitTerms
{
    public static FitLevel? ParseFitLevel(string? s) => Key(s) switch
    {
        "perfect" => FitLevel.Perfect,
        "good" => FitLevel.Good,
        "marginal" => FitLevel.Marginal,
        "tootight" => FitLevel.TooTight,
        _ => null,
    };

    public static RunMode? ParseRunMode(string? s) => Key(s) switch
    {
        "gpu" => RunMode.Gpu,
        "tp" or "tensorparallel" => RunMode.TensorParallel,
        "moe" or "moeoffload" => RunMode.MoeOffload,
        "cpu+gpu" or "cpuoffload" => RunMode.CpuOffload,
        "cpu" or "cpuonly" => RunMode.CpuOnly,
        _ => null,
    };

    public static Runtime? ParseRuntime(string? s) => Key(s) switch
    {
        "llama.cpp" or "llamacpp" => Runtime.LlamaCpp,
        "mlx" => Runtime.Mlx,
        "vllm" => Runtime.Vllm,
        "bitnet.cpp" or "bitnetcpp" => Runtime.BitnetCpp,
        "unsupported" => Runtime.Unsupported,
        _ => null,
    };

    /// <summary>A capability display label or code to llmfit's stable code (vision, tool_use, audio, tts).</summary>
    public static string? CapabilityCode(string? s) => Key(s) switch
    {
        "vision" => "vision",
        "tooluse" => "tool_use",
        "audio" => "audio",
        "tts" or "texttospeech" => "tts",
        _ => null,
    };

    /// <summary>llmfit's CLI display string for a fit level.</summary>
    public static string Display(FitLevel v) => v switch
    {
        FitLevel.Perfect => "Perfect",
        FitLevel.Good => "Good",
        FitLevel.Marginal => "Marginal",
        _ => "Too Tight",
    };

    /// <summary>llmfit's CLI display string for a run mode.</summary>
    public static string Display(RunMode v) => v switch
    {
        RunMode.Gpu => "GPU",
        RunMode.TensorParallel => "TP",
        RunMode.MoeOffload => "MoE",
        RunMode.CpuOffload => "CPU+GPU",
        _ => "CPU",
    };

    /// <summary>llmfit's CLI display string for a runtime.</summary>
    public static string Display(Runtime v) => v switch
    {
        Runtime.LlamaCpp => "llama.cpp",
        Runtime.Mlx => "MLX",
        Runtime.Vllm => "vLLM",
        Runtime.BitnetCpp => "bitnet.cpp",
        _ => "unsupported",
    };

    /// <summary>The CLI display string for any spelling of a fit level, or the text unchanged when unknown, or "-".</summary>
    public static string ShowFitLevel(string? s) => ParseFitLevel(s) is { } v ? Display(v) : Show(s);

    public static string ShowRunMode(string? s) => ParseRunMode(s) is { } v ? Display(v) : Show(s);

    public static string ShowRuntime(string? s) => ParseRuntime(s) is { } v ? Display(v) : Show(s);

    private static string Show(string? s) => string.IsNullOrWhiteSpace(s) ? LlmNumber.Missing : s;

    /// <summary>Lower case, spaces, underscores and dashes removed ("Too Tight", "too_tight", "TooTight" all give
    /// "tootight"). Dots and plus signs are kept ("llama.cpp", "cpu+gpu").</summary>
    private static string Key(string? s) =>
        s is null ? "" : new string(s.Trim().ToLowerInvariant().Where(c => c is not (' ' or '_' or '-')).ToArray());
}
