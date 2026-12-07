using System.Globalization;

namespace LlmFitWindows.Core.Engine;

/// <summary>
/// llmfit's global flags. Every value is passed to llmfit as typed; llmfit checks them (for example
/// <c>--profile</c> with <c>--memory</c> is llmfit's own usage error, shown to the user with llmfit's text).
/// Null or empty means the flag is not passed.
/// </summary>
public sealed record GlobalOptions
{
    public static readonly GlobalOptions None = new();

    /// <summary><c>--memory</c>: GPU VRAM override, in llmfit's size syntax ("32G", "32000M", "1.5T").</summary>
    public string? Memory { get; init; }

    /// <summary><c>--memory-percent</c>: use this percentage of detected GPU VRAM.</summary>
    public double? MemoryPercent { get; init; }

    /// <summary><c>--ram</c>: system RAM override, in llmfit's size syntax.</summary>
    public string? Ram { get; init; }

    /// <summary><c>--ram-percent</c>: use this percentage of detected system RAM.</summary>
    public double? RamPercent { get; init; }

    /// <summary><c>--cpu-cores</c>.</summary>
    public int? CpuCores { get; init; }

    /// <summary><c>--profile</c>: a hardware profile name (from <c>hardware list</c>) or a path to a profile JSON.</summary>
    public string? Profile { get; init; }

    /// <summary><c>--llama-cpp-path</c>: the llama.cpp folder the user chose in Settings. Passed only when set;
    /// see <see cref="LlamaCppLocation"/>.</summary>
    public string? LlamaCppPath { get; init; }

    /// <summary><c>--max-context</c>: cap the context length for memory estimates (tokens).</summary>
    public int? MaxContext { get; init; }

    /// <summary>The flags, in a stable order, to put before the subcommand. Each is one <c>--name=value</c>
    /// argument, so a value that starts with "-" is never read as a flag.</summary>
    public IReadOnlyList<string> ToArgs()
    {
        var a = new List<string>();
        if (!string.IsNullOrWhiteSpace(Memory)) a.Add("--memory=" + Memory.Trim());
        if (MemoryPercent is double mp) a.Add("--memory-percent=" + Num(mp));
        if (!string.IsNullOrWhiteSpace(Ram)) a.Add("--ram=" + Ram.Trim());
        if (RamPercent is double rp) a.Add("--ram-percent=" + Num(rp));
        if (CpuCores is int c) a.Add("--cpu-cores=" + c.ToString(CultureInfo.InvariantCulture));
        if (!string.IsNullOrWhiteSpace(Profile)) a.Add("--profile=" + Profile.Trim());
        a.AddRange(LlamaCppLocation.ArgsFor(LlamaCppPath));
        if (MaxContext is int mc) a.Add("--max-context=" + mc.ToString(CultureInfo.InvariantCulture));
        return a;
    }

    internal static string Num(double v) => v.ToString("R", CultureInfo.InvariantCulture);
}

/// <summary>
/// The one place that decides how llama.cpp is found. Today: behave exactly as llmfit does. llmfit uses
/// <c>--llama-cpp-path</c> when given, else <c>LLAMA_CPP_PATH</c>, else PATH. The app passes the flag only when
/// the user set a folder. A bundled llama.cpp later is a change to <see cref="ArgsFor"/> only.
/// </summary>
public static class LlamaCppLocation
{
    /// <summary>The arguments for the user's llama.cpp setting: none when unset.</summary>
    public static IReadOnlyList<string> ArgsFor(string? userPath) =>
        string.IsNullOrWhiteSpace(userPath) ? [] : ["--llama-cpp-path=" + userPath.Trim()];
}
