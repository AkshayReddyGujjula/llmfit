namespace LlmFitWindows.Core.Features;

/// <summary>
/// The llmfit features implemented by the Compare page, as ids from <c>docs\feature-inventory.md</c>:
/// <c>diff</c> with two named models (pickers search llmfit's catalogue; the first picker is the terminal's mark,
/// Compare its <c>c</c>, Clear its <c>x</c>), and llmfit's auto-compare of the top N with <c>--fit</c>,
/// <c>--sort</c> and <c>-n</c> (the terminal's multi-compare).
/// </summary>
public sealed class CompareFeatures : IPageFeatureSet
{
    public AppPage Page => AppPage.Compare;

    public IReadOnlyCollection<string> FeatureIds { get; } =
    [
        "cmd-diff",
        "flag-diff-sort",
        "flag-diff-fit",
        "flag-diff-limit",
        "tui-key-m",
        "tui-key-c",
        "tui-key-x",
        "tui-view-compare",
        "tui-view-multi-compare",
    ];
}
