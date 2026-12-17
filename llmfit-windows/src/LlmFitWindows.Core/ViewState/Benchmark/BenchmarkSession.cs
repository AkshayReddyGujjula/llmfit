using System.Text.Json;
using System.Text.Json.Serialization;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.GetModels;
using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Core.ViewState.Benchmark;

/// <summary>Which of llmfit's benchmarks to run.</summary>
public enum BenchMode
{
    /// <summary><c>bench</c>: tokens per second, first-token time and latency.</summary>
    Throughput,
    /// <summary><c>bench --quality</c> (with <c>--routing</c> when asked): role-based quality.</summary>
    Quality,
    /// <summary><c>bench --tool-calls</c>: one model's tool-call probe.</summary>
    ToolCalls,
}

/// <summary>What the user asked <c>bench</c> for. Every value maps to one llmfit flag; null or empty leaves
/// llmfit's default.</summary>
public sealed record BenchmarkRequest
{
    public BenchMode Mode { get; init; }
    /// <summary><c>--all</c>: every model on every running provider (not for the tool-call probe).</summary>
    public bool All { get; init; }
    public string? Model { get; init; }
    /// <summary><c>--provider</c>: auto, ollama, vllm, ferrum, lmstudio, mlx or llamacpp.</summary>
    public string? Provider { get; init; }
    public string? Url { get; init; }
    public int? Runs { get; init; }
    /// <summary>Full <c>u32</c> run count when provided (takes precedence over <see cref="Runs"/>).</summary>
    public uint? RunsU32 { get; init; }
    /// <summary><c>--routing</c> (quality mode).</summary>
    public bool Routing { get; init; }
    public IReadOnlyList<string> Roles { get; init; } = [];
    public string? QualityConfig { get; init; }
    public IReadOnlyList<string> Skip { get; init; } = [];
    /// <summary><c>LLMFIT_BENCH_STORE</c> for this run: where llmfit saves throughput results.</summary>
    public string? ResultsDir { get; init; }

    /// <summary>The llmfit command line. Omits options that llmfit ignores for the chosen mode; llmfit itself
    /// validates the remaining combinations (exit code 2).</summary>
    public LlmFitInvocation ToInvocation()
    {
        static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        var quality = Mode == BenchMode.Quality;
        var all = All && Mode != BenchMode.ToolCalls;
        var provider = all ? null : Clean(Provider);
        var explicitProvider = provider is not null && !provider.Equals("auto", StringComparison.OrdinalIgnoreCase)
            ? provider
            : null;
        int? runs = quality ? null : RunsU32 is { } u && u <= int.MaxValue ? (int)u : RunsU32 is null ? Runs : null;
        var inv = LlmFitCommands.Bench(new BenchOptions
        {
            Model = all ? null : Clean(Model),
            Provider = explicitProvider,
            Url = explicitProvider is null ? null : BenchmarkAddress.Clean(Url),
            Runs = runs,
            All = all,
            Quality = quality,
            Routing = quality && Routing,
            ToolCalls = Mode == BenchMode.ToolCalls,
            Roles = quality ? Roles.Select(r => r.Trim()).Where(r => r.Length > 0).ToList() : [],
            QualityConfig = quality ? Clean(QualityConfig) : null,
            Skip = quality && all ? Skip.Select(r => r.Trim()).Where(r => r.Length > 0).ToList() : [],
        });
        if (!quality && RunsU32 is { } bigRuns && bigRuns > int.MaxValue)
            inv = CliNumber.WithFlag(inv, "--runs", bigRuns.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var dir = Mode == BenchMode.Throughput ? Clean(ResultsDir) : null;
        return dir is null
            ? inv
            : inv with { Environment = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["LLMFIT_BENCH_STORE"] = dir } };
    }
}

/// <summary>Where the benchmark stands.</summary>
public enum BenchPhase { Idle, Running, Done, Failed, Cancelled }

/// <summary>Which kind of failure llmfit reported, read from its own text, so the page can pick a heading.
/// The text shown is always llmfit's.</summary>
public enum BenchProblem
{
    None,
    /// <summary>No model server answered (Ollama, LM Studio, llama-server and the others are not running).</summary>
    ProviderNotRunning,
    /// <summary>The provider runs but does not have the model.</summary>
    ModelNotFound,
    /// <summary>llmfit did not accept the options (exit code 2).</summary>
    BadOptions,
    /// <summary><c>--all</c> returned an empty list: llmfit leaves out every target that did not answer.</summary>
    NoResults,
    /// <summary>The app's own model server ended while the benchmark ran.</summary>
    ServerStopped,
    Other,
}

/// <summary>Everything the Benchmark page shows.</summary>
public sealed record BenchmarkViewState
{
    public BenchPhase Phase { get; init; }
    public BenchmarkRequest Request { get; init; } = new();
    /// <summary>The command line as run, for the "llmfit command" line under the result.</summary>
    public string? CommandText { get; init; }
    /// <summary>The <c>bench --json</c> document, exactly as llmfit printed it.</summary>
    [JsonIgnore] public BenchDocument? Document { get; init; }
    public BenchProblem Problem { get; init; }
    public string? Message { get; init; }
    /// <summary>llmfit's own error text, line by line.</summary>
    public IReadOnlyList<string> ErrorLines { get; init; } = [];
    /// <summary>llmfit's stderr note after a run: "Results saved locally ..." or "Warning: could not save ...".</summary>
    public string? SavedNote { get; init; }
    /// <summary>When the benchmark reaches another PC: the note shown instead of llmfit's "Results saved locally" line.</summary>
    public string? RemoteNote { get; init; }
    /// <summary>What to do when no model server answered llmfit. Shown before llmfit's own text.</summary>
    public string? Advice => Problem == BenchProblem.ProviderNotRunning ? NoServerAdvice : null;
    public const string NoServerAdvice =
        "llmfit found no model server it can use. Start one on Get models, or open Ollama or LM Studio. If one is running, check the server and its address. Then choose Start benchmark again.";
    /// <summary>Why Start is off: another long task runs. Null when it may be used.</summary>
    public string? Busy { get; init; }
    /// <summary>Start refusal or option error, kept in state so queued renders never hide it.</summary>
    public string? StartNotice { get; init; }
    /// <summary>The app's own model server from Get models, or null when it does not run.</summary>
    public BenchServer? Server { get; init; }
    /// <summary>Show the note about the model server. Not while a benchmark runs on another server (Ollama, for
    /// example) or has a result from it: that server is clearly running.</summary>
    public bool ShowServerNote => Server is not null
        || !(Phase == BenchPhase.Running || (Phase == BenchPhase.Done && Problem == BenchProblem.None));
}

/// <summary>
/// The Benchmark page's work, without UI: one <c>bench --json</c> run through the host's long-command runner (no
/// progress: llmfit prints its document only at the end), Cancel, and the outcome. Lives for the whole app
/// (<see cref="Shared"/>). <see cref="Changed"/> is raised on a background thread.
/// </summary>
public sealed class BenchmarkSession
{
    private static readonly Lazy<BenchmarkSession> s_shared = new(() => new BenchmarkSession(EngineHost.Shared));

    private readonly EngineHost _host;
    private readonly Lock _gate = new();
    private BenchmarkViewState _state = new();
    private LongCommand? _cmd;
    private CancellationTokenSource? _startCts;
    private object? _benchOp;
    /// <summary>The app's server that was ready when the last benchmark started, and whether that benchmark named it.</summary>
    private LongCommand? _server;
    private bool _usesServer;
    /// <summary>The benchmark this session stopped because its server had ended.</summary>
    private object? _lostServerOp;

    public static BenchmarkSession Shared => s_shared.Value;

    public BenchmarkSession(EngineHost host)
    {
        _host = host;
        _host.Long.BusyChanged += RaiseChanged;
    }

    public event Action? Changed;

    public BenchmarkViewState State
    {
        get
        {
            BenchmarkViewState s;
            lock (_gate) s = _state;
            return s with { Busy = BusyReason(), Server = BenchServer.From(_host.Long) };
        }
    }

    /// <summary>Keeps what the page's boxes hold when it is left, until the next benchmark starts.</summary>
    public void KeepForm(BenchmarkRequest form)
    {
        var command = _host.Long.Server;
        // The address of the app's own server is filled in again while that server runs.
        if (BenchServer.From(_host.Long)?.IsUsedBy(form) == true) form = form with { Provider = null, Url = null };
        lock (_gate) _form = (form with { Model = string.IsNullOrWhiteSpace(form.Model) ? null : form.Model }, command);
    }

    private (BenchmarkRequest Request, LongCommand? Server)? _form;

    /// <summary>What the form shows when the page opens: the app's own server when it became ready after the page was
    /// left or the last benchmark started, else what the boxes held then or the last benchmark asked for (without the
    /// address of a server that has ended).</summary>
    public BenchmarkRequest FormFor(string? routeModel)
    {
        var server = BenchServer.From(_host.Long);
        var command = _host.Long.Server;
        lock (_gate)
        {
            var (last, seen) = _form ?? (_state.Request, _server);
            var uses = _form is null && _usesServer;
            if (server is { Ready: true } && !ReferenceEquals(command, seen)) return server.Fill(last);
            if (uses && server is { Ready: true }) return last;
            if (uses) last = last with { Provider = null, Url = null };
            return last with { Model = last.Model ?? routeModel };
        }
    }

    /// <summary>Stores a start refusal or option error in state so queued renders never hide it.</summary>
    public void SetStartNotice(string? message)
    {
        lock (_gate) _state = _state with { StartNotice = message };
        RaiseChanged();
    }

    public string? BusyReason()
    {
        if (Volatile.Read(ref _starting) == 1) return GetModelsSession.StartingMessage;
        if (_host.Long.BlockedBy(LlmFitCommandKind.Bench) is not { } kind) return null;
        if (_host.Long is { JobKind: null, ServerStage: ServerStage.Starting }) return ServerStartingMessage;
        return $"llmfit is busy with a {GetModelsSession.Word(kind)}. Wait for it to finish, or stop it, before starting another.";
    }

    public const string ServerStartingMessage =
        "The model server from Get models is still starting. Start the benchmark when it runs.";

    public const string ServerStoppedMessage =
        "The model server from Get models stopped before the benchmark finished, so there is no result. Start the server again, then start the benchmark.";

    public const string RunsRefusal =
        "Number of runs must be a whole number from 1 to 4294967295.";

    /// <summary>Starts <c>bench --json</c>, waiting (without blocking) for the engine's version check. Refused with
    /// a reason when another long task runs or the engine is missing. The app's own model server may run: when it ends
    /// during a benchmark that uses it, the benchmark ends too, as <see cref="BenchProblem.ServerStopped"/>.</summary>
    public async Task<LongStart> StartAsync(BenchmarkRequest r, CancellationToken ct = default)
    {
        LlmFitInvocation inv;
        try { inv = r.ToInvocation(); }
        catch (FormatException ex)
        {
            SetStartNotice(ex.Message);
            return new LongStart(false, null, ex.Message);
        }
        if (r.RunsU32 == 0 || (r.RunsU32 is null && r.Runs is <= 0))
        {
            SetStartNotice(RunsRefusal);
            return new LongStart(false, null, RunsRefusal);
        }
        if (_host.Long.BlockedBy(LlmFitCommandKind.Bench) is { } busyKind)
        {
            var why = _host.Long.JobKind is null ? ServerStartingMessage
                : LlmFitMessages.Busy(LongCommandRunner.CommandWord(busyKind));
            SetStartNotice(why);
            return new LongStart(false, null, why);
        }
        if (Interlocked.CompareExchange(ref _starting, 1, 0) != 0)
        {
            SetStartNotice(GetModelsSession.StartingMessage);
            return new LongStart(false, null, GetModelsSession.StartingMessage);
        }
        RaiseChanged();
        var op = new object();
        var startCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            (inv, var remoteNote) = BenchmarkStore.Prepare(inv, r, _host.Defaults);
            var serverCommand = _host.Long.Server;
            var server = BenchServer.From(_host.Long);
            if (server is not { Ready: true }) serverCommand = null;
            var usesServer = server?.IsUsedBy(r) == true;
            var running = new BenchmarkViewState
            {
                Phase = BenchPhase.Running,
                Request = r,
                CommandText = "llmfit " + string.Join(' ', inv.ToArgumentList().Select(Quote)),
                RemoteNote = remoteNote,
            };
            BenchmarkViewState before;
            object? prevOp;
            (LongCommand?, bool) prevServer;
            lock (_gate)
            {
                before = _state;
                prevOp = _benchOp;
                prevServer = (_server, _usesServer);
                _benchOp = op;
                (_server, _usesServer) = (serverCommand, usesServer);
                _startCts = startCts;
                _state = running;
                _form = null;
            }
            RaiseChanged();
            LongStart start;
            try
            {
                start = await _host.Long.TryStartAsync(inv, e => OnEvent(op, e), startCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                var updated = false;
                lock (_gate)
                {
                    if (ReferenceEquals(_startCts, startCts)) _startCts = null;
                    if (ReferenceEquals(_benchOp, op))
                    {
                        _benchOp = null;
                        _state = running with
                        {
                            Phase = BenchPhase.Cancelled,
                            Message = "Benchmark stopped. llmfit prints no result when it is stopped.",
                        };
                        updated = true;
                    }
                }
                if (updated) RaiseChanged();
                return new LongStart(false, null, LlmFitMessages.Cancelled);
            }
            if (start.Started)
            {
                bool cancelNow;
                lock (_gate)
                {
                    _cmd = start.Command;
                    cancelNow = startCts.IsCancellationRequested;
                    if (ReferenceEquals(_startCts, startCts)) _startCts = null;
                }
                if (cancelNow) start.Command!.Cancel();
                else if (usesServer && serverCommand is not null) _ = StopWithServerAsync(op, start.Command!, serverCommand);
            }
            else
            {
                var updated = false;
                lock (_gate)
                {
                    if (ReferenceEquals(_startCts, startCts)) _startCts = null;
                    if (ReferenceEquals(_benchOp, op))
                    {
                        _benchOp = prevOp;
                        (_server, _usesServer) = prevServer;
                        _state = before with { StartNotice = start.Reason };
                        updated = true;
                    }
                }
                if (updated) RaiseChanged();
            }
            return start;
        }
        finally
        {
            lock (_gate) if (ReferenceEquals(_startCts, startCts)) _startCts = null;
            startCts.Dispose();
            Volatile.Write(ref _starting, 0);
            RaiseChanged();
        }
    }

    private int _starting;

    /// <summary>Cancels the running benchmark (including during the version check): kills llmfit's process tree.</summary>
    public void Cancel()
    {
        LongCommand? c;
        lock (_gate)
        {
            _startCts?.Cancel();
            c = _cmd;
        }
        if (c is { IsRunning: true }) c.Cancel();
    }

    /// <summary>Ends a benchmark whose server has ended, so it never waits for a server that is gone.</summary>
    private async Task StopWithServerAsync(object op, LongCommand bench, LongCommand server)
    {
        await Task.WhenAny(bench.Completion, server.Completion).ConfigureAwait(false);
        if (!bench.IsRunning) return;
        lock (_gate) _lostServerOp = op;
        bench.Cancel();
    }

    /// <summary>True when the benchmark has no good result because the app's server ended. llmfit can notice the lost
    /// connection a moment before the app sees the server end, so this waits for that (on the event thread).</summary>
    private bool LostServer(object op, LongCommandOutcome o)
    {
        LongCommand? server;
        bool uses, picked;
        lock (_gate)
        {
            if (!ReferenceEquals(_benchOp, op)) return false;
            if (ReferenceEquals(_lostServerOp, op) && o.State != LongCommandState.Done) return true;
            server = BenchServer.MayBeUsedBy(_state.Request) ? _server : null;
            uses = _usesServer;
            picked = _state.Request.All || string.IsNullOrWhiteSpace(_state.Request.Url); // llmfit chose the server itself
        }
        if (server is null) return false;
        // A quality run goes on after a failed request and reports the error per test.
        var failed = o.State switch
        {
            LongCommandState.Failed => Classify(o.ExitCode, GetModelsSession.ErrorLinesOf(o)) is BenchProblem.ProviderNotRunning or BenchProblem.Other,
            // With --all, what the other servers answered is still a result.
            LongCommandState.Done => o.Bench?.QualityResults is { Count: > 0 } results && results.All(q =>
                // A quality run prints "llama.cpp", a speed run "llamacpp" (llmfit-tui/src/main.rs, target_info).
                (uses || (picked && q.Provider?.Trim().ToLowerInvariant() is "llama.cpp" or BenchServer.Provider))
                && q.TestResults?.Any(t => !string.IsNullOrEmpty(t.Error)) == true),
            _ => false,
        };
        return failed && server.Completion.Wait(TimeSpan.FromSeconds(1));
    }

    private void OnEvent(object op, LongCommandEvent e)
    {
        if (e is not EndedEvent { Outcome: var o }) return;
        var lostServer = LostServer(op, o);
        var updated = false;
        lock (_gate)
        {
            if (ReferenceEquals(_benchOp, op))
            {
                _state = lostServer
                    ? _state with
                    {
                        Phase = BenchPhase.Failed,
                        Problem = BenchProblem.ServerStopped,
                        Message = ServerStoppedMessage,
                        ErrorLines = o.State == LongCommandState.Failed ? GetModelsSession.ErrorLinesOf(o) : [],
                    }
                    : Finish(_state, o);
                updated = true;
            }
        }
        if (updated) RaiseChanged();
    }

    /// <summary>The state after llmfit ended.</summary>
    public static BenchmarkViewState Finish(BenchmarkViewState s, LongCommandOutcome o)
    {
        var saved = o.StderrLines.Select(l => l.Trim())
            .LastOrDefault(l => l.StartsWith("Results saved locally", StringComparison.Ordinal)
                                || l.StartsWith("Warning: could not save results locally", StringComparison.Ordinal));
        if (saved is not null && saved.StartsWith("Results saved locally", StringComparison.Ordinal) && s.RemoteNote is { } remote)
            saved = remote;
        var errors = GetModelsSession.ErrorLinesOf(o);
        switch (o.State)
        {
            case LongCommandState.Cancelled:
                return s with { Phase = BenchPhase.Cancelled, Message = "Benchmark stopped. llmfit prints no result when it is stopped." };
            case LongCommandState.Failed:
                return s with
                {
                    Phase = BenchPhase.Failed,
                    Problem = Classify(o.ExitCode, errors),
                    Message = o.Message,
                    ErrorLines = errors,
                    SavedNote = saved,
                };
            default:
                var doc = o.Bench;
                var empty = doc is { Results.Count: 0, Result: null, QualityResults: null, Verdict: null };
                var all = s.Request.All && s.Request.Mode != BenchMode.ToolCalls;
                var count = doc?.Results?.Count ?? doc?.QualityResults?.Count ?? (doc?.Result is null ? 0 : 1);
                var allNote = all && doc is not null
                    ? $"llmfit returned {count.ToString(System.Globalization.CultureInfo.InvariantCulture)} {(count == 1 ? "result" : "results")} and leaves out models that did not answer."
                    : null;
                return s with
                {
                    Phase = BenchPhase.Done,
                    Document = doc,
                    Problem = empty ? BenchProblem.NoResults : BenchProblem.None,
                    Message = allNote ?? (empty ? "llmfit returned no results. With --all it leaves out models that did not answer." : null),
                    SavedNote = saved,
                };
        }
    }

    /// <summary>Picks the heading for llmfit's error text (llmfit-core/src/bench.rs, llmfit-tui/src/main.rs).</summary>
    public static BenchProblem Classify(int? exitCode, IReadOnlyList<string> errorLines)
    {
        if (exitCode == 2) return BenchProblem.BadOptions;
        var t = string.Join("\n", errorLines);
        bool Has(string s) => t.Contains(s, StringComparison.OrdinalIgnoreCase);
        if (Has("No inference provider found") || Has("actively refused")
            || Has("Connection refused") || Has("did not identify as")
            || Has("error sending request") || Has("os error 10061")
            || Has("os error 10060") || Has("os error 11001")
            || Has("timed out") || Has("failed to lookup"))
            return BenchProblem.ProviderNotRunning;
        if ((Has("Model '") && Has("not found")) || Has("No models installed"))
            return BenchProblem.ModelNotFound;
        return BenchProblem.Other;
    }

    private static string Quote(string s) => s.Length == 0 || s.Any(char.IsWhiteSpace) ? $"\"{s}\"" : s;

    private void RaiseChanged()
    {
        try { Changed?.Invoke(); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            System.Diagnostics.Debug.WriteLine("BenchmarkSession handler failed: " + ex.Message);
        }
    }
}

/// <summary>
/// Reads a UI walk state's <c>data</c> for the Benchmark page: the shape of <see cref="BenchmarkViewState"/> in
/// camelCase, plus <c>document</c>, the <c>bench --json</c> document exactly as llmfit prints it.
/// </summary>
public static class BenchmarkStateData
{
    public static BenchmarkViewState FromJson(JsonElement? data)
    {
        if (data is not { ValueKind: JsonValueKind.Object } d) return new BenchmarkViewState();
        try
        {
            var s = d.Deserialize<BenchmarkViewState>(GetModelsStateData.Options) ?? new BenchmarkViewState();
            if (d.TryGetProperty("document", out var doc) && doc.ValueKind == JsonValueKind.Object)
                s = s with { Document = doc.Deserialize<BenchDocument>(LlmFitParsers.Options) };
            return s;
        }
        catch (JsonException)
        {
            return new BenchmarkViewState();
        }
    }
}
