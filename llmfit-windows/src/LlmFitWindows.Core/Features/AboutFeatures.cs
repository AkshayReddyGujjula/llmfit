namespace LlmFitWindows.Core.Features;

/// <summary>
/// The llmfit features implemented by the About page, as ids from <c>docs\feature-inventory.md</c>:
/// reads <c>llmfit --version</c> alongside <c>engine\engine.json</c> (showing both if they disagree).
/// </summary>
public sealed class AboutFeatures : IPageFeatureSet
{
    public AppPage Page => AppPage.About;

    public IReadOnlyCollection<string> FeatureIds { get; } =
    [
        "gflag-version",
    ];
}
