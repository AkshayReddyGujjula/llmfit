using LlmFitWindows.Core.Engine;

namespace LlmFitWindows.Core.ViewState.ModelDetail;

/// <summary>Loads one model's details from <c>llmfit info &lt;model&gt; --json --no-dashboard</c>, then llmfit's text
/// <c>info</c> report for the same model: the numbers exactly as llmfit prints them and, for a MoE model, the
/// "MoE Architecture" block that llmfit does not print in JSON. Both calls go through the shared runner, one after
/// the other in its Info slot. When the text call fails, the page still shows the JSON values as written.</summary>
public static class ModelDetailLoader
{
    public static async Task<ModelDetailViewState> LoadAsync(
        LlmFitClient client,
        string? modelName,
        GlobalOptions? globals = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        var trimmed = modelName?.Trim() ?? "";
        if (string.IsNullOrEmpty(trimmed))
        {
            return ModelDetailViewStateBuilder.NoModelSelected();
        }

        var result = await client.InfoAsync(trimmed, codes: false, globals, ct).ConfigureAwait(false);

        string? infoText = null;
        if (result.Status == LlmFitStatus.Ok && result.Value?.Models is { Count: > 0 })
        {
            infoText = await ModelDetailText.InfoAsync(client, trimmed, globals, ct).ConfigureAwait(false);
        }

        return ModelDetailViewStateBuilder.FromResult(trimmed, result, infoText);
    }
}
