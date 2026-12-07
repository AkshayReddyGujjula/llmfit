using LlmFitWindows.Core.Engine;

namespace LlmFitWindows.Core.Wire;

/// <summary>One row of llmfit's hf-search table.</summary>
public sealed record HfSearchRow(string Repository, string Type);

/// <summary>
/// <c>hf-search</c>: llmfit prints a text table even with --json (llmfit-tui/src/main.rs <c>run_hf_search</c>).
/// llmfit exits 0 in every case, and an offline machine prints the same "No GGUF models found" line as a search
/// with no hits, so <see cref="NoResults"/> cannot tell the two apart; a page may show the network state
/// (<see cref="INetworkStatus"/>) beside it.
/// </summary>
public sealed record HfSearchResult
{
    /// <summary>The query as llmfit echoed it.</summary>
    public string? Query { get; init; }

    public IReadOnlyList<HfSearchRow> Rows { get; init; } = [];

    /// <summary>True when llmfit printed its "No GGUF models found" line.</summary>
    public bool NoResults { get; init; }

    /// <summary>llmfit's own line for an empty result, as printed.</summary>
    public string? NoResultsMessage { get; init; }

    /// <summary>The whole text llmfit printed.</summary>
    public string Text { get; init; } = "";

    public const string NoResultsLine = "No GGUF models found. Try a different search term.";

    private const string SearchingPrefix = "Searching HuggingFace for GGUF models matching '";

    /// <summary>Reads llmfit's hf-search text. Throws <see cref="LlmFitFormatException"/> when it is not that text.</summary>
    public static HfSearchResult Parse(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var first = lines.FirstOrDefault(l => l.Length > 0) ?? "";
        if (!first.StartsWith(SearchingPrefix, StringComparison.Ordinal))
            throw new LlmFitFormatException("hf-search did not print its \"Searching HuggingFace\" line");
        var query = first.EndsWith("'...", StringComparison.Ordinal) ? first[SearchingPrefix.Length..^4] : null;

        var noResults = lines.FirstOrDefault(l => l.StartsWith("No GGUF models found", StringComparison.Ordinal));
        if (noResults is not null)
            return new HfSearchResult { Query = query, NoResults = true, NoResultsMessage = noResults.TrimEnd(), Text = text };

        var header = Array.FindIndex(lines, l => l.StartsWith("Repository", StringComparison.Ordinal) && l.TrimEnd().EndsWith("Type", StringComparison.Ordinal));
        if (header < 0 || header + 1 >= lines.Length || !lines[header + 1].StartsWith("-----", StringComparison.Ordinal))
            throw new LlmFitFormatException("hf-search printed no result table");
        var rows = new List<HfSearchRow>();
        for (var i = header + 2; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd();
            if (line.Length == 0) break;
            // "{id:<50} {type}": the id never holds a space; a longer id simply pushes the type right.
            var space = line.IndexOf(' ');
            rows.Add(space < 0 ? new HfSearchRow(line, "") : new HfSearchRow(line[..space], line[space..].Trim()));
        }
        return new HfSearchResult { Query = query, Rows = rows, Text = text };
    }
}
