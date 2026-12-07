namespace LlmFitWindows.Core.Features;

/// <summary>
/// The llmfit features on the This PC page, as ids from docs\feature-inventory.md:
/// <list type="bullet">
/// <item><c>system</c> for the machine's CPU, RAM, GPU, backend and providers, shown as llmfit's own system
/// bar;</item>
/// <item><c>hardware list</c>, <c>hardware show</c>, <c>hardware path</c> and <c>hardware validate</c> for the
/// bundled and user hardware profiles;</item>
/// <item><c>doctor</c> for the Markdown diagnostic report and its Copy button;</item>
/// <item><c>LLMFIT_HARDWARE_PROFILES</c>, passed in the child environment by the shared engine host.</item>
/// </list>
/// </summary>
public sealed class ThisPcFeatures : IPageFeatureSet
{
    public AppPage Page => AppPage.ThisPc;

    public IReadOnlyCollection<string> FeatureIds { get; } =
    [
        "cmd-system",
        "cmd-hardware-list",
        "cmd-hardware-show",
        "cmd-hardware-validate",
        "cmd-hardware-path",
        "cmd-doctor",
        "env-llmfit-hardware-profiles",
        "tui-view-system-bar",
    ];
}
