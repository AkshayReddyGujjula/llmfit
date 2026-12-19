namespace LlmFitWindows.Tests.TestSupport;

/// <summary>A folder that does not answer, until the test lets it. Dispose always lets it go.</summary>
internal sealed class FolderGate : IDisposable
{
    private readonly ManualResetEventSlim _open = new(false);
    private int _asked;

    /// <summary>Which question gets no answer (the first is 1). 0: every one.</summary>
    public int Holds { get; init; } = 1;

    /// <summary>The error the late answer brings, if any.</summary>
    public Exception? ThenThrow { get; init; }

    /// <summary>How often it was asked so far.</summary>
    public int Asked => Volatile.Read(ref _asked);

    public void Ask()
    {
        var number = Interlocked.Increment(ref _asked);
        if (Holds != 0 && number != Holds) return;
        _open.Wait(TimeSpan.FromSeconds(60)); // a test that went wrong must still end
        if (ThenThrow is { } ex) throw ex;
    }

    public void Open() => _open.Set();

    public void Dispose() => _open.Set();
}

internal static class Soon
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(15);

    /// <summary>Makes the call as the window would and checks that it gives the thread back soon. Its task may go on.</summary>
    public static async Task<Task<T>> ReturnsAsync<T>(Func<Task<T>> call) =>
        await Task.Factory.StartNew(() =>
        {
            Thread.CurrentThread.Name = WindowThread;
            return call();
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).WaitAsync(Limit);

    /// <summary>The name of the thread that makes the call.</summary>
    public const string WindowThread = "the test's window";

    public static async Task<T> AnswersAsync<T>(Func<Task<T>> call) => await (await ReturnsAsync(call)).WaitAsync(Limit);
}
