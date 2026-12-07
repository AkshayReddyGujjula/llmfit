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
/// <item>llmfit's measured speeds (tick), the estimate label and basis (row tooltip) and installed marks in the rows.</item>
/// </list>
/// Known limits of llmfit's JSON, for the inventory's Reason column:
/// <list type="bullet">
/// <item>tui-view-params-bucket-popup: buckets use llmfit's raw parameter count from <c>list --json</c>
/// (<c>parameters_raw</c>), read once when Size is first used; if <c>list</c> cannot be read the page says so and uses
/// <c>fit --json</c>'s <c>params_b</c>, rounded to 2 dp.</item>
/// <item>tui-key-shift-f (params and Mem % ranges): the page filters llmfit's printed <c>params_b</c> (2 dp) and
/// <c>utilization_pct</c> (1 dp); the terminal UI compares the unrounded values, so a row within that rounding of a
/// bound can fall on the other side.</item>
/// <item>tui-view-quant-popup: <c>fit --json</c> clears <c>best_quant</c> for native low-precision repos
/// (serve_shared.rs:129-140; three rows on the test laptop), so a quantisation filter never matches them, while the
/// terminal UI compares its internal value.</item>
/// <item>tui-key-sort-direction: llmfit's ascending comparator (fit.rs:2042-2178) is exact for Score, Context, Date,
/// Use, Provider and Params (raw counts); tok/s and Mem % are printed rounded, so ties within that rounding keep
/// llmfit's returned order in blocks.</item>
/// <item>tui-key-slash: llmfit <c>search</c> matches name, provider and parameter size only (the box says so); the
/// terminal UI also matches use case, capabilities, licence and GGUF sources.</item>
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
