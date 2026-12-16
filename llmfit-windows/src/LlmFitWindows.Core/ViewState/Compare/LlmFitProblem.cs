using System.Text.Json;
using LlmFitWindows.Core.Engine;

namespace LlmFitWindows.Core.ViewState.Compare;

/// <summary>Why a Compare or Plan section has no result to show.</summary>
public enum ProblemKind
{
    /// <summary>No llmfit.exe at the engine path.</summary>
    EngineMissing,
    /// <summary>llmfit would not start, or crashed (exit 101).</summary>
    EngineCrashed,
    /// <summary>llmfit exited 0 but its output could not be read.</summary>
    BadOutput,
    Timeout,
    Cancelled,
    /// <summary>llmfit found no model, or several, for a name (<c>model_not_found</c>, <c>invalid_selector</c>).</summary>
    NotFound,
    /// <summary>llmfit refused the options (exit 2, clap's usage error), for example a bad size or a conflict.</summary>
    InvalidOptions,
    /// <summary>llmfit reported another error (exit 1), shown with its own text.</summary>
    Error,
}

/// <summary>A section's error state: a title, a plain body that includes llmfit's own error text, and llmfit's
/// message unchanged when it printed one.</summary>
public sealed record LlmFitProblem
{
    public required ProblemKind Kind { get; init; }
    public required string Title { get; init; }
    public required string Body { get; init; }
    /// <summary>llmfit's own error text, unchanged, or null.</summary>
    public string? EngineText { get; init; }

    /// <summary>The Segoe glyph for the error state.</summary>
    public string Glyph => Kind switch
    {
        ProblemKind.EngineMissing => "",
        ProblemKind.EngineCrashed or ProblemKind.BadOutput => "",
        ProblemKind.NotFound => "",
        ProblemKind.Cancelled => "",
        _ => "",
    };

    /// <summary>The problem for a call that did not end Ok. <paramref name="what"/> names the command for titles
    /// ("Compare", "Plan").</summary>
    public static LlmFitProblem From<T>(LlmFitResult<T> r, string what)
    {
        var engineText = string.IsNullOrWhiteSpace(r.EngineError) ? LlmFitMessages.FirstLines(r.Stderr) : r.EngineError.Trim();
        return r.Status switch
        {
            LlmFitStatus.EngineMissing => new() { Kind = ProblemKind.EngineMissing, Title = "llmfit engine not found", Body = r.Message },
            LlmFitStatus.StartFailed => new() { Kind = ProblemKind.EngineCrashed, Title = "llmfit could not start", Body = r.Message, EngineText = engineText },
            LlmFitStatus.BadOutput => new() { Kind = ProblemKind.BadOutput, Title = "Could not read llmfit output", Body = r.Message },
            LlmFitStatus.Timeout => new() { Kind = ProblemKind.Timeout, Title = "llmfit timed out", Body = r.Message },
            LlmFitStatus.Cancelled => new() { Kind = ProblemKind.Cancelled, Title = "Cancelled", Body = "Stopped before llmfit finished." },
            _ when r.ExitCode == 101 => new() { Kind = ProblemKind.EngineCrashed, Title = "llmfit stopped unexpectedly", Body = r.Message, EngineText = engineText },
            _ when r.ErrorKind is "model_not_found" or "invalid_selector" => new()
            {
                Kind = ProblemKind.NotFound,
                Title = r.ErrorKind == "model_not_found" ? "Model not found" : "Multiple models matched",
                Body = r.Message,
                EngineText = engineText,
            },
            _ when r.ExitCode == 2 => new() { Kind = ProblemKind.InvalidOptions, Title = "llmfit did not accept these options", Body = r.Message, EngineText = engineText },
            _ => new() { Kind = ProblemKind.Error, Title = $"{what}: llmfit reported an error", Body = r.Message, EngineText = engineText },
        };
    }

    /// <summary>A problem from a UI walk state: <c>{"state":"engine-missing"|"engine-crashed"|"bad-json"|"timeout"|
    /// "cancelled"|"not-found"|"invalid"|"error","message":"...","detail":"..."}</c>.</summary>
    public static LlmFitProblem FromStateData(JsonElement e, string what)
    {
        string? Str(string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        var message = Str("message") ?? "";
        var detail = Str("detail");
        return Str("state") switch
        {
            "engine-missing" => new() { Kind = ProblemKind.EngineMissing, Title = "llmfit engine not found", Body = message },
            "engine-crashed" => new() { Kind = ProblemKind.EngineCrashed, Title = "llmfit stopped unexpectedly", Body = message, EngineText = detail },
            "bad-json" => new() { Kind = ProblemKind.BadOutput, Title = "Could not read llmfit output", Body = message },
            "timeout" => new() { Kind = ProblemKind.Timeout, Title = "llmfit timed out", Body = message },
            "cancelled" => new() { Kind = ProblemKind.Cancelled, Title = "Cancelled", Body = "Stopped before llmfit finished." },
            "not-found" => new() { Kind = ProblemKind.NotFound, Title = "Model not found", Body = message, EngineText = detail },
            "invalid" => new() { Kind = ProblemKind.InvalidOptions, Title = "llmfit did not accept these options", Body = message, EngineText = detail },
            _ => new() { Kind = ProblemKind.Error, Title = $"{what}: llmfit reported an error", Body = message, EngineText = detail },
        };
    }

    /// <summary>The problem for a document that parsed but lacks what the page needs.</summary>
    public static LlmFitProblem Unreadable(string detail) =>
        new() { Kind = ProblemKind.BadOutput, Title = "Could not read llmfit output", Body = LlmFitMessages.BadOutput(detail) };
}
