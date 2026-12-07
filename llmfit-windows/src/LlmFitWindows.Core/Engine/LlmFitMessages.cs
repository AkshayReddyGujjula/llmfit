namespace LlmFitWindows.Core.Engine;

/// <summary>The plain sentences the runner gives for each way a call can end. llmfit's own error text is
/// always included as it printed it.</summary>
public static class LlmFitMessages
{
    public static string Missing(string path) => $"The llmfit engine was not found. Expected it at {path}.";

    public static string Timeout(TimeSpan t) =>
        $"llmfit did not finish within {t.TotalSeconds:0} seconds, so it was stopped.";

    public const string Cancelled = "Stopped.";

    /// <summary>The message for a non-zero exit code.</summary>
    public static string ForExit(int exitCode, string? engineError) => exitCode switch
    {
        1 => engineError is null ? "llmfit reported an error but gave no details." : $"llmfit reported an error: {engineError}",
        2 => engineError is null ? "llmfit did not accept these options." : $"llmfit did not accept these options: {engineError}",
        101 => "llmfit stopped unexpectedly (it crashed)." + (engineError is null ? "" : $" llmfit said: {engineError}"),
        _ => $"llmfit ended with exit code {exitCode}." + (engineError is null ? "" : $" llmfit said: {engineError}"),
    };

    public static string BadOutput(string detail) => $"llmfit's output could not be read: {detail}";

    /// <summary>The first meaningful lines of a block of text, joined into one line, or null if it is blank.
    /// clap's "Usage:" and "For more information" lines are dropped.</summary>
    public static string? FirstLines(string? text, int maxLines = 3, int maxChars = 600)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var lines = text.Replace("\r", "").Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0
                        && !l.StartsWith("Usage:", StringComparison.Ordinal)
                        && !l.StartsWith("For more information", StringComparison.Ordinal))
            .Take(maxLines)
            .ToList();
        if (lines.Count == 0) return null;
        var s = string.Join(" ", lines);
        return s.Length > maxChars ? s[..maxChars] + "..." : s;
    }
}
