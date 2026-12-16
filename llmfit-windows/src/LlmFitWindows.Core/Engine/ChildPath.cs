using System.Security;
using Microsoft.Win32;

namespace LlmFitWindows.Core.Engine;

/// <summary>
/// The PATH for llmfit and the chat terminal, worked out again at every start. The app keeps the PATH of the program
/// that opened it, for example a browser that was already running when llama.cpp was installed, so the PATH Windows
/// has now is added to it. The llama.cpp folder (<c>LLAMA_CPP_PATH</c>, from Settings or from Windows) goes first:
/// llmfit looks in that folder for "llama-server" without ".exe", so on Windows it only finds the programs on PATH.
/// </summary>
internal static class ChildPath
{
    /// <summary>Sets PATH in a child's environment.</summary>
    public static void Set(IDictionary<string, string?> env) => Set(env, OfWindows);

    /// <summary>Sets PATH for llmfit: the same, but without the folder of Windows' old program wmic, unless
    /// <see cref="KeepsWmic"/>. When PowerShell names no usable graphics card, llmfit 1.1.24 asks wmic, takes the heading
    /// of its answer for a card called "Name", and works out memory and speeds for it. Without wmic it goes on as on a new
    /// Windows 11, which has no wmic any more.</summary>
    public static void SetForLlmFit(IDictionary<string, string?> env)
    {
        Set(env);
        if (!KeepsWmic) env["PATH"] = WithoutWmic(env["PATH"]!);
    }

    internal static string WithoutWmic(string path) => string.Join(';', path.Split(';')
        .Where(folder => !folder.Trim().Trim('"').TrimEnd('\\').EndsWith(@"\system32\wbem", StringComparison.OrdinalIgnoreCase)));

    /// <summary>True on a PC with an AMD or Intel Arc card. Where PowerShell is blocked, wmic is llmfit's only way to find
    /// such a card, so it stays. Where PowerShell works, llmfit finds the card there and never asks wmic.</summary>
    internal static bool KeepsWmic => s_keepsWmic.Value;

    private static readonly Lazy<bool> s_keepsWmic = new(() => IsAmdOrArc(DisplayDrivers()));

    internal static bool IsAmdOrArc(IEnumerable<string> cards) => cards.Any(card =>
        card.Contains("AMD", StringComparison.OrdinalIgnoreCase) || card.Contains("Radeon", StringComparison.OrdinalIgnoreCase)
        || card.Contains("Arc(", StringComparison.OrdinalIgnoreCase) || card.Contains("Arc ", StringComparison.OrdinalIgnoreCase));

    /// <summary>The names of the graphics drivers in the registry. Empty when they cannot be read.</summary>
    private static List<string> DisplayDrivers()
    {
        var names = new List<string>();
        try
        {
            using var drivers = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            foreach (var number in drivers?.GetSubKeyNames().Where(n => n.All(char.IsAsciiDigit)) ?? [])
            {
                using var driver = drivers!.OpenSubKey(number);
                if (driver?.GetValue("DriverDesc") is string name) names.Add(name);
            }
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException) { }
        return names;
    }

    internal static void Set(IDictionary<string, string?> env, Func<string, EnvironmentVariableTarget, string?> ofWindows)
    {
        env.TryGetValue("LLAMA_CPP_PATH", out var llamaCpp);
        if (string.IsNullOrWhiteSpace(llamaCpp))
            llamaCpp = ofWindows("LLAMA_CPP_PATH", EnvironmentVariableTarget.User) ?? ofWindows("LLAMA_CPP_PATH", EnvironmentVariableTarget.Machine);
        env.TryGetValue("PATH", out var own);
        string?[] paths = [llamaCpp, own, ofWindows("PATH", EnvironmentVariableTarget.Machine), ofWindows("PATH", EnvironmentVariableTarget.User)];
        env["PATH"] = string.Join(';', paths
            .SelectMany(p => (p ?? "").Split(';'))
            .Where(folder => !string.IsNullOrWhiteSpace(folder))
            .DistinctBy(folder => folder.Trim().Trim('"').TrimEnd('\\'), StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>The variable as Windows keeps it for new programs, with its %VARIABLES% filled in. Null when there is none
    /// or it cannot be read.</summary>
    private static string? OfWindows(string name, EnvironmentVariableTarget target)
    {
        try { return Environment.GetEnvironmentVariable(name, target); }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException) { return null; }
    }
}
