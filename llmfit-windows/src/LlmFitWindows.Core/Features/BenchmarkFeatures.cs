namespace LlmFitWindows.Core.Features;

/// <summary>
/// The llmfit features implemented by the Benchmark page, as ids from <c>docs\feature-inventory.md</c>:
/// <c>bench --json</c> for speed (one model or <c>--all</c>), quality by role (<c>--quality</c>, <c>--routing</c>,
/// <c>--roles</c>, <c>--quality-config</c>, <c>--skip</c>) and the tool-call probe, with <c>--provider</c>,
/// <c>--url</c>, <c>--runs</c>, Cancel, and <c>LLMFIT_BENCH_STORE</c> for where llmfit saves its results.
/// </summary>
public sealed class BenchmarkFeatures : IPageFeatureSet
{
    public AppPage Page => AppPage.Benchmark;

    public IReadOnlyCollection<string> FeatureIds { get; } =
    [
        "cmd-bench",
        "flag-bench-provider",
        "flag-bench-url",
        "flag-bench-runs",
        "flag-bench-all",
        "flag-bench-json",
        "flag-bench-quality",
        "flag-bench-routing",
        "flag-bench-tool-calls",
        "flag-bench-roles",
        "flag-bench-quality-config",
        "flag-bench-skip",
        "env-llmfit-bench-store",
        "other-bench-local-store",
        "tui-key-shift-i",
        "tui-key-bench-routing",
        "tui-key-bench-detail",
        "tui-key-bench-stop",
        "tui-key-bench-offer-confirm",
        "tui-view-bench-offer-popup",
        "tui-view-inference-bench",
        "tui-view-inference-bench-detail",
        "tui-view-routing-matrix",
    ];
}
