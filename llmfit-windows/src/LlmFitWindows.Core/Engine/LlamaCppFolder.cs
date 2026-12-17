namespace LlmFitWindows.Core.Engine;

/// <summary>
/// Whether the llama.cpp folder saved in Settings is there. llmfit ends with an error when <c>--llama-cpp-path</c> names
/// a folder that is gone (a USB drive, an updated llama.cpp), also for This PC and Models, which do not need llama.cpp.
/// So <see cref="EngineHost"/> asks here and leaves such a folder out until it is back. The setting itself stays.
/// The look runs on a thread of its own, one at a time for each folder, and its answer is remembered: a network drive
/// that does not answer costs one wait, not one for every call. No answer counts as "not there now".
/// </summary>
public sealed class LlamaCppFolder
{
    /// <summary>How long the first look may take before it counts as "not there now". Its answer still counts later.</summary>
    internal static readonly TimeSpan DefaultPatience = TimeSpan.FromSeconds(5);

    /// <summary>The most <see cref="IsThere"/> waits. A folder on this PC answers in far less than a millisecond.</summary>
    internal const int ShortWaitMs = 100;

    private const int FreshMs = 2_000;
    private const int FreshWhenSlowMs = 15_000;

    private readonly Func<string, bool> _exists;
    private readonly SlowFolder _folders;
    private readonly Lock _lock = new();
    private readonly Dictionary<string, Answer> _answers = new(StringComparer.OrdinalIgnoreCase);

    public LlamaCppFolder() : this(Directory.Exists, DefaultPatience) { }

    internal LlamaCppFolder(Func<string, bool> exists, TimeSpan patience)
    {
        _exists = exists;
        _folders = new SlowFolder(atOnce: 4, patience);
    }

    private sealed class Answer
    {
        public bool? There;
        public bool Slow;        // the last look took long: nobody waits for the next one
        public bool Asking;      // Windows still works on a look
        public long AskedAt;
        public long AnsweredAt;
        public Task Look = Task.CompletedTask; // ends with the answer or when the time is up
    }

    /// <summary>The sentence for the user about a saved folder that is not there now.</summary>
    public static string MissingMessage(string folder) =>
        $"The saved llama.cpp folder is not there right now: {folder.Trim()}. The app uses it again as soon as it is back.";

    /// <summary>True when the folder was there at the last look. Starts a new look when the answer is not fresh, and waits
    /// for it at most <see cref="ShortWaitMs"/>, so it is safe on the window's thread.</summary>
    internal bool IsThere(string folder)
    {
        var (answer, wait) = Ask(folder);
        if (wait > 0) answer.Look.Wait(wait);
        lock (_lock) return answer.There ?? false;
    }

    /// <summary>The first look at this folder while it still runs, else null. It ends when its time is up and never fails.</summary>
    internal Task? FirstLook(string folder)
    {
        var (answer, _) = Ask(folder);
        lock (_lock) return answer.There is null && !answer.Look.IsCompleted ? answer.Look : null;
    }

    private (Answer Answer, int Wait) Ask(string folder)
    {
        var path = folder.Trim();
        lock (_lock)
        {
            if (!_answers.TryGetValue(path, out var a)) _answers[path] = a = new Answer();
            var now = Environment.TickCount64;
            if (a.There is not null && now - a.AnsweredAt < (a.Slow ? FreshWhenSlowMs : FreshMs)) return (a, 0);
            if (!a.Asking)
            {
                a.Asking = true;
                a.AskedAt = now;
                a.Look = LookAsync(path, a);
            }
            return (a, a.Slow ? 0 : (int)Math.Max(0, ShortWaitMs - (now - a.AskedAt)));
        }
    }

    private async Task LookAsync(string path, Answer a)
    {
        try
        {
            await _folders.RunAsync(() =>
            {
                var there = false;
                try { return there = _exists(path); }
                finally { Keep(a, there, done: true); } // also when it comes after the time was up
            }, "").ConfigureAwait(false);
        }
        catch (FolderNoAnswerException ex)
        {
            // Not asked at all when too many earlier folders still hang.
            lock (_lock) if (a.Asking) Keep(a, there: false, done: ex.Message == SlowFolder.StillWaiting);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { Keep(a, there: false, done: true); }
    }

    private void Keep(Answer a, bool there, bool done)
    {
        lock (_lock)
        {
            a.There = there;
            a.AnsweredAt = Environment.TickCount64;
            a.Slow = !done || a.AnsweredAt - a.AskedAt > ShortWaitMs;
            if (done) a.Asking = false;
        }
    }
}
