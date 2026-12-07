namespace LlmFitWindows.Core.Engine;

/// <summary>What the app found when it checked the engine.</summary>
public enum EngineState
{
    /// <summary>llmfit.exe ran and is new enough.</summary>
    Ready,

    /// <summary>There is no llmfit.exe at the expected path.</summary>
    Missing,

    /// <summary>llmfit.exe is there but would not start, crashed, hung, or did not print a version.</summary>
    Broken,

    /// <summary>llmfit.exe works but is older than <see cref="ProductInfo.MinimumEngineVersion"/>.</summary>
    TooOld,
}

/// <summary>The result of <see cref="EngineProbe.CheckAsync"/>. Never an exception: the UI shows
/// <see cref="Message"/> when <see cref="State"/> is not <see cref="EngineState.Ready"/>.</summary>
public sealed record EngineStatus
{
    public required EngineState State { get; init; }

    /// <summary>The path that was checked.</summary>
    public required string ExePath { get; init; }

    /// <summary>The parsed version, when llmfit printed one.</summary>
    public EngineVersion? Version { get; init; }

    /// <summary>Exactly what <c>llmfit --version</c> printed (trimmed), for About and bug reports.</summary>
    public string? VersionText { get; init; }

    /// <summary>A plain sentence for the user. Empty when Ready.</summary>
    public required string Message { get; init; }

    public bool IsReady => State == EngineState.Ready;
}
