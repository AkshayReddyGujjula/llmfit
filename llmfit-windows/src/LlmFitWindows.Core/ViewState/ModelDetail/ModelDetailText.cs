using System.Runtime.CompilerServices;
using LlmFitWindows.Core.Engine;

namespace LlmFitWindows.Core.ViewState.ModelDetail;

/// <summary>
/// Runs llmfit <c>info</c> without <c>--json</c>, for the one block llmfit prints only as text (the MoE
/// Architecture lines). The shared <see cref="LlmFitClient"/> cannot do this directly because
/// <see cref="LlmFitInvocation.ToArgumentList"/> always appends <c>--json</c>. This helper mirrors
/// <see cref="LlmFitRunner"/>: checks cancellation before starting, links the runner's shutdown token
/// (<see cref="LlmFitRunner.Closing"/>), runs the runner's engine check and engine selection, serializes concurrent
/// text calls per runner, and kills the process tree on cancel, timeout or app close.
/// </summary>
internal static class ModelDetailText
{
    /// <summary>llmfit prints a short report for <c>info</c>; the shared quick-command timeout applies.</summary>
    public static readonly TimeSpan DefaultTimeout = LlmFitRunner.DefaultTimeout;

    private static readonly ConditionalWeakTable<ILlmFitRunner, SemaphoreSlim> Gates = new();

    /// <summary>llmfit's text output, or null when llmfit is missing, failed, was cancelled or timed out.</summary>
    public static async Task<string?> InfoAsync(
        LlmFitClient client,
        string model,
        GlobalOptions? globals,
        EngineDefaults defaults,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        if (string.IsNullOrWhiteSpace(model) || ct.IsCancellationRequested) return null;

        var runner = client.Runner as LlmFitRunner;
        if (runner is not null && runner.Closing.IsCancellationRequested) return null;

        CancellationTokenSource linked;
        try
        {
            linked = runner is not null
                ? CancellationTokenSource.CreateLinkedTokenSource(ct, runner.Closing)
                : CancellationTokenSource.CreateLinkedTokenSource(ct);
        }
        catch (ObjectDisposedException)
        {
            return null;
        }
        using var _linked = linked;
        var token = linked.Token;
        if (token.IsCancellationRequested) return null;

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

        var exe = EngineLocator.SafeCall(() => client.Runner.ExePath);
        if (!EngineLocator.Exists(exe)) return null;

        if (runner?.EngineCheck is { } check)
        {
            EngineStatus status;
            try
            {
                status = await check(exe, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            if (!status.IsReady) return null;
        }

        var gate = Gates.GetValue(client.Runner, static _ => new SemaphoreSlim(1, 1));
        var gotGate = false;
        try
        {
            await gate.WaitAsync(token).ConfigureAwait(false);
            gotGate = true;
            if (token.IsCancellationRequested) return null;

            using var proc = EngineProcess.TryStart(exe, args, invocation.Environment, out _);
            if (proc is null) return null;
            if (token.IsCancellationRequested)
            {
                proc.KillTree();
                return null;
            }

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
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
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (ObjectDisposedException)
        {
            return null;
        }
        finally
        {
            if (gotGate) gate.Release();
        }
    }
}
