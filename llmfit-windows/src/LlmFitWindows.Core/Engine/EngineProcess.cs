using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace LlmFitWindows.Core.Engine;

/// <summary>
/// One running llmfit process: no window, stdin closed, stdout and stderr redirected, and the process put in a
/// kill-on-close job so <see cref="KillTree"/> ends llmfit and everything it started. Used by
/// <see cref="LlmFitRunner"/> and <see cref="LongCommandRunner"/>; pages never touch it.
/// </summary>
internal sealed class EngineProcess : IDisposable
{
    private readonly Lock _gate = new();
    private ProcessJob? _job;
    private bool _disposed;

    public Process Process { get; }

    private EngineProcess(Process process, ProcessJob? job)
    {
        Process = process;
        _job = job;
    }

    /// <summary>Starts the engine. Returns null and a plain reason if Windows refused to start it.</summary>
    public static EngineProcess? TryStart(string exePath, IReadOnlyList<string> args, out string? failure) =>
        TryStart(exePath, args, null, out failure);

    /// <summary>As above, with <paramref name="environment"/> set in the child's environment (a null value removes
    /// the variable). Everything else is inherited from the app.</summary>
    public static EngineProcess? TryStart(string exePath, IReadOnlyList<string> args,
        IReadOnlyDictionary<string, string?>? environment, out string? failure)
    {
        var psi = new ProcessStartInfo(exePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetTempPath(),
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        if (environment is not null)
        {
            foreach (var (name, value) in environment)
            {
                if (value is null) psi.Environment.Remove(name);
                else psi.Environment[name] = value;
            }
        }

        var p = new Process { StartInfo = psi };
        try
        {
            if (!p.Start())
            {
                p.Dispose();
                failure = "llmfit did not start.";
                return null;
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            p.Dispose();
            failure = $"llmfit could not be started: {ex.Message}";
            return null;
        }
        var job = ProcessJob.TryAttach(p);
        try { p.StandardInput.Close(); } catch (IOException) { /* already gone */ }
        failure = null;
        return new EngineProcess(p, job);
    }

    /// <summary>Kills llmfit and every process it started. Never throws. Safe to call more than once.</summary>
    public void KillTree()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _job?.Terminate(1);
            try
            {
                if (!Process.HasExited) Process.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Already exited, or access denied: the job terminate above is the main line.
            }
        }
    }

    /// <summary>After llmfit exited by itself: end anything it left in its job (a stray child holding the pipes).</summary>
    public void EndStragglers()
    {
        lock (_gate)
        {
            if (!_disposed) _job?.Terminate(0);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _job?.Dispose();
            _job = null;
        }
        try { Process.Dispose(); } catch (Exception ex) when (ex is not OutOfMemoryException) { }
    }

    /// <summary>Reads a stream to its end and keeps only the last <paramref name="keepChars"/> characters.</summary>
    public static async Task<string> ReadTailAsync(StreamReader reader, int keepChars = 16 * 1024)
    {
        var tail = new StringBuilder();
        var buf = new char[4096];
        try
        {
            int n;
            while ((n = await reader.ReadAsync(buf.AsMemory()).ConfigureAwait(false)) > 0)
            {
                tail.Append(buf, 0, n);
                if (tail.Length > 2 * keepChars) tail.Remove(0, tail.Length - keepChars);
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException) { /* the pipe closed */ }
        if (tail.Length > keepChars) tail.Remove(0, tail.Length - keepChars);
        return tail.ToString();
    }
}
