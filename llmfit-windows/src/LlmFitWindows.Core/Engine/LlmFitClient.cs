using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Core.Engine;

/// <summary>
/// The typed entry point pages use for quick commands: one method per llmfit command, each returning an
/// <see cref="LlmFitResult{T}"/> (never throwing for llmfit's failures). Long commands (download, run, bench,
/// update) go through <see cref="LongCommandRunner"/> instead.
/// <code>
/// var client = new LlmFitClient(runner);
/// var r = await client.FitAsync(new FitOptions { Limit = 50, Perfect = true }, globals, ct);
/// if (r.IsOk) Show(r.Value!.Models); else ShowError(r.Message);
/// </code>
/// </summary>
public sealed class LlmFitClient(ILlmFitRunner runner, LongCommandRunner? longTasks = null)
{
    public ILlmFitRunner Runner { get; } = runner;

    /// <summary>The long-task runner whose one-at-a-time slot <see cref="HfSearchAsync"/> takes (set by
    /// <see cref="EngineHost"/>). Null: hf-search is not limited.</summary>
    public LongCommandRunner? LongTasks { get; } = longTasks;

    public Task<LlmFitResult<SystemDocument>> SystemAsync(GlobalOptions? g = null, CancellationToken ct = default) =>
        Runner.RunAsync(LlmFitCommands.System(g), LlmFitParsers.System, ct);

    public Task<LlmFitResult<HardwareListDocument>> HardwareListAsync(GlobalOptions? g = null, CancellationToken ct = default) =>
        Runner.RunAsync(LlmFitCommands.HardwareList(g), LlmFitParsers.HardwareList, ct);

    public Task<LlmFitResult<HardwareShowDocument>> HardwareShowAsync(string nameOrPath, GlobalOptions? g = null,
        CancellationToken ct = default) =>
        Runner.RunAsync(LlmFitCommands.HardwareShow(nameOrPath, g), LlmFitParsers.HardwareShow, ct);

    public Task<LlmFitResult<HardwarePathDocument>> HardwarePathAsync(GlobalOptions? g = null, CancellationToken ct = default) =>
        Runner.RunAsync(LlmFitCommands.HardwarePath(g), LlmFitParsers.HardwarePath, ct);

    /// <summary>llmfit's Markdown diagnostic report (for the Copy button on This PC).</summary>
    public Task<LlmFitResult<DoctorReport>> DoctorAsync(GlobalOptions? g = null, CancellationToken ct = default) =>
        Runner.RunAsync(LlmFitCommands.Doctor(g), LlmFitParsers.Doctor, ct);

    public Task<LlmFitResult<FitDocument>> FitAsync(FitOptions? o = null, GlobalOptions? g = null, CancellationToken ct = default) =>
        Runner.RunAsync(LlmFitCommands.Fit(o, g), LlmFitParsers.Fit, ct);

    /// <summary>The whole catalogue. Large (about 20 000 entries): prefer <see cref="SearchAsync"/> or fit's limit.</summary>
    public Task<LlmFitResult<IReadOnlyList<CatalogModel>>> ListAsync(string? sort = null, GlobalOptions? g = null,
        CancellationToken ct = default) =>
        Runner.RunAsync(LlmFitCommands.List(sort, g), LlmFitParsers.Catalog, ct);

    public Task<LlmFitResult<IReadOnlyList<CatalogModel>>> SearchAsync(string query, GlobalOptions? g = null,
        CancellationToken ct = default) =>
        Runner.RunAsync(LlmFitCommands.Search(query, g), LlmFitParsers.Catalog, ct);

    /// <summary>One model scored for this PC. llmfit's <c>model_not_found</c> comes back as Failed with
    /// <see cref="LlmFitResult{T}.ErrorKind"/> set.</summary>
    public Task<LlmFitResult<FitDocument>> InfoAsync(string model, bool codes = false, GlobalOptions? g = null,
        CancellationToken ct = default) =>
        Runner.RunAsync(LlmFitCommands.Info(model, codes, g), LlmFitParsers.Fit, ct);

    public Task<LlmFitResult<FitDocument>> RecommendAsync(RecommendOptions? o = null, GlobalOptions? g = null,
        CancellationToken ct = default) =>
        Runner.RunAsync(LlmFitCommands.Recommend(o, g), LlmFitParsers.Fit, ct);

    /// <summary>Two models side by side, or llmfit's auto-compare of the top N when no models are given.</summary>
    public Task<LlmFitResult<DiffDocument>> DiffAsync(DiffOptions? o = null, GlobalOptions? g = null, CancellationToken ct = default) =>
        Runner.RunAsync(LlmFitCommands.Diff(o, g), LlmFitParsers.Diff, ct);

    /// <summary>The hardware a model setup needs. llmfit's "no feasible run path" comes back as Failed with
    /// <see cref="LlmFitResult{T}.ErrorKind"/> "plan".</summary>
    public Task<LlmFitResult<PlanDocument>> PlanAsync(PlanOptions o, GlobalOptions? g = null, CancellationToken ct = default) =>
        Runner.RunAsync(LlmFitCommands.Plan(o, g), LlmFitParsers.Plan, ct);

    public Task<LlmFitResult<ConcurrencyDocument>> ConcurrencyAsync(ConcurrencyOptions o, GlobalOptions? g = null,
        CancellationToken ct = default) =>
        Runner.RunAsync(LlmFitCommands.Concurrency(o, g), LlmFitParsers.Concurrency, ct);

    public Task<LlmFitResult<StorageDocument>> StorageAsync(StorageOptions? o = null, GlobalOptions? g = null,
        CancellationToken ct = default) =>
        Runner.RunAsync(LlmFitCommands.Storage(o, g), LlmFitParsers.Storage, ct);

    /// <summary>Searches Hugging Face (needs the network). llmfit exits 0 even when offline; see
    /// <see cref="HfSearchResult.NoResults"/>. hf-search is one of the long tasks: while a download, run, bench or
    /// update runs (or another hf-search), it is refused with Status StartFailed, ErrorKind "busy" and a plain
    /// message, and none of those can start while it runs.</summary>
    public async Task<LlmFitResult<HfSearchResult>> HfSearchAsync(string query, int? limit = null, GlobalOptions? g = null,
        CancellationToken ct = default)
    {
        var invocation = LlmFitCommands.HfSearch(query, limit, g);
        IDisposable? hold = null;
        if (LongTasks is not null)
        {
            hold = LongTasks.TryHold(LlmFitCommandKind.HfSearch, out var why);
            if (hold is null)
            {
                return new LlmFitResult<HfSearchResult>
                {
                    Status = LlmFitStatus.StartFailed,
                    Message = why ?? LlmFitMessages.Busy("another task"),
                    ErrorKind = "busy",
                    Arguments = invocation.ToArgumentList(),
                };
            }
        }
        using (hold)
            return await Runner.RunAsync(invocation, LlmFitParsers.HfSearch, ct).ConfigureAwait(false);
    }
}
