using System.Security;
using System.Text.RegularExpressions;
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
    /// Windows 11, which has no wmic any more. And without network folders that give no answer, see
    /// <see cref="NetworkFolders"/>: that can wait a moment, so not on the window's thread.</summary>
    public static void SetForLlmFit(IDictionary<string, string?> env)
    {
        Set(env);
        if (!KeepsWmic) env["PATH"] = WithoutWmic(env["PATH"]!);
        env["PATH"] = NetworkFolders.Shared.WithoutSilent(env["PATH"]!);
    }

    /// <summary>The entries of a PATH as Windows programs read it: a ";" inside quotes belongs to the folder's name. With a
    /// quote that is never closed, every ";" counts. The entries keep their quotes.</summary>
    internal static IEnumerable<string> Split(string? path)
    {
        path ??= "";
        if (!path.Contains('"') || path.Count(c => c == '"') % 2 != 0) return path.Split(';');
        var entries = new List<string>();
        var (start, quoted) = (0, false);
        for (var i = 0; i < path.Length; i++)
        {
            if (path[i] == '"') quoted = !quoted;
            else if (path[i] == ';' && !quoted)
            {
                entries.Add(path[start..i]);
                start = i + 1;
            }
        }
        entries.Add(path[start..]);
        return entries;
    }

    /// <summary>One folder as one entry of PATH.</summary>
    private static string Entry(string? folder)
    {
        var name = (folder ?? "").Trim().Trim('"').TrimEnd(';');
        return name.Contains(';') ? $"\"{name}\"" : name;
    }

    internal static string WithoutWmic(string path) => string.Join(';', Split(path)
        .Where(folder => !folder.Trim().Trim('"').TrimEnd('\\').EndsWith(@"\system32\wbem", StringComparison.OrdinalIgnoreCase)));

    /// <summary>True on a PC with a separate AMD or Intel Arc card. Where PowerShell is blocked, wmic is llmfit's only way to
    /// find such a card, so it stays. Where PowerShell works, llmfit finds the card there and never asks wmic. Graphics built
    /// into the processor do not count: beside "Name" llmfit drops them, so wmic would only bring the invented card.</summary>
    internal static bool KeepsWmic => s_keepsWmic.Value;

    private static readonly Lazy<bool> s_keepsWmic = new(() => HasSeparateAmdOrArc(DisplayDrivers()));

    internal static bool HasSeparateAmdOrArc(IEnumerable<string> cards) => cards.Any(card => !IsBuiltIn(card) &&
        (card.Contains("AMD", StringComparison.OrdinalIgnoreCase) || card.Contains("Radeon", StringComparison.OrdinalIgnoreCase)
        || card.Contains("Arc(", StringComparison.OrdinalIgnoreCase) || card.Contains("Arc ", StringComparison.OrdinalIgnoreCase)));

    /// <summary>The AMD and Arc names that are surely built into the processor: "AMD Radeon(TM) Graphics", "AMD Radeon 780M
    /// Graphics", "AMD Radeon(TM) Vega 8 Graphics", "AMD Radeon(TM) RX Vega 11 Graphics", "Intel(R) Arc(TM) Graphics",
    /// "Intel(R) Arc(TM) 140V GPU". Any other name counts as a separate card.</summary>
    private static bool IsBuiltIn(string card) => BuiltIn.IsMatch(Trademark.Replace(card, " "));

    private static readonly Regex Trademark = new(@"\((?:TM|R)\)|[™®]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex BuiltIn = new(
        @"^\s*(?:(?:AMD\s+)?Radeon\s+(?:(?:[6-8]\d0M|80[4-6]0S|(?:RX\s+)?Vega\s+(?:3|6|7|8|9|10|11))(?:\s+Graphics)?|Graphics)" +
        @"|(?:Intel\s+)?Arc\s+(?:(?:Pro\s+)?1[34]0[TV](?:\s+GPU)?(?:\s+\(\d+\s?GB\))?|Graphics(?:\s+1[34]0[TV])?))\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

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
        string?[] paths = [own, ofWindows("PATH", EnvironmentVariableTarget.Machine), ofWindows("PATH", EnvironmentVariableTarget.User)];
        env["PATH"] = string.Join(';', paths
            .SelectMany(Split)
            .Prepend(Entry(llamaCpp))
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
