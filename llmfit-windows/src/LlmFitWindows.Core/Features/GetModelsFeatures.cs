namespace LlmFitWindows.Core.Features;

/// <summary>
/// The llmfit features implemented by the Get models page, as ids from <c>docs\feature-inventory.md</c>:
/// <c>hf-search</c>, <c>download</c> (with <c>--quant</c>, <c>--budget</c>, <c>--list</c>, <c>--output-dir</c>, live
/// progress and Cancel), <c>run</c> (a terminal chat, or <c>--server</c> with <c>--port</c>, <c>--ngl</c>,
/// <c>--ctx-size</c> and Stop) and <c>LLMFIT_MODELS_DIR</c> for download and run.
/// </summary>
public sealed class GetModelsFeatures : IPageFeatureSet
{
    public AppPage Page => AppPage.GetModels;

    public IReadOnlyCollection<string> FeatureIds { get; } =
    [
        "cmd-hf-search",
        "flag-hf-search-limit",
        "cmd-download",
        "flag-download-quant",
        "flag-download-budget",
        "flag-download-list",
        "flag-download-output-dir",
        "cmd-run",
        "flag-run-server",
        "flag-run-port",
        "flag-run-ngl",
        "flag-run-ctx-size",
        "env-llmfit-models-dir",
        "tui-key-d",
        "tui-key-shift-d",
        "tui-key-download-edit-dir",
        "tui-key-download-dir-confirm",
        "tui-view-download-manager",
        "tui-view-download-active",
        "tui-view-download-config",
    ];
}
