using System.Text;
using System.Text.Json;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Core.ViewState.Models;

/// <summary>
/// A Models page UI walk state (<c>tests\ui-states\models-*.json</c>, its <c>data</c> object), read through the same
/// llmfit parsers and the same <see cref="ModelsView"/> pipeline as the live page:
/// <code>
/// {
///   "outcome": "ready",            // ready (default), loading, no-engine, engine-broken, engine-too-old, timed-out,
///                                  // crashed, bad-output, failed, cancelled
///   "message": "...",              // the runner's sentence for an error outcome
///   "query": { "search": "qwen", "sort": "tps", "reversed": false, "installedFirst": false, "toolUse": false,
///              "showIncompatible": false, "providers": ["Qwen"], "limit": null, "source": "fit",
///              "fit": "All", "availability": "All", "tp": "All", "quants": ["Q8_0"], "runModes": ["GPU"],
///              "paramsBuckets": [0], "paramsMin": "", "paramsMax": "", "memPctMin": "", "memPctMax": "" },
///              // a list left out = all selected; an empty list = nothing selected (no row matches)
///   "fit": { "system": {...}, "models": [...] },   // llmfit fit --json
///   "list": [ ... ],                                // llmfit list --json: the catalogue view's rows, or with the fit
///                                                   // view the unrounded parameter counts (RawParams)
///   "search": [ ... ],                              // llmfit search --json (when query.search is set)
///   "picks": { "system": {...}, "models": [...] },  // llmfit recommend --json
///   "picksOutcome": "ready",       // with no "picks" and no "picksOutcome" the Top picks section is not shown
///   "picksQuery": { "limit": 5, "useCase": "coding", ... },
///   "showFilters": false, "showPickOptions": false,  // open the page's option panels
///   "picksRunning": false,         // new picks are being chosen: the ones given are dimmed
///   "showPickDetails": false,      // open Details on the first pick
///   "stderr": "Warning: ..."       // what llmfit printed on stderr with the table
/// }
/// </code>
/// </summary>
public sealed class ModelsStateData
{
    public ModelsOutcome Outcome { get; init; } = ModelsOutcome.Ready;
    public string Message { get; init; } = "";
    public ModelsQuery Query { get; init; } = ModelsQuery.Default;
    public IReadOnlyList<ModelRowView> Returned { get; init; } = [];
    public IReadOnlyList<ModelRowView>? SearchHits { get; init; }
    public SystemSpecs? System { get; init; }

    /// <summary>The top picks, or null when the state has no picks data (the section is not shown).</summary>
    public PicksLoad? Picks { get; init; } = PicksLoad.Loading;
    public PicksQuery PicksQuery { get; init; } = PicksQuery.Start;
    public bool ShowFilters { get; init; }
    public bool ShowPickOptions { get; init; }

    /// <summary>The picks on screen are the previous ones, and llmfit is choosing new ones.</summary>
    public bool PicksRunning { get; init; }
    public bool ShowPickDetails { get; init; }
    public string? CustomModelsSkipped { get; init; }

    /// <summary>llmfit's unrounded parameter counts, when the state gives a <c>list</c> with the fit view.</summary>
    public RawParams? RawParams { get; init; }

    /// <summary>The table's load for this state.</summary>
    public ModelsLoad Load => new() { Outcome = Outcome, Message = Message, Rows = Returned, System = System, CustomModelsSkipped = CustomModelsSkipped,
        Facts = Outcome == ModelsOutcome.Ready && Query.Source == ModelsSource.Fit ? TableFacts.From(Returned) : null };

    /// <summary>The shown list for this state.</summary>
    public ModelsView View => ModelsView.Build(Query, Returned, SearchHits, RawParams);

    /// <summary>Reads a state's <c>data</c> object. Throws <see cref="JsonException"/> or
    /// <see cref="LlmFitFormatException"/> when the llmfit parts are not llmfit's shape.</summary>
    public static ModelsStateData Parse(JsonElement? data)
    {
        // A state with no data has no llmfit output to draw: show the loading state, never an empty-table verdict.
        if (data is not { ValueKind: JsonValueKind.Object } d)
            return new ModelsStateData { Outcome = ModelsOutcome.Loading, Picks = PicksLoad.Loading };

        var query = ReadQuery(d);
        IReadOnlyList<ModelRowView> returned = [];
        SystemSpecs? system = null;
        RawParams? raw = null;
        if (query.Source == ModelsSource.Catalogue && d.TryGetProperty("list", out var list))
        {
            returned = ModelsLoad.CatalogRows(ParseWith(LlmFitParsers.Catalog, list));
        }
        else if (d.TryGetProperty("fit", out var fit))
        {
            var doc = ParseWith(LlmFitParsers.Fit, fit);
            returned = ModelsLoad.FitRows(doc);
            system = doc.System;
            if (d.TryGetProperty("list", out var rawList)) raw = RawParams.From(ParseWith(LlmFitParsers.Catalog, rawList));
        }

        IReadOnlyList<ModelRowView>? hits = null;
        if (query.HasSearch && d.TryGetProperty("search", out var search))
            hits = ModelsLoad.CatalogRows(ParseWith(LlmFitParsers.Catalog, search));

        // Tool runs never run llmfit: picks come only from the state. No "picks" and no "picksOutcome" = no section.
        PicksLoad? picks = null;
        if (d.TryGetProperty("picks", out var p) && p.ValueKind == JsonValueKind.Object)
        {
            var doc = ParseWith(LlmFitParsers.Fit, p);
            picks = new PicksLoad
            {
                Load = new ModelsLoad { Outcome = ModelsOutcome.Ready, Rows = ModelsLoad.FitRows(doc), System = doc.System },
                LlamaCppCommands = (doc.Models ?? []).Select(m => m?.LlamaCppCommand).ToList(),
            };
        }
        if (Str(d, "picksOutcome").Length > 0)
        {
            var picksOutcome = ReadOutcome(d, "picksOutcome", ModelsOutcome.Ready);
            if (picksOutcome != ModelsOutcome.Ready)
                picks = new PicksLoad { Load = new ModelsLoad { Outcome = picksOutcome, Message = Str(d, "picksMessage") } };
            else picks ??= new PicksLoad { Load = new ModelsLoad { Outcome = ModelsOutcome.Ready } };
        }

        return new ModelsStateData
        {
            Outcome = ReadOutcome(d, "outcome", ModelsOutcome.Ready),
            Message = Str(d, "message"),
            Query = query,
            Returned = returned,
            SearchHits = hits,
            System = system,
            Picks = picks,
            RawParams = raw,
            PicksQuery = ReadPicksQuery(d) with { Providers = KnownMakers.IsChoice(query.Providers) ? KnownMakers.Providers : null },
            PicksRunning = Bool(d, "picksRunning"),
            ShowFilters = Bool(d, "showFilters"),
            ShowPickOptions = Bool(d, "showPickOptions"),
            ShowPickDetails = Bool(d, "showPickDetails"),
            CustomModelsSkipped = CustomModelsWarning.Reason(Str(d, "stderr")),
        };
    }

    private static T ParseWith<T>(OutputParser<T> parser, JsonElement e) =>
        LlmFitParsers.ParseBytes(parser, Encoding.UTF8.GetBytes(e.GetRawText()));

    private static ModelsQuery ReadQuery(JsonElement d)
    {
        if (!d.TryGetProperty("query", out var q) || q.ValueKind != JsonValueKind.Object) return ModelsQuery.Default;
        return new ModelsQuery
        {
            Source = Str(q, "source").Equals("catalogue", StringComparison.OrdinalIgnoreCase) ? ModelsSource.Catalogue : ModelsSource.Fit,
            Search = Str(q, "search"),
            Sort = SortKey.Find(Str(q, "sort")).Value,
            Reversed = Bool(q, "reversed"),
            InstalledFirst = Bool(q, "installedFirst"),
            ToolUse = Bool(q, "toolUse"),
            ShowIncompatible = Bool(q, "showIncompatible"),
            Providers = StringsOrNull(q, "providers"),
            Limit = q.TryGetProperty("limit", out var l) && l.ValueKind == JsonValueKind.Number ? l.GetInt32() : null,
            Filters = new ModelsFilters
            {
                Fit = ReadEnum<FitFilter>(q, "fit"),
                Availability = ReadEnum<AvailabilityFilter>(q, "availability"),
                Tp = ReadEnum<TpFilter>(q, "tp"),
                Quants = StringsOrNull(q, "quants")?.ToHashSet(StringComparer.Ordinal),
                RunModes = StringsOrNull(q, "runModes")?.ToHashSet(StringComparer.Ordinal),
                ParamsBuckets = q.TryGetProperty("paramsBuckets", out var b) && b.ValueKind == JsonValueKind.Array
                    ? b.EnumerateArray().Select(x => x.GetInt32()).ToHashSet()
                    : null,
                ParamsMin = Str(q, "paramsMin"),
                ParamsMax = Str(q, "paramsMax"),
                MemPctMin = Str(q, "memPctMin"),
                MemPctMax = Str(q, "memPctMax"),
            },
        };
    }

    private static PicksQuery ReadPicksQuery(JsonElement d)
    {
        if (!d.TryGetProperty("picksQuery", out var q) || q.ValueKind != JsonValueKind.Object) return PicksQuery.Start;
        return new PicksQuery
        {
            Limit = q.TryGetProperty("limit", out var l) && l.ValueKind == JsonValueKind.Number ? l.GetInt32() : null,
            UseCase = Null(Str(q, "useCase")),
            MinFit = Null(Str(q, "minFit")),
            Runtime = Str(q, "runtime") switch { "" => PicksQuery.Start.Runtime, "any" => null, var r => r },
            ForceRuntime = Null(Str(q, "forceRuntime")),
            Capabilities = Strings(q, "capabilities"),
            Licenses = Strings(q, "licenses"),
            OutputLlamaCpp = Bool(q, "outputLlamaCpp"),
        };
    }

    private static ModelsOutcome ReadOutcome(JsonElement d, string key, ModelsOutcome fallback) => Str(d, key).ToLowerInvariant() switch
    {
        "" => fallback,
        "ready" => ModelsOutcome.Ready,
        "loading" => ModelsOutcome.Loading,
        "no-engine" => ModelsOutcome.NoEngine,
        "engine-broken" => ModelsOutcome.EngineBroken,
        "engine-too-old" => ModelsOutcome.EngineTooOld,
        "timed-out" => ModelsOutcome.TimedOut,
        "crashed" => ModelsOutcome.Crashed,
        "bad-output" => ModelsOutcome.BadOutput,
        "cancelled" => ModelsOutcome.Cancelled,
        "failed" => ModelsOutcome.Failed,
        var other => throw new JsonException($"Unknown outcome \"{other}\"."),
    };

    private static T ReadEnum<T>(JsonElement e, string key) where T : struct, global::System.Enum =>
        global::System.Enum.TryParse<T>(Str(e, key), ignoreCase: true, out var v) ? v : default;

    private static string Str(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static string? Null(string s) => s.Length == 0 ? null : s;

    private static bool Bool(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.True;

    /// <summary>A list that is left out is null ("all"); an empty list is empty ("none").</summary>
    private static IReadOnlyList<string>? StringsOrNull(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Array ? Strings(e, key) : null;

    private static IReadOnlyList<string> Strings(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList()
            : [];
}
