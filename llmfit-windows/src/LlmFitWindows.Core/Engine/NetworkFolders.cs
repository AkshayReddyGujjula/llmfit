using System.Diagnostics;

namespace LlmFitWindows.Core.Engine;

/// <summary>
/// llmfit looks into every folder of PATH for several programs. When a folder is on a server that gives no answer, for
/// example the laptop is not in the office, Windows waits each time, for minutes in all, and the call ends without a
/// result. So before a start every network folder of PATH is asked once, all at the same time, and those that are not there
/// or give no answer are left out of PATH for this call. "Not there" counts too: for some seconds after a wait Windows
/// gives this answer at once, and then waits again. Without a network folder on PATH nothing is asked or changed.
/// </summary>
/// <param name="onNetwork">Whether a folder is on the network. Must not ask the server.</param>
/// <param name="exists">Asks for the folder. May hang.</param>
/// <param name="patience">How long one call waits for all of them together.</param>
/// <param name="keep">How long an answer counts.</param>
internal sealed class NetworkFolders(Func<string, bool> onNetwork, Func<string, bool> exists, TimeSpan patience, TimeSpan keep)
{
    public static NetworkFolders Shared { get; } = new(IsOnNetwork, Directory.Exists, TimeSpan.FromSeconds(2), TimeSpan.FromMinutes(1));

    private sealed record Question(Task<(bool There, TimeSpan Took)> Answer, long Asked);

    private readonly Lock _lock = new();
    private readonly Dictionary<string, Question> _questions = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>This PATH without the network folders that cannot be reached, all others in their order. Waits up to the
    /// patience when there are network folders, so never call it on the window's thread.</summary>
    public string WithoutSilent(string path)
    {
        var entries = ChildPath.Split(path).ToList();
        var asked = entries.Select(Name).Where(onNetwork).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (asked.Count == 0) return path;
        var questions = asked.Select(folder => (Folder: folder, Question: Ask(folder))).ToList(); // all at once, then wait
        var silent = questions.Where(q => !Reachable(q.Question)).Select(q => q.Folder).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return silent.Count == 0 ? path : string.Join(';', entries.Where(entry => !silent.Contains(Name(entry))));
    }

    private static string Name(string entry) => entry.Trim().Trim('"');

    private Question Ask(string folder)
    {
        lock (_lock)
        {
            // One that still hangs is not asked again, so a folder never holds more than one thread.
            if (_questions.TryGetValue(folder, out var known) && (!known.Answer.IsCompleted || Counts(known))) return known;
            var asked = Stopwatch.GetTimestamp();
            // A thread of its own: one that hangs must not use up the threads the rest of the app shares.
            var answer = Task.Factory.StartNew(() =>
            {
                var there = false;
                try { there = exists(folder); }
                catch (Exception ex) when (ex is not OutOfMemoryException) { } // an answer too: not there
                return (there, Stopwatch.GetElapsedTime(asked));
            }, CancellationToken.None, TaskCreationOptions.LongRunning | TaskCreationOptions.DenyChildAttach, TaskScheduler.Default);
            return _questions[folder] = new Question(answer, asked);
        }
    }

    /// <summary>A folder that was there but slow, as on a connection that had to wake up, is asked again at the next start.</summary>
    private bool Counts(Question q) =>
        (q.Answer.Result.Took <= patience || !q.Answer.Result.There) && Stopwatch.GetElapsedTime(q.Asked) - q.Answer.Result.Took < keep;

    /// <summary>Whether the folder is there and said so in time. Waits only for what is left of the patience.</summary>
    private bool Reachable(Question q)
    {
        var left = patience - Stopwatch.GetElapsedTime(q.Asked);
        return (q.Answer.IsCompleted || left > TimeSpan.Zero && q.Answer.Wait(left)) && q.Answer.Result.There && q.Answer.Result.Took <= patience;
    }

    /// <summary>True for \\server\share and for a drive letter that Windows has connected to one. Windows knows that itself,
    /// without asking the server.</summary>
    internal static bool IsOnNetwork(string folder)
    {
        var name = folder.Replace('/', '\\');
        if (name.StartsWith(@"\\?\", StringComparison.Ordinal) || name.StartsWith(@"\\.\", StringComparison.Ordinal))
            return name.AsSpan(4).StartsWith(@"UNC\", StringComparison.OrdinalIgnoreCase);
        if (name.StartsWith(@"\\", StringComparison.Ordinal)) return true;
        return name.Length >= 2 && name[1] == ':' && char.IsAsciiLetter(name[0]) && new DriveInfo(name[..1]).DriveType == DriveType.Network;
    }
}
