namespace LlmFitWindows.Core.Features;

/// <summary>
/// The llmfit features on the Model detail page, as ids from docs\feature-inventory.md:
/// <list type="bullet">
/// <item><c>info &lt;model&gt; --json --no-dashboard</c> for the one model, its fit, scores, memory, quantization,
/// runtime and estimate basis, and the terminal UI's detail view;</item>
/// <item>the text <c>info</c> call that prints llmfit's "MoE Architecture" lines (only for a MoE model);</item>
/// <item>the terminal UI's Enter (open the selected model's detail) and y (copy the model name).</item>
/// </list>
/// </summary>
public sealed class ModelDetailFeatures : IPageFeatureSet
{
    public AppPage Page => AppPage.ModelDetail;

    public IReadOnlyCollection<string> FeatureIds { get; } =
    [
        "cmd-info",
        "tui-key-enter",
        "tui-key-y",
        "tui-view-detail",
    ];
}
