using System.Diagnostics;

namespace LlmFitWindows.Core.Engine;

/// <summary>
/// Technical detail about llmfit's output that the user never sees (the JSON serializer's own text, with its path
/// and line and byte positions). Core has no logger; the app subscribes once at startup and writes these to its log:
/// <code>EngineDiagnostics.Detail += line => log.LogWarning("{Detail}", line);</code>
/// The same text is on <see cref="LlmFitResult{T}.Detail"/> and <see cref="LongCommandOutcome.Detail"/>.
/// </summary>
public static class EngineDiagnostics
{
    /// <summary>Raised with one line of detail, on the thread that read llmfit's output.</summary>
    public static event Action<string>? Detail;

    /// <summary>The exception's type and full message, for the log.</summary>
    internal static string Describe(Exception ex) => $"{ex.GetType().Name}: {ex.Message}";

    internal static void Report(string context, string detail)
    {
        var line = $"{context}: {detail}";
        try { Detail?.Invoke(line); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { Debug.WriteLine("EngineDiagnostics handler failed: " + ex.Message); }
    }
}
