using LlmFitWindows.Core.Engine;

namespace LlmFitWindows.Core.Shell;

/// <summary>What the app asks before its window closes, and what it runs while it shuts down. The app owns one
/// instance (<c>App.Hooks</c>); pages register through it.
/// <list type="bullet">
/// <item><b>Close checks</b> answer "what is still running?" with one plain sentence ("A model download is still
/// running.") or null. The shell asks every check, then shows one dialog that lists the answers. A check that throws
/// or does not answer within <see cref="CheckTimeout"/> counts as "something may still be running": the user is
/// asked, the app never closes on its own.</item>
/// <item><b>Shutdown steps</b> run once while the app exits, each on a background thread and each bounded at
/// <see cref="StepTimeout"/>, so a stuck step cannot hold the window.</item>
/// <item>Both return an <see cref="IDisposable"/>: dispose it when the page goes away (the page base class does this
/// on Unloaded). Adding the same delegate twice keeps one entry.</item>
/// </list></summary>
public sealed class ShellHooks
{
    public static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(10);

    private readonly object _gate = new();
    private readonly List<Entry<Func<CancellationToken, Task<string?>>>> _checks = [];
    private readonly List<Entry<Action>> _closing = [];
    private readonly List<Entry<Func<Task>>> _steps = [];

    private sealed class Entry<T>(object key, T run)
    {
        public object Key { get; } = key;
        public T Run { get; } = run;
    }

    /// <summary>The number of close checks registered now.</summary>
    public int CloseCheckCount { get { lock (_gate) return _checks.Count; } }

    /// <summary>The number of shutdown steps registered now.</summary>
    public int ShutdownStepCount { get { lock (_gate) return _steps.Count; } }

    /// <summary>Adds a close check that reads state the caller owns and answers at once (on the thread that closes the
    /// window, the UI thread in the app). Return a sentence for what is still running, or null.</summary>
    public IDisposable AddCloseCheck(Func<string?> whatIsStillRunning)
    {
        ArgumentNullException.ThrowIfNull(whatIsStillRunning);
        return Add(_checks, whatIsStillRunning, _ => Task.FromResult(whatIsStillRunning()));
    }

    /// <summary>Adds a close check that needs to wait for its answer (bounded at <see cref="CheckTimeout"/>; the token is
    /// cancelled then).</summary>
    public IDisposable AddCloseCheck(Func<CancellationToken, Task<string?>> whatIsStillRunning)
    {
        ArgumentNullException.ThrowIfNull(whatIsStillRunning);
        return Add(_checks, whatIsStillRunning, whatIsStillRunning);
    }

    /// <summary>Adds a synchronous callback run as soon as closing is accepted or shutdown starts (before any
    /// yield or background shutdown step).</summary>
    public IDisposable AddCloseAccepted(Action onClosing)
    {
        ArgumentNullException.ThrowIfNull(onClosing);
        return Add(_closing, onClosing, onClosing);
    }

    /// <summary>Wires an <see cref="EngineHost"/> into the shell's close prompt, synchronous close-acceptance gate,
    /// and shutdown disposal.</summary>
    public IDisposable WireEngine(EngineHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        // Two checks: a benchmark can run beside the model server, and closing stops both.
        var check = AddCloseCheck(() => EngineWork(host.Long.JobKind));
        var server = AddCloseCheck(() =>
            EngineWork(host.Long.ServerStage == ServerStage.None ? null : LlmFitCommandKind.Run));
        var closing = AddCloseAccepted(() => host.Long.BeginClosing());
        var shutdown = AddShutdownStep(() => host.Dispose());
        return new Registration(() =>
        {
            check.Dispose();
            server.Dispose();
            closing.Dispose();
            shutdown.Dispose();
        });
    }

    /// <summary>Runs every close-accepted callback synchronously. Safe to call more than once; never throws.</summary>
    public void NotifyClosing()
    {
        Entry<Action>[] callbacks;
        lock (_gate) callbacks = [.. _closing];
        foreach (var cb in callbacks)
        {
            try { cb.Run(); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { }
        }
    }

    /// <summary>Runs every close check; when work is running (or a check failed), asks <paramref name="confirm"/>.
    /// When close is accepted (or nothing is running), runs <see cref="NotifyClosing"/> synchronously before
    /// returning true so pending starts cannot launch across the yield into shutdown.</summary>
    public async Task<bool> AcceptCloseAsync(Func<CloseDecision, Task<bool>> confirm,
        Action<string, Exception?>? log = null, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(confirm);
        try
        {
            var decision = await DecideAsync(timeout).ConfigureAwait(true);
            foreach (var p in decision.Problems) log?.Invoke($"Close check: {p}", null);
            if (decision.MustAsk && !await confirm(decision).ConfigureAwait(true)) return false;
            NotifyClosing();
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            log?.Invoke("Could not ask before closing; the app stays open.", ex);
            return false;
        }
    }

    /// <summary>Adds a shutdown step. It runs on a background thread: stop work, do not touch the UI.</summary>
    public IDisposable AddShutdownStep(Func<Task> step)
    {
        ArgumentNullException.ThrowIfNull(step);
        return Add(_steps, step, step);
    }

    /// <summary>Adds a shutdown step that runs to completion at once (Dispose a runner, for example).</summary>
    public IDisposable AddShutdownStep(Action step)
    {
        ArgumentNullException.ThrowIfNull(step);
        return Add(_steps, step, () => { step(); return Task.CompletedTask; });
    }

    private Registration Add<T>(List<Entry<T>> list, object key, T run)
    {
        lock (_gate)
        {
            var existing = list.FirstOrDefault(e => e.Key.Equals(key));
            if (existing is null)
            {
                existing = new Entry<T>(key, run);
                list.Add(existing);
            }
            var entry = existing;
            return new Registration(() => { lock (_gate) list.Remove(entry); });
        }
    }

    private sealed class Registration(Action remove) : IDisposable
    {
        private Action? _remove = remove;
        public void Dispose() => Interlocked.Exchange(ref _remove, null)?.Invoke();
    }

    /// <summary>Asks every close check. Checks are asked one by one on the calling thread (a check that waits is bounded
    /// at <paramref name="timeout"/>, default <see cref="CheckTimeout"/>).</summary>
    public async Task<CloseDecision> DecideAsync(TimeSpan? timeout = null)
    {
        Entry<Func<CancellationToken, Task<string?>>>[] checks;
        lock (_gate) checks = [.. _checks];
        var running = new List<string>();
        var problems = new List<string>();
        foreach (var check in checks)
        {
            using var cts = new CancellationTokenSource();
            try
            {
                var ask = check.Run(cts.Token);
                var limit = Task.Delay(timeout ?? CheckTimeout);
                if (await Task.WhenAny(ask, limit).ConfigureAwait(true) != ask)
                {
                    cts.Cancel();
                    problems.Add($"a check did not answer within {(timeout ?? CheckTimeout).TotalSeconds:0} s");
                    continue;
                }
                var answer = await ask.ConfigureAwait(true);
                if (!string.IsNullOrWhiteSpace(answer) && !running.Contains(answer.Trim())) running.Add(answer.Trim());
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                problems.Add($"a check failed ({ex.GetType().Name}: {ex.Message})");
            }
        }
        return new CloseDecision(running, problems);
    }

    /// <summary>Runs every shutdown step once, each inside <see cref="Task.Run(Func{Task})"/> and bounded at
    /// <paramref name="timeout"/> (default <see cref="StepTimeout"/>), so even a step that blocks before its first
    /// await cannot hold the caller. Problems go to <paramref name="log"/>; nothing throws.</summary>
    public async Task RunShutdownAsync(Action<string, Exception?> log, TimeSpan? timeout = null)
    {
        NotifyClosing();
        Entry<Func<Task>>[] steps;
        lock (_gate) steps = [.. _steps];
        var limit = timeout ?? StepTimeout;
        foreach (var step in steps)
        {
            try
            {
                var run = Task.Run(step.Run);
                if (await Task.WhenAny(run, Task.Delay(limit)).ConfigureAwait(true) != run)
                {
                    log($"A shutdown step took more than {limit.TotalSeconds:0} s. Exiting anyway.", null);
                    _ = run.ContinueWith(t => _ = t.Exception, TaskScheduler.Default); // observe a late failure
                    continue;
                }
                await run.ConfigureAwait(true);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                log("A shutdown step failed.", ex);
            }
        }
    }

    /// <summary>The sentence for a long task that runs (<c>LongCommandRunner.JobKind</c>, or Run for the model server),
    /// or null when there is none.</summary>
    public static string? EngineWork(LlmFitCommandKind? busy) => busy switch
    {
        null => null,
        LlmFitCommandKind.Download => "A model download is still running.",
        LlmFitCommandKind.Run => "A model is still running.",
        LlmFitCommandKind.Bench => "A benchmark is still running.",
        LlmFitCommandKind.Update => "A catalogue update is still running.",
        LlmFitCommandKind.HfSearch => "A Hugging Face search is still running.",
        _ => "An llmfit command is still running.",
    };
}

/// <summary>The answers of every close check: what is still running, and the checks that could not answer.</summary>
public sealed record CloseDecision(IReadOnlyList<string> Running, IReadOnlyList<string> Problems)
{
    /// <summary>False when nothing runs and every check answered: close at once. True: ask the user first.</summary>
    public bool MustAsk => Running.Count > 0 || Problems.Count > 0;

    public const string Title = "Stop running work and close?";
    public const string StopAndClose = "Stop and close";
    public const string KeepRunning = "Keep running";

    /// <summary>The dialog text: what runs, one line each, then what closing does.</summary>
    public string Message(string productName)
    {
        var lines = new List<string>(Running);
        if (Problems.Count > 0)
            lines.Add($"{productName} could not check whether some work is still running.");
        lines.Add(Running.Count > 1 || Problems.Count > 0
            ? $"Closing {productName} will stop anything still running."
            : $"Closing {productName} will stop it.");
        return string.Join("\n", lines);
    }
}
