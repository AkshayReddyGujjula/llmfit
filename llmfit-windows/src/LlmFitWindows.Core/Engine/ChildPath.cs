using System.Security;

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
    public static void Set(IDictionary<string, string?> env) => Set(env, PathOfWindows);

    internal static void Set(IDictionary<string, string?> env, Func<EnvironmentVariableTarget, string?> pathOfWindows)
    {
        env.TryGetValue("LLAMA_CPP_PATH", out var llamaCpp);
        env.TryGetValue("PATH", out var own);
        string?[] paths = [llamaCpp, own, pathOfWindows(EnvironmentVariableTarget.Machine), pathOfWindows(EnvironmentVariableTarget.User)];
        env["PATH"] = string.Join(';', paths
            .SelectMany(p => (p ?? "").Split(';'))
            .Where(folder => !string.IsNullOrWhiteSpace(folder))
            .DistinctBy(folder => folder.Trim().Trim('"').TrimEnd('\\'), StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>PATH as Windows keeps it for new programs, with its %VARIABLES% filled in, or null when it cannot be read.</summary>
    private static string? PathOfWindows(EnvironmentVariableTarget target)
    {
        try { return Environment.GetEnvironmentVariable("PATH", target); }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException) { return null; }
    }
}
