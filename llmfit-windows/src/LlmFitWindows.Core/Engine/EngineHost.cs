namespace LlmFitWindows.Core.Engine;

/// <summary>
/// The app's one way to reach llmfit. Pages use <c>EngineHost.Shared.Client</c> for quick commands and
/// <c>EngineHost.Shared.Long</c> for download, run, bench and update; they never create runners. Every llmfit
/// process the app starts goes through this host:
/// <list type="bullet">
/// <item>quick commands: one at a time per command kind, at most two at once;</item>
/// <item>long tasks (download, run, bench, update and hf-search): one at a time in the whole app, except that a
/// bench may run beside the app's own model server (<see cref="LongTaskRules"/>);</item>
/// <item>the version check (<c>--version</c>): once per engine file, before its first use, and again when the
/// file changes. No command starts on an engine that is missing, broken or older than
/// <see cref="ProductInfo.MinimumEngineVersion"/>; the call returns the check's message instead.</item>
/// </list>
/// So at most five llmfit processes run at once: two quick, one long task, the model server, one version check.
/// <code>
/// // App startup, once:
/// EngineHost.Shared.UseDefaults(() => new EngineDefaults { LlamaCppPath = settings.Current.LlamaCppPath });
/// var engine = await EngineHost.Shared.CheckEngineAsync(ct); // also warms the version gate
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
    private readonly CancellationTokenSource _closing = new();
    private readonly Lock _gateLock = new();
    private readonly SemaphoreSlim _probeSlot = new(1, 1);
    private string? _checkedKey;
    private Task<EngineStatus>? _check;
    private Func<EngineDefaults>? _defaults;
    private readonly LlamaCppFolder _llamaCppFolder;
    private readonly WindowsProxy _proxy;

    static EngineHost()
    {
        // Two quick commands and a version check can occupy six workers reading synchronous pipes.
        // Leave room for other work, including timers and cancellation, while those reads block.
        var workerMinimum = Environment.ProcessorCount + 8;
        ThreadPool.GetMinThreads(out var workers, out var ioThreads);
        if (workers < workerMinimum) ThreadPool.SetMinThreads(workerMinimum, ioThreads);
    }

    /// <summary>The app-wide host. The engine is found with <see cref="EngineLocator.Resolve"/> on every call.</summary>
    public static EngineHost Shared => s_shared.Value;

    /// <summary>A separate host, for tests and tools. The app uses <see cref="Shared"/>.</summary>
    /// <param name="exePath">The engine path, read on every call; null means <see cref="EngineLocator.Resolve"/>.</param>
    /// <param name="defaults">The settings applied to every call; can also be set later with <see cref="UseDefaults"/>.</param>
    /// <param name="quickTimeout">The quick-command timeout; null means <see cref="LlmFitRunner.DefaultTimeout"/>.</param>
    /// <param name="llamaCppFolder">Knows whether the saved llama.cpp folder is there; null means ask Windows.</param>
    public EngineHost(Func<string>? exePath = null, Func<EngineDefaults>? defaults = null, TimeSpan? quickTimeout = null,
        LlamaCppFolder? llamaCppFolder = null) : this(exePath, defaults, quickTimeout, llamaCppFolder, new WindowsProxy()) { }

    internal EngineHost(Func<string>? exePath, Func<EngineDefaults>? defaults, TimeSpan? quickTimeout, LlamaCppFolder? llamaCppFolder,
        WindowsProxy proxy)
    {
        _proxy = proxy;
        _llamaCppFolder = llamaCppFolder ?? new LlamaCppFolder();
        _exePath = exePath ?? (() => EngineLocator.Resolve());
        _defaults = defaults;
        Runner = new LlmFitRunner(_exePath, quickTimeout, ForCalls) { EngineCheck = GateAsync };
        Long = new LongCommandRunner(_exePath, ForCalls) { EngineCheck = GateAsync };
        Client = new LlmFitClient(Runner, Long);
    }

    /// <summary>Quick commands (system, fit, list, plan, and the rest) and hf-search.</summary>
    public LlmFitClient Client { get; }

    /// <summary>The long-command runner: download, run, bench, update. One long task at a time app-wide.</summary>
    public LongCommandRunner Long { get; }

    /// <summary>The quick-command runner behind <see cref="Client"/>.</summary>
    public LlmFitRunner Runner { get; }

    /// <summary>The engine path calls will use now.</summary>
    public string ExePath => EngineLocator.SafeCall(_exePath);

    /// <summary>The settings that the next call will get. Without the saved llama.cpp folder while it is not there.</summary>
    public EngineDefaults Defaults => ReadDefaults();

    /// <summary>Sets where the user's settings come from. <paramref name="provider"/> is read on every call (cheap
    /// reads only, for example from <c>ISettingsStore.Current</c>), so a setting changed in Settings reaches the next
    /// call without restarting anything. Calls already running keep what they started with.</summary>
    public void UseDefaults(Func<EngineDefaults>? provider) 
    {
        Volatile.Write(ref _defaults, provider);
        if (EngineDefaults.Read(provider).LlamaCppPath is { } folder && !string.IsNullOrWhiteSpace(folder)) _ = _llamaCppFolder.LookAgain(folder);
    }

    /// <summary>The ready sentence when the llama.cpp folder saved in Settings is not there now, else null (also when none
    /// is saved). Looks again each time, without holding the window's thread (<see cref="LlamaCppFolder"/>).</summary>
    public async Task<string?> LlamaCppFolderProblemAsync(CancellationToken ct = default)
    {
        if (EngineDefaults.Read(Volatile.Read(ref _defaults)).LlamaCppPath is not { } folder || string.IsNullOrWhiteSpace(folder)) return null;
        await _llamaCppFolder.LookAgain(folder).WaitAsync(ct).ConfigureAwait(false);
        return _llamaCppFolder.Now(folder).There ? null : LlamaCppFolder.MissingMessage(folder);
    }

    /// <summary>Checks the engine: found, starts, and new enough (see <see cref="EngineProbe"/>). The result is the
    /// same one the version gate uses, kept until the engine file changes. After <see cref="Dispose"/> it returns
    /// Broken with "The app is closing." without starting anything. Throws only when <paramref name="ct"/> is
    /// cancelled.</summary>
    public async Task<EngineStatus> CheckEngineAsync(CancellationToken ct = default)
    {
        var exe = ExePath;
        try
        {
            return await GateAsync(exe, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Closed(exe);
        }
    }

    private static EngineStatus Closed(string exe) =>
        new() { State = EngineState.Broken, ExePath = exe, Message = LlmFitMessages.Closing };

    /// <summary>The version gate. One check per engine file (path, size, write time); calls share a check in
    /// progress. Ready and TooOld are kept; Broken is checked again next time, since it can be passing (a hang
    /// under load). A missing file is reported without starting anything.</summary>
    private Task<EngineStatus> GateAsync(string exe, CancellationToken ct)
    {
        if (_closing.IsCancellationRequested) return Task.FromResult(Closed(exe));
        var key = Identity(exe);
        if (key is null)
            return Task.FromResult(new EngineStatus { State = EngineState.Missing, ExePath = exe, Message = LlmFitMessages.Missing(exe) });
        Task<EngineStatus> check;
        lock (_gateLock)
        {
            var reuse = _check is { } c && _checkedKey == key
                        && (!c.IsCompleted || (c.IsCompletedSuccessfully && c.Result.State is EngineState.Ready or EngineState.TooOld));
            if (!reuse)
            {
                _checkedKey = key;
                // Start on a worker: a scanner can hold up CreateProcess before the first real await.
                _check = Task.Run(() => ProbeAsync(exe));
            }
            check = _check!;
        }
        return check.WaitAsync(ct);
    }

    /// <summary>Runs <c>--version</c> once, tracked by the host: Dispose stops it.</summary>
    private async Task<EngineStatus> ProbeAsync(string exe)
    {
        var token = _closing.Token;
        await _probeSlot.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await EngineProbe.CheckAsync(exe, ct: token).ConfigureAwait(false);
        }
        finally
        {
            _probeSlot.Release();
        }
    }

    /// <summary>Path, size and write time of the engine file, or null when there is no such file.</summary>
    private static string? Identity(string exe)
    {
        try
        {
            var info = new FileInfo(exe);
            return info.Exists ? $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}" : null;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException
                                       or NotSupportedException or System.Security.SecurityException)
        {
            return null;
        }
    }

    /// <summary>The user's settings, without a llama.cpp folder that is not there now: llmfit would end with an error.</summary>
    private EngineDefaults ReadDefaults()
    {
        var defaults = EngineDefaults.Read(Volatile.Read(ref _defaults));
        if (defaults.LlamaCppPath is not { } folder || string.IsNullOrWhiteSpace(folder)) return defaults;
        var (there, look) = _llamaCppFolder.Now(folder);
        return there ? defaults : defaults.WithoutLlamaCppFolder() with { FirstLook = look };
    }

    /// <summary>What the runners read. The pages read <see cref="Defaults"/>, without the proxy: it changes no result.</summary>
    private EngineDefaults ForCalls() => ReadDefaults() with { Proxy = _proxy };

    /// <summary>Cancels every call, the long task and any version check, and kills every llmfit this host started.
    /// Call once when the app closes (ask first while <see cref="LongCommandRunner.IsRunning"/>). Later calls are
    /// refused with "The app is closing." and start nothing.</summary>
    public void Dispose()
    {
        if (!_closing.IsCancellationRequested) _closing.Cancel();
        Long.Dispose();
        Runner.Dispose();
    }
}
