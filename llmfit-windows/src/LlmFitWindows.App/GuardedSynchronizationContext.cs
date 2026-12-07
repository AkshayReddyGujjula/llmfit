namespace LlmFitWindows.App;

/// <summary>Wraps the UI thread's DispatcherQueueSynchronizationContext so an exception thrown by a continuation
/// (for example an async void event handler) goes to ErrorReporter instead of ending the process with 0xC000027B.
/// Without it, an exception in an async void handler ends the app with no log line.</summary>
internal sealed class GuardedSynchronizationContext(SynchronizationContext inner) : SynchronizationContext
{
    public override void Post(SendOrPostCallback d, object? state) => inner.Post(s => Run(d, s), state);

    public override void Send(SendOrPostCallback d, object? state) => inner.Send(s => Run(d, s), state);

    public override SynchronizationContext CreateCopy() => this;

    private static void Run(SendOrPostCallback d, object? state)
    {
        try
        {
            d(state);
        }
        catch (Exception ex)
        {
            ErrorReporter.Report(ex, "UI thread (async)");
        }
    }
}
