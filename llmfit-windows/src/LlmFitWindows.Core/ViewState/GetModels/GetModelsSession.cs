using System.Globalization;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Models;
using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Core.ViewState.GetModels;

/// <summary>What the user asked <c>download</c> for. Null values leave llmfit's own choice.</summary>
public sealed record DownloadRequest
{
    /// <summary>A Hugging Face repo id, a known model name, or a search term (llmfit decides which).</summary>
    public required string Model { get; init; }
    public string? Quant { get; init; }
    /// <summary><c>--budget</c> in GB, as the user typed it.</summary>
    public double? Budget { get; init; }
    /// <summary><c>--output-dir</c>: llmfit checks that it exists.</summary>
    public string? OutputDir { get; init; }
}

/// <summary>The result of starting an interactive terminal chat.</summary>
public sealed record ChatStart(bool Opened, string? Reason);

/// <summary>
/// The Get models page's work, without UI: hf-search, <c>download --list</c>, <c>download</c> with live progress
/// and Cancel, <c>run --server</c> with Stop, and contained "Chat in a terminal" with Stop. It lives for the whole
/// app (<see cref="Shared"/>), so a download, server or chat keeps showing after the user leaves the page and comes
/// back. Long commands and held tasks go through the host's one <see cref="LongCommandRunner"/>, so only one runs
/// app-wide (a benchmark may run beside the server); while any runs, <see cref="GetModelsViewState.Busy"/> says why the start buttons are off.
/// <see cref="Changed"/> is raised on a background thread: marshal before touching controls, then read
/// <see cref="State"/>.
/// </summary>
public sealed class GetModelsSession
{
    private const int KeepLogLines = 400;
    private const int KeepLogChars = 1024 * 1024;
    private static readonly Lazy<GetModelsSession> s_shared =
        new(() => new GetModelsSession(EngineHost.Shared, new WindowsNetworkStatus(), new ConsoleTerminalLauncher()));

    private readonly EngineHost _host;
    private readonly INetworkStatus _network;
    private readonly ITerminalLauncher _terminal;
    private readonly SlowFolder _folders;
    private readonly SlowFolder _chatFolders;
    private readonly SlowFolder _listFolders;
    private readonly Lock _gate = new();
    private GetModelsViewState _state = new();
    private LongCommand? _download;
    private LongCommand? _files;
    private LongCommand? _server;
    private CancellationTokenSource? _downloadStartCts;
    private CancellationTokenSource? _filesStartCts;
    private CancellationTokenSource? _serverStartCts;
    private CancellationTokenSource? _chatStartCts;
    private DownloadRun? _downloadOp;
    private object? _filesOp;
    private object? _serverOp;
    private ITerminalSession? _chatSession;
    private IDisposable? _chatHold;
    private CancellationTokenSource? _search;
    private Task? _runningSearch;

    /// <summary>The app's session, on <see cref="EngineHost.Shared"/>.</summary>
    public static GetModelsSession Shared => s_shared.Value;

    public GetModelsSession(EngineHost host, INetworkStatus network, ITerminalLauncher terminal)
        : this(host, network, terminal, new SlowFolder(), new SlowFolder(), new SlowFolder()) { }

    internal GetModelsSession(EngineHost host, INetworkStatus network, ITerminalLauncher terminal, SlowFolder folders,
        SlowFolder? chatFolders = null, SlowFolder? listFolders = null)
    {
        _folders = folders;
        _chatFolders = chatFolders ?? folders;
        _listFolders = listFolders ?? folders;
        _host = host;
        _network = network;
        _terminal = terminal;
        _host.Long.BusyChanged += RaiseChanged;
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
            return s with
            {
                Busy = BusyReason(),
                BenchmarkRunning = _host.Long.JobKind == LlmFitCommandKind.Bench,
                LlamaCppRunToolsAvailable = KnownRunTools(),
                NetworkAvailable = _network.IsAvailable,
            };
        }
    }

    /// <summary><c>LLMFIT_MODELS_DIR</c> for download and run (llmfit's models folder), or null for llmfit's default.</summary>
    public string? ModelsDir
    {
        get { lock (_gate) return _state.ModelsDir; }
        set
        {
            var normalized = ModelFiles.CleanPath(value) is { Length: > 0 } path ? path : null;
            var changed = false;
            lock (_gate)
            {
                if (!string.Equals(_state.ModelsDir, normalized, StringComparison.Ordinal))
                {
                    _state = _state with { ModelsDir = normalized };
                    changed = true;
                }
            }
            if (changed) RaiseChanged();
        }
    }

    /// <summary>Stores a Download/List files start notice in state so queued renders never hide it.</summary>
    public void SetDownloadNotice(string? message) => Update(s => s with { DownloadNotice = message });

    /// <summary>Stores a Run (server/chat) start notice in state so queued renders never hide it.</summary>
    public void SetServerNotice(string? message) => Update(s => WithServerNotice(s, message));

    /// <summary>The new notice. The reason a chat was refused with before goes with the old one.</summary>
    private static GetModelsViewState WithServerNotice(GetModelsViewState s, string? message) => s with
    {
        Chat = s.Chat.Message == s.ServerNotice ? new ChatState() : s.Chat,
        ServerNotice = message,
    };

    private (string Stamp, bool? Available) _runTools = ("", null);

    /// <summary>What the last check of llama.cpp found with the engine and llama.cpp folder in use now. Null when it
    /// was not checked yet, or llmfit gave no answer.</summary>
    private bool? KnownRunTools()
    {
        var stamp = RunToolsStamp();
        lock (_gate) return _runTools.Stamp == stamp ? _runTools.Available : null;
    }

    private string RunToolsStamp() => _host.ExePath + "|" + _host.Defaults.LlamaCppPath;

    /// <summary>Checks llama.cpp and keeps the answer between visits to the page. Once both programs were found it
    /// does not ask again until the engine or the llama.cpp folder in Settings changes. False when llmfit gave no
    /// answer: what was known stays.</summary>
    public async Task<bool> RefreshRunToolsAsync(CancellationToken ct)
    {
        var stamp = RunToolsStamp();
        if (KnownRunTools() == true && !State.Server.LlamaCppMissing) return true;
        if (await CheckLlamaCppRunToolsAsync(ct).ConfigureAwait(false) is not { } available)
        {
            if (State.LlamaCppFolderProblem is not null) Update(s => s with { LlamaCppFolderProblem = null }); // not known to be true any more
            return false;
        }
        var folderProblem = available ? null : await _host.LlamaCppFolderProblemAsync(ct).ConfigureAwait(false);
        lock (_gate)
        {
            _runTools = (stamp, available);
            _state = _state with { LlamaCppFolderProblem = folderProblem };
            // Found since: the last run's "not found" is no longer true.
            if (available && _state.Server.LlamaCppMissing) _state = _state with { Server = new ServerState { Model = _state.Server.Model } };
        }
        RaiseChanged();
        return true;
    }

    /// <summary>Use the same provider report as This PC to show installation help.</summary>
    public async Task<bool?> CheckLlamaCppRunToolsAsync(CancellationToken ct)
    {
        var result = await _host.Client.SystemAsync(ct: ct).ConfigureAwait(false);
        if (!result.IsOk || result.Value?.Providers is not { } providers
            || !providers.TryGetValue("llama.cpp", out var llamaCpp) || llamaCpp is null)
            return null;

        // The provider can be available with only one executable or with an external server.
        return !string.IsNullOrWhiteSpace(llamaCpp.LlamaCliPath)
            && !string.IsNullOrWhiteSpace(llamaCpp.LlamaServerPath);
    }

    /// <summary>Why a new long task cannot start now, or null.</summary>
    public string? BusyReason()
    {
        if (Volatile.Read(ref _starting) == 1) return StartingMessage;
        if (_host.Long.BusyKind is not { } kind) return null;
        return $"llmfit is busy with a {Word(kind)}. Wait for it to finish, or stop it, before starting another.";
    }

    // ---------------- hf-search ----------------

    /// <summary>Runs <c>hf-search</c>. With no network (Windows' own state) it does not run llmfit, because llmfit
    /// prints the same "No GGUF models found" line offline as for a search with no hits. The last search wins.</summary>
    public Task SearchAsync(string query, int? limit, CancellationToken ct = default) =>
        SearchAsync(query, limit is { } v && v >= 0 ? (ulong?)v : null, ct);

    /// <summary>Runs <c>hf-search</c> with a full <c>usize</c> limit (null leaves llmfit's default of 10).</summary>
    public async Task SearchAsync(string query, ulong? limit, CancellationToken ct = default)
    {
        query = query.Trim();
        if (query.Length == 0) return;
        int? limitInt = limit is { } lv && lv <= int.MaxValue ? (int)lv : null;
        string? limitText = limit?.ToString(CultureInfo.InvariantCulture);
        CancellationTokenSource? cts = null;
        var offline = !_network.IsAvailable;
        lock (_gate)
        {
            _search?.Cancel();
            if (offline)
            {
                _search = null;
                _state = _state with { Search = new SearchState { Phase = SearchPhase.NoNetwork, Query = query, Limit = limitInt, LimitText = limitText } };
            }
            else
            {
                cts = _search = CancellationTokenSource.CreateLinkedTokenSource(ct);
                _state = _state with { Search = new SearchState { Phase = SearchPhase.Searching, Query = query, Limit = limitInt, LimitText = limitText } };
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
                        _state = _state with { Search = new SearchState { Phase = SearchPhase.Idle, Query = query, Limit = limitInt, LimitText = limitText } };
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

            LlmFitResult<HfSearchResult> r;
            if (limit is { } bigLimit && bigLimit > int.MaxValue)
            {
                var inv = CliNumber.WithFlag(LlmFitCommands.HfSearch(query, null), "--limit", limitText);
                var hold = _host.Long.TryHold(LlmFitCommandKind.HfSearch, out var why);
                if (hold is null)
                {
                    r = new LlmFitResult<HfSearchResult>
                    {
                        Status = LlmFitStatus.StartFailed,
                        Message = why ?? LlmFitMessages.Busy("another task"),
                        ErrorKind = "busy",
                        Arguments = inv.ToArgumentList(),
                    };
                }
                else
                {
                    using (hold)
                        r = await _host.Runner.RunAsync(inv, LlmFitParsers.HfSearch, cts!.Token).ConfigureAwait(false);
                }
            }
            else
            {
                r = await _host.Client.HfSearchAsync(query, limitInt, ct: cts!.Token).ConfigureAwait(false);
            }

            SearchState next;
            if (r.Status == LlmFitStatus.Cancelled) next = new SearchState { Phase = SearchPhase.Idle, Query = query, Limit = limitInt, LimitText = limitText };
            else if (r is { IsOk: true, Value: { } v })
                next = v.NoResults
                    ? new SearchState { Phase = SearchPhase.NoResults, Query = query, Limit = limitInt, LimitText = limitText, Message = SearchState.NoResultsMessage }
                    : new SearchState { Phase = SearchPhase.Results, Query = query, Limit = limitInt, LimitText = limitText, Rows = v.Rows };
            else next = new SearchState { Phase = SearchPhase.Failed, Query = query, Limit = limitInt, LimitText = limitText, Message = r.Message };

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
        if (repo.Length == 0) return RefuseDownload("Type a repository first.");
        if (FolderProblem() is { } problem) return RefuseDownload(problem);
        if (!_network.IsAvailable) return RefuseDownload(NoNetwork);
        if (_host.Long.BusyKind is { } busyKind) return RefuseDownload(LlmFitMessages.Busy(LongCommandRunner.CommandWord(busyKind)));
        if (!BeginStart()) return RefuseDownload(BusyReason());
        var op = new object();
        var startCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            var inv = WithModelsDir(LlmFitCommands.Download(new DownloadOptions { Model = repo, List = true }), ModelsDir);
            lock (_gate)
            {
                _filesOp = op;
                _filesStartCts = startCts;
                _state = _state with { Files = new FileListState { Phase = TaskPhase.Running, Repo = repo }, DownloadNotice = null };
            }
            RaiseChanged();
            LongStart start;
            try
            {
                start = await _host.Long.TryStartAsync(inv, e => OnFilesEvent(op, e), startCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                var updated = false;
                lock (_gate)
                {
                    if (ReferenceEquals(_filesStartCts, startCts)) _filesStartCts = null;
                    if (ReferenceEquals(_filesOp, op))
                    {
                        _filesOp = null;
                        _state = _state with { Files = new FileListState { Phase = TaskPhase.Cancelled, Repo = repo, Message = "Stopped." } };
                        updated = true;
                    }
                }
                if (updated) RaiseChanged();
                return Refused(LlmFitMessages.Cancelled);
            }
            if (start.Started)
            {
                bool cancelNow;
                lock (_gate)
                {
                    _files = start.Command;
                    cancelNow = startCts.IsCancellationRequested;
                    if (ReferenceEquals(_filesStartCts, startCts)) _filesStartCts = null;
                }
                if (cancelNow) start.Command!.Cancel();
            }
            else
            {
                var updated = false;
                lock (_gate)
                {
                    if (ReferenceEquals(_filesStartCts, startCts)) _filesStartCts = null;
                    if (ReferenceEquals(_filesOp, op))
                    {
                        _filesOp = null;
                        _state = _state with { Files = new FileListState { Phase = TaskPhase.Idle, Repo = repo }, DownloadNotice = start.Reason };
                        updated = true;
                    }
                }
                if (updated) RaiseChanged();
            }
            return start;
        }
        finally
        {
            lock (_gate) if (ReferenceEquals(_filesStartCts, startCts)) _filesStartCts = null;
            startCts.Dispose();
            EndStart();
        }
    }

    private void OnFilesEvent(object op, LongCommandEvent e)
    {
        if (e is not EndedEvent { Outcome: var o }) return;
        var updated = false;
        lock (_gate)
        {
            if (!ReferenceEquals(_filesOp, op)) return;
            var f = _state.Files;
            FileListState next;
            switch (o.State)
            {
                case LongCommandState.Cancelled:
                    next = f with { Phase = TaskPhase.Cancelled, Message = "Stopped." };
                    break;
                case LongCommandState.Failed:
                    next = f with { Phase = TaskPhase.Failed, Message = o.Message, ErrorLines = ErrorLinesOf(o) };
                    break;
                default:
                    try
                    {
                        var (resolvedRepo, rows) = GgufFileList.Parse(o.StdoutLines);
                        var repo = string.IsNullOrWhiteSpace(resolvedRepo) ? f.Repo : resolvedRepo;
                        next = f with { Phase = TaskPhase.Done, Repo = repo, Rows = rows };
                    }
                    catch (LlmFitFormatException ex)
                    {
                        next = f with { Phase = TaskPhase.Failed, Message = LlmFitMessages.BadOutput(ex.Message), ErrorLines = TrimBlank(o.StdoutLines) };
                    }
                    break;
            }
            _state = _state with { Files = next };
            updated = true;
        }
        if (updated) RaiseChanged();
    }

    // ---------------- download ----------------

    /// <summary>One download: what was asked for, and what is known about it before llmfit fetches the file.</summary>
    private sealed class DownloadRun(DownloadRequest request, IReadOnlySet<string> answers)
    {
        public DownloadRequest Request => request;
        public IReadOnlySet<string> Answers => answers;
        public SavedModelsHold Saved { get; } = new();
        /// <summary>llmfit's lines until it starts to download. Only for the task that delivers them.</summary>
        public List<string> Lines { get; } = [];
        public DownloadPlan? Plan;
        /// <summary>Why the app stopped it. Under the session's lock, like <see cref="Cancelled"/>.</summary>
        public DownloadQuestion? Question;
        public bool Cancelled;
    }

    /// <summary>Starts <c>download</c>, waiting (without blocking) for the engine's version check. Refused with a
    /// reason when another long task runs, there is no network or the engine is missing. It can end in a
    /// <see cref="DownloadState.Question"/>: answer it with <see cref="AnswerDownloadAsync"/>. A new download is a No.</summary>
    public Task<LongStart> StartDownloadAsync(DownloadRequest r, CancellationToken ct = default) =>
        StartDownloadAsync(r, DownloadQuestion.None, ct);

    /// <summary>Yes starts the same download again, No leaves everything as it was. Does nothing when the question is
    /// no longer the one on the page.</summary>
    public async Task AnswerDownloadAsync(DownloadQuestion question, bool yes)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_state.Download.Question, question)) return;
            _state = _state with { Download = yes ? _state.Download with { Question = null } : AnsweredNo(_state.Download) };
        }
        RaiseChanged();
        if (yes && question.Request is { } request) await StartDownloadAsync(request, question.Answers, CancellationToken.None).ConfigureAwait(false);
    }

    private async Task<LongStart> StartDownloadAsync(DownloadRequest r, IReadOnlySet<string> answers, CancellationToken ct)
    {
        var model = r.Model.Trim();
        if (model.Length == 0) return RefuseDownload("Type a model or repository first.");
        if (FolderProblem() is { } problem) return RefuseDownload(problem);
        var dir = ModelFiles.CleanPath(r.OutputDir) is { Length: > 0 } typed ? typed : null;
        if (dir is not null && !Path.IsPathFullyQualified(dir)) return RefuseDownload(ModelFiles.FullSaveFolder);
        if (!_network.IsAvailable) return RefuseDownload(NoNetwork);
        if (_host.Long.BusyKind is { } busyKind) return RefuseDownload(LlmFitMessages.Busy(LongCommandRunner.CommandWord(busyKind)));
        if (!BeginStart()) return RefuseDownload(BusyReason());
        var op = new DownloadRun(r, answers);
        var startCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var handedOver = false;
        try
        {
            var quant = string.IsNullOrWhiteSpace(r.Quant) ? null : r.Quant.Trim();
            var inv = WithModelsDir(LlmFitCommands.Download(new DownloadOptions { Model = model, Quant = quant, Budget = r.Budget, OutputDir = dir }), ModelsDir);
            var running = new DownloadState
            {
                Phase = TaskPhase.Running,
                Model = model,
                Quant = quant,
                Budget = r.Budget?.ToString(CultureInfo.InvariantCulture),
                OutputDir = dir,
            };
            lock (_gate)
            {
                _downloadOp = op;
                _downloadStartCts = startCts;
                _state = _state with { Download = running, DownloadNotice = null };
            }
            RaiseChanged();
            LongStart start;
            try
            {
                var folder = ModelFiles.OneSpelling(dir ?? ModelFiles.Folder(ModelsDir));
                var known = DownloadQuestion.KnownPlan(State.Files, model, quant, folder);
                var question = await _folders.RunAsync(() =>
                {
                    op.Saved.Take(folder, answers);
                    return known is null ? null : DownloadQuestion.For(known, r, answers, File.Exists);
                }, SaveNoAnswer, startCts.Token).ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
                if (question is not null)
                {
                    lock (_gate)
                    {
                        startCts.Token.ThrowIfCancellationRequested(); // Cancel came in this moment: it wins
                        if (ReferenceEquals(_downloadOp, op))
                            _state = _state with { Download = running with { Phase = TaskPhase.Idle, Question = question } };
                    }
                    RaiseChanged();
                    return Refused(question.Text);
                }
                start = await _host.Long.TryStartAsync(inv, e => OnDownloadEvent(op, e), startCts.Token).ConfigureAwait(false);
            }
            catch (FolderNoAnswerException ex)
            {
                start = Refused(ex.Message);
            }
            catch (OperationCanceledException)
            {
                var updated = false;
                lock (_gate)
                {
                    if (ReferenceEquals(_downloadStartCts, startCts)) _downloadStartCts = null;
                    if (ReferenceEquals(_downloadOp, op))
                    {
                        _downloadOp = null;
                        _state = _state with { Download = running with { Phase = TaskPhase.Cancelled, Message = "Download stopped." } };
                        updated = true;
                    }
                }
                if (updated) RaiseChanged();
                return Refused(LlmFitMessages.Cancelled);
            }
            if (start.Started)
            {
                handedOver = true;
                bool cancelNow;
                lock (_gate)
                {
                    _download = start.Command;
                    cancelNow = startCts.IsCancellationRequested || op.Question is not null;
                    if (ReferenceEquals(_downloadStartCts, startCts)) _downloadStartCts = null;
                }
                if (cancelNow) start.Command!.Cancel();
            }
            else
            {
                var updated = false;
                lock (_gate)
                {
                    if (ReferenceEquals(_downloadStartCts, startCts)) _downloadStartCts = null;
                    if (ReferenceEquals(_downloadOp, op))
                    {
                        _downloadOp = null;
                        _state = _state with { Download = running with { Phase = TaskPhase.Idle }, DownloadNotice = start.Reason };
                        updated = true;
                    }
                }
                if (updated) RaiseChanged();
            }
            return start;
        }
        finally
        {
            if (!handedOver) op.Saved.Dispose();
            lock (_gate) if (ReferenceEquals(_downloadStartCts, startCts)) _downloadStartCts = null;
            startCts.Dispose();
            EndStart();
        }
    }

    /// <summary>Cancels the download or the file list (including during the version check): kills llmfit's process tree.
    /// A question on the page is answered with No.</summary>
    public void CancelDownload()
    {
        LongCommand? d, f;
        var asked = false;
        lock (_gate)
        {
            if (_downloadOp is { } run) (run.Cancelled, run.Question) = (true, null); // Cancel wins over a question
            if (_state.Download.Question is not null)
            {
                _state = _state with { Download = AnsweredNo(_state.Download) };
                asked = true;
            }
            _downloadStartCts?.Cancel();
            _filesStartCts?.Cancel();
            d = _download;
            f = _files;
        }
        if (d is { IsRunning: true }) d.Cancel();
        if (f is { IsRunning: true }) f.Cancel();
        if (asked) RaiseChanged();
    }

    private static DownloadState AnsweredNo(DownloadState d) =>
        d with { Question = null, Phase = TaskPhase.Cancelled, Message = "Nothing was changed." };

    /// <summary>llmfit has said what it will download: stops it when that needs a question first.</summary>
    private void LookAtPlan(DownloadRun run, DownloadPlan plan)
    {
        run.Plan = plan = plan with { Folder = ModelFiles.OneSpelling(plan.Folder) };
        var question = DownloadQuestion.For(plan, run.Request, run.Answers, run.Saved.WasThere);
        LongCommand? running = null;
        if (question is not null)
        {
            lock (_gate)
            {
                if (run.Cancelled || !ReferenceEquals(_downloadOp, run)) return;
                run.Question = question;
                running = _download; // still the one before when the start has not returned: it then sees the question
            }
            running?.Cancel();
        }
        else run.Saved.Dispose();
    }

    /// <summary>True when the download ended because of a question, which is then on the page.</summary>
    private bool EndedWithQuestion(DownloadRun run, LongCommandOutcome o)
    {
        DownloadQuestion? question;
        lock (_gate) question = run.Question;
        // Done: it was faster than the stop, and it did no harm, because the old files were held.
        if (question is null || o.State == LongCommandState.Done) return false;
        run.Saved.RemoveBegun(run.Plan!);
        lock (_gate)
        {
            if (run.Question is null || !ReferenceEquals(_downloadOp, run)) return false;
            _state = _state with
            {
                Download = _state.Download with { Phase = TaskPhase.Idle, Question = question, PercentText = null, Percent = null, Status = null },
            };
        }
        RaiseChanged();
        return true;
    }

    private void OnDownloadEvent(DownloadRun op, LongCommandEvent e)
    {
        if (op.Plan is null && e is OutputLineEvent { FromStderr: false, Text: var said } && !DownloadText.IsProgressLine(said))
        {
            op.Lines.Add(said);
            if (said.StartsWith("Downloading ", StringComparison.Ordinal) && DownloadText.Plan(op.Lines) is { } plan) LookAtPlan(op, plan);
        }
        if (e is EndedEvent { Outcome: var end })
        {
            op.Saved.Dispose();
            if (EndedWithQuestion(op, end)) return;
        }
        var updated = false;
        DownloadState? stopped = null;
        // Before the page hears of the end, so that whoever looks again then asks llmfit again.
        if (e is EndedEvent { Outcome.State: LongCommandState.Done }) InstalledRevision.Advance();
        lock (_gate)
        {
            if (!ReferenceEquals(_downloadOp, op)) return;
            if (op.Question is not null && e is not EndedEvent) return; // it is being stopped
            switch (e)
            {
                case ProgressEvent { Progress: var p }:
                    _state = _state with { Download = _state.Download with { PercentText = p.PercentText, Percent = p.Percent, Status = p.Status } };
                    updated = true;
                    break;
                case OutputLineEvent { FromStderr: false, Text: var t } when !DownloadText.IsProgressLine(t) && !IsHomebrewHint(t):
                    var log = Append(_state.Download.Log, t);
                    var chosen = t.TrimStart().StartsWith("Using first result: ", StringComparison.Ordinal)
                        ? DownloadText.ChosenRepo([t]) : _state.Download.ChosenRepo;
                    _state = _state with { Download = _state.Download with { Log = log, ChosenRepo = chosen } };
                    updated = true;
                    break;
                case EndedEvent { Outcome: var o }:
                    _state = _state with { Download = Finish(_state.Download, o) };
                    updated = true;
                    if (o.State == LongCommandState.Cancelled) stopped = _state.Download;
                    break;
            }
        }
        if (updated) RaiseChanged();
        if (stopped is not null) _ = NameUnfinishedFileAsync(stopped);
    }

    /// <summary>After Cancel: says that the file llmfit had begun stays, when it is really there.</summary>
    private async Task NameUnfinishedFileAsync(DownloadState stopped)
    {
        if (DownloadText.Plan(stopped.Log) is not { } plan) return;
        try
        {
            var name = await _listFolders.RunAsync(
                () => plan.Files.Select(file => file + DownloadText.Unfinished).FirstOrDefault(file => File.Exists(Path.Combine(plan.Folder, file))),
                ModelsNoAnswer).ConfigureAwait(false);
            if (name is null) return;
            Update(s => !ReferenceEquals(s.Download, stopped) ? s : s with
            {
                Download = stopped with { Message = $"{stopped.Message} The unfinished file {name} stays in {plan.Folder}." },
            });
        }
        catch (FolderNoAnswerException) { }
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
                    Message = "Download stopped.",
                    ErrorLines = errors,
                };
            case LongCommandState.Failed:
                return d with { Phase = TaskPhase.Failed, Message = o.Message, ErrorLines = errors };
            default:
                var saved = DownloadText.ParseSaved(o.StdoutLines);
                if (saved is null && o.SavedTo is null)
                    return d with
                    {
                        Phase = TaskPhase.Failed,
                        Message = LlmFitMessages.BadOutput("llmfit ended without its \"Saved to\" line"),
                        ErrorLines = errors,
                    };
                var savedTo = saved?.SavedTo ?? o.SavedTo!;
                var savedLine = saved?.SavedLine ?? ("Saved to: " + savedTo);
                var isSharded = saved?.IsSharded ?? false;
                return d with
                {
                    Phase = TaskPhase.Done,
                    SavedTo = savedTo,
                    SavedLine = savedLine,
                    IsSharded = isSharded,
                    // Without llmfit's line it could be a folder, and a helper file cannot run.
                    RunTarget = ModelFiles.IsHelper(Path.GetFileName(saved?.RunTarget)) ? null : saved?.RunTarget,
                    ErrorLines = errors,
                };
        }
    }

    // ---------------- run --server ----------------

    /// <summary>Starts <c>run &lt;model&gt; --server [--port N]</c> in the background, waiting (without blocking) for
    /// the engine's version check. Stop kills the whole tree (llmfit and llama-server).</summary>
    public async Task<LongStart> StartServerAsync(RunRequest r, CancellationToken ct = default)
    {
        var model = r.Model.Trim();
        if (model.Length == 0) return RefuseServer(NoModelTyped);
        if (FolderProblem() is { } problem) return RefuseServer(problem);
        if (_host.Long.BusyKind is { } busyKind) return RefuseServer(LlmFitMessages.Busy(LongCommandRunner.CommandWord(busyKind)));
        if (!BeginStart()) return RefuseServer(BusyReason());
        var op = new object();
        var startCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var folder = ModelsDir;
        var handedOver = false;
        try
        {
            // Before the name is looked up, so that Stop works from the first moment.
            lock (_gate)
            {
                _serverOp = op;
                _serverStartCts = startCts;
                _state = _state with
                {
                    Server = new ServerState { Phase = ServerPhase.Starting, FindingModel = true, Model = model },
                    ServerNotice = null,
                    Chat = new ChatState(), // a chat and the server never run together: what it said is over
                };
            }
            RaiseChanged();
            LongStart start;
            try
            {
                if (await FindModelAsync(model, folder, startCts.Token).ConfigureAwait(ConfigureAwaitOptions.ForceYielding) is { } file)
                {
                    Update(s => s with { Server = s.Server with { FindingModel = false } });
                    var inv = (r with { Model = file }).ToInvocation(server: true, folder);
                    start = await _host.Long.TryStartAsync(inv, e => OnServerEvent(op, e), startCts.Token).ConfigureAwait(false);
                }
                else start = Refused(SeveralFiles);
            }
            catch (FolderNoAnswerException ex)
            {
                start = Refused(ex.Message);
            }
            catch (OperationCanceledException)
            {
                var updated = false;
                lock (_gate)
                {
                    if (ReferenceEquals(_serverStartCts, startCts)) _serverStartCts = null;
                    if (ReferenceEquals(_serverOp, op))
                    {
                        _serverOp = null;
                        _state = _state with
                        {
                            Server = new ServerState
                            {
                                Phase = ServerPhase.Stopped,
                                Model = model,
                                Message = "Stopped before llama-server started.",
                            },
                        };
                        updated = true;
                    }
                }
                if (updated) RaiseChanged();
                return Refused(LlmFitMessages.Cancelled);
            }
            if (start.Started)
            {
                handedOver = true;
                bool cancelNow;
                lock (_gate)
                {
                    _server = start.Command;
                    cancelNow = startCts.IsCancellationRequested;
                    if (ReferenceEquals(_serverStartCts, startCts)) _serverStartCts = null;
                }
                if (cancelNow) start.Command!.Cancel();
            }
            else
            {
                var updated = false;
                lock (_gate)
                {
                    if (ReferenceEquals(_serverStartCts, startCts)) _serverStartCts = null;
                    if (ReferenceEquals(_serverOp, op))
                    {
                        _serverOp = null;
                        _state = _state with { Server = new ServerState { Model = model }, ServerNotice = start.Reason };
                        updated = true;
                    }
                }
                if (updated) RaiseChanged();
            }
            return start;
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(_serverStartCts, startCts)) _serverStartCts = null;
                if (!handedOver && ReferenceEquals(_serverOp, op))
                {
                    // Only after an error nobody expected: never leave the page on "starting".
                    _serverOp = null;
                    _state = _state with { Server = new ServerState { Model = model } };
                }
            }
            startCts.Dispose();
            EndStart();
        }
    }

    /// <summary>Stops the server (including while its file is looked up and during the version check): kills llmfit and
    /// llama-server.</summary>
    public void StopServer()
    {
        LongCommand? c;
        lock (_gate)
        {
            _ = _serverStartCts?.CancelAsync(); // what waits for it goes on elsewhere, not in here under the lock
            c = _server;
        }
        if (c is { IsRunning: true }) c.Stop();
    }

    private void OnServerEvent(object op, LongCommandEvent e)
    {
        var updated = false;
        lock (_gate)
        {
            if (!ReferenceEquals(_serverOp, op)) return;
            switch (e)
            {
                case RunStartedEvent { Info: var i }:
                    var listening = !string.IsNullOrWhiteSpace(i.ListeningLine);
                    _state = _state with
                    {
                        Server = _state.Server with
                        {
                            Phase = listening && _state.Server.Phase == ServerPhase.Starting ? ServerPhase.Running : _state.Server.Phase,
                            Port = i.Port ?? _state.Server.Port,
                            StartLine = i.StartLine ?? _state.Server.StartLine,
                            ListeningLine = i.ListeningLine ?? _state.Server.ListeningLine,
                        },
                    };
                    updated = true;
                    break;
                case OutputLineEvent { Text: var t } when !IsHomebrewHint(t):
                    _state = _state with { Server = _state.Server with { Log = Append(_state.Server.Log, t) } };
                    updated = true;
                    break;
                case EndedEvent { Outcome: var o }:
                    _state = _state with
                    {
                        Server = _state.Server with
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
                    };
                    updated = true;
                    break;
            }
        }
        if (updated) RaiseChanged();
    }

    // ---------------- chat in a terminal ----------------

    /// <summary>Opens a contained console window running llama.cpp's own chat (<see cref="ChatTerminal"/>), backed
    /// by the shared version gate, the one-long-task slot, and a kill-on-close Job Object with a Stop handle.</summary>
    public async Task<ChatStart> OpenChatAsync(RunRequest r, CancellationToken ct = default)
    {
        var model = r.Model.Trim();
        if (model.Length == 0) return RefuseChat(model, NoModelTyped);
        if (FolderProblem() is { } problem) return RefuseChat(model, problem);
        if (_host.Long.BusyKind is { } busyKind) return RefuseChat(model, LlmFitMessages.Busy(LongCommandRunner.CommandWord(busyKind)));
        if (!BeginStart()) return RefuseChat(model, BusyReason());
        var startCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var folder = ModelsDir;
        IDisposable? hold = null;
        var handedOver = false;
        try
        {
            lock (_gate) _chatStartCts = startCts; // first, so that a Stop or an app close right after the hold is not lost
            // Reserve the shared slot before the async version check so app close sees the pending chat immediately.
            hold = _host.Long.TryHold(LlmFitCommandKind.Run, StopChat, out var busyWhy);
            if (hold is null)
            {
                var why = busyWhy ?? LlmFitMessages.Busy("another task");
                FinishChatRefused(model, why, startCts);
                return new ChatStart(false, why);
            }

            lock (_gate)
            {
                _state = _state with
                {
                    Chat = new ChatState { Model = model, Opened = false, Running = true, Message = "Starting terminal chat..." },
                    ServerNotice = null,
                };
            }
            RaiseChanged();

            EngineStatus status;
            try
            {
                status = await _host.CheckEngineAsync(startCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                FinishChatCancelled(model, startCts);
                return new ChatStart(false, LlmFitMessages.Cancelled);
            }
            if (!status.IsReady)
            {
                FinishChatRefused(model, status.Message, startCts);
                return new ChatStart(false, status.Message);
            }

            System.Diagnostics.ProcessStartInfo? startInfo;
            string? buildWhy;
            bool withoutLlamaCli;
            try
            {
                if (await FindModelAsync(model, folder, startCts.Token).ConfigureAwait(ConfigureAwaitOptions.ForceYielding) is not { } file)
                {
                    FinishChatRefused(model, SeveralFiles, startCts);
                    return new ChatStart(false, SeveralFiles);
                }
                // Looks at the model file and for llama-cli in every folder on PATH, the user's llama.cpp folder first.
                var defaults = _host.Defaults;
                var singleProgram = KnownRunTools() == true; // llmfit tried it: other tools have a llama.exe too
                (startInfo, buildWhy, withoutLlamaCli) = await _chatFolders.RunAsync(
                    () =>
                    {
                        var start = ChatTerminal.Build(status.ExePath, defaults, r with { Model = file }, folder, singleProgram, out var why);
                        return (start, why, start is not null && ChatTerminal.ChatProgram(start.Environment["PATH"], singleProgram) is null);
                    },
                    ChatNoAnswer, startCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                FinishChatCancelled(model, startCts);
                return new ChatStart(false, LlmFitMessages.Cancelled);
            }
            catch (FolderNoAnswerException ex)
            {
                FinishChatRefused(model, ex.Message, startCts);
                return new ChatStart(false, ex.Message);
            }
            if (_host.Long.IsClosing)
            {
                FinishChatRefused(model, LlmFitMessages.Closing, startCts);
                return new ChatStart(false, LlmFitMessages.Closing);
            }
            if (startInfo is null)
            {
                var why = buildWhy ?? "Chat could not start.";
                FinishChatRefused(model, why, startCts);
                return new ChatStart(false, why);
            }

            if (startCts.IsCancellationRequested)
            {
                FinishChatCancelled(model, startCts);
                return new ChatStart(false, LlmFitMessages.Cancelled);
            }

            var term = _terminal.TryOpen(startInfo, out var openWhy);
            if (term is null)
            {
                var why = openWhy ?? "Windows did not open the terminal window.";
                FinishChatRefused(model, why, startCts);
                return new ChatStart(false, why);
            }

            bool cancelNow;
            lock (_gate)
            {
                _chatSession = term;
                _chatHold = hold;
                cancelNow = startCts.IsCancellationRequested || _host.Long.IsClosing;
                if (ReferenceEquals(_chatStartCts, startCts)) _chatStartCts = null;
                if (!cancelNow)
                {
                    _state = _state with
                    {
                        Chat = new ChatState
                        {
                            Model = model,
                            Opened = true,
                            Running = true,
                            WithoutLlamaCli = withoutLlamaCli,
                            Message = "A terminal window opened with llmfit's chat. Close that window or press Stop chat to end it.",
                        },
                    };
                }
            }
            handedOver = true;
            _ = WatchChatAsync(term, hold, model);
            if (cancelNow)
            {
                StopChat();
                return new ChatStart(false, _host.Long.IsClosing ? LlmFitMessages.Closing : LlmFitMessages.Cancelled);
            }
            RaiseChanged();
            return new ChatStart(true, null);
        }
        finally
        {
            lock (_gate)
            {
                // Every expected end has taken it out already, so this is an error: never leave the page on "starting".
                if (!handedOver && ReferenceEquals(_chatStartCts, startCts))
                    _state = _state with { Chat = new ChatState { Model = model, Message = "Chat did not start." } };
                if (ReferenceEquals(_chatStartCts, startCts)) _chatStartCts = null;
            }
            if (!handedOver) hold?.Dispose();
            startCts.Dispose();
            EndStart();
        }
    }

    /// <summary>Stops the running interactive terminal chat (or cancels it while it starts).</summary>
    public void StopChat()
    {
        ITerminalSession? session;
        lock (_gate)
        {
            _ = _chatStartCts?.CancelAsync(); // as in StopServer
            session = _chatSession;
        }
        session?.Stop();
    }

    private async Task WatchChatAsync(ITerminalSession term, IDisposable hold, string model)
    {
        try
        {
            await term.Exited.ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
        finally
        {
            var consoleStillOpen = term is ConsoleTerminalLauncher.ConsoleTerminalSession { HasConsoleExited: false };
            var updated = false;
            lock (_gate)
            {
                if (ReferenceEquals(_chatSession, term))
                {
                    _chatSession = null;
                    _chatHold = null;
                    _state = _state with
                    {
                        Chat = new ChatState
                        {
                            Model = model,
                            Opened = _state.Chat.Opened,
                            Running = false,
                            WithoutLlamaCli = _state.Chat.WithoutLlamaCli,
                            Message = consoleStillOpen
                                ? "Terminal chat ended. The terminal window stays open so you can read its output."
                                : term.ClosedAtOnce ? ChatClosedAtOnce : "Terminal chat ended.",
                        },
                    };
                    updated = true;
                }
            }
            hold.Dispose();
            // Keep an open cmd /k window alive so llmfit's output stays readable; its own exit watcher cleans up when closed.
            if (!consoleStillOpen) term.Dispose();
            if (updated) RaiseChanged();
        }
    }

    private ChatStart RefuseChat(string model, string? reason)
    {
        var why = reason ?? "Chat did not start.";
        Update(s => s.ServerRunning || s.ChatRunning ? s : s with
        {
            Chat = new ChatState { Model = model, Opened = false, Running = false, Message = why },
            ServerNotice = why,
        });
        return new ChatStart(false, why);
    }

    private void FinishChatRefused(string model, string reason, CancellationTokenSource startCts)
    {
        lock (_gate)
        {
            if (ReferenceEquals(_chatStartCts, startCts)) _chatStartCts = null;
            _state = _state with
            {
                Chat = new ChatState { Model = model, Opened = false, Running = false, Message = reason },
                ServerNotice = reason,
            };
        }
        RaiseChanged();
    }

    private void FinishChatCancelled(string model, CancellationTokenSource startCts)
    {
        lock (_gate)
        {
            if (ReferenceEquals(_chatStartCts, startCts)) _chatStartCts = null;
            _state = _state with
            {
                Chat = new ChatState { Model = model, Opened = false, Running = false, Message = "Terminal chat stopped." },
            };
        }
        RaiseChanged();
    }

    // ---------------- helpers ----------------

    /// <summary>Shown while this page waits for llmfit to start (the engine check can take a moment).</summary>
    public const string StartingMessage = "Starting llmfit...";

    /// <summary>Why a run was refused: the Model file box is empty.</summary>
    public const string NoModelTyped = "Type a model file name or path first.";

    /// <summary>Why a run was refused: the page then opens the list of the files that fit.</summary>
    public const string SeveralFiles = "Several of your model files fit this name. Choose one in Model file.";

    private string? FolderProblem() =>
        ModelsDir is { } folder && !Path.IsPathFullyQualified(folder) ? ModelFiles.FullFolder : null;

    /// <summary>The models folder gave no answer, so nothing is known about the typed name and nothing starts.</summary>
    public const string ModelsNoAnswer =
        "The models folder does not answer in time. Check the connection, or type the full path of the file.";

    /// <summary>The chat's window closed by itself at once. cmd.exe does that where a policy forbids it.</summary>
    public const string ChatClosedAtOnce =
        "Terminal chat ended: its window closed at once. This can happen when your company blocks the command prompt on this PC.";

    /// <summary>The folder a download goes to gave no answer, so nothing is known about the files in it.</summary>
    public const string SaveNoAnswer = "The folder for the download does not answer in time. Check the connection to it.";

    /// <summary>The same for what Chat looks for after that.</summary>
    public const string ChatNoAnswer =
        "Windows got no answer about the model file or llama.cpp. Check the connection to their folders and start again.";

    /// <summary><see cref="ModelFiles.Resolve"/> away from the UI thread: the models folder can be on a drive that does
    /// not answer. A full path needs no look, so it works also while earlier looks hang. Await it with ForceYielding: the
    /// rest of the start (starting a program) must leave the window's thread also when the answer is there at once.</summary>
    private Task<string?> FindModelAsync(string text, string? folder, CancellationToken ct) =>
        ModelFiles.FullPath(text) is { } path
            ? Task.FromResult<string?>(path)
            : _folders.RunAsync(() => ModelFiles.Resolve(text, folder), ModelsNoAnswer, ct);

    /// <summary>The model files for the list on the page, or why nothing is known about them. With looks of its own, so
    /// that opening the page again and again does not use up those of Start server.</summary>
    public async Task<(IReadOnlyList<ModelFile> Files, string? Problem)> ListModelsAsync(CancellationToken ct = default)
    {
        var folder = ModelsDir;
        try
        {
            return await _listFolders.RunAsync(() =>
            {
                var files = ModelFiles.List(folder, out var answered);
                return (files, answered ? null : ModelsNoAnswer);
            }, ModelsNoAnswer, ct).ConfigureAwait(false);
        }
        catch (FolderNoAnswerException ex)
        {
            return ([], ex.Message);
        }
    }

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

    private LongStart RefuseDownload(string? reason)
    {
        var why = reason ?? "llmfit did not start.";
        Update(s => s.DownloadRunning ? s : s with { DownloadNotice = why }); // a second click says nothing about the first
        return new LongStart(false, null, why);
    }

    private LongStart RefuseServer(string? reason)
    {
        var why = reason ?? "llmfit did not start.";
        Update(s => s.ServerRunning || s.ChatRunning ? s : WithServerNotice(s, why)); // as in RefuseDownload
        return new LongStart(false, null, why);
    }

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

    /// <summary>llmfit's line for installing llama.cpp with Homebrew, which Windows does not have. The page leaves it
    /// out and shows the winget command instead.</summary>
    private static bool IsHomebrewHint(string line) => line.Contains("brew install llama.cpp", StringComparison.Ordinal);

    /// <summary>What a page shows as llmfit's own words: its stderr lines, blank edges trimmed. Of more than 60 (a long
    /// list of files) the first lines stay, because they name the error, and the last ones. When stderr is empty, the
    /// last stdout lines.</summary>
    public static IReadOnlyList<string> ErrorLinesOf(LongCommandOutcome o)
    {
        var err = TrimBlank(o.StderrLines.Where(l => !IsHomebrewHint(l)).ToList());
        if (err.Count > 0) return err.Count > 60 ? [.. err.Take(4), "...", .. err.TakeLast(55)] : err;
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

    internal static IReadOnlyList<string> Append(IReadOnlyList<string> lines, string line, int keepChars = KeepLogChars)
    {
        var next = new List<string>(lines.Count + 1);
        next.AddRange(lines.Count >= KeepLogLines ? lines.Skip(lines.Count - KeepLogLines + 1) : lines);
        next.Add(line);
        long chars = 0;
        foreach (var l in next) chars += l.Length;
        while (chars > keepChars && next.Count > 1)
        {
            chars -= next[0].Length;
            next.RemoveAt(0);
        }
        return next;
    }

    private const string NoNetwork = "Windows reports no network connection, and llmfit needs one to reach Hugging Face.";

    internal static string Word(LlmFitCommandKind k) => k switch
    {
        LlmFitCommandKind.Download => "download",
        LlmFitCommandKind.Run => "running model",
        LlmFitCommandKind.Bench => "benchmark",
        LlmFitCommandKind.Update => "catalogue update",
        LlmFitCommandKind.HfSearch => "Hugging Face search",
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
