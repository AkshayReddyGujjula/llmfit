namespace LlmFitWindows.Core.Features;

public sealed class UpdatesFeatures : IPageFeatureSet
{
    public AppPage Page => AppPage.Updates;

    public IReadOnlyCollection<string> FeatureIds { get; } =
    [
        "cmd-update",
        "flag-update-trending",
        "flag-update-downloads",
        "flag-update-token",
        "flag-update-status",
        "flag-update-clear",
        "env-hf-token",
        "env-hugging-face-hub-token",
    ];
}
