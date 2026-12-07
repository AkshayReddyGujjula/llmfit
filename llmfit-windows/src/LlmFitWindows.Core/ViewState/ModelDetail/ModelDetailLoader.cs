using LlmFitWindows.Core.Engine;

namespace LlmFitWindows.Core.ViewState.ModelDetail;

/// <summary>Loads one model's details from <c>llmfit info &lt;model&gt; --json --no-dashboard</c>, plus, for a MoE
/// model, llmfit's text <c>info</c> call for the "MoE Architecture" block that llmfit does not print in JSON.</summary>
public static class ModelDetailLoader
{
    public static async Task<ModelDetailViewState> LoadAsync(
        LlmFitClient client,
        string? modelName,
        GlobalOptions? globals = null,
        EngineDefaults? defaults = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        var trimmed = modelName?.Trim() ?? "";
        if (string.IsNullOrEmpty(trimmed))
        {
            return ModelDetailViewStateBuilder.NoModelSelected();
        }

        var result = await client.InfoAsync(trimmed, codes: false, globals, ct).ConfigureAwait(false);

        string? moeText = null;
        if (result.Status == LlmFitStatus.Ok && result.Value?.Models is { Count: > 0 } models && models[0].IsMoe == true)
        {
            moeText = await ModelDetailText
                .InfoAsync(client, trimmed, globals, defaults ?? EngineDefaults.None, ct)
                .ConfigureAwait(false);
        }

        return ModelDetailViewStateBuilder.FromResult(trimmed, result, moeText);
    }
}
