namespace LlmFitWindows.Core.Engine;

/// <summary>The plain sentences the runner gives for each way a call can end. llmfit's own error text is
/// always included as it printed it.</summary>
public static class LlmFitMessages
{
    public static string Missing(string? path) => string.IsNullOrWhiteSpace(path)
        ? $"The llmfit engine was not found: no engine path was given (check {EngineLocator.OverrideVariable})."
        : $"The llmfit engine was not found. Expected it at {path}.";

    public static string Timeout(TimeSpan t) =>
        $"llmfit did not finish within {t.TotalSeconds:0} seconds, so it was stopped.";

    public const string Cancelled = "Stopped.";

    /// <summary>For a call or task refused or stopped because the app is closing.</summary>
    public const string Closing = "The app is closing.";

    /// <summary>For a long task refused because another one is running.</summary>
    public static string Busy(string runningWord) =>
        $"Another long task is running ({runningWord}). Wait for it to finish or cancel it first.";

    /// <summary>The message for a non-zero exit code.</summary>
    public static string ForExit(int exitCode, string? engineError) => exitCode switch
    {
        1 => engineError is null ? "llmfit reported an error but gave no details." : $"llmfit reported an error: {engineError}",
        2 => engineError is null ? "llmfit did not accept these options." : $"llmfit did not accept these options: {engineError}",
        101 => "llmfit stopped unexpectedly (it crashed)." + (engineError is null ? "" : $" llmfit said: {engineError}"),
        _ => $"llmfit ended with exit code {exitCode}." + (engineError is null ? "" : $" llmfit said: {engineError}"),
    };

    public static string BadOutput(string detail) => $"llmfit's output could not be read: {detail}";

    /// <summary>The plain part for output that is not valid JSON (the serializer's own text goes to the log only).</summary>
    public const string BadJsonPart = "bad JSON. llmfit may have stopped part way or printed something unexpected.";

    /// <summary>The plain part for JSON that is not in the shape the app reads.</summary>
    public const string BadShapePart = "it is not in the shape the app reads.";

    /// <summary>The plain part for output past <see cref="LlmFitRunner.DefaultMaxOutputBytes"/>.</summary>
    public const string TooLargePart = "it is larger than the app reads (256 MB).";

    /// <summary>The whole message for output that is not valid JSON.</summary>
    public static string BadJson => BadOutput(BadJsonPart);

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
        var s = string.Join(" ", lines.Select(Clean));
        return s.Length > maxChars ? s[..maxChars] + "..." : s;
    }

    /// <summary>A line without terminal escape codes or other control characters, so it can be shown as text.</summary>
    private static string Clean(string line)
    {
        var noEscapes = TerminalLineSplitter.StripEscapes(line);
        return new string(noEscapes.Where(c => !char.IsControl(c)).ToArray()).Trim();
    }
}
