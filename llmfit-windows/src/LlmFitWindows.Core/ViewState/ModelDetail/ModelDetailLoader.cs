using LlmFitWindows.Core.Engine;

namespace LlmFitWindows.Core.ViewState.ModelDetail;

/// <summary>Loads one model's details from <c>llmfit info &lt;model&gt; --json --no-dashboard</c>.</summary>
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
        return ModelDetailViewStateBuilder.FromResult(trimmed, result);
    }
}
