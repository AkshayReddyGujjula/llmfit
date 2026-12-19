namespace LlmFitWindows.Core.Engine;

/// <summary>How one llmfit call ended. Only <see cref="Ok"/> carries a value.</summary>
public enum LlmFitStatus
{
    /// <summary>llmfit exited 0 and its output was read.</summary>
    Ok,

    /// <summary>There is no llmfit.exe at the engine path.</summary>
    EngineMissing,

    /// <summary>Windows would not start llmfit, or the app refused the arguments.</summary>
    StartFailed,

    /// <summary>llmfit did not finish within the timeout; its process tree was killed.</summary>
    Timeout,

    /// <summary>The caller cancelled; the process tree was killed.</summary>
    Cancelled,

    /// <summary>llmfit exited with a non-zero code. <see cref="LlmFitResult{T}.Message"/> carries llmfit's own error text.</summary>
    Failed,

    /// <summary>llmfit exited 0 but its output could not be read, or it printed too much and was stopped.</summary>
    BadOutput,
}

/// <summary>
/// The result of one llmfit call. Never thrown: pages switch on <see cref="Status"/> and show
/// <see cref="Message"/> when it is not Ok.
/// </summary>
public sealed record LlmFitResult<T>
{
    public required LlmFitStatus Status { get; init; }

    /// <summary>The parsed output. Set only when <see cref="Status"/> is Ok.</summary>
    public T? Value { get; init; }

    /// <summary>llmfit's exit code, when it exited by itself.</summary>
    public int? ExitCode { get; init; }

    /// <summary>A plain sentence for the user. Includes llmfit's own error text when there is one. Empty when Ok.</summary>
    public string Message { get; init; } = "";

    /// <summary>llmfit's error <c>kind</c> from its <c>{"error":{"kind","message"}}</c> document (for example
    /// <c>model_not_found</c>), when it printed one.</summary>
    public string? ErrorKind { get; init; }

    /// <summary>llmfit's own error message (from its JSON error document or stderr), unchanged.</summary>
    public string? EngineError { get; init; }

    /// <summary>The tail of llmfit's stderr (warnings appear here even on success).</summary>
    public string Stderr { get; init; } = "";

    /// <summary>The arguments that were run, for bug reports.</summary>
    public IReadOnlyList<string> Arguments { get; init; } = [];

    public TimeSpan Elapsed { get; init; }

    /// <summary>Technical detail for the log when llmfit's output could not be read (the serializer's own text, with
    /// its path and line and byte positions). Never shown to the user; <see cref="Message"/> is the plain sentence.</summary>
    public string? Detail { get; init; }

    public bool IsOk => Status == LlmFitStatus.Ok;
}
