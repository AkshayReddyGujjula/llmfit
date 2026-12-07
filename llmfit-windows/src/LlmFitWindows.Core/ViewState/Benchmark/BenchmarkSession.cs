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
    /// <summary><c>--routing</c> (quality mode).</summary>
    public bool Routing { get; init; }
    public IReadOnlyList<string> Roles { get; init; } = [];
    public string? QualityConfig { get; init; }
    public IReadOnlyList<string> Skip { get; init; } = [];
    /// <summary><c>LLMFIT_BENCH_STORE</c> for this run: where llmfit saves throughput results.</summary>
    public string? ResultsDir { get; init; }

    /// <summary>The llmfit command line. llmfit itself rejects combinations it does not allow (exit code 2).</summary>
    public LlmFitInvocation ToInvocation()
    {
        static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        var quality = Mode == BenchMode.Quality;
        var provider = Clean(Provider);
        var inv = LlmFitCommands.Bench(new BenchOptions
        {
            Model = All && Mode != BenchMode.ToolCalls ? null : Clean(Model),
            Provider = provider is null || provider.Equals("auto", StringComparison.OrdinalIgnoreCase) ? null : provider,
            Url = Clean(Url),
            Runs = Runs,
            All = All && Mode != BenchMode.ToolCalls,
            Quality = quality,
            Routing = quality && Routing,
            ToolCalls = Mode == BenchMode.ToolCalls,
            Roles = quality ? Roles.Select(r => r.Trim()).Where(r => r.Length > 0).ToList() : [],
            QualityConfig = quality ? Clean(QualityConfig) : null,
            Skip = All ? Skip.Select(r => r.Trim()).Where(r => r.Length > 0).ToList() : [],
        });
        var dir = Clean(ResultsDir);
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
    /// <summary><c>--all</c> returned an empty list: llmfit leaves out every target that failed.</summary>
    NoResults,
    Other,
}

/// <summary>Everything the Benchmark page shows.</summary>
public sealed record BenchmarkViewState
{
    public BenchPhase Phase { get; init; }
    public BenchmarkRequest Request { get; init; } = new();
    /// <summary>The command line as run, for the "llmfit command" line under the result.</summary>
    public string? CommandText { get; init; }
    public DateTimeOffset? StartedAt { get; init; }
    /// <summary>The <c>bench --json</c> document, exactly as llmfit printed it.</summary>
    [JsonIgnore] public BenchDocument? Document { get; init; }
    public BenchProblem Problem { get; init; }
    public string? Message { get; init; }
    /// <summary>llmfit's own error text, line by line.</summary>
    public IReadOnlyList<string> ErrorLines { get; init; } = [];
    /// <summary>llmfit's stderr note after a run: "Results saved locally ..." or "Warning: could not save ...".</summary>
    public string? SavedNote { get; init; }
    /// <summary>Why Start is off: another long task runs. Null when it may be used.</summary>
    public string? Busy { get; init; }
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

    public static BenchmarkSession Shared => s_shared.Value;

    public BenchmarkSession(EngineHost host)
    {
        _host = host;
        _host.Long.RunningChanged += _ => RaiseChanged();
    }

    public event Action? Changed;

    public BenchmarkViewState State
    {
        get
        {
            BenchmarkViewState s;
            lock (_gate) s = _state;
            return s with { Busy = BusyReason() };
        }
    }

    public string? BusyReason()
    {
        if (_host.Long.Current is not { IsRunning: true } c) return null;
        return $"llmfit is busy with a {GetModelsSession.Word(c.Kind)}. Wait for it to finish, or stop it, before starting another.";
    }

    /// <summary>Starts <c>bench --json</c>, waiting (without blocking) for the engine's version check. Refused with
    /// a reason when another long task runs or the engine is missing.</summary>
    public async Task<LongStart> StartAsync(BenchmarkRequest r, CancellationToken ct = default)
    {
        if (r.Mode == BenchMode.ToolCalls && string.IsNullOrWhiteSpace(r.Model))
            return new LongStart(false, null, "The tool-call probe needs one model name.");
        if (Interlocked.CompareExchange(ref _starting, 1, 0) != 0) return new LongStart(false, null, GetModelsSession.StartingMessage);
        try
        {
            var inv = r.ToInvocation();
            var running = new BenchmarkViewState
            {
                Phase = BenchPhase.Running,
                Request = r,
                CommandText = "llmfit " + string.Join(' ', inv.ToArgumentList().Select(Quote)),
                StartedAt = DateTimeOffset.Now,
            };
            BenchmarkViewState before;
            lock (_gate) { before = _state; _state = running; }
            RaiseChanged();
            var start = await _host.Long.TryStartAsync(inv, OnEvent, ct).ConfigureAwait(false);
            if (start.Started) lock (_gate) _cmd = start.Command;
            else
            {
                lock (_gate) if (ReferenceEquals(_state, running)) _state = before;
                RaiseChanged();
            }
            return start;
        }
        finally { Volatile.Write(ref _starting, 0); }
    }

    private int _starting;

    /// <summary>Cancels the running benchmark (kills llmfit's process tree). llmfit prints nothing when killed.</summary>
    public void Cancel()
    {
        LongCommand? c;
        lock (_gate) c = _cmd;
        if (c is { IsRunning: true }) c.Cancel();
    }

    private void OnEvent(LongCommandEvent e)
    {
        if (e is not EndedEvent { Outcome: var o }) return;
        lock (_gate) _state = Finish(_state, o);
        RaiseChanged();
    }

    /// <summary>The state after llmfit ended.</summary>
    public static BenchmarkViewState Finish(BenchmarkViewState s, LongCommandOutcome o)
    {
        var saved = o.StderrLines.Select(l => l.Trim())
            .LastOrDefault(l => l.StartsWith("Results saved locally", StringComparison.Ordinal)
                                || l.StartsWith("Warning: could not save results locally", StringComparison.Ordinal));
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
                return s with
                {
                    Phase = BenchPhase.Done,
                    Document = doc,
                    Problem = empty ? BenchProblem.NoResults : BenchProblem.None,
                    Message = empty ? "llmfit returned no results. With --all it leaves out every model that failed." : null,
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
        if (Has("No inference provider found") || Has("No providers or models found") || Has("actively refused")
            || Has("Connection refused") || Has("did not identify as") || Has("could not detect model from llama-server")
            || Has("error sending request") || Has("os error 10061"))
            return BenchProblem.ProviderNotRunning;
        if ((Has("Model '") && Has("not found")) || Has("No models installed") || Has("model name required"))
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
