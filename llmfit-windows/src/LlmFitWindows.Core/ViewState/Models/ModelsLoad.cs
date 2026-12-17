using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Core.ViewState.Models;

/// <summary>How a Models page llmfit call ended, as the page shows it.</summary>
public enum ModelsOutcome
{
    /// <summary>llmfit is running.</summary>
    Loading,

    /// <summary>llmfit answered and its output was read (the row list may be empty).</summary>
    Ready,

    /// <summary>There is no llmfit.exe at the engine path.</summary>
    NoEngine,

    /// <summary>The engine file is there but could not be started (not a valid program, or the version check
    /// failed), or the app refused the arguments.</summary>
    EngineBroken,

    /// <summary>The engine started but is older than the version this app needs.</summary>
    EngineTooOld,

    /// <summary>llmfit did not finish within the time limit and was stopped.</summary>
    TimedOut,

    /// <summary>llmfit stopped unexpectedly (exit code 101, a Rust panic).</summary>
    Crashed,

    /// <summary>llmfit exited 0 but its output could not be read.</summary>
    BadOutput,

    /// <summary>llmfit reported an error (any other non-zero exit).</summary>
    Failed,

    /// <summary>The user stopped the call.</summary>
    Cancelled,

    /// <summary>The app itself failed while running or reading the call. The details go to the log only.</summary>
    Unexpected,
}

/// <summary>The rows from one llmfit call, or why there are none. Pages switch on <see cref="Outcome"/>.</summary>
public sealed record ModelsLoad
{
    public required ModelsOutcome Outcome { get; init; }

    /// <summary>The rows in llmfit's order. Empty unless <see cref="Outcome"/> is Ready.</summary>
    public IReadOnlyList<ModelRowView> Rows { get; init; } = [];

    /// <summary>The <c>system</c> object llmfit printed with <c>fit</c> or <c>recommend</c>, if any.</summary>
    public SystemSpecs? System { get; init; }

    /// <summary>The picker choices and the fit counts of <see cref="Rows"/> (<c>fit</c> calls that are Ready).</summary>
    public TableFacts? Facts { get; init; }

    /// <summary>The runner's plain sentence (with llmfit's own error text) when not Ready.</summary>
    public string Message { get; init; } = "";

    /// <summary>The arguments that were run, for the error details.</summary>
    public string Command { get; init; } = "";

    /// <summary>llmfit's reason when it answered without the user's own models file (<see cref="CustomModelsWarning"/>).</summary>
    public string? CustomModelsSkipped { get; init; }

    /// <summary>The <see cref="InstalledRevision"/> a <c>fit</c> or <c>recommend</c> call started under; null for calls that
    /// say nothing about installed models.</summary>
    public int? InstalledAt { get; init; }

    /// <summary>True when a download finished after this call started: its Installed marks may be old.</summary>
    public bool IsBeforeDownload => InstalledAt is { } at && at != InstalledRevision.Current;

    public static ModelsLoad Loading { get; } = new() { Outcome = ModelsOutcome.Loading };

    /// <summary>The app failed while running or reading the call (the exception is logged, not shown).</summary>
    public static ModelsLoad Unexpected { get; } = new()
    {
        Outcome = ModelsOutcome.Unexpected,
        Message = "The table could not be loaded. The details are in the app's log. Try again.",
    };

    /// <summary>The same for the search. The count line puts "The search did not run: " before it.</summary>
    public static ModelsLoad UnexpectedSearch { get; } = Unexpected with
    {
        Message = "Something went wrong in the app. The details are in the app's log. Press Enter or Refresh (F5) to try again.",
    };

    /// <summary>The same for the top picks.</summary>
    public static ModelsLoad UnexpectedPicks { get; } = Unexpected with
    {
        Message = "The top picks could not be loaded. The details are in the app's log. Press Refresh (F5) to try again.",
    };

    public bool IsReady => Outcome == ModelsOutcome.Ready;

    /// <summary>The heading for an outcome that is not Ready (the runner's sentence goes under it).</summary>
    public static string Title(ModelsOutcome o) => o switch
    {
        ModelsOutcome.NoEngine => "The llmfit engine is missing.",
        ModelsOutcome.EngineBroken => "The llmfit engine could not be started.",
        ModelsOutcome.EngineTooOld => "The llmfit engine is too old.",
        ModelsOutcome.TimedOut => "llmfit did not finish in time.",
        ModelsOutcome.Crashed => "llmfit stopped unexpectedly.",
        ModelsOutcome.BadOutput => "llmfit's output could not be read.",
        ModelsOutcome.Cancelled => "Stopped.",
        ModelsOutcome.Failed => "llmfit reported an error.",
        ModelsOutcome.Unexpected => "Something went wrong in the app.",
        _ => "",
    };

    /// <summary>True for the outcomes where llmfit cannot run at all, so every call on the page says the same.</summary>
    public static bool IsEngineProblem(ModelsOutcome o) =>
        o is ModelsOutcome.NoEngine or ModelsOutcome.EngineBroken or ModelsOutcome.EngineTooOld;

    /// <summary>Maps a runner result to the page's outcome. Never throws.</summary>
    public static ModelsLoad From<T>(LlmFitResult<T> r, Func<T, IReadOnlyList<ModelRowView>> rows, Func<T, SystemSpecs?>? system = null)
    {
        var command = r.Arguments.Count == 0 ? "" : "llmfit " + string.Join(' ', r.Arguments);
        if (r.IsOk && r.Value is { } v)
            return new ModelsLoad { Outcome = ModelsOutcome.Ready, Rows = rows(v), System = system?.Invoke(v), Command = command,
                CustomModelsSkipped = CustomModelsWarning.Reason(r.Stderr) };
        var outcome = r.Status switch
        {
            LlmFitStatus.EngineMissing => ModelsOutcome.NoEngine,
            // The runner's version gate marks its refusals with these kinds (LlmFitRunner.cs:118-119).
            LlmFitStatus.StartFailed when r.ErrorKind == "engine-too-old" => ModelsOutcome.EngineTooOld,
            LlmFitStatus.StartFailed => ModelsOutcome.EngineBroken,
            LlmFitStatus.Timeout => ModelsOutcome.TimedOut,
            LlmFitStatus.Failed when r.ExitCode == 101 => ModelsOutcome.Crashed,
            LlmFitStatus.BadOutput => ModelsOutcome.BadOutput,
            LlmFitStatus.Cancelled => ModelsOutcome.Cancelled,
            LlmFitStatus.Ok => ModelsOutcome.BadOutput,
            _ => ModelsOutcome.Failed,
        };
        return new ModelsLoad { Outcome = outcome, Message = r.Message, Command = command };
    }

    /// <summary>Rows from a <c>fit</c>/<c>recommend</c> document, in llmfit's order.</summary>
    public static IReadOnlyList<ModelRowView> FitRows(FitDocument d) =>
        (d.Models ?? []).Where(m => m is not null).Select(ModelRowView.FromFit).ToList();

    /// <summary>Rows from a <c>list</c>/<c>search</c> array, in llmfit's order.</summary>
    public static IReadOnlyList<ModelRowView> CatalogRows(IReadOnlyList<CatalogModel> d) =>
        d.Where(m => m is not null).Select(ModelRowView.FromCatalog).ToList();
}

/// <summary>The top picks from <c>recommend</c>: the rows plus the llama.cpp command llmfit printed for each
/// (<c>--output-llamacpp</c>).</summary>
public sealed record PicksLoad
{
    public required ModelsLoad Load { get; init; }

    /// <summary>The <c>llamacpp_command</c> for each row, by index; null where llmfit printed none.</summary>
    public IReadOnlyList<string?> LlamaCppCommands { get; init; } = [];

    public static PicksLoad Loading { get; } = new() { Load = ModelsLoad.Loading };

    /// <summary>True when the page shows the top picks section for <paramref name="picks"/>: there are picks data, and
    /// they are not an engine problem (the table already says that).</summary>
    public static bool ShowsSection(PicksLoad? picks) => picks is not null && !ModelsLoad.IsEngineProblem(picks.Load.Outcome);

    public static PicksLoad From(LlmFitResult<FitDocument> r) => new()
    {
        Load = ModelsLoad.From(r, ModelsLoad.FitRows, d => d.System),
        LlamaCppCommands = r.IsOk && r.Value?.Models is { } ms ? ms.Select(m => m?.LlamaCppCommand).ToList() : [],
    };
}

/// <summary>The page's llmfit calls. Each runs llmfit off the UI thread and builds the rows on a worker thread, so
/// the 33 MB <c>fit</c> output never blocks the window.</summary>
public static class ModelsLoader
{
    public static Task<ModelsLoad> FitAsync(LlmFitClient client, ModelsQuery q, GlobalOptions? g, CancellationToken ct) =>
        Task.Run(async () =>
        {
            var installedAt = InstalledRevision.Current;
            var r = await client.FitAsync(q.ToFitOptions(), g, ct).ConfigureAwait(false);
            var load = ModelsLoad.From(r, ModelsLoad.FitRows, d => d.System) with { InstalledAt = installedAt };
            return load.IsReady ? load with { Facts = TableFacts.From(load.Rows) } : load;
        }, CancellationToken.None);

    /// <summary><c>system</c>: what llmfit found in this PC, or null when the call did not give one (the table call says
    /// why when llmfit cannot run).</summary>
    public static Task<SystemSpecs?> SystemAsync(LlmFitClient client, GlobalOptions? g, CancellationToken ct) =>
        Task.Run(async () =>
        {
            var r = await client.SystemAsync(g, ct).ConfigureAwait(false);
            return r.IsOk ? r.Value?.System : null;
        }, CancellationToken.None);

    /// <summary>Asks <c>fit</c> whether one model is installed (<c>info</c> does not look), or null when it gave no answer.
    /// Only for a model page opened after a download, before Models has read its table again.</summary>
    public static async Task<(bool Installed, int At)?> InstalledAsync(LlmFitClient client, string name, string provider, GlobalOptions? g, CancellationToken ct)
    {
        var load = await FitAsync(client, ModelsQuery.Default with { Providers = [provider], ShowIncompatible = true }, g, ct).ConfigureAwait(false);
        if (load is not { IsReady: true, InstalledAt: { } at } || load.Rows.FirstOrDefault(r => r.Name == name) is not { } row) return null;
        // "Not installed" from before one more download is no answer: that download may be this model.
        return row.Installed || !load.IsBeforeDownload ? (row.Installed, at) : null;
    }

    public static Task<ModelsLoad> CatalogueAsync(LlmFitClient client, ModelsQuery q, GlobalOptions? g, CancellationToken ct) =>
        Task.Run(async () =>
        {
            var r = await client.ListAsync(q.ToListSort(), g, ct).ConfigureAwait(false);
            return ModelsLoad.From(r, ModelsLoad.CatalogRows);
        }, CancellationToken.None);

    /// <summary><c>search &lt;query&gt;</c>: llmfit's matching catalogue rows.</summary>
    public static Task<ModelsLoad> SearchAsync(LlmFitClient client, string query, GlobalOptions? g, CancellationToken ct) =>
        Task.Run(async () =>
        {
            var r = await client.SearchAsync(query.Trim(), g, ct).ConfigureAwait(false);
            return ModelsLoad.From(r, ModelsLoad.CatalogRows);
        }, CancellationToken.None);

    /// <summary><c>list</c> read only for its <c>parameters_raw</c>: the name to count map is kept, the rows are not.</summary>
    public static Task<(ModelsLoad Load, RawParams? Raw)> RawParamsAsync(LlmFitClient client, GlobalOptions? g, CancellationToken ct) =>
        Task.Run(async () =>
        {
            var r = await client.ListAsync(null, g, ct).ConfigureAwait(false);
            var load = ModelsLoad.From(r, _ => []);
            return (load, r.IsOk && r.Value is { } rows ? RawParams.From(rows) : null);
        }, CancellationToken.None);

    public static Task<PicksLoad> PicksAsync(LlmFitClient client, PicksQuery q, GlobalOptions? g, CancellationToken ct) =>
        Task.Run(async () =>
        {
            var installedAt = InstalledRevision.Current;
            var r = await client.RecommendAsync(q.ToRecommendOptions(), g, ct).ConfigureAwait(false);
            var picks = PicksLoad.From(r is { IsOk: true, Value: { } all } ? r with { Value = PicksFromFit.KeepProviders(all, q) } : r);
            return picks with { Load = picks.Load with { InstalledAt = installedAt } };
        }, CancellationToken.None);
}
