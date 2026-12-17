namespace LlmFitWindows.Core.Engine;

/// <summary>
/// The version gate: runs <c>llmfit --version</c> and says whether the engine can be used. Never throws to the
/// caller (except when the caller's own token is cancelled).
/// </summary>
public static class EngineProbe
{
    /// <summary>How long <c>--version</c> may take before the engine counts as broken.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(60);

    /// <summary>Checks the engine at <paramref name="exePath"/>, or at <see cref="EngineLocator.Resolve"/> when null.</summary>
    public static async Task<EngineStatus> CheckAsync(string? exePath = null, TimeSpan? timeout = null,
        CancellationToken ct = default)
    {
        var path = exePath ?? EngineLocator.Resolve();
        if (!EngineLocator.Exists(path))
        {
            return new EngineStatus
            {
                State = EngineState.Missing,
                ExePath = path,
                Message = LlmFitMessages.Missing(path),
            };
        }

        // On a worker: a scanner can hold up Windows here, and the caller can be the window's thread.
        string? failure = null;
        using var proc = await Task.Run(() => EngineProcess.TryCreate(path, ["--no-dashboard", "--version"], null, out failure)).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (proc is null || !proc.TryResume(out failure))
        {
            return new EngineStatus { State = EngineState.Broken, ExePath = path, Message = failure ?? "llmfit did not start." };
        }

        var stdoutTask = EngineProcess.ReadTailAsync(proc.Stdout, 4096);
        var stderrTask = EngineProcess.ReadTailAsync(proc.Stderr, 4096);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout ?? DefaultTimeout);
        try
        {
            await proc.Process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            proc.EndStragglers();
        }
        catch (OperationCanceledException)
        {
            proc.KillTree();
            ct.ThrowIfCancellationRequested();
            return new EngineStatus
            {
                State = EngineState.Broken,
                ExePath = path,
                Message = "The llmfit engine did not answer when asked for its version, so it was stopped.",
            };
        }

        string stdout, stderr;
        try
        {
            stdout = await stdoutTask.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
            stderr = await stderrTask.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            proc.KillTree();
            throw;
        }
        catch (TimeoutException)
        {
            proc.KillTree();
            return new EngineStatus { State = EngineState.Broken, ExePath = path, Message = "The llmfit engine's output did not close." };
        }

        var text = stdout.Trim();
        var version = EngineVersion.TryParseEngineOutput(text);
        if (proc.Process.ExitCode != 0 || version is null)
        {
            var detail = LlmFitMessages.FirstLines(stderr.Length > 0 ? stderr : stdout);
            return new EngineStatus
            {
                State = EngineState.Broken,
                ExePath = path,
                VersionText = text.Length > 0 ? text : null,
                Message = $"The llmfit engine did not report its version (exit code {proc.Process.ExitCode})."
                          + (detail is null ? "" : $" llmfit said: {detail}"),
            };
        }

        var minimum = EngineVersion.TryParse(ProductInfo.MinimumEngineVersion)!;
        if (version < minimum)
        {
            return new EngineStatus
            {
                State = EngineState.TooOld,
                ExePath = path,
                Version = version,
                VersionText = text,
                Message = $"The llmfit engine is version {version}. This app needs {minimum} or newer.",
            };
        }

        return new EngineStatus { State = EngineState.Ready, ExePath = path, Version = version, VersionText = text, Message = "" };
    }
}
