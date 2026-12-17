using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Core.ViewState.GetModels;

/// <summary>Where the hf-search part of the page stands.</summary>
public enum SearchPhase { Idle, Searching, Results, NoResults, NoNetwork, Failed }

/// <summary>Where a long task on the page stands (download, file list).</summary>
public enum TaskPhase { Idle, Running, Done, Failed, Cancelled }

/// <summary>Where the model started with <c>run --server</c> stands.</summary>
public enum ServerPhase
{
    Idle,
    /// <summary>llmfit started or printed its launch announcement; llama-server is not listening yet.</summary>
    Starting,
    /// <summary>llama-server emitted its listening line.</summary>
    Running,
    /// <summary>The user pressed Stop; the whole process tree was ended.</summary>
    Stopped,
    /// <summary>llama-server ended by itself with exit code 0.</summary>
    Ended,
    Failed,
}

/// <summary>hf-search: llmfit's GGUF search on Hugging Face.</summary>
public sealed record SearchState
{
    internal const string NoResultsMessage =
        "llmfit found no GGUF models for these words. It gives the same answer when Hugging Face cannot be reached or " +
        "reports an error. Check your internet connection and whether a firewall or proxy blocks llmfit.";

    public SearchPhase Phase { get; init; }
    public string Query { get; init; } = "";
    /// <summary>The <c>--limit</c> passed, or null for llmfit's default (10).</summary>
    public int? Limit { get; init; }
    /// <summary>The exact <c>--limit</c> text when it exceeds <see cref="int.MaxValue"/> or was typed explicitly.</summary>
    public string? LimitText { get; init; }
    public IReadOnlyList<HfSearchRow> Rows { get; init; } = [];
    /// <summary>The explanation for an empty search or the error sentence.</summary>
    public string? Message { get; init; }
}

/// <summary><c>download &lt;repo&gt; --list</c>: the GGUF files in one repo.</summary>
public sealed record FileListState
{
    public TaskPhase Phase { get; init; }
    public string Repo { get; init; } = "";
    public IReadOnlyList<GgufFileRow> Rows { get; init; } = [];
    public string? Message { get; init; }
    /// <summary>What llmfit printed on stderr when it failed, line by line.</summary>
    public IReadOnlyList<string> ErrorLines { get; init; } = [];

    /// <summary>The repository when llmfit failed because it found no GGUF file in it, else null.</summary>
    public string? RepositoryWithoutGguf => Phase == TaskPhase.Failed ? GgufSearch.RepositoryWithoutGguf(ErrorLines) : null;
}

/// <summary>A download started with <c>download</c>.</summary>
public sealed record DownloadState
{
    public TaskPhase Phase { get; init; }
    public string Model { get; init; } = "";
    public string? Quant { get; init; }
    public string? Budget { get; init; }
    public string? OutputDir { get; init; }
    /// <summary>llmfit's percent as printed ("12.4"), or null before the first progress line.</summary>
    public string? PercentText { get; init; }
    /// <summary>The same as a number, for the progress bar only.</summary>
    public double? Percent { get; init; }
    /// <summary>llmfit's status text after the percent ("Downloading 0.1/0.4 GB").</summary>
    public string? Status { get; init; }
    /// <summary>A question that waits for its answer. The download was stopped for it (<see cref="TaskPhase.Idle"/>).</summary>
    public DownloadQuestion? Question { get; init; }
    /// <summary>The repo llmfit chose when it searched for the name ("Using first result: ...").</summary>
    public string? ChosenRepo { get; init; }
    /// <summary>Every stdout line except the progress redraws, as llmfit printed them.</summary>
    public IReadOnlyList<string> Log { get; init; } = [];
    /// <summary>The path in llmfit's "Saved to:" or "Saved N shards to:" line.</summary>
    public string? SavedTo { get; init; }
    /// <summary>llmfit's exact save line ("Saved to: FILE" or "Saved N shards to: DIR").</summary>
    public string? SavedLine { get; init; }
    /// <summary>True when llmfit saved a multi-part sharded model into a directory.</summary>
    public bool IsSharded { get; init; }
    /// <summary>The single GGUF file or primary shard safe to prefill into Run, or null.</summary>
    public string? RunTarget { get; init; }
    public string? Message { get; init; }
    /// <summary>What llmfit printed on stderr, line by line (its own error text).</summary>
    public IReadOnlyList<string> ErrorLines { get; init; } = [];

    /// <summary>The repository when llmfit failed because it found no GGUF file in it, else null.</summary>
    public string? RepositoryWithoutGguf => Phase == TaskPhase.Failed ? GgufSearch.RepositoryWithoutGguf(ErrorLines) : null;
}

/// <summary>A model started with <c>run --server</c>.</summary>
public sealed record ServerState
{
    public ServerPhase Phase { get; init; }
    /// <summary>True in the first part of Starting, while the file of the typed name is looked up. llmfit does not run yet.</summary>
    public bool FindingModel { get; init; }
    public string Model { get; init; } = "";
    /// <summary>The port llmfit printed in its start line.</summary>
    public string? Port { get; init; }
    /// <summary>llmfit's start line, exactly.</summary>
    public string? StartLine { get; init; }
    /// <summary>llama-server's own "listening on" line, exactly, once it printed one.</summary>
    public string? ListeningLine { get; init; }
    /// <summary>The last lines llmfit and llama-server printed.</summary>
    public IReadOnlyList<string> Log { get; init; } = [];
    public string? Message { get; init; }
    public IReadOnlyList<string> ErrorLines { get; init; } = [];
    public int? ExitCode { get; init; }

    /// <summary>llmfit did not find llama-server. (Its line about llama-cli appears only in the chat's own window.)</summary>
    public bool LlamaCppMissing => Phase == ServerPhase.Failed
        && ErrorLines.Contains("llama-server not found in PATH.");
}

/// <summary>The last "Chat in a terminal" request.</summary>
public sealed record ChatState
{
    public string? Model { get; init; }
    /// <summary>True when the terminal window was opened.</summary>
    public bool Opened { get; init; }
    /// <summary>True while the terminal chat window is starting or open (its Stop button is on).</summary>
    public bool Running { get; init; }
    /// <summary>No llama-cli was found for the window, so llmfit says in it what is missing: the model file first.</summary>
    public bool WithoutLlamaCli { get; init; }
    public string? Message { get; init; }
}

/// <summary>Everything the Get models page shows. Built by <see cref="GetModelsSession"/> (live) or from a UI walk
/// state file (<see cref="GetModelsStateData"/>).</summary>
public sealed record GetModelsViewState
{
    public SearchState Search { get; init; } = new();
    public FileListState Files { get; init; } = new();
    public DownloadState Download { get; init; } = new();
    public ServerState Server { get; init; } = new();
    public ChatState Chat { get; init; } = new();

    /// <summary>llmfit found both local llama.cpp executables. Null means no provider result was available.</summary>
    public bool? LlamaCppRunToolsAvailable { get; init; }

    /// <summary>Why the llama.cpp folder saved in Settings is not used now, or null. Shown where the page explains that
    /// llama.cpp is missing.</summary>
    public string? LlamaCppFolderProblem { get; init; }

    /// <summary>The <c>LLMFIT_MODELS_DIR</c> folder passed to download and run, or null for llmfit's own default.</summary>
    public string? ModelsDir { get; init; }

    /// <summary>Why the start buttons are off: another long task runs. Null when they may be used.</summary>
    public string? Busy { get; init; }

    /// <summary>False when Windows reports no network connection.</summary>
    public bool NetworkAvailable { get; init; } = true;

    /// <summary>Start refusal or option error for Download / List files, kept in state so queued renders never hide it.</summary>
    public string? DownloadNotice { get; init; }

    /// <summary>Start refusal or option error for Run (server or chat), kept in state so queued renders never hide it.</summary>
    public string? ServerNotice { get; init; }

    /// <summary>True while this page's download or file list runs (its Cancel is on).</summary>
    public bool DownloadRunning => Download.Phase == TaskPhase.Running || Files.Phase == TaskPhase.Running;

    /// <summary>True while the server runs or starts (its Stop is on).</summary>
    public bool ServerRunning => Server.Phase is ServerPhase.Starting or ServerPhase.Running;

    /// <summary>True while a benchmark runs, which may use the server on this page.</summary>
    public bool BenchmarkRunning { get; init; }

    /// <summary>Show how to install llama.cpp: only when it is known to be missing, and never beside a server that
    /// starts or runs.</summary>
    public bool ShowRunSetup => !ServerRunning
        && (LlamaCppRunToolsAvailable == false || (Server.LlamaCppMissing && LlamaCppRunToolsAvailable is null));

    /// <summary>Shown first when a start cannot work without llama.cpp. How to set it up stands above the buttons.</summary>
    internal const string NeedsLlamaCpp = "This needs llama.cpp on this PC. Set it up as described above";

    /// <summary>True when llama.cpp is known to be missing and the page shows how to set it up.</summary>
    private bool SetupStandsAbove => ShowRunSetup && LlamaCppRunToolsAvailable == false;

    /// <summary><see cref="ServerNotice"/> as the page shows it.</summary>
    public string? ServerNoticeText => LlamaCppFirst(ServerNotice);

    /// <summary>The chat's message as the page shows it.</summary>
    public string? ChatText => SetupStandsAbove && Chat.WithoutLlamaCli
        ? NeedsLlamaCpp + ". " + Chat.Message
        : LlamaCppFirst(Chat.Message);

    /// <summary>The line under the buttons: <see cref="ChatText"/>, except when the message bar gives the same reason.</summary>
    public string? ChatLine => Chat.Message == ServerNotice ? null : ChatText;

    /// <summary>llmfit looks for the model file before it looks for llama-server, so it names only the file when both
    /// are missing.</summary>
    public bool ModelAndLlamaCppMissing => LlamaCppRunToolsAvailable == false && Server.Phase == ServerPhase.Failed
        && Server.ErrorLines is [var first, ..] && first.StartsWith("Model '", StringComparison.Ordinal) && first.EndsWith("' not found.", StringComparison.Ordinal);

    /// <summary>A complaint about the Model file box names llama.cpp first when that is known to be missing.</summary>
    private string? LlamaCppFirst(string? message) => !SetupStandsAbove ? message : message switch
    {
        GetModelsSession.NoModelTyped => NeedsLlamaCpp + ", then type a model file name or path.",
        GetModelsSession.SeveralFiles => NeedsLlamaCpp + ". " + message,
        _ => message,
    };

    /// <summary>True while the interactive terminal chat is starting or open (its Stop chat button is on).</summary>
    public bool ChatRunning => Chat.Running;
}
