using System.Globalization;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Core.ViewState.GetModels;

/// <summary>What the user asked <c>download</c> for. Null values leave llmfit's own choice.</summary>
public sealed record DownloadRequest
{
    /// <summary>A HuggingFace repo id, a known model name, or a search term (llmfit decides which).</summary>
    public required string Model { get; init; }
    public string? Quant { get; init; }
    /// <summary><c>--budget</c> in GB, as the user typed it.</summary>
    public double? Budget { get; init; }
    /// <summary><c>--output-dir</c>: llmfit checks that it exists.</summary>
    public string? OutputDir { get; init; }
}

/// <summary>
/// The Get models page's work, without UI: hf-search, <c>download --list</c>, <c>download</c> with live progress
/// and Cancel, <c>run --server</c> with Stop, and "Chat in a terminal". It lives for the whole app
/// (<see cref="Shared"/>), so a download or a server keeps showing after the user leaves the page and comes back.
/// Long commands go through the host's one <see cref="LongCommandRunner"/>, so only one runs app-wide; while any
/// runs, <see cref="GetModelsViewState.Busy"/> says why the start buttons are off. <see cref="Changed"/> is raised on
/// a background thread: marshal before touching controls, then read <see cref="State"/>.
/// </summary>
public sealed class GetModelsSession
{
    private const int KeepLogLines = 400;
    private static readonly Lazy<GetModelsSession> s_shared =
        new(() => new GetModelsSession(EngineHost.Shared, new WindowsNetworkStatus(), new ConsoleTerminalLauncher()));

    private readonly EngineHost _host;
    private readonly INetworkStatus _network;
    private readonly ITerminalLauncher _terminal;
    private readonly Lock _gate = new();
    private GetModelsViewState _state = new();
    private LongCommand? _download;
    private LongCommand? _files;
    private LongCommand? _server;
    private CancellationTokenSource? _search;
    private Task? _runningSearch;

    /// <summary>The app's session, on <see cref="EngineHost.Shared"/>.</summary>
    public static GetModelsSession Shared => s_shared.Value;

    public GetModelsSession(EngineHost host, INetworkStatus network, ITerminalLauncher terminal)
    {
        _host = host;
        _network = network;
        _terminal = terminal;
        _host.Long.RunningChanged += _ => RaiseChanged();
    }

    /// <summary>Raised after every change (any thread).</summary>
    public event Action? Changed;

    /// <summary>The page's state now, with the busy reason and the network state read fresh.</summary>
    public GetModelsViewState State
    {
        get
        {
            GetModelsViewState s;
            lock (_gate) s = _state;
            return s with { Busy = BusyReason(), NetworkAvailable = _network.IsAvailable };
        }
    }

    /// <summary><c>LLMFIT_MODELS_DIR</c> for download and run (llmfit's models folder), or null for llmfit's default.</summary>
    public string? ModelsDir
    {
        get { lock (_gate) return _state.ModelsDir; }
        set
        {
            Update(s => s with { ModelsDir = string.IsNullOrWhiteSpace(value) ? null : value.Trim() });
        }
    }

    /// <summary>Why a new long task cannot start now, or null.</summary>
    public string? BusyReason()
    {
        if (Volatile.Read(ref _starting) == 1) return StartingMessage;
        if (_host.Long.Current is not { IsRunning: true } c) return null;
        return $"llmfit is busy with a {Word(c.Kind)}. Wait for it to finish, or stop it, before starting another.";
    }

    // ---------------- hf-search ----------------

    /// <summary>Runs <c>hf-search</c>. With no network (Windows' own state) it does not run llmfit, because llmfit
    /// prints the same "No GGUF models found" line offline as for a search with no hits. The last search wins.</summary>
    public async Task SearchAsync(string query, int? limit, CancellationToken ct = default)
    {
        query = query.Trim();
        if (query.Length == 0) return;
        CancellationTokenSource? cts = null;
        var offline = !_network.IsAvailable;
        lock (_gate)
        {
            _search?.Cancel();
            if (offline)
            {
                _search = null;
                _state = _state with { Search = new SearchState { Phase = SearchPhase.NoNetwork, Query = query, Limit = limit } };
            }
            else
            {
                cts = _search = CancellationTokenSource.CreateLinkedTokenSource(ct);
                _state = _state with { Search = new SearchState { Phase = SearchPhase.Searching, Query = query, Limit = limit } };
            }
        }
        RaiseChanged();
        if (offline) return;

        TaskCompletionSource? mySlot = null;
        try
        {
            while (true)
            {
                Task? waitFor;
                var cancelledBeforeStart = false;
                lock (_gate)
                {
                    if (!ReferenceEquals(_search, cts)) return;
                    if (cts!.IsCancellationRequested)
                    {
                        _search = null;
                        _state = _state with { Search = new SearchState { Phase = SearchPhase.Idle, Query = query, Limit = limit } };
                        cancelledBeforeStart = true;
                        waitFor = null;
                    }
                    else
                    {
                        waitFor = _runningSearch;
                        if (waitFor is null)
                        {
                            mySlot = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                            _runningSearch = mySlot.Task;
                            break;
                        }
                    }
                }
                if (cancelledBeforeStart)
                {
                    RaiseChanged();
                    return;
                }
                try { await waitFor!.WaitAsync(cts!.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { }
            }

            var r = await _host.Client.HfSearchAsync(query, limit, ct: cts!.Token).ConfigureAwait(false);
            SearchState next;
            if (r.Status == LlmFitStatus.Cancelled) next = new SearchState { Phase = SearchPhase.Idle, Query = query, Limit = limit };
            else if (r is { IsOk: true, Value: { } v })
                next = v.NoResults
                    ? new SearchState { Phase = SearchPhase.NoResults, Query = query, Limit = limit, Message = v.NoResultsMessage ?? HfSearchResult.NoResultsLine }
                    : new SearchState { Phase = SearchPhase.Results, Query = query, Limit = limit, Rows = v.Rows };
            else next = new SearchState { Phase = SearchPhase.Failed, Query = query, Limit = limit, Message = r.Message };

            var published = false;
            lock (_gate)
            {
                if (ReferenceEquals(_search, cts))
                {
                    _search = null;
                    _state = _state with { Search = next };
                    published = true;
                }
            }
            if (published) RaiseChanged();
        }
        finally
        {
            lock (_gate)
            {
                if (mySlot is not null && ReferenceEquals(_runningSearch, mySlot.Task)) _runningSearch = null;
                if (cts is not null && ReferenceEquals(_search, cts)) _search = null;
            }
            mySlot?.TrySetResult();
            cts?.Dispose();
        }
    }

    /// <summary>Cancels a running search.</summary>
    public void CancelSearch()
    {
        lock (_gate) _search?.Cancel();
    }

    // ---------------- download --list ----------------

    /// <summary>Starts <c>download &lt;repo&gt; --list</c> (a long command: it takes the one long-task slot briefly).
    /// Waits, without blocking, for the engine's version check.</summary>
    public async Task<LongStart> ListFilesAsync(string repo, CancellationToken ct = default)
    {
        repo = repo.Trim();
        if (repo.Length == 0) return Refused("Type a repository first.");
        if (!_network.IsAvailable) return Refused(NoNetwork);
        if (!BeginStart()) return Refused(BusyReason());
        try
        {
            var inv = WithModelsDir(LlmFitCommands.Download(new DownloadOptions { Model = repo, List = true }), ModelsDir);
            Update(s => s with { Files = new FileListState { Phase = TaskPhase.Running, Repo = repo } });
            var start = await _host.Long.TryStartAsync(inv, OnFilesEvent, ct).ConfigureAwait(false);
            if (start.Started) lock (_gate) _files = start.Command;
            else Update(s => s with { Files = new FileListState { Phase = TaskPhase.Idle, Repo = repo } });
            return start;
        }
        finally { EndStart(); }
    }

    private void OnFilesEvent(LongCommandEvent e)
    {
        if (e is not EndedEvent { Outcome: var o }) return;
        Update(s =>
        {
            var f = s.Files;
            switch (o.State)
            {
                case LongCommandState.Cancelled:
                    return s with { Files = f with { Phase = TaskPhase.Cancelled, Message = "Stopped." } };
                case LongCommandState.Failed:
                    return s with { Files = f with { Phase = TaskPhase.Failed, Message = o.Message, ErrorLines = ErrorLinesOf(o) } };
                default:
                    try
                    {
                        var (_, rows) = GgufFileList.Parse(o.StdoutLines);
                        return s with { Files = f with { Phase = TaskPhase.Done, Rows = rows } };
                    }
                    catch (LlmFitFormatException ex)
                    {
                        return s with
                        {
                            Files = f with { Phase = TaskPhase.Failed, Message = LlmFitMessages.BadOutput(ex.Message), ErrorLines = TrimBlank(o.StdoutLines) },
                        };
                    }
            }
        });
    }

    // ---------------- download ----------------

    /// <summary>Starts <c>download</c>, waiting (without blocking) for the engine's version check. Refused with a
    /// reason when another long task runs, there is no network or the engine is missing.</summary>
    public async Task<LongStart> StartDownloadAsync(DownloadRequest r, CancellationToken ct = default)
    {
        var model = r.Model.Trim();
        if (model.Length == 0) return Refused("Type a model or repository first.");
        if (!_network.IsAvailable) return Refused(NoNetwork);
        if (!BeginStart()) return Refused(BusyReason());
        try
        {
            var quant = string.IsNullOrWhiteSpace(r.Quant) ? null : r.Quant.Trim();
            var dir = string.IsNullOrWhiteSpace(r.OutputDir) ? null : r.OutputDir.Trim();
            var inv = WithModelsDir(LlmFitCommands.Download(new DownloadOptions { Model = model, Quant = quant, Budget = r.Budget, OutputDir = dir }), ModelsDir);
            var running = new DownloadState
            {
                Phase = TaskPhase.Running,
                Model = model,
                Quant = quant,
                Budget = r.Budget?.ToString(CultureInfo.InvariantCulture),
                OutputDir = dir,
            };
            Update(s => s with { Download = running });
            var start = await _host.Long.TryStartAsync(inv, OnDownloadEvent, ct).ConfigureAwait(false);
            if (start.Started) lock (_gate) _download = start.Command;
            else Update(s => s with { Download = running with { Phase = TaskPhase.Idle } });
            return start;
        }
        finally { EndStart(); }
    }

    /// <summary>Cancels the download or the file list: kills llmfit's process tree.</summary>
    public void CancelDownload()
    {
        LongCommand? d, f;
        lock (_gate) { d = _download; f = _files; }
        if (d is { IsRunning: true }) d.Cancel();
        if (f is { IsRunning: true }) f.Cancel();
    }

    private void OnDownloadEvent(LongCommandEvent e)
    {
        switch (e)
        {
            case ProgressEvent { Progress: var p }:
                Update(s => s with { Download = s.Download with { PercentText = p.PercentText, Percent = p.Percent, Status = p.Status } });
                break;
            case OutputLineEvent { FromStderr: false, Text: var t } when !DownloadText.IsProgressLine(t):
                Update(s =>
                {
                    var log = Append(s.Download.Log, t);
                    var chosen = t.TrimStart().StartsWith("Using first result: ", StringComparison.Ordinal)
                        ? DownloadText.ChosenRepo([t]) : s.Download.ChosenRepo;
                    return s with { Download = s.Download with { Log = log, ChosenRepo = chosen } };
                });
                break;
            case EndedEvent { Outcome: var o }:
                Update(s => s with { Download = Finish(s.Download, o) });
                break;
        }
    }

    private static DownloadState Finish(DownloadState d, LongCommandOutcome o)
    {
        var errors = ErrorLinesOf(o);
        switch (o.State)
        {
            case LongCommandState.Cancelled:
                return d with
                {
                    Phase = TaskPhase.Cancelled,
                    Message = "Download stopped. llmfit keeps its unfinished .part file in the models folder.",
                };
            case LongCommandState.Failed:
                return d with { Phase = TaskPhase.Failed, Message = o.Message, ErrorLines = errors };
            default:
                if (o.SavedTo is null)
                    return d with
                    {
                        Phase = TaskPhase.Failed,
                        Message = LlmFitMessages.BadOutput("llmfit ended without its \"Saved to\" line"),
                        ErrorLines = errors,
                    };
                return d with { Phase = TaskPhase.Done, SavedTo = o.SavedTo, ErrorLines = errors };
        }
    }

    // ---------------- run --server ----------------

    /// <summary>Starts <c>run &lt;model&gt; --server [--port N]</c> in the background, waiting (without blocking) for
    /// the engine's version check. Stop kills the whole tree (llmfit and llama-server).</summary>
    public async Task<LongStart> StartServerAsync(RunRequest r, CancellationToken ct = default)
    {
        var model = r.Model.Trim();
        if (model.Length == 0) return Refused("Type a model file name or path first.");
        if (!BeginStart()) return Refused(BusyReason());
        try
        {
            var inv = WithModelsDir(LlmFitCommands.Run(new RunOptions
            {
                Model = model, Server = true, Port = r.Port, Ngl = r.Ngl, CtxSize = r.CtxSize,
            }), ModelsDir);
            Update(s => s with { Server = new ServerState { Phase = ServerPhase.Starting, Model = model } });
            var start = await _host.Long.TryStartAsync(inv, OnServerEvent, ct).ConfigureAwait(false);
            if (start.Started) lock (_gate) _server = start.Command;
            else Update(s => s with { Server = new ServerState { Model = model } });
            return start;
        }
        finally { EndStart(); }
    }

    /// <summary>Stops the server: kills llmfit and llama-server.</summary>
    public void StopServer()
    {
        LongCommand? c;
        lock (_gate) c = _server;
        if (c is { IsRunning: true }) c.Stop();
    }

    private void OnServerEvent(LongCommandEvent e)
    {
        switch (e)
        {
            case RunStartedEvent { Info: var i }:
                Update(s => s with
                {
                    Server = s.Server with
                    {
                        Phase = s.Server.Phase == ServerPhase.Starting ? ServerPhase.Running : s.Server.Phase,
                        Port = i.Port,
                        StartLine = i.StartLine,
                        ListeningLine = i.ListeningLine,
                    },
                });
                break;
            case OutputLineEvent { Text: var t }:
                Update(s => s with { Server = s.Server with { Log = Append(s.Server.Log, t) } });
                break;
            case EndedEvent { Outcome: var o }:
                Update(s => s with
                {
                    Server = s.Server with
                    {
                        Phase = o.State switch
                        {
                            LongCommandState.Cancelled => ServerPhase.Stopped,
                            LongCommandState.Failed => ServerPhase.Failed,
                            _ => ServerPhase.Ended,
                        },
                        Message = o.State switch
                        {
                            LongCommandState.Cancelled => "Stopped. llmfit and llama-server were ended.",
                            LongCommandState.Failed => o.Message,
                            _ => "llama-server ended by itself (exit code 0).",
                        },
                        ErrorLines = o.State == LongCommandState.Failed ? ErrorLinesOf(o) : [],
                        ExitCode = o.ExitCode,
                    },
                });
                break;
        }
    }

    // ---------------- chat in a terminal ----------------

    /// <summary>Opens a new console window running <c>llmfit run &lt;model&gt;</c> (llmfit's own chat). The app
    /// does not capture it and it does not take the long-task slot.</summary>
    public bool OpenChat(RunRequest r, out string? reason)
    {
        var start = ChatTerminal.Build(_host.ExePath, _host.Defaults, r, ModelsDir, out reason);
        var ok = start is not null && _terminal.TryOpen(start, out reason);
        var msg = ok ? "A terminal window opened with llmfit's chat. Close that window to end the chat." : reason;
        Update(s => s with { Chat = new ChatState { Model = r.Model.Trim(), Opened = ok, Message = msg } });
        return ok;
    }

    // ---------------- helpers ----------------

    /// <summary>Shown while this page waits for llmfit to start (the engine check can take a moment).</summary>
    public const string StartingMessage = "Starting llmfit...";

    private int _starting;

    /// <summary>One start at a time on this page: a second click while the first waits is refused.</summary>
    private bool BeginStart()
    {
        if (Interlocked.CompareExchange(ref _starting, 1, 0) != 0) return false;
        RaiseChanged();
        return true;
    }

    private void EndStart()
    {
        Volatile.Write(ref _starting, 0);
        RaiseChanged();
    }

    private static LongStart Refused(string? reason) => new(false, null, reason ?? "llmfit did not start.");

    /// <summary>The invocation with <c>LLMFIT_MODELS_DIR</c> set for this call only, when a folder is given.</summary>
    public static LlmFitInvocation WithModelsDir(LlmFitInvocation inv, string? modelsDir) =>
        string.IsNullOrWhiteSpace(modelsDir)
            ? inv
            : inv with
            {
                Environment = new Dictionary<string, string?>(inv.Environment, StringComparer.OrdinalIgnoreCase)
                {
                    ["LLMFIT_MODELS_DIR"] = modelsDir.Trim(),
                },
            };

    /// <summary>What a page shows as llmfit's own words: its stderr lines, blank edges trimmed (all lines: the
    /// "Model not found" list must stay whole). When stderr is empty, the last stdout lines.</summary>
    public static IReadOnlyList<string> ErrorLinesOf(LongCommandOutcome o)
    {
        var err = TrimBlank(o.StderrLines);
        if (err.Count > 0) return err.Count > 60 ? err.TakeLast(60).ToList() : err;
        return o.State == LongCommandState.Failed ? TrimBlank(o.StdoutLines.TakeLast(6).ToList()) : [];
    }

    private static IReadOnlyList<string> TrimBlank(IReadOnlyList<string> lines)
    {
        var start = 0;
        var end = lines.Count;
        while (start < end && lines[start].Trim().Length == 0) start++;
        while (end > start && lines[end - 1].Trim().Length == 0) end--;
        return lines.Skip(start).Take(end - start).ToList();
    }

    private static IReadOnlyList<string> Append(IReadOnlyList<string> lines, string line)
    {
        var next = new List<string>(lines.Count + 1);
        next.AddRange(lines.Count >= KeepLogLines ? lines.Skip(lines.Count - KeepLogLines + 1) : lines);
        next.Add(line);
        return next;
    }

    private const string NoNetwork = "Windows reports no network connection, and llmfit needs one to reach HuggingFace.";

    internal static string Word(LlmFitCommandKind k) => k switch
    {
        LlmFitCommandKind.Download => "download",
        LlmFitCommandKind.Run => "running model",
        LlmFitCommandKind.Bench => "benchmark",
        LlmFitCommandKind.Update => "catalogue update",
        _ => k.ToString().ToLowerInvariant(),
    };

    private void Update(Func<GetModelsViewState, GetModelsViewState> change)
    {
        lock (_gate) _state = change(_state);
        RaiseChanged();
    }

    private void RaiseChanged()
    {
        try { Changed?.Invoke(); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            System.Diagnostics.Debug.WriteLine("GetModelsSession handler failed: " + ex.Message);
        }
    }
}
