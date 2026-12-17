using System.Text.RegularExpressions;
using LlmFitWindows.Core.Engine;

namespace LlmFitWindows.Core.ViewState.GetModels;

/// <summary>One file in llmfit's <c>download --list</c> table, both columns exactly as llmfit printed them.</summary>
public sealed record GgufFileRow(string Filename, string Size);

/// <summary>
/// llmfit's <c>download &lt;repo&gt; --list</c> text (llmfit-tui/src/main.rs:2808-2821):
/// <code>
/// Available GGUF files in &lt;repo&gt;:
/// Filename                                                           Size
/// ------------------------------------------------------------------------
/// &lt;filename, 60 wide&gt; &lt;size, right-aligned in 10: "{:.1} GB" or "{:.0} MB"&gt;
/// </code>
/// </summary>
public static partial class GgufFileList
{
    private const string Prefix = "Available GGUF files in ";

    /// <summary>The repo and the rows. Throws <see cref="LlmFitFormatException"/> when the text holds no such table.</summary>
    public static (string? Repo, IReadOnlyList<GgufFileRow> Rows) Parse(IEnumerable<string> lines)
    {
        var all = lines.ToList();
        var title = all.FindIndex(l => l.StartsWith(Prefix, StringComparison.Ordinal));
        if (title < 0) throw new LlmFitFormatException("download --list printed no \"Available GGUF files\" line");
        var repo = all[title][Prefix.Length..].TrimEnd().TrimEnd(':');
        var dashes = all.FindIndex(title, l => l.StartsWith("-----", StringComparison.Ordinal));
        if (dashes < 0) throw new LlmFitFormatException("download --list printed no file table");
        var rows = new List<GgufFileRow>();
        for (var i = dashes + 1; i < all.Count; i++)
        {
            var line = all[i].TrimEnd();
            if (line.Length == 0) break;
            var m = RowPattern().Match(line);
            rows.Add(m.Success ? new GgufFileRow(m.Groups[1].Value, m.Groups[2].Value) : new GgufFileRow(line.Trim(), "-"));
        }
        return (repo, rows);
    }

    [GeneratedRegex(@"^(.*\S)\s+(\d+(?:\.\d+)? (?:GB|MB))$")]
    private static partial Regex RowPattern();
}

/// <summary>What llmfit printed at the end of a download: a single file or a sharded directory.</summary>
public sealed record DownloadSaveInfo(string SavedLine, string SavedTo, bool IsSharded, string? RunTarget);

/// <summary>What llmfit says before it downloads (main.rs:2852-2919). <see cref="Files"/> are the names the files get in
/// <see cref="Folder"/>: every part of a model in several files. <see cref="Size"/> is the size of all of them.</summary>
public sealed record DownloadPlan(IReadOnlyList<string> Files, string Size, string Folder)
{
    /// <summary>The memory budget in GB from llmfit's warning that no file fits it, else null.</summary>
    public string? OverBudget { get; init; }
}

/// <summary>Reads llmfit's download text for the lines a page shows apart from the log.</summary>
public static partial class DownloadText
{
    /// <summary>The ending of the file llmfit writes until a download is complete (providers.rs:1672).</summary>
    public const string Unfinished = ".part";

    /// <summary>The plan, complete with llmfit's line "Downloading FILE (SIZE) to FOLDER". Null before that line.</summary>
    public static DownloadPlan? Plan(IReadOnlyList<string> lines)
    {
        var parts = new List<string>();
        string? overBudget = null;
        foreach (var line in lines)
        {
            if (BudgetPattern().Match(line) is { Success: true } budget) overBudget = budget.Groups[1].Value;
            else if (PartPattern().Match(line) is { Success: true } part) parts.Add(LocalName(part.Groups[1].Value));
            else if (StartPattern().Match(line) is { Success: true } start)
                return new(parts.Count > 0 ? parts : [LocalName(start.Groups[1].Value)], start.Groups[2].Value, start.Groups[3].Value) { OverBudget = overBudget };
        }
        return null;
    }

    /// <summary>llmfit saves "Q4_K_M/model.gguf" as "model.gguf".</summary>
    internal static string LocalName(string repoPath) => repoPath[(repoPath.LastIndexOf('/') + 1)..];
    /// <summary>The repo llmfit chose when it searched for the name (main.rs:2789-2795: "Using first result: &lt;repo&gt;").</summary>
    public static string? ChosenRepo(IEnumerable<string> lines) =>
        lines.Select(l => l.Trim())
             .Where(l => l.StartsWith("Using first result: ", StringComparison.Ordinal))
             .Select(l => l["Using first result: ".Length..].Trim())
             .LastOrDefault();

    /// <summary>True for a progress redraw line (the progress bar shows it instead of the log).</summary>
    public static bool IsProgressLine(string line) => LongCommandText.ParseProgress(line) is not null;

    /// <summary>Reads llmfit's <c>Saved to: FILE</c> or <c>Saved N shards to: DIR</c> line (main.rs:2940-2960),
    /// keeping the exact line and extracting a file or primary shard suitable for <c>llmfit run</c>.</summary>
    public static DownloadSaveInfo? ParseSaved(IReadOnlyList<string> lines)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            var raw = lines[i];
            var single = SingleSavedPattern().Match(raw);
            if (single.Success)
            {
                var path = single.Groups[1].Value.Trim();
                // llmfit prints this line for one file only. No look at the disk: the folder may be slow or gone by now.
                return new DownloadSaveInfo(raw.Trim(), path, IsSharded: false, RunTarget: path.Length > 0 ? path : null);
            }
            var sharded = ShardedSavedPattern().Match(raw);
            if (sharded.Success)
            {
                var dir = sharded.Groups[1].Value.Trim();
                string? firstShard = null;
                for (var j = i + 1; j < lines.Count; j++)
                {
                    var next = lines[j];
                    if (string.IsNullOrWhiteSpace(next)) break;
                    if (char.IsWhiteSpace(next[0]))
                    {
                        var trimmed = next.Trim();
                        if (trimmed.StartsWith("Run with:", StringComparison.Ordinal)) break;
                        firstShard ??= trimmed;
                    }
                    else break;
                }
                string? runTarget = firstShard is not null && dir.Length > 0
                    ? Path.Combine(dir, firstShard)
                    : ParseRunHint(lines, i + 1);
                return new DownloadSaveInfo(raw.Trim(), dir, IsSharded: true, RunTarget: runTarget);
            }
        }
        return null;
    }

    private static string? ParseRunHint(IReadOnlyList<string> lines, int startIndex)
    {
        for (var i = startIndex; i < lines.Count; i++)
        {
            var t = lines[i].Trim();
            const string prefix = "Run with: llmfit run ";
            if (t.StartsWith(prefix, StringComparison.Ordinal) && t.Length > prefix.Length)
                return t[prefix.Length..].Trim();
        }
        return null;
    }

    [GeneratedRegex(@"^Warning: No quantization fits within (\d+) GB\. ")]
    private static partial Regex BudgetPattern();

    [GeneratedRegex(@"^  \[\d+/\d+\] (.+\.gguf) \(\d+\.\d GB\)$")]
    private static partial Regex PartPattern();

    [GeneratedRegex(@"^Downloading (.+?\.gguf) \((\d+\.\d GB)\) to (.+)$")]
    private static partial Regex StartPattern();

    [GeneratedRegex(@"^\s*Saved to:\s*(.+)$")]
    private static partial Regex SingleSavedPattern();

    [GeneratedRegex(@"^\s*Saved \d+ shards to:\s*(.+)$")]
    private static partial Regex ShardedSavedPattern();
}
