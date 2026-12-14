using System.Text;
using System.Text.Json;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Core.ViewState.Compare;

/// <summary>One catalogue entry offered by a model picker: llmfit's name, provider and parameter count.</summary>
public sealed record ModelSuggestion(string Name, string Provider, string Params)
{
    public override string ToString() => Name;
}

/// <summary>What a model picker shows after <c>llmfit search</c>.</summary>
public sealed record ModelSearchView
{
    public required string Query { get; init; }
    public IReadOnlyList<ModelSuggestion> Items { get; init; } = [];
    /// <summary>How many models llmfit matched (the picker lists at most <see cref="ModelPicker.MaxShown"/>).</summary>
    public int MatchCount { get; init; }
    public LlmFitProblem? Problem { get; init; }
}

/// <summary>Model pickers on Compare and Plan search llmfit's own catalogue with <c>llmfit search &lt;query&gt;</c>.</summary>
public static class ModelPicker
{
    /// <summary>The most suggestions a picker lists at once (presentation only; llmfit's order is kept).</summary>
    public const int MaxShown = 30;

    /// <summary>Runs <c>llmfit search</c>. An empty query gives no suggestions and runs nothing.
    /// <para><paramref name="only"/>: the models llmfit can score on this PC, when the page needs that. <c>search</c> looks in
    /// the whole catalogue, but <c>diff</c> answers "No model found" for the ones it cannot score here.</para></summary>
    public static async Task<ModelSearchView> SearchAsync(LlmFitClient client, string query, GlobalOptions? g = null,
        IReadOnlySet<string>? only = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        var q = query?.Trim() ?? "";
        if (q.Length == 0) return new ModelSearchView { Query = q };
        var r = await client.SearchAsync(q, g, ct).ConfigureAwait(false);
        return FromResult(q, r, only);
    }

    public static ModelSearchView FromResult(string query, LlmFitResult<IReadOnlyList<CatalogModel>> r, IReadOnlySet<string>? only = null) =>
        r.IsOk ? FromCatalog(query, r.Value ?? [], only) : new ModelSearchView { Query = query, Problem = LlmFitProblem.From(r, "Search") };

    public static ModelSearchView FromCatalog(string query, IReadOnlyList<CatalogModel> rows, IReadOnlySet<string>? only = null)
    {
        var named = rows.Where(m => !string.IsNullOrWhiteSpace(m.Name) && only?.Contains(m.Name) != false).ToList();
        return new ModelSearchView
        {
            Query = query,
            MatchCount = named.Count,
            Items = named.Take(MaxShown)
                .Select(m => new ModelSuggestion(m.Name!, m.Provider ?? LlmNumber.Missing, m.ParameterCount ?? LlmNumber.Missing))
                .ToList(),
        };
    }
}

/// <summary>Runs <c>llmfit diff</c> for the Compare page, and reads Compare's UI walk states.</summary>
public static class CompareLoader
{
    public static async Task<CompareViewState> LoadAsync(LlmFitClient client, CompareRequest request, GlobalOptions? g = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(request);
        if (!request.IsComplete) return CompareViewState.Idle(request);
        var r = await client.Runner.RunAsync(request.ToInvocation(g), LlmFitParsers.Diff, ct).ConfigureAwait(false);
        return CompareViewStateBuilder.FromResult(r, request);
    }

    /// <summary>A UI walk state's <c>data</c>:
    /// <code>
    /// { "request": { "modelA": "...", "modelB": "...", "auto": false, "limit": 3, "fit": "runnable", "sort": "score" },
    ///   "diff": { ...llmfit's diff --json document... } }
    /// { "request": {...}, "state": "loading" | "engine-missing" | "bad-json" | ..., "message": "...", "detail": "..." }
    /// </code>
    /// No data, or a request without a diff or state, gives the idle page.</summary>
    public static CompareViewState FromStateData(JsonElement? data)
    {
        if (data is not { ValueKind: JsonValueKind.Object } d) return CompareViewState.Idle();
        var request = d.TryGetProperty("request", out var req) && req.ValueKind == JsonValueKind.Object ? ReadRequest(req) : new CompareRequest();
        if (d.TryGetProperty("diff", out var diff) && diff.ValueKind == JsonValueKind.Object)
        {
            try
            {
                var doc = LlmFitParsers.ParseBytes(LlmFitParsers.Diff, Encoding.UTF8.GetBytes(diff.GetRawText()));
                return CompareViewStateBuilder.FromDocument(doc, request);
            }
            catch (Exception ex) when (ex is JsonException or LlmFitFormatException)
            {
                return new CompareViewState { Kind = CompareStateKind.Problem, Request = request, Problem = LlmFitProblem.Unreadable(ex.Message) };
            }
        }
        if (d.TryGetProperty("state", out var st) && st.ValueKind == JsonValueKind.String)
        {
            if (st.GetString() == "loading") return CompareViewState.Loading(request);
            return new CompareViewState { Kind = CompareStateKind.Problem, Request = request, Problem = LlmFitProblem.FromStateData(d, "Compare") };
        }
        return CompareViewState.Idle(request);
    }

    /// <summary>Picker suggestions in a walk state (<c>"suggestions": [catalogue entries]</c>), or null.</summary>
    public static ModelSearchView? SuggestionsFromStateData(JsonElement? data, string key = "suggestions")
    {
        if (data is not { ValueKind: JsonValueKind.Object } d || !d.TryGetProperty(key, out var s) || s.ValueKind != JsonValueKind.Array) return null;
        var rows = LlmFitParsers.ParseBytes(LlmFitParsers.Catalog, Encoding.UTF8.GetBytes(s.GetRawText()));
        var query = d.TryGetProperty("query", out var q) && q.ValueKind == JsonValueKind.String ? q.GetString() ?? "" : "";
        return ModelPicker.FromCatalog(query, rows);
    }

    private static CompareRequest ReadRequest(JsonElement e)
    {
        string? Str(string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        CliInteger? Int(string k) =>
            e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number &&
            CliInteger.TryRead(v.GetRawText(), 2, 20, out var integer) ? integer : null;
        var auto = e.TryGetProperty("auto", out var a) && a.ValueKind == JsonValueKind.True;
        return new CompareRequest { ModelA = Str("modelA"), ModelB = Str("modelB"), Auto = auto, Limit = Int("limit"), Fit = Str("fit"), Sort = Str("sort") };
    }
}
