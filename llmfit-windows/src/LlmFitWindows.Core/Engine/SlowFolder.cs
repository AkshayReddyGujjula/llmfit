namespace LlmFitWindows.Core.Engine;

/// <summary>A folder gave no answer in time. The message is for the user.</summary>
public sealed class FolderNoAnswerException(string message) : Exception(message);

/// <summary>
/// For work on a folder or file the user chose. It can be on a network drive that does not answer, and Windows then
/// keeps a simple "does it exist" waiting for a long time and offers no way to stop it. So the work runs on a thread of
/// its own, the caller waits a limited time, and an answer that comes later is thrown away. Only a few can wait at once.
/// The work must only read and return something: it can still be running after the caller went on.
/// </summary>
public sealed class SlowFolder
{
    /// <summary>When the limit is reached: the folder asked for now may be fine.</summary>
    public const string StillWaiting = "Windows still waits for an answer about earlier folders. Try again in a minute.";

    private readonly SemaphoreSlim _free;
    private readonly TimeSpan _patience;
    private readonly Action? _before;

    public SlowFolder() : this(atOnce: 4, TimeSpan.FromSeconds(10)) { }

    /// <param name="before">For tests: runs on the worker before each work, where a slow folder would hold it.</param>
    internal SlowFolder(int atOnce, TimeSpan patience, Action? before = null)
    {
        _free = new SemaphoreSlim(atOnce);
        _patience = patience;
        _before = before;
    }

    /// <summary>How many more can start now.</summary>
    internal int Free => _free.CurrentCount;

    /// <summary>The result of <paramref name="work"/>, or its own error. Throws <see cref="FolderNoAnswerException"/>
    /// (with <paramref name="noAnswer"/> after the time is up) and <see cref="OperationCanceledException"/>.</summary>
    public async Task<T> RunAsync<T>(Func<T> work, string noAnswer, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!_free.Wait(0, CancellationToken.None)) throw new FolderNoAnswerException(StillWaiting);
        Task<T> running;
        try
        {
            // A thread of its own: a few that hang must not use up the threads the rest of the app shares.
            running = Task.Factory.StartNew(() =>
            {
                try
                {
                    _before?.Invoke();
                    return work();
                }
                finally { _free.Release(); }
            }, CancellationToken.None, TaskCreationOptions.LongRunning | TaskCreationOptions.DenyChildAttach, TaskScheduler.Default);
        }
        catch
        {
            _free.Release(); // no thread, so the work never ran
            throw;
        }
        // An error that comes after the caller went on belongs to nobody.
        _ = running.ContinueWith(static t => _ = t.Exception, CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

        T answer;
        try { answer = await running.WaitAsync(_patience, ct).ConfigureAwait(false); }
        catch (TimeoutException ex) when (running.Exception?.InnerException != ex) { throw new FolderNoAnswerException(noAnswer); }
        ct.ThrowIfCancellationRequested();
        return answer;
    }
}
