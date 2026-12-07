using LlmFitWindows.Core.Engine;

namespace LlmFitWindows.Core.ViewState.ModelDetail;

/// <summary>
/// llmfit's "MoE Architecture" block, which llmfit prints only as text
/// (<c>llmfit --no-dashboard info "&lt;model&gt;"</c>, no <c>--json</c>; llmfit-tui/src/display.rs
/// display_model_detail). The block is the heading <c>MoE Architecture:</c> followed by indented lines up to the
/// next blank line, for example:
/// <code>
/// MoE Architecture:
///   Experts: 2 active / 4 total per token
///   Active VRAM: 7.5 GB (vs 12.4 GB full model)
/// </code>
/// The lines are kept exactly as llmfit printed them (indent trimmed for layout); the card shows them verbatim.
/// When the heading or a known line is missing, the block is treated as absent and the card hides it.
/// </summary>
public static class MoeArchitectureText
{
    public const string Heading = "MoE Architecture:";

    /// <summary>The block's lines after the heading, or an empty list when the text has no usable block.</summary>
    public static IReadOnlyList<string> ParseLines(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];

        var splitter = new TerminalLineSplitter();
        var lines = new List<string>(splitter.Feed(text));
        if (splitter.Flush() is { } last) lines.Add(last);

        var start = lines.FindIndex(l => string.Equals(l.Trim(), Heading, StringComparison.Ordinal));
        if (start < 0) return [];

        var block = new List<string>();
        for (var i = start + 1; i < lines.Count; i++)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line)) break;
            // A section heading means the block ended without a blank line: do not swallow the next section.
            if (line.TrimEnd().EndsWith(':')) break;
            block.Add(line.Trim());
        }

        var hasKnownLine = block.Any(l =>
            l.StartsWith("Experts:", StringComparison.Ordinal)
            || l.StartsWith("Active VRAM:", StringComparison.Ordinal)
            || l.StartsWith("Offloaded:", StringComparison.Ordinal));
        return hasKnownLine ? block : [];
    }
}
