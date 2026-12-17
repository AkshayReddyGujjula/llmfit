using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Core.Engine;

/// <summary>How a long command stands.</summary>
public enum LongCommandState { Running, Done, Failed, Cancelled }

/// <summary>Something a long command printed or reached, raised while it runs (on a background thread).</summary>
public abstract record LongCommandEvent;

/// <summary>One line llmfit printed (escape codes removed, otherwise as printed).</summary>
public sealed record OutputLineEvent(string Text, bool FromStderr) : LongCommandEvent;

/// <summary>A download progress line.</summary>
public sealed record ProgressEvent(DownloadProgress Progress) : LongCommandEvent;

/// <summary>llmfit said where the model started with <c>run</c> is running.</summary>
public sealed record RunStartedEvent(RunInfo Info) : LongCommandEvent;

/// <summary>The command ended. Always the last event, raised exactly once.</summary>
public sealed record EndedEvent(LongCommandOutcome Outcome) : LongCommandEvent;

/// <summary>How a long command ended.</summary>
public sealed record LongCommandOutcome
{
    public required LongCommandState State { get; init; }

    /// <summary>llmfit's exit code when it ended by itself.</summary>
    public int? ExitCode { get; init; }

    /// <summary>A plain sentence for the user; includes llmfit's own error text. Empty when Done.</summary>
    public string Message { get; init; } = "";

    /// <summary>llmfit's own error text (from stderr), unchanged.</summary>
    public string? EngineError { get; init; }

    /// <summary>Everything llmfit printed on stdout, as lines (the last 5 000 at most, fewer when they are very long).</summary>
    public IReadOnlyList<string> StdoutLines { get; init; } = [];

    /// <summary>Everything llmfit printed on stderr, as lines (the last 5 000 at most, fewer when they are very long).</summary>
    public IReadOnlyList<string> StderrLines { get; init; } = [];

    /// <summary><c>bench --json</c>: the document llmfit printed at the end. Null for other commands.</summary>
    public BenchDocument? Bench { get; init; }

    /// <summary><c>download</c>: the path in llmfit's "Saved to:" line.</summary>
    public string? SavedTo { get; init; }

    /// <summary><c>run</c>: where llmfit said the model ran.</summary>
    public RunInfo? Run { get; init; }

    public TimeSpan Elapsed { get; init; }

    /// <summary>Technical detail for the log when the output could not be read (the serializer's own text). Never
    /// shown to the user.</summary>
    public string? Detail { get; init; }
}

/// <summary>How much of a long command's output the app keeps, so a program that never stops printing cannot fill the
/// memory. llmfit's own lines and tables are far below these. Smaller in tests.</summary>
internal sealed record LongOutputLimits
{
    public static readonly LongOutputLimits Default = new();

    /// <summary>The most characters kept of one line. The rest of a longer line is dropped.</summary>
    public int LineChars { get; init; } = 64 * 1024;

    /// <summary>The most characters kept in one list of printed lines. Past this the oldest lines go.</summary>
    public int HistoryChars { get; init; } = 1024 * 1024;

    /// <summary>The most bench stdout kept for reading its JSON document, which may be one line (characters).</summary>
    public int BenchChars { get; init; } = 64 * 1024 * 1024;
}

/// <summary>
/// One long llmfit command (download, run, bench or update) started by <see cref="LongCommandRunner"/>. It ends
/// in exactly one of Done, Failed or Cancelled; <see cref="Completion"/> gives the outcome and the last
/// <see cref="Event"/> is an <see cref="EndedEvent"/>. Events are raised on a background thread: marshal to the
/// UI thread before touching controls.
/// </summary>
public sealed class LongCommand
{
    private const int KeepLines = 5000;

    /// <summary>Events waiting for a slow subscriber are capped; past this the oldest lines are dropped from the
    /// event stream (they stay in <see cref="StdoutLines"/>). The end event is never dropped: it is always last.</summary>
    internal const int MaxQueuedEvents = 10_000;

    private readonly Lock _gate = new();
    private readonly Channel<LongCommandEvent> _events = Channel.CreateBounded<LongCommandEvent>(
        new BoundedChannelOptions(MaxQueuedEvents) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
    private readonly StringBuilder? _benchText;
    private bool _benchTooLong;
    private bool _closed;
    private readonly List<string> _stdout = [];
    private readonly List<string> _stderr = [];
    private long _stdoutChars;
    private long _stderrChars;
    private readonly TaskCompletionSource<LongCommandOutcome> _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource _cancel = new();
    private LongCommandState _state = LongCommandState.Running;
    private DownloadProgress? _progress;
    private RunInfo? _run;
    private string? _listening;
    private string? _savedTo;

    internal LongCommand(LlmFitInvocation invocation, IReadOnlyList<string> arguments, LongOutputLimits? limits = null)
    {
        Limits = limits ?? LongOutputLimits.Default;
        Invocation = invocation;
        Arguments = arguments;
        if (invocation.Kind == LlmFitCommandKind.Bench) _benchText = new StringBuilder();
    }

    /// <summary>Delivers events to <see cref="Event"/> subscribers, in order, on one background task. The pipe
    /// readers only queue events, so a subscriber that blocks (even one waiting for <see cref="Completion"/>)
    /// never stops llmfit's output from being read.</summary>
    internal void StartDelivery() => _ = Task.Run(DeliverAsync);

    private async Task DeliverAsync()
    {
        await foreach (var e in _events.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            try { Event?.Invoke(e); }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // A page's handler must not break the command.
                Debug.WriteLine("LongCommand event handler failed: " + ex.Message);
            }
        }
    }

    internal LongOutputLimits Limits { get; }

    public LlmFitInvocation Invocation { get; }

    public LlmFitCommandKind Kind => Invocation.Kind;

    /// <summary>The exact arguments passed to llmfit.</summary>
    public IReadOnlyList<string> Arguments { get; }

    public DateTimeOffset StartedAt { get; } = DateTimeOffset.Now;

    public LongCommandState State
    {
        get { lock (_gate) return _state; }
    }

    public bool IsRunning => State == LongCommandState.Running;

    /// <summary>The latest download progress line, if any.</summary>
    public DownloadProgress? LastProgress
    {
        get { lock (_gate) return _progress; }
    }

    /// <summary>For <c>run</c>: where llmfit said the model is running, once it said so.</summary>
    public RunInfo? RunInfo
    {
        get { lock (_gate) return _run; }
    }

    /// <summary>The lines printed so far (stdout and stderr in arrival order is not kept; use the event for that).</summary>
    public IReadOnlyList<string> StdoutLines
    {
        get { lock (_gate) return _stdout.ToList(); }
    }

    public IReadOnlyList<string> StderrLines
    {
        get { lock (_gate) return _stderr.ToList(); }
    }

    /// <summary>Raised for every line, progress update, run start and, last, the end. Subscribers run one at a time,
    /// in order, on a background thread of their own. <see cref="Completion"/> is already complete when the end
    /// event arrives.</summary>
    public event Action<LongCommandEvent>? Event;

    /// <summary>Completes once, with the outcome, independently of event subscribers. Never faults.</summary>
    public Task<LongCommandOutcome> Completion => _done.Task;

    /// <summary>Stops the command: kills llmfit and every process it started (for <c>run</c>, the llama.cpp
    /// process too). The command then ends Cancelled. Safe to call at any time and more than once.</summary>
    public void Cancel()
    {
        try { _cancel.Cancel(); } catch (ObjectDisposedException) { }
    }

    /// <summary>The same as <see cref="Cancel"/>: the Stop button for a model started with <c>run</c>.</summary>
    public void Stop() => Cancel();

    internal CancellationToken CancelToken => _cancel.Token;

    internal void OnLine(string line, bool fromStderr)
    {
        DownloadProgress? progress = null;
        RunInfo? started = null;
        lock (_gate)
        {
            if (_closed) return; // nothing is published after the end
            if (!fromStderr && _benchText is not null && !_benchTooLong)
            {
                if (_benchText.Length + line.Length + 1 > Limits.BenchChars) _benchTooLong = true;
                else _benchText.Append(line).Append('\n');
            }
            // Only a bench line can still be longer here: the document above needs it whole, the list does not.
            if (line.Length > Limits.LineChars) line = line[..Limits.LineChars];
            if (fromStderr) Keep(_stderr, ref _stderrChars, line);
            else Keep(_stdout, ref _stdoutChars, line);
            if (!fromStderr && Kind == LlmFitCommandKind.Download)
            {
                progress = LongCommandText.ParseProgress(line);
                if (progress is not null) _progress = progress;
                _savedTo ??= LongCommandText.ParseSavedTo(line);
            }
            if (Kind == LlmFitCommandKind.Run)
            {
                // The start line comes on stdout and the listening line on stderr, and the two are read separately, so
                // the listening line may be seen first. It is kept until the start line is there.
                if (_listening is null && LongCommandText.IsListeningLine(line)) _listening = line.Trim();
                var run = _run ?? (fromStderr ? null : LongCommandText.ParseRunStart(line));
                if (run is { ListeningLine: null } && _listening is not null) run = run with { ListeningLine = _listening };
                if (run is not null && !Equals(run, _run)) started = _run = run;
            }
            // Queued under the lock, so no line can be queued after the end event.
            Raise(new OutputLineEvent(line, fromStderr));
            if (progress is not null) Raise(new ProgressEvent(progress));
            if (started is not null) Raise(new RunStartedEvent(started));
        }
    }

    /// <summary>Adds a line and drops the oldest ones past either limit. The new line always stays.</summary>
    private void Keep(List<string> list, ref long chars, string line)
    {
        list.Add(line);
        chars += line.Length;
        while (list.Count > KeepLines || (chars > Limits.HistoryChars && list.Count > 1))
        {
            chars -= list[0].Length;
            list.RemoveAt(0);
        }
    }

    /// <summary>bench --json: the whole of stdout, or null when it was longer than <see cref="LongOutputLimits.BenchChars"/>.</summary>
    internal string? BenchText
    {
        get { lock (_gate) return _benchTooLong ? null : _benchText?.ToString(); }
    }

    internal void Finish(LongCommandOutcome outcome)
    {
        lock (_gate)
        {
            if (_state != LongCommandState.Running) return;
            outcome = outcome with
            {
                StdoutLines = _stdout.ToList(),
                StderrLines = _stderr.ToList(),
                SavedTo = outcome.State == LongCommandState.Done ? _savedTo : null,
                Run = _run,
            };
            _state = outcome.State;
            _closed = true;
            // The outcome first, so nothing a subscriber does can hold it up; then the end event, always last.
            _done.TrySetResult(outcome);
            _events.Writer.TryWrite(new EndedEvent(outcome));
            _events.Writer.TryComplete();
        }
        _cancel.Dispose();
    }

    private void Raise(LongCommandEvent e) => _events.Writer.TryWrite(e);
}

/// <summary>The result of <see cref="LongCommandRunner.TryStartAsync"/>: the command when it started, else the plain
/// reason it did not.</summary>
public sealed record LongStart(bool Started, LongCommand? Command, string? Reason)
{
    internal static LongStart Refused(string reason) => new(false, null, reason);
}

/// <summary>Where the app's own model server (<c>run --server</c>) stands.</summary>
public enum ServerStage
{
    /// <summary>No server runs.</summary>
    None,
    /// <summary>The start is decided or llmfit runs, but llama-server has not said where it listens yet.</summary>
    Starting,
    /// <summary>llama-server printed its "listening on" line.</summary>
    Ready,
}

/// <summary>The one place that says which long tasks may run together. One job at a time (download, chat, bench,
/// update, hf-search), and the app's own model server counts as one too, with one exception: <c>bench</c> may start
/// while the server is ready, because a benchmark needs a running server.</summary>
public static class LongTaskRules
{
    /// <summary>What stops <paramref name="next"/> from starting now, or null when it may start.</summary>
    /// <param name="next">The command that wants to start. Run means a chat or the server: both need a free app.</param>
    /// <param name="job">The job that runs or is about to, not counting the server.</param>
    /// <param name="server">The app's own model server.</param>
    public static LlmFitCommandKind? BlockedBy(LlmFitCommandKind next, LlmFitCommandKind? job, ServerStage server)
    {
        if (job is not null) return job;
        if (server == ServerStage.None) return null;
        return next == LlmFitCommandKind.Bench && server == ServerStage.Ready ? null : LlmFitCommandKind.Run;
    }
}

/// <summary>
/// Runs llmfit's long commands: download, run, bench and update. Only one job runs at a time app-wide (the app holds
/// one runner); the model server has a slot of its own, so a bench can use it (<see cref="LongTaskRules"/>). Output is streamed as lines while llmfit prints it; Cancel kills the whole process tree; every
/// command ends in exactly one of Done, Failed or Cancelled. <see cref="IsRunning"/> tells the app to ask before
/// closing. Disposing the runner cancels the running command.
/// <code>
/// if (longRunner.TryStart(LlmFitCommands.Download(new DownloadOptions { Model = repo }), out var cmd, out var why))
/// {
///     cmd.Event += e => dispatcher.TryEnqueue(() => Show(e));
///     var outcome = await cmd.Completion;
/// }
/// else ShowError(why);
/// </code>
/// </summary>
public sealed class LongCommandRunner : IDisposable
{
    /// <summary>How long llmfit's output may stay open after llmfit ended before the task is failed.</summary>
    internal static TimeSpan DrainTimeout = TimeSpan.FromSeconds(10);

    private readonly Func<string> _exePath;
    private readonly Func<EngineDefaults>? _defaults;
    private readonly Lock _gate = new();
    private readonly Slot _job = new();
    private readonly Slot _server = new();
    private bool _closing;
    private bool _disposed;

    /// <summary>What one slot holds: the command that runs (or ran last), or a task that reserved it. Read and
    /// changed under the runner's lock.</summary>
    private sealed class Slot
    {
        public LongCommand? Command;
        public LlmFitCommandKind? Held;
        public Action? HeldCancel;
        public object? Reservation;

        public LlmFitCommandKind? BusyKind => Command is { IsRunning: true } running ? running.Kind : Held;

        public void Release()
        {
            Held = null;
            HeldCancel = null;
            Reservation = null;
        }
    }

    public LongCommandRunner(string? exePath = null)
        : this(exePath is null ? () => EngineLocator.Resolve() : () => exePath) { }

    /// <summary>A runner that asks <paramref name="exePath"/> for the engine path, and <paramref name="defaults"/>
    /// (when given) for the user's settings, on every start (see <see cref="EngineDefaults.ApplyTo"/>).</summary>
    public LongCommandRunner(Func<string> exePath, Func<EngineDefaults>? defaults = null)
    {
        _exePath = exePath;
        _defaults = defaults;
    }

    /// <summary>How much output each command keeps. Smaller in tests.</summary>
    internal LongOutputLimits Limits { get; init; } = LongOutputLimits.Default;

    /// <summary>The version gate, set by <see cref="EngineHost"/>. Null (a runner made directly) means no gate.</summary>
    internal Func<string, CancellationToken, Task<EngineStatus>>? EngineCheck { get; set; }

    /// <summary>The job running now, or the last one (check its <see cref="LongCommand.State"/>). The model server is
    /// not a job: see <see cref="Server"/>.</summary>
    public LongCommand? Current
    {
        get { lock (_gate) return _job.Command; }
    }

    /// <summary>The app's own model server (<c>run --server</c>), running or the last one. Null when none was started.</summary>
    public LongCommand? Server
    {
        get { lock (_gate) return _server.Command; }
    }

    /// <summary>Where the app's own model server stands, including a start that still waits for the version check.</summary>
    public ServerStage ServerStage
    {
        get { lock (_gate) return Stage(); }
    }

    /// <summary>True while a <see cref="LongCommand"/> (download, run, bench, update) runs. An hf-search holding the
    /// slot does not count here; use <see cref="IsBusy"/> for the app's close check.</summary>
    public bool IsRunning => Current?.IsRunning == true || Server?.IsRunning == true;

    /// <summary>The kind of the job that runs or is about to (download, chat, bench, update, hf-search), not counting
    /// the model server. Null when there is none.</summary>
    public LlmFitCommandKind? JobKind
    {
        get { lock (_gate) return _job.BusyKind; }
    }

    /// <summary>The kind of whatever keeps a normal long task from starting now: the job (<see cref="JobKind"/>), else
    /// Run while the model server runs. Null when nothing runs. A bench asks <see cref="BlockedBy"/> instead.</summary>
    public LlmFitCommandKind? BusyKind
    {
        get { lock (_gate) return _job.BusyKind ?? _server.BusyKind; }
    }

    /// <summary>True while any long task runs (<see cref="BusyKind"/> is not null).</summary>
    public bool IsBusy => BusyKind is not null;

    /// <summary>What stops <paramref name="next"/> from starting now (<see cref="LongTaskRules"/>), or null.</summary>
    public LlmFitCommandKind? BlockedBy(LlmFitCommandKind next)
    {
        lock (_gate) return LongTaskRules.BlockedBy(next, _job.BusyKind, Stage());
    }

    /// <summary>Call under the lock.</summary>
    private ServerStage Stage() =>
        _server.BusyKind is null ? ServerStage.None
        : _server.Command is { IsRunning: true, RunInfo.ListeningLine: not null } ? ServerStage.Ready
        : ServerStage.Starting;

    private static bool IsServer(LlmFitInvocation invocation, IReadOnlyList<string> args) =>
        invocation.Kind == LlmFitCommandKind.Run && args.Contains("--server");

    /// <summary>The words for a kind as llmfit names the command ("download", "hf-search").</summary>
    public static string CommandWord(LlmFitCommandKind kind) => Word(kind);

    /// <summary>Raised when a command starts and when it ends (on a background thread).</summary>
    public event Action<LongCommand>? RunningChanged;

    /// <summary>Raised whenever <see cref="BusyKind"/> or <see cref="ServerStage"/> may have changed: a command starts
    /// or ends, the model server says where it listens, or a held task (hf-search) takes or frees the slot. On a background thread or the caller's thread.</summary>
    public event Action? BusyChanged;

    /// <summary>How long <see cref="TryStart(LlmFitInvocation, out LongCommand?, out string?)"/> waits for a version
    /// check that is still running before it refuses with <see cref="CheckingEngineMessage"/>.</summary>
    public static readonly TimeSpan GateWaitOnStart = TimeSpan.FromMilliseconds(100);

    /// <summary>The refusal when the engine's version check has not finished yet.</summary>
    public const string CheckingEngineMessage = "Checking the llmfit engine. Try again in a moment.";

    /// <summary>Starts a long command without waiting. False, with a plain reason, when another long task is running
    /// (including an hf-search), the invocation is not a long command, the arguments are refused, the engine is
    /// missing, too old or broken, or it would not start. With a host, if the engine's version check has not finished
    /// (the first use of an engine), it waits at most <see cref="GateWaitOnStart"/> and then refuses with
    /// <see cref="CheckingEngineMessage"/>; the check goes on in the background, so trying again works. It returns
    /// when Windows has created llmfit, which a virus scanner can hold up, so on the UI thread use
    /// <see cref="TryStartAsync"/>: it blocks nobody and waits for the check too.</summary>
    public bool TryStart(LlmFitInvocation invocation, out LongCommand? command, out string? reason) =>
        TryStart(invocation, null, out command, out reason);

    /// <summary>As above, with <paramref name="onEvent"/> attached before llmfit starts, so no line is missed.</summary>
    public bool TryStart(LlmFitInvocation invocation, Action<LongCommandEvent>? onEvent, out LongCommand? command,
        out string? reason)
    {
        command = null;
        if (!Prepare(ref invocation, out var args, out var exe, out reason)) return false;
        if (EngineCheck is { } check)
        {
            var gate = Task.Run(() => check(exe, CancellationToken.None));
            try
            {
                if (!gate.Wait(GateWaitOnStart))
                {
                    reason = CheckingEngineMessage;
                    return false;
                }
            }
            catch (AggregateException ex) when (ex.InnerException is OperationCanceledException)
            {
                reason = LlmFitMessages.Closing;
                return false;
            }
            if (!gate.Result.IsReady)
            {
                reason = gate.Result.Message;
                return false;
            }
        }
        var (wanted, commandArgs, engine) = (invocation, args, exe);
        var start = Task.Run(() => StartAsync(wanted, commandArgs, engine, onEvent, null, CancellationToken.None)).GetAwaiter().GetResult();
        (command, reason) = (start.Command, start.Reason);
        return start.Started;
    }

    /// <summary>True once <see cref="BeginClosing"/> or <see cref="Dispose"/> has been called.</summary>
    public bool IsClosing
    {
        get { lock (_gate) return _closing || _disposed; }
    }

    /// <summary>Stops accepting new long commands or slot reservations (for example once app close is accepted,
    /// before shutdown disposes the runner). Pending starts waiting on the version check will not launch after
    /// this call.</summary>
    public void BeginClosing()
    {
        lock (_gate) _closing = true;
    }

    /// <summary>Starts a long command, waiting (without blocking) for the engine's version check when it has not
    /// finished. Reserves the slot before awaiting the version check, so the app's close check sees
    /// the pending start immediately and concurrent starts are refused. <paramref name="ct"/> stops the wait only;
    /// once started, the command is stopped with <see cref="LongCommand.Cancel"/>.
    /// <code>
    /// var start = await EngineHost.Shared.Long.TryStartAsync(LlmFitCommands.Update(), e => Show(e), ct);
    /// if (start.Started) await start.Command!.Completion; else ShowError(start.Reason);
    /// </code></summary>
    public async Task<LongStart> TryStartAsync(LlmFitInvocation invocation, Action<LongCommandEvent>? onEvent = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        invocation = await EngineDefaults.SettleAsync(_defaults, invocation, ct).ConfigureAwait(false); // a slow llama.cpp folder and the proxy answer first
        if (!Prepare(ref invocation, out var args, out var exe, out var reason)) return LongStart.Refused(reason!);
        return await StartAsync(invocation, args, exe, onEvent, EngineCheck, ct).ConfigureAwait(false);
    }

    /// <summary>Reserves the slot before the first wait, waits for <paramref name="engineCheck"/> (if any) and for
    /// Windows to create llmfit, and lets it run only if the start is still wanted then. The lock is never held while
    /// Windows works.</summary>
    private async Task<LongStart> StartAsync(LlmFitInvocation invocation, IReadOnlyList<string> args, string exe,
        Action<LongCommandEvent>? onEvent, Func<string, CancellationToken, Task<EngineStatus>>? engineCheck, CancellationToken ct)
    {
        var server = IsServer(invocation, args);
        var slot = server ? _server : _job;
        var reservation = new object();
        using var pendingCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        lock (_gate)
        {
            ct.ThrowIfCancellationRequested();
            if (Refusal(invocation.Kind) is { } busy) return LongStart.Refused(busy);
            slot.Held = invocation.Kind;
            slot.Reservation = reservation;
            slot.HeldCancel = () =>
            {
                try { pendingCts.Cancel(); } catch (ObjectDisposedException) { }
            };
        }
        RaiseBusyChanged();

        EngineProcess? proc = null;
        var handedOver = false;
        try
        {
            if (engineCheck is { } check)
            {
                EngineStatus status;
                try
                {
                    status = await check(exe, pendingCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    return LongStart.Refused(IsClosing ? LlmFitMessages.Closing : LlmFitMessages.Cancelled);
                }
                if (!status.IsReady) return LongStart.Refused(status.Message);
            }
            lock (_gate)
                if (NotWanted() is { } stopped) return LongStart.Refused(stopped);

            var created = new LongCommand(invocation, args, Limits);
            if (onEvent is not null) created.Event += onEvent;
            // A bench may start once the server listens, so the pages must hear about it.
            if (server) created.Event += e => { if (e is RunStartedEvent) RaiseBusyChanged(); };
            string? failure = null;
            proc = await Task.Run(() => EngineProcess.TryCreate(exe, args, invocation.Environment, out failure)).ConfigureAwait(false);
            lock (_gate)
            {
                // Under the lock, so that nothing starts to run after BeginClosing or Dispose came back.
                var reason = NotWanted();
                if (reason is null && proc?.TryResume(out failure) != true) reason = failure ?? "llmfit did not start.";
                if (reason is not null) return LongStart.Refused(reason);
                slot.Release();
                created.StartDelivery();
                slot.Command = created;
                var running = proc!;
                proc = null;
                handedOver = true;
                _ = Task.Run(() => WatchAsync(created, running));
            }
            RaiseChanged(created);
            return new LongStart(true, created, null);
        }
        finally
        {
            proc?.Dispose(); // created, but not wanted any more: it never ran
            if (!handedOver)
            {
                var released = false;
                lock (_gate)
                {
                    if (ReferenceEquals(slot.Reservation, reservation))
                    {
                        slot.Release();
                        released = true;
                    }
                }
                if (released) RaiseBusyChanged();
            }
        }

        // Why this start must not go on, or null. Throws when the caller cancelled. Call under the lock.
        string? NotWanted()
        {
            var cancelled = pendingCts.IsCancellationRequested; // read first: it follows ct
            ct.ThrowIfCancellationRequested();
            if (_disposed || _closing) return LlmFitMessages.Closing;
            return cancelled || !ReferenceEquals(slot.Reservation, reservation) ? LlmFitMessages.Cancelled : null;
        }
    }

    /// <summary>The checks before the version gate: a long command, allowed arguments, a free slot, an engine file.</summary>
    private bool Prepare(ref LlmFitInvocation invocation, out IReadOnlyList<string> args, out string exe, out string? reason)
    {
        args = [];
        exe = "";
        if (!invocation.IsLong)
        {
            reason = $"{invocation.Kind} is not a long command.";
            return false;
        }
        invocation = EngineDefaults.Read(_defaults).ApplyTo(invocation);
        args = invocation.ToArgumentList();
        reason = LlmFitInvocation.Check(args);
        if (reason is not null) return false;
        lock (_gate)
        {
            reason = Refusal(invocation.Kind);
            if (reason is not null) return false;
        }
        exe = EngineLocator.SafeCall(_exePath);
        if (!EngineLocator.Exists(exe))
        {
            reason = LlmFitMessages.Missing(exe);
            return false;
        }
        return true;
    }

    /// <summary>Takes the job slot for a task that is not a <see cref="LongCommand"/> (hf-search or
    /// interactive chat). Null, with the reason, when a long task is running or the app is closing. Dispose the
    /// result to free the slot.</summary>
    internal IDisposable? TryHold(LlmFitCommandKind kind, out string? reason) =>
        TryHold(kind, null, out reason);

    /// <summary>As above, with <paramref name="onCancel"/> invoked when <see cref="CancelCurrent"/> or
    /// <see cref="Dispose"/> is called while the hold is active.</summary>
    internal IDisposable? TryHold(LlmFitCommandKind kind, Action? onCancel, out string? reason)
    {
        lock (_gate)
        {
            reason = Refusal(kind);
            if (reason is not null) return null;
            _job.Held = kind;
            _job.HeldCancel = onCancel;
        }
        RaiseBusyChanged();
        return new Hold(this);
    }

    private sealed class Hold(LongCommandRunner owner) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) != 0) return;
            lock (owner._gate) owner._job.Release();
            owner.RaiseBusyChanged();
        }
    }

    /// <summary>Why <paramref name="next"/> cannot start now, or null. Call under the lock.</summary>
    private string? Refusal(LlmFitCommandKind next)
    {
        if (_disposed || _closing) return LlmFitMessages.Closing;
        return LongTaskRules.BlockedBy(next, _job.BusyKind, Stage()) is { } blocker ? LlmFitMessages.Busy(Word(blocker)) : null;
    }

    /// <summary>Cancels everything that runs or is about to: the job, a held task and the model server.</summary>
    public void CancelCurrent()
    {
        foreach (var slot in new[] { _job, _server })
        {
            LongCommand? running;
            Action? heldCancel;
            lock (_gate)
            {
                running = slot.Command;
                heldCancel = slot.HeldCancel;
            }
            running?.Cancel();
            InvokeHeldCancel(heldCancel);
        }
    }

    public void Dispose()
    {
        lock (_gate) _disposed = true; // nothing starts after this, so both slots can only empty
        CancelCurrent();
    }

    private static void InvokeHeldCancel(Action? onCancel)
    {
        if (onCancel is null) return;
        try { onCancel(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { Debug.WriteLine("Held task cancel failed: " + ex.Message); }
    }

    private async Task WatchAsync(LongCommand cmd, EngineProcess proc)
    {
        var sw = Stopwatch.StartNew();
        LongCommandOutcome outcome;
        try
        {
            var stdoutTask = PumpAsync(proc.Stdout, cmd, fromStderr: false);
            var stderrTask = PumpAsync(proc.Stderr, cmd, fromStderr: true);
            var cancelled = false;
            var timedOut = false;
            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(cmd.CancelToken))
            {
                if (cmd.Invocation.Timeout is { } t) cts.CancelAfter(t);
                try
                {
                    await proc.Process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
                    proc.EndStragglers();
                }
                catch (OperationCanceledException)
                {
                    cancelled = cmd.CancelToken.IsCancellationRequested;
                    timedOut = !cancelled;
                    proc.KillTree();
                }
            }
            var drained = await DrainAsync(proc, stdoutTask, stderrTask).ConfigureAwait(false);

            var stderrText = string.Join("\n", cmd.StderrLines);
            if (cancelled)
            {
                outcome = new LongCommandOutcome { State = LongCommandState.Cancelled, Message = LlmFitMessages.Cancelled };
            }
            else if (timedOut)
            {
                outcome = new LongCommandOutcome
                {
                    State = LongCommandState.Failed,
                    Message = LlmFitMessages.Timeout(cmd.Invocation.Timeout!.Value),
                };
            }
            else if (!drained)
            {
                outcome = new LongCommandOutcome
                {
                    State = LongCommandState.Failed,
                    ExitCode = proc.Process.ExitCode,
                    Message = "llmfit's output did not close after it finished, so the task was stopped and its output may be incomplete.",
                };
            }
            else if (proc.Process.ExitCode != 0)
            {
                var exit = proc.Process.ExitCode;
                var engineError = LlmFitMessages.FirstLines(stderrText) ?? LastLines(cmd.StdoutLines);
                outcome = new LongCommandOutcome
                {
                    State = LongCommandState.Failed,
                    ExitCode = exit,
                    EngineError = engineError,
                    Message = LlmFitMessages.ForExit(exit, engineError),
                };
            }
            else if (cmd.Kind == LlmFitCommandKind.Bench && cmd.Invocation.ToArgumentList().Contains("--json"))
            {
                outcome = ReadBench(cmd);
            }
            else
            {
                outcome = new LongCommandOutcome { State = LongCommandState.Done, ExitCode = 0 };
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            proc.KillTree();
            outcome = new LongCommandOutcome { State = LongCommandState.Failed, Message = "The task stopped unexpectedly: " + ex.Message };
        }
        finally
        {
            proc.Dispose();
        }
        cmd.Finish(outcome with { Elapsed = sw.Elapsed });
        RaiseChanged(cmd);
    }

    /// <summary>Waits for both pipes to reach their end. If they do not within <see cref="DrainTimeout"/>, kills the
    /// tree (which closes them) and returns false: the output may be incomplete.</summary>
    private static async Task<bool> DrainAsync(EngineProcess proc, Task stdoutTask, Task stderrTask)
    {
        try
        {
            await Task.WhenAll(stdoutTask, stderrTask).WaitAsync(DrainTimeout).ConfigureAwait(false);
            return true;
        }
        catch (TimeoutException)
        {
            proc.KillTree();
            try { await Task.WhenAll(stdoutTask, stderrTask).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false); }
            catch (TimeoutException) { /* the pumps stop publishing once the command has ended */ }
            return false;
        }
    }

    private static LongCommandOutcome ReadBench(LongCommand cmd)
    {
        var text = cmd.BenchText;
        if (text is null)
        {
            return new LongCommandOutcome
            {
                State = LongCommandState.Failed, ExitCode = 0,
                Message = LlmFitMessages.BadOutput("the benchmark output is larger than the app reads (64 MB)"),
            };
        }
        try
        {
            var doc = JsonSerializer.Deserialize<BenchDocument>(text, LlmFitParsers.Options);
            var empty = doc is { HasContent: true } ? NullRows.Find(doc) : "$";
            if (empty is null) return new LongCommandOutcome { State = LongCommandState.Done, ExitCode = 0, Bench = doc };
            return new LongCommandOutcome
            {
                State = LongCommandState.Failed, ExitCode = 0,
                Message = LlmFitMessages.BadOutput(empty == "$" ? "the benchmark result is empty" : $"the output holds an empty entry at {empty}"),
            };
        }
        catch (JsonException ex)
        {
            var detail = EngineDiagnostics.Describe(ex);
            EngineDiagnostics.Report("bench output", detail);
            return new LongCommandOutcome
            {
                State = LongCommandState.Failed, ExitCode = 0, Message = LlmFitMessages.BadOutput(LlmFitMessages.BadJsonPart),
                Detail = detail,
            };
        }
    }

    // These pipes use synchronous handles. A blocked read needs its own thread so cancellation and
    // shutdown can still run on the pool while a server and a benchmark are both waiting for output.
    internal static Task PumpAsync(StreamReader reader, LongCommand cmd, bool fromStderr) =>
        Task.Factory.StartNew(() => Pump(reader, cmd, fromStderr), CancellationToken.None,
            TaskCreationOptions.LongRunning | TaskCreationOptions.DenyChildAttach, TaskScheduler.Default);

    private static void Pump(StreamReader reader, LongCommand cmd, bool fromStderr)
    {
        // The bench document may be one line, so its stdout has only the limit of the whole document.
        var isBenchDocument = cmd.Kind == LlmFitCommandKind.Bench && !fromStderr;
        var splitter = new TerminalLineSplitter(isBenchDocument ? cmd.Limits.BenchChars : cmd.Limits.LineChars);
        var buf = new char[4096];
        try
        {
            int n;
            while ((n = reader.Read(buf, 0, buf.Length)) > 0)
                foreach (var line in splitter.Feed(buf.AsSpan(0, n))) cmd.OnLine(line, fromStderr);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException) { /* the pipe closed */ }
        if (splitter.Flush() is { } last) cmd.OnLine(last, fromStderr);
    }

    private static string? LastLines(IReadOnlyList<string> lines) =>
        LlmFitMessages.FirstLines(string.Join("\n", lines.Where(l => l.Trim().Length > 0).TakeLast(2)));

    private void RaiseChanged(LongCommand cmd)
    {
        try { RunningChanged?.Invoke(cmd); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { Debug.WriteLine("RunningChanged handler failed: " + ex.Message); }
        RaiseBusyChanged();
    }

    private void RaiseBusyChanged()
    {
        try { BusyChanged?.Invoke(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { Debug.WriteLine("BusyChanged handler failed: " + ex.Message); }
    }

    internal static string Word(LlmFitCommandKind k) => k switch
    {
        LlmFitCommandKind.Download => "download",
        LlmFitCommandKind.Run => "run",
        LlmFitCommandKind.Bench => "bench",
        LlmFitCommandKind.Update => "update",
        LlmFitCommandKind.HfSearch => "hf-search",
        _ => k.ToString().ToLowerInvariant(),
    };
}