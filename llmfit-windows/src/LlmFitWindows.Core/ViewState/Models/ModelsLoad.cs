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

    /// <summary>There is no llmfit.exe, or Windows would not start it.</summary>
    NoEngine,

    /// <summary>llmfit stopped unexpectedly (exit code 101, a Rust panic).</summary>
    Crashed,

    /// <summary>llmfit exited 0 but its output could not be read.</summary>
    BadOutput,

    /// <summary>llmfit reported an error (any other non-zero exit), or did not finish in time.</summary>
    Failed,

    /// <summary>The user stopped the call.</summary>
    Cancelled,
}

/// <summary>The rows from one llmfit call, or why there are none. Pages switch on <see cref="Outcome"/>.</summary>
public sealed record ModelsLoad
{
    public required ModelsOutcome Outcome { get; init; }

    /// <summary>The rows in llmfit's order. Empty unless <see cref="Outcome"/> is Ready.</summary>
    public IReadOnlyList<ModelRowView> Rows { get; init; } = [];

    /// <summary>The <c>system</c> object llmfit printed with <c>fit</c> or <c>recommend</c>, if any.</summary>
    public SystemSpecs? System { get; init; }

    /// <summary>The runner's plain sentence (with llmfit's own error text) when not Ready.</summary>
    public string Message { get; init; } = "";

    /// <summary>The arguments that were run, for the error details.</summary>
    public string Command { get; init; } = "";

    public static ModelsLoad Loading { get; } = new() { Outcome = ModelsOutcome.Loading };

    public bool IsReady => Outcome == ModelsOutcome.Ready;

    /// <summary>Maps a runner result to the page's outcome. Never throws.</summary>
    public static ModelsLoad From<T>(LlmFitResult<T> r, Func<T, IReadOnlyList<ModelRowView>> rows, Func<T, SystemSpecs?>? system = null)
    {
        var command = r.Arguments.Count == 0 ? "" : "llmfit " + string.Join(' ', r.Arguments);
        if (r.IsOk && r.Value is { } v)
            return new ModelsLoad { Outcome = ModelsOutcome.Ready, Rows = rows(v), System = system?.Invoke(v), Command = command };
        var outcome = r.Status switch
        {
            LlmFitStatus.EngineMissing or LlmFitStatus.StartFailed => ModelsOutcome.NoEngine,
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
            var r = await client.FitAsync(q.ToFitOptions(), g, ct).ConfigureAwait(false);
            return ModelsLoad.From(r, ModelsLoad.FitRows, d => d.System);
        }, CancellationToken.None);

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

    public static Task<PicksLoad> PicksAsync(LlmFitClient client, PicksQuery q, GlobalOptions? g, CancellationToken ct) =>
        Task.Run(async () => PicksLoad.From(await client.RecommendAsync(q.ToRecommendOptions(), g, ct).ConfigureAwait(false)),
            CancellationToken.None);
}
