namespace LlmFitWindows.Core.Features;

/// <summary>
/// The llmfit features on the Models page (home), as ids from docs\feature-inventory.md:
/// <list type="bullet">
/// <item>the table: <c>fit</c> with <c>--perfect</c>, <c>--tool-use</c>, <c>--providers</c>, <c>--show-incompatible</c>,
/// <c>--limit</c> and <c>--sort</c> (the root forms of those flags do the same), or <c>list</c> for the catalogue
/// with custom entries;</item>
/// <item>the search box: <c>search</c>, cleared with Ctrl+U;</item>
/// <item>the top picks: <c>recommend</c> with every flag (use case, lowest fit, runtime, forced runtime, capabilities,
/// licences, count, llama.cpp commands);</item>
/// <item>the terminal UI's keys and popups: fit filter, availability, tensor parallel, quantisation, run mode, size,
/// params and Mem % ranges (its own rule from tui_app.rs apply_filters on llmfit's rows), sort and direction,
/// installed first, refresh (installed detection), provider picker, all providers;</item>
/// <item>llmfit's measured speeds (tick) and installed marks in the rows.</item>
/// </list>
/// </summary>
public sealed class ModelsFeatures : IPageFeatureSet
{
    public AppPage Page => AppPage.Models;

    public IReadOnlyCollection<string> FeatureIds { get; } =
    [
        "cmd-list",
        "cmd-fit",
        "cmd-search",
        "cmd-recommend",
        "flag-fit-show-incompatible",
        "flag-fit-perfect",
        "flag-fit-tool-use",
        "flag-fit-providers",
        "flag-fit-limit",
        "flag-fit-sort",
        "flag-recommend-limit",
        "flag-recommend-use-case",
        "flag-recommend-min-fit",
        "flag-recommend-runtime",
        "flag-recommend-force-runtime",
        "flag-recommend-capability",
        "flag-recommend-license",
        "flag-recommend-json",
        "flag-recommend-output-llamacpp",
        "gflag-json",
        "gflag-perfect",
        "gflag-tool-use",
        "gflag-limit",
        "gflag-sort",
        "tui-key-ctrl-u",
        "tui-key-slash",
        "tui-key-f",
        "tui-key-shift-f",
        "tui-key-sort-direction",
        "tui-key-a",
        "tui-key-shift-t",
        "tui-key-s",
        "tui-key-shift-p",
        "tui-key-shift-u",
        "tui-key-shift-c",
        "tui-key-shift-l",
        "tui-key-shift-r",
        "tui-key-i",
        "tui-key-r",
        "tui-key-space",
        "tui-key-picker-select-all",
        "tui-key-ctrl-a",
        "tui-view-model-table",
        "tui-view-search-and-filter-bar",
        "tui-view-provider-popup",
        "tui-view-use-case-popup",
        "tui-view-capability-popup",
        "tui-view-quant-popup",
        "tui-view-run-mode-popup",
        "tui-view-params-bucket-popup",
        "tui-view-license-popup",
        "tui-view-runtime-popup",
        "tui-view-filter-popup",
        "other-model-table-sort",
        "other-measured-estimates",
        "other-installed-detection",
        "other-catalogue-custom-entries",
    ];
}
