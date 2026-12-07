using LlmFitWindows.Core.Engine;

namespace LlmFitWindows.Core.ViewState.Models;

/// <summary>
/// Which version of llmfit's model catalogue the app has seen. It advances when a catalogue update or a cache clear
/// finishes, so results read from the previous catalogue (the Models table, search hits, picks and raw parameter
/// counts) are not reused. Shared by every page for the whole run.
/// </summary>
public static class CatalogueRevision
{
    private static int _value;

    public static int Current => Volatile.Read(ref _value);

    public static void Advance() => Interlocked.Increment(ref _value);

    /// <summary>Advances after an <c>update</c> or <c>update --clear</c> that llmfit finished.</summary>
    public static void AdvanceAfter(LongCommandOutcome outcome)
    {
        if (outcome.State == LongCommandState.Done) Advance();
    }
}
