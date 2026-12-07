using System.Text;
using LlmFitWindows.Core.Engine;

namespace LlmFitWindows.Core.ViewState.ModelDetail;

/// <summary>
/// Runs llmfit <c>info</c> without <c>--json</c> (llmfit-tui/src/display.rs display_model_detail). The page needs
/// it for two things llmfit gives only as text: the numbers exactly as llmfit prints them (the JSON rounds them
/// differently, so re-rounding the JSON can change a digit) and the MoE Architecture block.
/// The call goes through the shared runner like every quick command (<see cref="LlmFitInvocation.OmitJson"/>), so it
/// takes the runner's Info slot and overall process limit, its engine check and engine path, its timeout, the user's
/// engine settings and its shutdown token.
/// </summary>
internal static class ModelDetailText
{
    /// <summary>llmfit's text output, or null when llmfit is missing, failed, was cancelled or timed out.</summary>
    public static async Task<string?> InfoAsync(
        LlmFitClient client,
        string model,
        GlobalOptions? globals,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        if (string.IsNullOrWhiteSpace(model) || ct.IsCancellationRequested) return null;

        var invocation = new LlmFitInvocation
        {
            Kind = LlmFitCommandKind.Info,
            Command = ["info"],
            Positionals = [model.Trim()],
            Globals = globals ?? GlobalOptions.None,
            OmitJson = true,
        };

        var result = await client.Runner.RunAsync(invocation, ReadTextAsync, ct).ConfigureAwait(false);
        return result.Status == LlmFitStatus.Ok ? result.Value : null;
    }

    private static async ValueTask<string> ReadTextAsync(Stream stdout, CancellationToken ct)
    {
        using var reader = new StreamReader(stdout, Encoding.UTF8, detectEncodingFromByteOrderMarks: false,
            bufferSize: 4096, leaveOpen: true);
        return await reader.ReadToEndAsync(ct).ConfigureAwait(false);
    }
}
