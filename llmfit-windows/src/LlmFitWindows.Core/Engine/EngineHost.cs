namespace LlmFitWindows.Core.Engine;

/// <summary>
/// The app's one way to reach llmfit. Pages use <c>EngineHost.Shared.Client</c> for quick commands and
/// <c>EngineHost.Shared.Long</c> for download, run, bench and update; they never create runners. One host means
/// one <see cref="LlmFitRunner"/> (so "one call at a time per command kind" and "at most two llmfit processes" hold
/// app-wide) and one <see cref="LongCommandRunner"/> (so only one long command runs in the whole app).
/// <code>
/// // App startup, once:
/// EngineHost.Shared.UseDefaults(() => new EngineDefaults { LlamaCppPath = settings.Current.LlamaCppPath });
/// // Any page:
/// var fit = await EngineHost.Shared.Client.FitAsync(new FitOptions { Limit = 50 }, ct: ct);
/// // Plan's what-if: per call only, never seen by other pages' calls:
/// var plan = await EngineHost.Shared.Client.PlanAsync(opts, new GlobalOptions { Ram = "64G" }, ct);
/// // App close:
/// EngineHost.Shared.Dispose();
/// </code>
/// </summary>
public sealed class EngineHost : IDisposable
{
    private static readonly Lazy<EngineHost> s_shared = new(() => new EngineHost(), LazyThreadSafetyMode.ExecutionAndPublication);

    private readonly Func<string> _exePath;
    private Func<EngineDefaults>? _defaults;

    /// <summary>The app-wide host. The engine is found with <see cref="EngineLocator.Resolve"/> on every call.</summary>
    public static EngineHost Shared => s_shared.Value;

    /// <summary>A separate host, for tests and tools. The app uses <see cref="Shared"/>.</summary>
    /// <param name="exePath">The engine path, read on every call; null means <see cref="EngineLocator.Resolve"/>.</param>
    /// <param name="defaults">The settings applied to every call; can also be set later with <see cref="UseDefaults"/>.</param>
    /// <param name="quickTimeout">The quick-command timeout; null means <see cref="LlmFitRunner.DefaultTimeout"/>.</param>
    public EngineHost(Func<string>? exePath = null, Func<EngineDefaults>? defaults = null, TimeSpan? quickTimeout = null)
    {
        _exePath = exePath ?? (() => EngineLocator.Resolve());
        _defaults = defaults;
        Runner = new LlmFitRunner(_exePath, quickTimeout, ReadDefaults);
        Client = new LlmFitClient(Runner);
        Long = new LongCommandRunner(_exePath, ReadDefaults);
    }

    /// <summary>Quick commands (system, fit, list, plan, and the rest).</summary>
    public LlmFitClient Client { get; }

    /// <summary>The long-command runner: download, run, bench, update. One long command at a time app-wide.</summary>
    public LongCommandRunner Long { get; }

    /// <summary>The quick-command runner behind <see cref="Client"/>.</summary>
    public LlmFitRunner Runner { get; }

    /// <summary>The engine path calls will use now.</summary>
    public string ExePath => _exePath();

    /// <summary>The settings that the next call will get.</summary>
    public EngineDefaults Defaults => ReadDefaults();

    /// <summary>Sets where the user's settings come from. <paramref name="provider"/> is read on every call (cheap
    /// reads only, for example from <c>ISettingsStore.Current</c>), so a setting changed in Settings reaches the next
    /// call without restarting anything. Calls already running keep what they started with.</summary>
    public void UseDefaults(Func<EngineDefaults>? provider) => Volatile.Write(ref _defaults, provider);

    /// <summary>Checks the engine: found, starts, and new enough (see <see cref="EngineProbe"/>).</summary>
    public Task<EngineStatus> CheckEngineAsync(CancellationToken ct = default) => EngineProbe.CheckAsync(_exePath(), ct: ct);

    private EngineDefaults ReadDefaults() => EngineDefaults.Read(Volatile.Read(ref _defaults));

    /// <summary>Cancels every call and the long command, and kills every llmfit this host started. Call once when
    /// the app closes (ask first while <see cref="LongCommandRunner.IsRunning"/>).</summary>
    public void Dispose()
    {
        Long.Dispose();
        Runner.Dispose();
    }
}
