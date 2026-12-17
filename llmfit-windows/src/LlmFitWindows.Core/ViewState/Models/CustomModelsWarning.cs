namespace LlmFitWindows.Core.ViewState.Models;

/// <summary>
/// llmfit's warning that it left out the user's own models file. It prints one line on stderr, "Warning: skipping custom
/// models: cannot read ..." or "... invalid JSON in ...", and goes on with its built-in list (models.rs
/// ModelDatabase::new, load_custom_models_from), so the call itself succeeds.
/// </summary>
public static class CustomModelsWarning
{
    private const string Start = "Warning: skipping custom models: ";

    /// <summary>llmfit's reason from a call's stderr, or null when it did not print this warning.</summary>
    public static string? Reason(string? stderr)
    {
        foreach (var line in (stderr ?? "").Split('\n'))
            if (line.Trim() is var l && l.StartsWith(Start, StringComparison.Ordinal) && l[Start.Length..].Trim() is { Length: > 0 } reason)
                return reason;
        return null;
    }

    /// <summary>The sentence over the Models table.</summary>
    public static string Sentence(string reason) =>
        $"Your own models are not in this list, because llmfit skipped the file: {reason}{(reason.EndsWith('.') ? "" : ".")}";
}
