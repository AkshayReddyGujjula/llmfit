using System.Text.RegularExpressions;
using LlmFitWindows.Core;
using LlmFitWindows.Core.Features;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Features;

/// <summary>One row of the table in docs\feature-inventory.md.</summary>
public sealed record InventoryRow(int Line, string Id, string Feature, string Kind, string Status, string Page, string Reason)
{
    public bool IsApp => Status == "app";
}

/// <summary>Reads the feature table of docs\feature-inventory.md and checks page feature sets against it (gate 6).</summary>
public static partial class FeatureInventory
{
    public const string Header = "| Id | Feature | Kind | Status | Page | Reason |";

    public static string FilePath => Path.Combine(TestPaths.AppRoot, "docs", "feature-inventory.md");

    /// <summary>The id prefix each kind must use.</summary>
    public static readonly IReadOnlyDictionary<string, string> PrefixForKind = new Dictionary<string, string>
    {
        ["command"] = "cmd-",
        ["flag"] = "flag-",
        ["global-flag"] = "gflag-",
        ["env"] = "env-",
        ["tui-key"] = "tui-key-",
        ["tui-view"] = "tui-view-",
        ["other"] = "other-",
    };

    /// <summary>The rows of the table that starts with <see cref="Header"/>, up to the first line that is not a table
    /// row. Other tables in the file (command output forms, CLI coverage limits) are not feature rows.</summary>
    public static IReadOnlyList<InventoryRow> Parse(IReadOnlyList<string> lines)
    {
        var start = -1;
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].Trim() == Header)
            {
                start = i;
                break;
            }
        }
        if (start < 0) throw new InvalidDataException($"The feature table header was not found: {Header}");
        var rows = new List<InventoryRow>();
        for (var i = start + 2; i < lines.Count; i++)
        {
            var line = lines[i].Trim();
            if (!line.StartsWith('|')) break;
            var cells = CellSplit().Split(line.Trim('|')).Select(c => c.Trim()).ToArray();
            if (cells.Length != 6)
                throw new InvalidDataException($"Line {i + 1} has {cells.Length} cells, not 6: {line}");
            rows.Add(new InventoryRow(i + 1, cells[0], cells[1], cells[2], cells[3], cells[4], cells[5]));
        }
        return rows;
    }

    public static IReadOnlyList<InventoryRow> Read() => Parse(File.ReadAllLines(FilePath));

    /// <summary>Format problems in the table itself.</summary>
    public static IReadOnlyList<string> FormatProblems(IReadOnlyList<InventoryRow> rows)
    {
        var problems = new List<string>();
        if (rows.Count == 0) problems.Add("The feature table has no rows.");
        foreach (var dup in rows.GroupBy(r => r.Id).Where(g => g.Count() > 1))
            problems.Add($"Id {dup.Key} is used {dup.Count()} times (lines {string.Join(", ", dup.Select(r => r.Line))}).");
        foreach (var r in rows)
        {
            var at = $"line {r.Line} ({r.Id})";
            if (!IdPattern().IsMatch(r.Id)) problems.Add($"{at}: the id is not lower-case words joined by '-'.");
            if (!PrefixForKind.TryGetValue(r.Kind, out var prefix)) problems.Add($"{at}: unknown kind \"{r.Kind}\".");
            else if (!r.Id.StartsWith(prefix, StringComparison.Ordinal)) problems.Add($"{at}: kind {r.Kind} ids start with {prefix}.");
            if (string.IsNullOrWhiteSpace(r.Reason)) problems.Add($"{at}: the reason is empty.");
            switch (r.Status)
            {
                case "app":
                    if (!Enum.TryParse<AppPage>(r.Page, ignoreCase: false, out _) || int.TryParse(r.Page, out _))
                        problems.Add($"{at}: \"{r.Page}\" is not an AppPage name.");
                    break;
                case "left-out":
                    if (r.Page != "-") problems.Add($"{at}: a left-out row has page \"-\", not \"{r.Page}\".");
                    break;
                default:
                    problems.Add($"{at}: status is \"{r.Status}\", not app or left-out.");
                    break;
            }
        }
        return problems;
    }

    /// <summary>Gate 6. Problems: a page with two feature sets; an id declared twice; a declared id that is not an
    /// "app" row, or is an app row of another page; an "app" row that its page does not declare. The last check
    /// covers only pages that have a feature set, unless <paramref name="allPages"/> is true; then a page with
    /// app rows and no feature set fails too. <paramref name="notYetDeclared"/> lists the rows skipped that way.</summary>
    public static IReadOnlyList<string> GateProblems(IReadOnlyList<InventoryRow> rows, IReadOnlyList<IPageFeatureSet> sets,
        bool allPages, out IReadOnlyList<InventoryRow> notYetDeclared)
    {
        var problems = new List<string>();
        var appRows = rows.Where(r => r.IsApp).ToDictionary(r => r.Id, StringComparer.Ordinal);
        var allIds = rows.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);

        foreach (var g in sets.GroupBy(s => s.Page).Where(g => g.Count() > 1))
            problems.Add($"Page {g.Key} has {g.Count()} feature sets ({string.Join(", ", g.Select(s => s.GetType().Name))}); keep one.");

        var declarations = PageFeatureSets.Declarations(sets);
        foreach (var dup in declarations.GroupBy(d => d.Id).Where(g => g.Count() > 1))
            problems.Add($"{dup.Key} is declared {dup.Count()} times ({string.Join(", ", dup.Select(d => d.DeclaredBy))}).");

        foreach (var (id, page, by) in declarations.DistinctBy(d => (d.Id, d.Page)))
        {
            if (!appRows.TryGetValue(id, out var row))
                problems.Add(allIds.Contains(id)
                    ? $"{by} declares {id}, which the inventory marks left-out."
                    : $"{by} declares {id}, which is not in the inventory.");
            else if (row.Page != page.ToString())
                problems.Add($"{by} ({page}) declares {id}, which the inventory gives to {row.Page} (line {row.Line}).");
        }

        var declaredPages = sets.Select(s => s.Page.ToString()).ToHashSet(StringComparer.Ordinal);
        var declared = declarations.Select(d => (d.Id, Page: d.Page.ToString())).ToHashSet();
        var skipped = new List<InventoryRow>();
        foreach (var row in appRows.Values.OrderBy(r => r.Line))
        {
            if (declared.Contains((row.Id, row.Page))) continue;
            if (allPages || declaredPages.Contains(row.Page))
                problems.Add($"{row.Id} (line {row.Line}) is an app row for {row.Page}, but no {row.Page} feature set declares it.");
            else
                skipped.Add(row);
        }
        notYetDeclared = skipped;
        return problems;
    }

    [GeneratedRegex(@"(?<!\\)\|")]
    private static partial Regex CellSplit();

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex IdPattern();
}
