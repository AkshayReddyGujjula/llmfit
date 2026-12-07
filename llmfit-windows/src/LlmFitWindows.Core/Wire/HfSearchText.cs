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

    /// <summary>llmfit's footer after a complete table (main.rs run_hf_search).</summary>
    public const string FooterLine = "To download: llmfit download <repository>";

    /// <summary>
    /// Reads llmfit's hf-search text. Throws <see cref="LlmFitFormatException"/> when it is not that text or the text
    /// is incomplete: every row must be a whole <c>owner/name</c> id followed by its type, and the table must end with
    /// llmfit's footer, so output cut off part way (a crash, a closed pipe) never yields a partial repository id.
    /// </summary>
    public static HfSearchResult Parse(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var first = lines.FirstOrDefault(l => l.Length > 0) ?? "";
        if (!first.StartsWith(SearchingPrefix, StringComparison.Ordinal))
            throw new LlmFitFormatException("hf-search did not print its \"Searching HuggingFace\" line");
        var query = first.EndsWith("'...", StringComparison.Ordinal) ? first[SearchingPrefix.Length..^4] : null;

        var noResults = lines.FirstOrDefault(l => l.TrimEnd() == NoResultsLine);
        if (noResults is not null)
            return new HfSearchResult { Query = query, NoResults = true, NoResultsMessage = noResults.TrimEnd(), Text = text };

        var header = Array.FindIndex(lines, l => l.StartsWith("Repository ", StringComparison.Ordinal) && l.TrimEnd().EndsWith(" Type", StringComparison.Ordinal));
        if (header < 0 || header + 1 >= lines.Length || lines[header + 1].TrimEnd() != new string('-', 65))
            throw new LlmFitFormatException("hf-search printed no result table");
        var rows = new List<HfSearchRow>();
        var i = header + 2;
        for (; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd();
            if (line.Length == 0) break;
            // "{id:<50} {type}": the id never holds a space; a longer id simply pushes the type right.
            var space = line.IndexOf(' ');
            var id = space < 0 ? line : line[..space];
            var type = space < 0 ? "" : line[space..].Trim();
            if (!IsRepositoryId(id) || type.Length == 0)
                throw new LlmFitFormatException($"hf-search printed a row that is not a whole repository and type: \"{line}\"");
            rows.Add(new HfSearchRow(id, type));
        }
        var footer = lines.Skip(i).FirstOrDefault(l => l.Trim().Length > 0)?.TrimEnd();
        if (footer != FooterLine)
            throw new LlmFitFormatException("hf-search's result table is incomplete (llmfit's closing lines are missing)");
        return new HfSearchResult { Query = query, Rows = rows, Text = text };
    }

    /// <summary>A Hugging Face repository id: <c>owner/name</c>, letters, digits, '.', '_' and '-'.</summary>
    public static bool IsRepositoryId(string id)
    {
        var slash = id.IndexOf('/');
        if (slash <= 0 || slash == id.Length - 1 || id.IndexOf('/', slash + 1) >= 0) return false;
        foreach (var c in id)
            if (!(char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or '/')) return false;
        return true;
    }
}