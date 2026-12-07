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
public sealed class LlmFitClient(ILlmFitRunner runner)
{
    public ILlmFitRunner Runner { get; } = runner;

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
}
