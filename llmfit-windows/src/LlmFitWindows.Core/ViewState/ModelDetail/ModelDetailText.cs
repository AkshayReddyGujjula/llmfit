using LlmFitWindows.Core.Engine;

namespace LlmFitWindows.Core.ViewState.ModelDetail;

/// <summary>
/// Runs llmfit <c>info</c> without <c>--json</c>, for the one block llmfit prints only as text (the MoE
/// Architecture lines). The shared <see cref="LlmFitClient"/> cannot do this: every call it makes goes through
/// <see cref="LlmFitInvocation.ToArgumentList"/>, which always appends <c>--json</c>. This class uses the same
/// process pattern as <see cref="LlmFitRunner"/>: <c>--no-dashboard</c>, no window, stdin closed, a kill-on-close
/// job, the user's <see cref="EngineDefaults"/> applied, one timeout, and the whole tree killed on cancel or
/// timeout. It is one extra llmfit process, only for a MoE model, and only after <c>info --json</c> came back.
/// </summary>
internal static class ModelDetailText
{
    /// <summary>llmfit prints a short report for <c>info</c>; the shared quick-command timeout applies.</summary>
    public static readonly TimeSpan DefaultTimeout = LlmFitRunner.DefaultTimeout;

    /// <summary>llmfit's text output, or null when llmfit is missing, failed, was cancelled or timed out.</summary>
    public static async Task<string?> InfoAsync(
        LlmFitClient client,
        string model,
        GlobalOptions? globals,
        EngineDefaults defaults,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        if (string.IsNullOrWhiteSpace(model)) return null;

        var invocation = defaults.ApplyTo(new LlmFitInvocation
        {
            Kind = LlmFitCommandKind.Info,
            Command = ["info"],
            Globals = globals ?? GlobalOptions.None,
        });

        // LlmFitInvocation.ToArgumentList always adds --json, so this call builds its own list and leaves it out.
        var args = new List<string> { "--no-dashboard" };
        args.AddRange(invocation.Globals.ToArgs());
        args.AddRange(invocation.Command);
        args.Add("--");
        args.Add(model.Trim());
        if (LlmFitInvocation.Check(args) is not null) return null;

        var exe = client.Runner.ExePath;
        if (!File.Exists(exe)) return null;

        using var proc = EngineProcess.TryStart(exe, args, invocation.Environment, out _);
        if (proc is null) return null;

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(invocation.Timeout ?? DefaultTimeout);
        try
        {
            var stdoutTask = proc.Stdout.ReadToEndAsync(cts.Token);
            var stderrTask = EngineProcess.ReadTailAsync(proc.Stderr);
            await proc.Process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            proc.EndStragglers();
            var text = await stdoutTask.ConfigureAwait(false);
            await stderrTask.ConfigureAwait(false);
            return proc.Process.ExitCode == 0 ? text : null;
        }
        catch (OperationCanceledException)
        {
            proc.KillTree();
            return null;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException)
        {
            proc.KillTree();
            return null;
        }
    }
}
