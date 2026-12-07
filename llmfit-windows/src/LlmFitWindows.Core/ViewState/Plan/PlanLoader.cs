using System.Text;
using System.Text.Json;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Compare;
using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Core.ViewState.Plan;

/// <summary>The Plan page's sections, in the order the page shows them.</summary>
public enum PlanTab { Plan, Sessions, Storage, WhatIf }

/// <summary>Everything the Plan page shows.</summary>
public sealed record PlanPageState
{
    public string? Model { get; init; }
    public WhatIfInput WhatIf { get; init; } = WhatIfInput.None;
    public PlanTab Tab { get; init; } = PlanTab.Plan;
    public PlanRequest PlanRequest { get; init; } = new();
    public ConcurrencyRequest SessionsRequest { get; init; } = new();
    public StorageRequest StorageRequest { get; init; } = new();
    /// <summary><c>fit --limit</c> for the what-if models.</summary>
    public CliInteger WhatIfLimit { get; init; } = PlanLoader.DefaultWhatIfLimit;
    public SectionState<PlanView> Plan { get; init; } = SectionState<PlanView>.Idle(PlanLoader.PlanIdleText);
    public SectionState<ConcurrencyView> Sessions { get; init; } = SectionState<ConcurrencyView>.Idle(PlanLoader.ModelIdleText);
    public SectionState<StorageView> Storage { get; init; } = SectionState<StorageView>.Idle(PlanLoader.StorageIdleText);
    public SectionState<WhatIfView> WhatIfModels { get; init; } = SectionState<WhatIfView>.Idle(PlanLoader.WhatIfIdleText);
    /// <summary>Profile names from <c>hardware list</c>, for the profile picker.</summary>
    public IReadOnlyList<string> Profiles { get; init; } = [];
    /// <summary>Why the profile list is empty, when <c>hardware list</c> failed.</summary>
    public string? ProfilesProblem { get; init; }
}

/// <summary>Runs llmfit's plan, concurrency, storage, fit and hardware list for the Plan page. Every call gets the
/// what-if hardware overrides for its own invocation.</summary>
public static class PlanLoader
{
    public const int DefaultWhatIfLimit = 10;
    public const string PlanIdleText = "Choose a model and a context length. llmfit's plan needs both.";
    public const string ModelIdleText = "Choose a model to see how many sessions fit.";
    public const string StorageIdleText = "Run llmfit storage to size an SSD for a library of models.";
    public const string WhatIfIdleText = "Run llmfit fit with these hardware settings to see which models fit.";

    public static async Task<SectionState<PlanView>> LoadPlanAsync(LlmFitClient client, PlanRequest request, WhatIfInput whatIf, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        var hardware = whatIf.ForTab(PlanTab.Plan);
        var invocation = request.ToInvocation(hardware.ToGlobals());
        if (invocation is null) return SectionState<PlanView>.Idle(PlanIdleText);
        var r = await client.Runner.RunAsync(hardware.Apply(invocation), LlmFitParsers.Plan, ct).ConfigureAwait(false);
        return PlanViewBuilder.FromResult(r);
    }

    public static async Task<SectionState<ConcurrencyView>> LoadSessionsAsync(LlmFitClient client, ConcurrencyRequest request, WhatIfInput whatIf, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        var invocation = request.ToInvocation(whatIf.ToGlobals());
        if (invocation is null) return SectionState<ConcurrencyView>.Idle(ModelIdleText);
        var r = await client.Runner.RunAsync(whatIf.Apply(invocation), LlmFitParsers.Concurrency, ct).ConfigureAwait(false);
        return ConcurrencyViewBuilder.FromResult(r);
    }

    public static async Task<SectionState<StorageView>> LoadStorageAsync(LlmFitClient client, StorageRequest request, WhatIfInput whatIf, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        var r = await client.Runner.RunAsync(whatIf.Apply(request.ToInvocation(whatIf.ToGlobals())), LlmFitParsers.Storage, ct).ConfigureAwait(false);
        return StorageViewBuilder.FromResult(r);
    }

    /// <summary><c>fit --limit N</c> with the what-if flags (the terminal's hardware simulation and advanced
    /// configuration). With an empty what-if this is the terminal's Ctrl-R: plain <c>fit</c> for this PC.</summary>
    public static async Task<SectionState<WhatIfView>> LoadWhatIfAsync(LlmFitClient client, WhatIfInput whatIf, CliInteger? limit = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        var invocation = CliInteger.WithFlag(LlmFitCommands.Fit(g: whatIf.ToGlobals()), "--limit", limit ?? DefaultWhatIfLimit);
        var r = await client.Runner.RunAsync(whatIf.Apply(invocation), LlmFitParsers.Fit, ct).ConfigureAwait(false);
        return WhatIfViewBuilder.FromResult(r, whatIf);
    }

    /// <summary>Profile names from <c>hardware list</c> (plain, no what-if flags).</summary>
    public static async Task<(IReadOnlyList<string> Names, string? Problem)> LoadProfilesAsync(LlmFitClient client, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        var r = await client.HardwareListAsync(null, ct).ConfigureAwait(false);
        return r.IsOk ? (ProfileNames(r.Value), null) : ([], r.Message);
    }

    public static IReadOnlyList<string> ProfileNames(HardwareListDocument? d) =>
        (d?.Profiles ?? []).Select(p => p.Name).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!).ToList();

    // -----------------------------------------------------------------------------------------------------------
    // UI walk states

    /// <summary>A Plan UI walk state's <c>data</c>. Every key is optional:
    /// <code>
    /// { "model": "...", "tab": "plan" | "sessions" | "storage" | "whatif",
    ///   "whatIf": { "memory": "8G", "memoryPercent": 50, "ram": "16G", "ramPercent": 50, "cpuCores": 4,
    ///               "profile": "nvidia-rtx-4090", "maxContext": 8192, "ollamaContextLength": "4096", "ddrBandwidth": "90" },
    ///   "planRequest": { "context": 4096, "quant": "Q4_K_M", "kvQuant": "fp16", "targetTps": 5 },
    ///   "sessionsRequest": { "context": 4096, "users": 4, "quant": "...", "kvQuant": "..." },
    ///   "storageRequest": { "keep": 5, "selection": "largest", "osReserve": "100G", "scratch": "auto", "headroom": 15, "perfect": false, "search": "" },
    ///   "plan": {llmfit plan --json} or {"state": "loading" | "engine-missing" | ..., "message": "...", "detail": "..."},
    ///   "concurrency": {...}, "storage": {...}, "fit": {...},
    ///   "profiles": {llmfit hardware list --json} }
    /// </code></summary>
    public static PlanPageState FromStateData(JsonElement? data, string? routeModel = null)
    {
        var s = new PlanPageState { Model = routeModel };
        if (data is not { ValueKind: JsonValueKind.Object } d)
            return s with { SessionsRequest = new ConcurrencyRequest { Model = routeModel }, PlanRequest = new PlanRequest { Model = routeModel } };

        var model = Str(d, "model") ?? routeModel;
        var whatIf = d.TryGetProperty("whatIf", out var w) && w.ValueKind == JsonValueKind.Object ? ReadWhatIf(w) : WhatIfInput.None;
        var tab = Str(d, "tab") switch { "sessions" => PlanTab.Sessions, "storage" => PlanTab.Storage, "whatif" => PlanTab.WhatIf, _ => PlanTab.Plan };
        var pr = Obj(d, "planRequest");
        var sr = Obj(d, "sessionsRequest");
        var st = Obj(d, "storageRequest");

        s = s with
        {
            Model = model,
            WhatIf = whatIf,
            Tab = tab,
            PlanRequest = new PlanRequest { Model = model, Context = Int(pr, "context", 1, CliInteger.Int32Max), Quant = Str(pr, "quant"), KvQuant = Str(pr, "kvQuant"), TargetTps = Dbl(pr, "targetTps") },
            SessionsRequest = new ConcurrencyRequest { Model = model, Context = Int(sr, "context", 1, CliInteger.Int32Max), Users = Int(sr, "users", 1, CliInteger.Int32Max), Quant = Str(sr, "quant"), KvQuant = Str(sr, "kvQuant") },
            StorageRequest = new StorageRequest
            {
                Keep = Int(st, "keep", 1, CliInteger.Int32Max), Selection = Str(st, "selection"), OsReserve = Str(st, "osReserve"), Scratch = Str(st, "scratch"),
                Headroom = Int(st, "headroom", 0, 99), Perfect = st is { } so && so.TryGetProperty("perfect", out var p) && p.ValueKind == JsonValueKind.True,
                Search = Str(st, "search"),
            },
            WhatIfLimit = Int(d, "limit", 1, 200) ?? DefaultWhatIfLimit,
        };
        s = s with
        {
            Plan = Section(d, "plan", "Plan", LlmFitParsers.Plan, PlanViewBuilder.FromDocument, s.Plan),
            Sessions = Section(d, "concurrency", "Sessions", LlmFitParsers.Concurrency, ConcurrencyViewBuilder.FromDocument, s.Sessions),
            Storage = Section(d, "storage", "Storage", LlmFitParsers.Storage, StorageViewBuilder.FromDocument, s.Storage),
            WhatIfModels = Section(d, "fit", "What-if", LlmFitParsers.Fit, f => WhatIfViewBuilder.FromDocument(f, whatIf), s.WhatIfModels),
        };
        if (d.TryGetProperty("profiles", out var pl) && pl.ValueKind == JsonValueKind.Object)
            s = s with { Profiles = ProfileNames(LlmFitParsers.ParseBytes(LlmFitParsers.HardwareList, Encoding.UTF8.GetBytes(pl.GetRawText()))) };
        return s;
    }

    private static SectionState<T> Section<T, TDoc>(JsonElement d, string key, string what, OutputParser<TDoc> parser,
        Func<TDoc, SectionState<T>> build, SectionState<T> fallback) where T : class
    {
        if (!d.TryGetProperty(key, out var e) || e.ValueKind != JsonValueKind.Object) return fallback;
        if (e.TryGetProperty("state", out var st) && st.ValueKind == JsonValueKind.String)
            return st.GetString() == "loading" ? SectionState<T>.Loading() : SectionState<T>.Failed(LlmFitProblem.FromStateData(e, what));
        try
        {
            return build(LlmFitParsers.ParseBytes(parser, Encoding.UTF8.GetBytes(e.GetRawText())));
        }
        catch (Exception ex) when (ex is JsonException or LlmFitFormatException)
        {
            return SectionState<T>.Failed(LlmFitProblem.Unreadable(ex.Message));
        }
    }

    private static WhatIfInput ReadWhatIf(JsonElement w) => new()
    {
        Memory = Str(w, "memory"),
        MemoryPercent = Dbl(w, "memoryPercent"),
        Ram = Str(w, "ram"),
        RamPercent = Dbl(w, "ramPercent"),
        CpuCores = Int(w, "cpuCores", 1, CliInteger.Int32Max),
        Profile = Str(w, "profile"),
        MaxContext = Int(w, "maxContext", 1, CliInteger.Int32Max),
        OllamaContextLength = Str(w, "ollamaContextLength"),
        DdrBandwidth = Str(w, "ddrBandwidth"),
    };

    private static JsonElement? Obj(JsonElement d, string k) => d.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Object ? v : null;

    private static string? Str(JsonElement? e, string k) =>
        e is { } o && o.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static CliInteger? Int(JsonElement? e, string key, ulong min, ulong max) =>
        e is { } o && o.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number &&
        CliInteger.TryRead(v.GetRawText(), min, max, out var integer) ? integer : null;

    private static double? Dbl(JsonElement? e, string k) =>
        e is { } o && o.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
}
