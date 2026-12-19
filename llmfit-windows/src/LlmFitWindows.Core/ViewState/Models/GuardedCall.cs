namespace LlmFitWindows.Core.ViewState.Models;

/// <summary>
/// One llmfit call of the Models page that newer calls of its kind replace. An error nobody expected never leaves the
/// page on "checking": the call is ended and the page shows that it failed. A call that was replaced changes nothing.
/// </summary>
public static class GuardedCall
{
    /// <param name="call">The call.</param>
    /// <param name="isLatest">False once a newer call took its place, or the page was left.</param>
    /// <param name="ended">Clears the running flag. May run more than once.</param>
    /// <param name="take">Takes the answer and draws it.</param>
    /// <param name="failed">Shows that it failed.</param>
    /// <param name="log">Writes the error to the app's log.</param>
    public static async Task RunAsync<T>(Func<Task<T>> call, Func<bool> isLatest, Action ended, Action<T> take, Action failed, Action<Exception> log)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(isLatest);
        ArgumentNullException.ThrowIfNull(ended);
        ArgumentNullException.ThrowIfNull(take);
        ArgumentNullException.ThrowIfNull(failed);
        ArgumentNullException.ThrowIfNull(log);
        try
        {
            var answer = await call();
            if (!isLatest()) return;
            ended();
            take(answer);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            log(ex);
            if (!isLatest()) return;
            ended();
            failed();
        }
        finally
        {
            if (isLatest()) ended();
        }
    }
}
