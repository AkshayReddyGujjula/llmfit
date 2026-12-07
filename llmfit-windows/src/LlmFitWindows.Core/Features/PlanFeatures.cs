namespace LlmFitWindows.Core.Features;

/// <summary>
/// The llmfit features implemented by the Plan page, as ids from <c>docs\feature-inventory.md</c>: <c>plan</c>,
/// <c>concurrency</c> and <c>storage</c> with all their flags, and the what-if: llmfit's hardware flags, profile,
/// context cap and two environment variables, passed to this page's calls only, with a <c>fit</c> re-run under them
/// (the terminal's hardware simulation, advanced configuration, Enter to apply and Ctrl-R to reset).
/// </summary>
public sealed class PlanFeatures : IPageFeatureSet
{
    public AppPage Page => AppPage.Plan;

    public IReadOnlyCollection<string> FeatureIds { get; } =
    [
        "cmd-concurrency",
        "cmd-plan",
        "cmd-storage",
        "flag-concurrency-quant",
        "flag-concurrency-kv-quant",
        "flag-concurrency-context",
        "flag-concurrency-users",
        "flag-plan-context",
        "flag-plan-quant",
        "flag-plan-kv-quant",
        "flag-plan-target-tps",
        "flag-storage-keep",
        "flag-storage-selection",
        "flag-storage-os-reserve",
        "flag-storage-scratch",
        "flag-storage-headroom",
        "flag-storage-perfect",
        "flag-storage-search",
        "gflag-memory",
        "gflag-memory-percent",
        "gflag-ram",
        "gflag-ram-percent",
        "gflag-cpu-cores",
        "gflag-profile",
        "gflag-max-context",
        "env-ollama-context-length",
        "env-llmfit-ddr-bandwidth",
        "tui-key-p",
        "tui-key-shift-s",
        "tui-key-shift-a",
        "tui-key-simulation-apply",
        "tui-key-ctrl-r",
        "tui-view-plan",
        "tui-view-simulation-popup",
        "tui-view-advanced-config-popup",
    ];
}
