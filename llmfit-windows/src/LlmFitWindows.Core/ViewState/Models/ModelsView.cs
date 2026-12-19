using System.Text;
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

    /// <summary>llmfit's <c>search</c> found models, but none of them is in the rows <c>fit</c> returned for this PC
    /// (for example MLX-only or backend-incompatible models).</summary>
    SearchNotInFit,

    /// <summary>llmfit's <c>search</c> found models, but none of them is in the table, which has only the
    /// well-known makers' models because that switch is on.</summary>
    SearchNotByMakers,

    /// <summary>llmfit returned rows, and the terminal UI's filters (or the search) hid them all (tui_ui.rs:1309-1322).</summary>
    NoFilterMatch,
}

/// <summary>
/// What the Models table shows: the rows llmfit returned, narrowed by the search (llmfit's <c>search</c> picks the
/// names) and the terminal UI's filters, in llmfit's order (or llmfit's ascending order, installed first). The one
/// pipeline for the live page, the UI walk states and the tests.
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

    /// <summary>True when the view needed llmfit's unrounded parameter counts and had none, so the size buckets (and
    /// the ascending Params order) used the printed, rounded <c>params_b</c>.</summary>
    public bool ParamsFromJson { get; init; }

    /// <summary>True when some shown row carries llmfit's measured speed (the CLI then prints its tick legend).</summary>
    public bool AnyMeasured => Rows.Any(r => r.TpsMeasured);

    /// <summary>The distinct <c>best_quant</c> values in the returned rows, most common first (the terminal UI's
    /// quantisation popup lists the values present).</summary>
    public IReadOnlyList<string> QuantOptions => QuantsIn(Returned);

    internal static IReadOnlyList<string> QuantsIn(IReadOnlyList<ModelRowView> rows) => Distinct(rows.Select(r => r.Source?.BestQuant));

    /// <summary>The distinct providers in the returned rows, most common first: each model's provider and every
    /// <c>gguf_sources[].provider</c>, as the terminal UI's provider popup (tui_app.rs:1437-1450).</summary>
    public IReadOnlyList<string> ProviderOptions => ProvidersIn(Returned);

    internal static IReadOnlyList<string> ProvidersIn(IReadOnlyList<ModelRowView> rows) => Distinct(rows.SelectMany(ProvidersOf));

    private static IEnumerable<string?> ProvidersOf(ModelRowView r)
    {
        yield return r.Source?.Provider ?? r.CatalogSource?.Provider;
        var sources = r.Source?.GgufSources ?? r.CatalogSource?.GgufSources;
        if (sources is null) yield break;
        foreach (var s in sources) yield return s?.Provider;
    }

    /// <summary>Builds the shown list.</summary>
    /// <param name="query">The page's query.</param>
    /// <param name="returned">The rows from <c>fit</c> (or <c>list</c> in catalogue view), in llmfit's order.</param>
    /// <param name="searchHits">The rows from <c>search &lt;query&gt;</c> when a search is active, else null.</param>
    /// <param name="raw">llmfit's unrounded parameter counts, when the page has read them.</param>
    public static ModelsView Build(ModelsQuery query, IReadOnlyList<ModelRowView> returned, IReadOnlyList<ModelRowView>? searchHits,
        RawParams? raw = null)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(returned);
        IEnumerable<ModelRowView> rows = returned;
        var catalogue = query.Source == ModelsSource.Catalogue;
        var hitsInFit = true;

        if (query.HasSearch && searchHits is not null)
        {
            if (catalogue)
            {
                rows = searchHits;
            }
            else
            {
                // llmfit's search picks the names; the fit rows supply the numbers. A hit with no fit row (an MLX-only
                // or backend-incompatible model) is not in this table, as in the terminal UI, whose table holds only
                // fit's rows (tui_app.rs:1996-2002). The Catalogue tab lists the whole catalogue.
                var names = new HashSet<string>(searchHits.Select(h => h.Name), StringComparer.Ordinal);
                var fitRows = returned.Where(r => names.Contains(r.Name)).ToList();
                hitsInFit = fitRows.Count > 0;
                rows = fitRows;
            }
        }

        // The terminal UI's filters read fit fields; the catalogue has none, so they do not apply there.
        List<ModelRowView> filtered;
        if (catalogue) filtered = rows.ToList();
        else if (query.NoProviders) filtered = [];
        else filtered = rows.Where(r => query.Filters.Matches(r, raw)).ToList();
        var ordered = Order(filtered, query, raw);

        var empty = ModelsEmpty.None;
        if (ordered.Count == 0)
        {
            // No provider selected hides every row, whatever llmfit returned (and no call runs for it).
            if (!catalogue && query.NoProviders) empty = ModelsEmpty.NoFilterMatch;
            else if (query.HasSearch && searchHits is { Count: 0 }) empty = ModelsEmpty.NoSearchMatch;
            else if (returned.Count == 0) empty = ModelsEmpty.NothingFits;
            else if (query.HasSearch && searchHits is not null && !hitsInFit)
                empty = KnownMakers.IsChoice(query.Providers) ? ModelsEmpty.SearchNotByMakers : ModelsEmpty.SearchNotInFit;
            else if (query.HasSearch && (catalogue || (!query.Filters.IsActive && !query.NoProviders))) empty = ModelsEmpty.NoSearchMatch;
            else empty = ModelsEmpty.NoFilterMatch;
        }

        return new ModelsView
        {
            Query = query,
            Returned = returned,
            Rows = ordered,
            SearchHits = query.HasSearch ? searchHits : null,
            Empty = empty,
            ParamsFromJson = query.NeedsRawParams && raw is null,
        };
    }

    // ----- order -----

    /// <summary>
    /// Presentation of llmfit's order. Not reversed: exactly the order llmfit returned. Reversed: llmfit's own
    /// ascending direction from fit.rs rank_models_by_fit_opts_col_dir (lines 2042-2178), which is not the returned
    /// list backwards: only the column key flips, Too Tight rows and rows with no date stay last, and the final name
    /// tiebreak stays A to Z. Then installed rows first when asked (fit.rs:2063-2068), a stable move.
    /// <para>Score, Context, Date, Use and Provider are compared on llmfit's printed values, which are exact for
    /// them. tok/s and Mem % are printed rounded (serve_shared.rs:67, 77), and Params too unless
    /// <paramref name="raw"/> is given; for those the returned sequence is flipped in blocks: a run of rows with the
    /// same printed value and names in A to Z order (llmfit's tiebreak) keeps its order, the blocks are reversed.</para>
    /// <para>Catalogue: <c>list --json</c> and <c>search --json</c> print the catalogue unsorted (main.rs:4401), so
    /// the rows get the text table's stable sort (display.rs:53-84) on the key <c>list</c> was given, date when it
    /// had none. Reversed flips only the key: rows that tie keep llmfit's order and rows with no date stay last.</para>
    /// </summary>
    public static IReadOnlyList<ModelRowView> Order(IReadOnlyList<ModelRowView> rows, ModelsQuery q, RawParams? raw = null)
    {
        IReadOnlyList<ModelRowView> r = rows;
        if (q.Source == ModelsSource.Catalogue) r = CatalogueOrder(rows, q.ToListSort() ?? "date", q.Reversed);
        else if (q.Reversed) r = FitAscending(rows, q.Sort, raw);
        if (q.InstalledFirst) r = r.Where(x => x.Installed).Concat(r.Where(x => !x.Installed)).ToList();
        return r is List<ModelRowView> list ? list : r.ToList();
    }

    private static List<ModelRowView> FitAscending(IReadOnlyList<ModelRowView> rows, string sort, RawParams? raw)
    {
        var key = SortKey.Find(sort).Value;
        var runnable = rows.Where(x => x.Fit != FitLevel.TooTight).ToList();
        var tight = rows.Where(x => x.Fit == FitLevel.TooTight).ToList();
        return Part(runnable).Concat(Part(tight)).ToList();

        List<ModelRowView> Part(List<ModelRowView> part) => key switch
        {
            "tps" => FlipBlocks(part, x => $"{Text(x.Source?.EstimatedTps)}|{Text(x.Source?.Score)}"),
            "mem" => FlipBlocks(part, x => Text(x.Source?.UtilizationPct)),
            "params" when raw is null => FlipBlocks(part, x => Text(x.Source?.ParamsB)),
            _ => SortAscending(part, key, raw),
        };
    }

    private static string Text(LlmNumber? n) => n?.Text ?? "";

    /// <summary>fit.rs's comparator with <c>ascending = true</c>, on llmfit's printed values (exact for these keys).</summary>
    private static List<ModelRowView> SortAscending(List<ModelRowView> part, string key, RawParams? raw)
    {
        var keyed = part.Select(x => (Row: x, K: FitKey.Of(x, raw))).ToList();
        keyed.Sort((a, b) => FitKey.CompareAscending(a.K, b.K, key));
        return keyed.Select(k => k.Row).ToList();
    }

    /// <summary>The rows reversed block by block. A block is a run with the same printed key and names in A to Z
    /// order (llmfit's tiebreak); its order is kept, since llmfit keeps A to Z in both directions.</summary>
    private static List<ModelRowView> FlipBlocks(List<ModelRowView> part, Func<ModelRowView, string> printed)
    {
        var blocks = new List<List<ModelRowView>>();
        ModelRowView? prev = null;
        foreach (var x in part)
        {
            if (prev is null || printed(prev) != printed(x) || NameOrder(prev.Name, x.Name) >= 0) blocks.Add([]);
            blocks[^1].Add(x);
            prev = x;
        }
        blocks.Reverse();
        return blocks.SelectMany(b => b).ToList();
    }

    /// <summary>The values fit.rs compares, read once per row.</summary>
    private readonly record struct FitKey(string Name, double Score, double ParamsB, long Usable, long Native, string Date,
        string Use, string Provider)
    {
        public static FitKey Of(ModelRowView r, RawParams? raw)
        {
            var m = r.Source;
            return new FitKey(
                r.Name,
                Num(m?.Score),
                m is null ? double.NaN : RawParams.Of(m, raw) ?? double.NaN,
                m?.UsableContext?.AsLong ?? 0,
                m?.ContextLength?.AsLong ?? 0,
                m?.ReleaseDate ?? "",
                m?.Category ?? "",
                (m?.Provider ?? "").ToLowerInvariant());
        }

        private static double Num(LlmNumber? n) => n is { } v ? v.Value : double.NaN;

        /// <summary>fit.rs:2083-2177 with the direction flipped on the column key only.</summary>
        public static int CompareAscending(FitKey a, FitKey b, string key)
        {
            var byColumn = key switch
            {
                "params" => Partial(a.ParamsB, b.ParamsB),
                "ctx" => a.Usable != b.Usable ? a.Usable.CompareTo(b.Usable) : a.Native.CompareTo(b.Native),
                "date" => ByDate(a, b),
                "use" => Then(-string.CompareOrdinal(a.Use, b.Use), a, b),
                "provider" => Then(-NameOrder(a.Provider, b.Provider), a, b),
                _ => Partial(a.Score, b.Score),
            };
            return byColumn != 0 ? byColumn : NameOrder(a.Name, b.Name);
        }

        // Each llmfit arm compares in its default direction (best first, or A to Z for use and provider), then the
        // direction flips it. Ascending: smaller numbers first, and Z to A for use and provider.
        private static int Partial(double a, double b) => double.IsNaN(a) || double.IsNaN(b) ? 0 : a.CompareTo(b);

        private static int Then(int column, FitKey a, FitKey b) => column != 0 ? column : Partial(a.Score, b.Score);

        private static int ByDate(FitKey a, FitKey b)
        {
            var ae = a.Date.Length == 0;
            var be = b.Date.Length == 0;
            if (ae && !be) return 1;
            if (!ae && be) return -1;
            if (ae && be) return Partial(a.Score, b.Score);
            var c = string.CompareOrdinal(a.Date, b.Date);
            return c != 0 ? c : Partial(a.Score, b.Score);
        }
    }

    /// <summary>Rust's <c>String</c> order: by UTF-8 bytes, which is code point order.</summary>
    internal static int NameOrder(string a, string b)
    {
        var ea = a.EnumerateRunes();
        var eb = b.EnumerateRunes();
        while (true)
        {
            var ha = ea.MoveNext();
            var hb = eb.MoveNext();
            if (!ha || !hb) return ha == hb ? 0 : ha ? 1 : -1;
            var c = ea.Current.Value.CompareTo(eb.Current.Value);
            if (c != 0) return c;
        }
    }

    /// <summary>display.rs:53-84: a stable sort, largest first (newest date first), on llmfit's raw catalogue
    /// values. A missing date, parameter count or context counts as the smallest value, as in display.rs. Ascending
    /// flips the key only, and rows with no date stay last in both directions.</summary>
    internal static List<ModelRowView> CatalogueOrder(IReadOnlyList<ModelRowView> rows, string key, bool ascending)
    {
        var indexed = rows.Select((r, i) => (Row: r, I: i)).ToList();
        int Direction(int c) => ascending ? c : -c;
        Comparison<(ModelRowView Row, int I)> byKey = key switch
        {
            "params" => (a, b) => Direction((a.Row.CatalogSource?.ParametersRaw?.AsLong ?? 0).CompareTo(b.Row.CatalogSource?.ParametersRaw?.AsLong ?? 0)),
            "ctx" => (a, b) => Direction((a.Row.CatalogSource?.ContextLength?.AsLong ?? 0).CompareTo(b.Row.CatalogSource?.ContextLength?.AsLong ?? 0)),
            "mem" => (a, b) => Direction(CatalogueMem(a.Row).CompareTo(CatalogueMem(b.Row))),
            _ => (a, b) =>
            {
                var ad = a.Row.CatalogSource?.ReleaseDate ?? "";
                var bd = b.Row.CatalogSource?.ReleaseDate ?? "";
                if (ad.Length == 0 || bd.Length == 0) return (ad.Length == 0).CompareTo(bd.Length == 0);
                return Direction(string.CompareOrdinal(ad, bd));
            },
        };
        indexed.Sort((a, b) => byKey(a, b) is var c && c != 0 ? c : a.I.CompareTo(b.I));
        return indexed.Select(x => x.Row).ToList();
    }

    /// <summary>display.rs:76-77: <c>min_vram_gb</c>, else <c>min_ram_gb</c>.</summary>
    private static double CatalogueMem(ModelRowView r) =>
        r.CatalogSource?.MinVramGb?.Value ?? r.CatalogSource?.MinRamGb?.Value ?? 0.0;

    // ----- words -----

    /// <summary>The sentence for an empty table: llmfit's own words where it has them.</summary>
    public string EmptyTitle => Empty switch
    {
        ModelsEmpty.NothingFits => Query.Source == ModelsSource.Catalogue
            ? "llmfit's catalogue is empty."
            : "No compatible models found for your system.",
        ModelsEmpty.NoSearchMatch => $"No models found matching '{Query.Search.Trim()}'",
        ModelsEmpty.SearchNotInFit => "No models match current filters.",
        ModelsEmpty.SearchNotByMakers => $"No model in this table matches '{Query.Search.Trim()}'",
        ModelsEmpty.NoFilterMatch when Query.Filters.HasRange =>
            $"No models match current filters. Active range filter: {string.Join(", ", Query.Filters.RangeLabels())}.",
        ModelsEmpty.NoFilterMatch when Query.Filters.HasAdvanced || Query.Filters.Availability != AvailabilityFilter.All
                                       || Query.NoProviders =>
            "No models match current filters.",
        ModelsEmpty.NoFilterMatch when Query.Filters.Fit != FitFilter.All => "No models match the selected fit level.",
        ModelsEmpty.NoFilterMatch => "No models match current filters.",
        _ => "",
    };

    /// <summary>The line under an empty table's title: what hid the rows, from llmfit's own output.</summary>
    public string EmptyBody => Empty switch
    {
        ModelsEmpty.SearchNotInFit =>
            $"llmfit search found {SearchHits?.Count ?? 0} model(s) for '{Query.Search.Trim()}', but none is in the rows llmfit fit returned for this PC. The Catalogue tab lists them.",
        ModelsEmpty.SearchNotByMakers =>
            $"Well-known makers is on, so the table has only their models. llmfit search found {SearchHits?.Count ?? 0} model(s) for these words in its whole catalogue.",
        ModelsEmpty.NoFilterMatch when Query.NoProviders => "No provider is selected.",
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
