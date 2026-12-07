using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Core.ViewState.Models;

/// <summary>Why the table shows no rows.</summary>
public enum ModelsEmpty
{
    /// <summary>There are rows.</summary>
    None,

    /// <summary>llmfit itself returned no rows (display.rs:119-125).</summary>
    NothingFits,

    /// <summary>llmfit's <c>search</c> found no model (display.rs:503-509).</summary>
    NoSearchMatch,

    /// <summary>llmfit returned rows, and the terminal UI's filters (or the search) hid them all (tui_ui.rs:1309-1322).</summary>
    NoFilterMatch,
}

/// <summary>
/// What the Models table shows: the rows llmfit returned, narrowed by the search (llmfit's <c>search</c> picks the
/// names) and the terminal UI's filters, in llmfit's order (optionally reversed, installed first). The one pipeline
/// for the live page, the UI walk states and the tests.
/// </summary>
public sealed class ModelsView
{
    public required ModelsQuery Query { get; init; }

    /// <summary>The rows llmfit returned for the table's call (fit or list).</summary>
    public required IReadOnlyList<ModelRowView> Returned { get; init; }

    /// <summary>The rows shown, in order.</summary>
    public required IReadOnlyList<ModelRowView> Rows { get; init; }

    /// <summary>llmfit's search hits when a search is active, else null.</summary>
    public IReadOnlyList<ModelRowView>? SearchHits { get; init; }

    public ModelsEmpty Empty { get; init; }

    /// <summary>True when some shown row carries llmfit's measured speed (the CLI then prints its tick legend).</summary>
    public bool AnyMeasured => Rows.Any(r => r.TpsMeasured);

    /// <summary>The distinct <c>best_quant</c> values in the returned rows, most common first (the terminal UI's
    /// quantisation popup lists the values present).</summary>
    public IReadOnlyList<string> QuantOptions => Distinct(Returned.Select(r => r.Source?.BestQuant));

    /// <summary>The distinct providers in the returned rows, most common first (the terminal UI's provider popup).</summary>
    public IReadOnlyList<string> ProviderOptions => Distinct(Returned.Select(r => r.Source?.Provider ?? r.CatalogSource?.Provider));

    /// <summary>Builds the shown list.</summary>
    /// <param name="query">The page's query.</param>
    /// <param name="returned">The rows from <c>fit</c> (or <c>list</c> in catalogue view), in llmfit's order.</param>
    /// <param name="searchHits">The rows from <c>search &lt;query&gt;</c> when a search is active, else null.</param>
    public static ModelsView Build(ModelsQuery query, IReadOnlyList<ModelRowView> returned, IReadOnlyList<ModelRowView>? searchHits)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(returned);
        IEnumerable<ModelRowView> rows = returned;

        if (query.HasSearch && searchHits is not null)
        {
            if (query.Source == ModelsSource.Catalogue)
            {
                rows = searchHits;
            }
            else
            {
                // llmfit's search picks the names; the fit rows supply the numbers. Names with no fit row (MLX-only or
                // backend-incompatible models) show as catalogue rows with "-", but only when no llmfit flag narrowed
                // the fit rows, so a flag never lets a model back in.
                var names = new HashSet<string>(searchHits.Select(h => h.Name), StringComparer.Ordinal);
                var fitRows = returned.Where(r => names.Contains(r.Name)).ToList();
                if (!query.HasFitFlags && !query.Filters.IsActive)
                {
                    var haveFit = new HashSet<string>(fitRows.Select(r => r.Name), StringComparer.Ordinal);
                    fitRows.AddRange(searchHits.Where(h => !haveFit.Contains(h.Name)));
                }
                rows = fitRows;
            }
        }

        // The terminal UI's filters read fit fields; the catalogue has none, so they do not apply there.
        var filtered = query.Source == ModelsSource.Catalogue ? rows.ToList() : rows.Where(query.Filters.Matches).ToList();
        var ordered = Order(filtered, query);

        var empty = ModelsEmpty.None;
        if (ordered.Count == 0)
        {
            if (query.HasSearch && searchHits is { Count: 0 }) empty = ModelsEmpty.NoSearchMatch;
            else if (returned.Count == 0) empty = ModelsEmpty.NothingFits;
            else if (query.HasSearch && (query.Source == ModelsSource.Catalogue || !query.Filters.IsActive)) empty = ModelsEmpty.NoSearchMatch;
            else empty = ModelsEmpty.NoFilterMatch;
        }

        return new ModelsView { Query = query, Returned = returned, Rows = ordered, SearchHits = query.HasSearch ? searchHits : null, Empty = empty };
    }

    /// <summary>Presentation only: llmfit's order, reversed on request with Too Tight rows kept last (fit.rs:2071-2079),
    /// then installed rows first when asked (fit.rs:2063-2068). Both steps are stable.</summary>
    public static IReadOnlyList<ModelRowView> Order(IReadOnlyList<ModelRowView> rows, ModelsQuery q)
    {
        IEnumerable<ModelRowView> r = rows;
        if (q.Reversed)
        {
            var runnable = rows.Where(x => x.Fit != FitLevel.TooTight).Reverse();
            var tight = rows.Where(x => x.Fit == FitLevel.TooTight).Reverse();
            r = runnable.Concat(tight);
        }
        if (q.InstalledFirst) r = r.Where(x => x.Installed).Concat(r.Where(x => !x.Installed));
        return r.ToList();
    }

    /// <summary>The sentence for an empty table: llmfit's own words where it has them.</summary>
    public string EmptyTitle => Empty switch
    {
        ModelsEmpty.NothingFits => Query.Source == ModelsSource.Catalogue
            ? "llmfit's catalogue is empty."
            : "No compatible models found for your system.",
        ModelsEmpty.NoSearchMatch => $"No models found matching '{Query.Search.Trim()}'",
        ModelsEmpty.NoFilterMatch when Query.Filters.HasRange =>
            $"No models match current filters. Active range filter: {string.Join(", ", Query.Filters.RangeLabels())}.",
        ModelsEmpty.NoFilterMatch when Query.Filters.HasAdvanced || Query.Filters.Availability != AvailabilityFilter.All =>
            "No models match current filters.",
        ModelsEmpty.NoFilterMatch when Query.Filters.Fit != FitFilter.All => "No models match the selected fit level.",
        ModelsEmpty.NoFilterMatch => "No models match current filters.",
        _ => "",
    };

    /// <summary>llmfit's count line for the rows it returned (display.rs:127-139, display.rs list header).</summary>
    public string ReturnedLine()
    {
        if (Query.Source == ModelsSource.Catalogue) return $"Total models: {Returned.Count}";
        var incompatible = Returned.Count(r => r.NonRunnable);
        return incompatible > 0
            ? $"Found {Returned.Count} model(s), including {incompatible} backend-incompatible (non-runnable)"
            : $"Found {Returned.Count} compatible model(s)";
    }

    private static IReadOnlyList<string> Distinct(IEnumerable<string?> values) =>
        values.Where(v => !string.IsNullOrWhiteSpace(v)).GroupBy(v => v!, StringComparer.Ordinal)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.Key).ToList();
}
