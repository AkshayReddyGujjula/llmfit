using System.Diagnostics;
using System.Text;
using LlmFitWindows.Core.Engine;

namespace LlmFitWindows.Core.ViewState.GetModels;

/// <summary>What the user asked <c>run</c> for. Null values leave llmfit's defaults (port 8080, all GPU layers,
/// 4096 context).</summary>
public sealed record RunRequest
{
    /// <summary>A GGUF path, or part of a GGUF file name in llmfit's models folder (llmfit matches it).</summary>
    public required string Model { get; init; }
    public int? Port { get; init; }
    public int? Ngl { get; init; }
    public int? CtxSize { get; init; }
}

/// <summary>Opens a new console window. The app does not watch or capture it.</summary>
public interface ITerminalLauncher
{
    /// <summary>Starts <paramref name="start"/>. False, with a plain reason, when Windows would not start it.</summary>
    bool TryOpen(ProcessStartInfo start, out string? reason);
}

/// <summary>The real launcher: <see cref="Process.Start(ProcessStartInfo)"/>. A console program started from this
/// windowed app gets its own new console window.</summary>
public sealed class ConsoleTerminalLauncher : ITerminalLauncher
{
    public bool TryOpen(ProcessStartInfo start, out string? reason)
    {
        try
        {
            using var p = Process.Start(start);
            reason = p is null ? "Windows did not open the terminal window." : null;
            return p is not null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            reason = "Windows did not open the terminal window: " + ex.Message;
            return false;
        }
    }
}

/// <summary>
/// "Chat in a terminal": a new console window running <c>llmfit run &lt;model&gt;</c>, llmfit's own interactive chat
/// (llama-cli), exactly as on the command line. The window is <c>cmd.exe /k</c>, so it stays open after llmfit
/// ends and llmfit's own messages (for example "llama-cli not found in PATH.") stay readable. The arguments come
/// from <see cref="LlmFitCommands.Run"/> with the user's settings applied by <see cref="EngineDefaults.ApplyTo"/>
/// (the llama.cpp folder through <see cref="LlamaCppLocation"/>), the same as every other llmfit call.
/// </summary>
public static class ChatTerminal
{
    /// <summary>Characters cmd.exe would read even inside double quotes, refused in any argument.</summary>
    private static readonly char[] Refused = ['"', '%', '\r', '\n', '\0'];

    /// <summary>The invocation for the chat: <c>run &lt;model&gt;</c> with the optional GPU layers and context, and
    /// <c>LLMFIT_MODELS_DIR</c> when the page sets a models folder.</summary>
    public static LlmFitInvocation Invocation(RunRequest r, string? modelsDir) =>
        GetModelsSession.WithModelsDir(
            LlmFitCommands.Run(new RunOptions { Model = r.Model.Trim(), Ngl = r.Ngl, CtxSize = r.CtxSize }), modelsDir);

    /// <summary>The process to start, or null with a reason (engine missing, an argument cmd.exe cannot carry).</summary>
    public static ProcessStartInfo? Build(string exePath, EngineDefaults defaults, RunRequest r, string? modelsDir,
        out string? reason)
    {
        if (string.IsNullOrWhiteSpace(r.Model))
        {
            reason = "Type a model file name or path first.";
            return null;
        }
        if (!File.Exists(exePath))
        {
            reason = LlmFitMessages.Missing(exePath);
            return null;
        }
        var inv = defaults.ApplyTo(Invocation(r, modelsDir));
        var args = inv.ToArgumentList();
        reason = LlmFitInvocation.Check(args);
        if (reason is not null) return null;
        foreach (var a in args.Prepend(exePath))
        {
            if (a.IndexOfAny(Refused) >= 0)
            {
                reason = $"The terminal window cannot pass \"{a}\" to llmfit: it holds a quote, a percent sign or a line break.";
                return null;
            }
        }

        // cmd /s /k "<line>": with /s, cmd removes the first and the last quote and runs the rest as typed.
        var line = new StringBuilder();
        line.Append('"').Append(exePath).Append('"');
        foreach (var a in args) line.Append(" \"").Append(a).Append('"');

        var start = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            Arguments = "/d /v:off /s /k \"" + line + "\"",
            UseShellExecute = false,
            CreateNoWindow = false,
            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        };
        foreach (var (k, v) in inv.Environment)
        {
            if (v is null) start.Environment.Remove(k);
            else start.Environment[k] = v;
        }
        return start;
    }
}
