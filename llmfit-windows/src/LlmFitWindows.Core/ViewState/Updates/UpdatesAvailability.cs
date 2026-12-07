using LlmFitWindows.Core.Engine;

namespace LlmFitWindows.Core.ViewState.Updates;

/// <summary>Which Updates controls are offered, and the plain reason when the cache actions are not.</summary>
public sealed record UpdatesActions(bool CanUpdate, bool CanClear, bool CanCheckStatus, bool ShowCancel, bool CanCancel, string? Reason);

/// <summary>
/// Decides the Updates page's controls from what holds the shared one-long-task slot
/// (<see cref="LongCommandRunner.BusyKind"/>), so Update and Clear cache are never offered while any long task runs,
/// including an hf-search, which holds the slot without being a <see cref="LongCommand"/>.
/// </summary>
public static class UpdatesAvailability
{
    public const string OwnCommandRunning = "A cache command is running.";
    public const string Checking = "Checking the engine and cache status...";
    public const string NoEngine = "A working llmfit engine is required.";

    /// <summary>Why a cache write cannot start now because of the slot, or null when it is free.</summary>
    public static string? BlockedBy(LlmFitCommandKind? busyKind) => busyKind switch
    {
        null => null,
        LlmFitCommandKind.Update => OwnCommandRunning,
        var kind => $"Another task is running ({TaskName(kind.Value)}).",
    };

    public static UpdatesActions For(LlmFitCommandKind? busyKind, bool engineReady, bool checking, bool confirmingClear,
        bool hasNetwork, bool cancelling)
    {
        var blocked = BlockedBy(busyKind);
        var ownCommand = busyKind == LlmFitCommandKind.Update;
        var canWrite = engineReady && !checking && blocked is null && !confirmingClear;
        var reason = blocked ?? (checking ? Checking
            : !engineReady ? NoEngine
            : !hasNetwork ? UpdatesWorkflow.NoNetworkMessage : null);
        return new UpdatesActions(
            CanUpdate: canWrite && hasNetwork,
            CanClear: canWrite,
            CanCheckStatus: !checking && !ownCommand && !confirmingClear,
            ShowCancel: ownCommand,
            CanCancel: ownCommand && !cancelling,
            Reason: reason);
    }

    /// <summary>The llmfit subcommand name, as the user would type it.</summary>
    public static string TaskName(LlmFitCommandKind kind) => kind switch
    {
        LlmFitCommandKind.HfSearch => "hf-search",
        _ => kind.ToString().ToLowerInvariant(),
    };
}
