using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Core.ViewState.Models;

/// <summary>Which llmfit table the page shows.</summary>
public enum ModelsSource
{
    /// <summary><c>fit</c>: every model scored for this PC.</summary>
    Fit,

    /// <summary><c>list</c>: llmfit's whole catalogue, no scores (custom entries included).</summary>
    Catalogue,
}

/// <summary>One of llmfit's sort keys (<c>fit --sort</c>, fit.rs:159-198), with the terminal UI's label.</summary>
public sealed record SortKey(string Value, string Label)
{
    /// <summary>The eight keys in the terminal UI's <c>s</c> cycle order (fit.rs:186-197).</summary>
    public static readonly IReadOnlyList<SortKey> All =
    [
        new("score", "Score"),
        new("tps", "tok/s"),
        new("mem", "Mem%"),
        new("ctx", "Ctx"),
        new("date", "Date"),
        new("use", "Use"),
        new("provider", "Provider"),
        new("params", "Params"),
    ];

    /// <summary><c>list --sort</c> honours only these four (display.rs:55-84); the others keep catalogue order.</summary>
    public static readonly IReadOnlyList<string> CatalogueKeys = ["date", "params", "ctx", "mem"];

    public static SortKey Default => All[0];

    public static SortKey Find(string? value) =>
        All.FirstOrDefault(k => string.Equals(k.Value, value, StringComparison.OrdinalIgnoreCase)) ?? Default;
}

/// <summary>
/// Everything the Models table is asked for. Fields that are llmfit flags become a new llmfit call
/// (<see cref="ToFitOptions"/>); the others (<see cref="Filters"/>, <see cref="Reversed"/>,
/// <see cref="InstalledFirst"/>) are applied to the rows llmfit returned.
/// </summary>
public sealed record ModelsQuery
{
    /// <summary>llmfit's own defaults: no flag, every maker.</summary>
    public static readonly ModelsQuery Default = new();

    /// <summary>What the page starts with: the "Well-known makers" switch on. Most of llmfit's models are versions made by
    /// the community, and for most of those llmfit knows no GGUF file that Get models could download.</summary>
    public static readonly ModelsQuery Start = new() { Providers = KnownMakers.Providers };

    public ModelsSource Source { get; init; } = ModelsSource.Fit;

    /// <summary><c>--sort</c>. The default key is not passed, so the call is plain <c>fit --json</c>.</summary>
    public string Sort { get; init; } = SortKey.Default.Value;

    /// <summary>llmfit's ascending direction (fit.rs:2042-2049, the terminal UI's sort direction key): only the
    /// column key flips. Too Tight rows and rows with no date stay last and the name tiebreak stays A to Z
    /// (<see cref="ModelsView.Order"/>).</summary>
    public bool Reversed { get; init; }

    /// <summary>The terminal UI's installed-first toggle (key i, fit.rs:2063-2068).</summary>
    public bool InstalledFirst { get; init; }

    /// <summary><c>--tool-use</c>.</summary>
    public bool ToolUse { get; init; }

    /// <summary><c>--show-incompatible</c>.</summary>
    public bool ShowIncompatible { get; init; }

    /// <summary><c>--providers a,b</c>. Null = every provider (no flag, the terminal UI's Ctrl-A). Empty = no provider
    /// selected: llmfit is not asked again and no row matches, as in the terminal UI (tui_app.rs:968-974).</summary>
    public IReadOnlyList<string>? Providers { get; init; }

    /// <summary>True when the provider picker was applied with nothing selected.</summary>
    public bool NoProviders => Providers is { Count: 0 };

    /// <summary><c>-n/--limit</c>. Null = every row.</summary>
    public int? Limit { get; init; }

    /// <summary>The search text. Non-blank = llmfit <c>search</c> picks the names shown.</summary>
    public string Search { get; init; } = "";

    /// <summary>The terminal UI's filters that have no llmfit flag.</summary>
    public ModelsFilters Filters { get; init; } = ModelsFilters.None;

    public bool HasSearch => !string.IsNullOrWhiteSpace(Search);

    /// <summary>True when a llmfit flag narrows <c>fit</c>'s rows (tool use, providers, limit; <c>--perfect</c> goes only with a limit).</summary>
    public bool HasFitFlags => ToolUse || Providers is { Count: > 0 } || Limit is not null;

    /// <summary>True for a <c>fit</c> call with no flag that narrows its rows. The terminal UI builds its provider and
    /// quantisation lists from all of fit's rows (tui_app.rs:1437-1450), so the pickers take their options only from
    /// such a call, and the fit bar counts it (<c>--show-incompatible</c> only adds rows the count leaves out).</summary>
    public bool IsUnrestrictedFit => Source == ModelsSource.Fit && !HasFitFlags;

    /// <summary>True for the table of plain <c>fit</c>: score order and no flag, whatever <see cref="Providers"/> says.</summary>
    public bool IsPlainFit => this is { Source: ModelsSource.Fit, ToolUse: false, ShowIncompatible: false, Limit: null }
        && string.Equals(Sort, SortKey.Default.Value, StringComparison.OrdinalIgnoreCase);

    /// <summary>The <c>fit</c> flags for this query. No provider selected passes no <c>--providers</c> (that would
    /// mean every provider); the page shows no rows instead.</summary>
    public FitOptions ToFitOptions() => new()
    {
        Perfect = Filters.Fit == FitFilter.Perfect && Limit is not null, // without a limit the app's own filter keeps the same rows
        ToolUse = ToolUse,
        ShowIncompatible = ShowIncompatible,
        Providers = Providers ?? [],
        Limit = Limit,
        Sort = string.Equals(Sort, SortKey.Default.Value, StringComparison.OrdinalIgnoreCase) ? null : Sort,
    };

    /// <summary>True when the view needs llmfit's unrounded parameter counts (<see cref="RawParams"/>): the size
    /// buckets, or the Params order in the ascending direction.</summary>
    public bool NeedsRawParams => Source == ModelsSource.Fit &&
        (Filters.ParamsBuckets is not null || (Reversed && string.Equals(Sort, "params", StringComparison.OrdinalIgnoreCase)));

    /// <summary>The <c>list --sort</c> value, or null for llmfit's default (date).</summary>
    public string? ToListSort() =>
        SortKey.CatalogueKeys.Contains(Sort, StringComparer.OrdinalIgnoreCase) ? Sort : null;

    /// <summary>True when the llmfit call behind <paramref name="other"/> is the same as this one, so only the
    /// in-app filters, order or search changed.</summary>
    public bool SameCall(ModelsQuery other) => Source == other.Source && (Source == ModelsSource.Catalogue
        ? ToListSort() == other.ToListSort()
        : ToFitOptions() is var a && other.ToFitOptions() is var b && a.Perfect == b.Perfect && a.ToolUse == b.ToolUse
          && a.ShowIncompatible == b.ShowIncompatible && a.Limit == b.Limit && a.Sort == b.Sort
          && a.Providers.SequenceEqual(b.Providers, StringComparer.OrdinalIgnoreCase));
}

/// <summary>The top picks' <c>recommend</c> flags (main.rs:786-830). Null or empty = llmfit's default.</summary>
public sealed record PicksQuery
{
    /// <summary>llmfit's own defaults: no flag.</summary>
    public static readonly PicksQuery Default = new();

    /// <summary>What the page starts with: only models llmfit rates for llama.cpp (<c>--runtime llamacpp</c>), because that
    /// is what Get models can download and run. On a PC with an NVIDIA card llmfit also rates models for vLLM, which this
    /// app cannot run. On other PCs the picks are the same with and without it.</summary>
    public static readonly PicksQuery Start = new() { Runtime = "llamacpp", Providers = ModelsQuery.Start.Providers };

    /// <summary>llmfit's default limit for recommend.</summary>
    public const int DefaultLimit = 5;

    public int? Limit { get; init; }

    /// <summary>general, coding, reasoning, chat, multimodal, embedding.</summary>
    public string? UseCase { get; init; }

    /// <summary>perfect, good, marginal (llmfit's default is marginal).</summary>
    public string? MinFit { get; init; }

    /// <summary>mlx, llamacpp, vllm, bitnetcpp, any (llmfit's default is any).</summary>
    public string? Runtime { get; init; }

    /// <summary><c>--force-runtime</c>: mlx, llamacpp, vllm, bitnetcpp.</summary>
    public string? ForceRuntime { get; init; }

    /// <summary>vision, tool_use, audio, tts. llmfit requires all of them.</summary>
    public IReadOnlyList<string> Capabilities { get; init; } = [];

    /// <summary>License names as typed, for example apache-2.0, mit.</summary>
    public IReadOnlyList<string> Licenses { get; init; } = [];

    /// <summary><c>--output-llamacpp</c>.</summary>
    public bool OutputLlamaCpp { get; init; }

    /// <summary>Only models from these llmfit providers, or null for everyone's. <c>recommend</c> has no provider flag:
    /// see <see cref="PicksFromFit"/>.</summary>
    public IReadOnlyList<string>? Providers { get; init; }

    /// <summary>The "What do you want it for?" buttons, in order: the word on the button, llmfit's <c>--use-case</c> (null =
    /// no flag) and the tooltip.</summary>
    public static readonly IReadOnlyList<(string Label, string? UseCase, string Tip)> Purposes =
    [
        ("Everything", null, "The best models of every kind"),
        ("General", "general", "Everyday questions and writing (llmfit's use case General)"),
        ("Coding", "coding", "Writing and explaining code (llmfit's use case Coding)"),
        ("Reasoning", "reasoning", "Harder problems, worked out step by step (llmfit's use case Reasoning)"),
        ("Chat", "chat", "Conversation and following instructions (llmfit's use case Chat)"),
        ("Images", "multimodal", "Models that can also work with pictures (llmfit's use case Multimodal)"),
        ("Search", "embedding", "Models that help search your own text (llmfit's use case Embedding)"),
    ];

    /// <summary>The plain sentence over the picks.</summary>
    public string Sentence()
    {
        var purpose = Purposes.FirstOrDefault(p => p.UseCase is not null && string.Equals(p.UseCase, UseCase, StringComparison.OrdinalIgnoreCase)).Label;
        return "Picked by llmfit for this PC" + (purpose is null ? "" : $", for {purpose.ToLowerInvariant()}")
            + (Providers is null ? "" : ", from well-known makers")
            + (Runtime is null ? "" : ", estimated for " + LlmFitTerms.ShowRuntime(Runtime));
    }

    /// <summary>The line in place of the picks when llmfit has none.</summary>
    public string NoPicks() => "llmfit found no model for this choice that fits this PC."
        + (Providers is null ? "" : " Well-known makers is on. Turn it off to see models from everyone.");

    /// <summary>The llmfit command that gives the same picks, for the tooltip.</summary>
    public string CommandText()
    {
        var command = "llmfit recommend" + string.Concat(LlmFitCommands.Recommend(ToRecommendOptions(wholeRanking: false)).Flags.Select(f => " " + f));
        return "The same as: " + command + (Providers is null ? "" : ", keeping only llmfit's providers " + string.Join(", ", Providers));
    }

    public static readonly IReadOnlyList<string> UseCases = ["general", "coding", "reasoning", "chat", "multimodal", "embedding"];
    public static readonly IReadOnlyList<string> MinFits = ["perfect", "good", "marginal"];
    public static readonly IReadOnlyList<string> Runtimes = ["any", "llamacpp", "mlx", "vllm", "bitnetcpp"];
    public static readonly IReadOnlyList<string> ForceRuntimes = ["llamacpp", "mlx", "vllm", "bitnetcpp"];
    public static readonly IReadOnlyList<string> CapabilityCodes = ["vision", "tool_use", "audio", "tts"];

    /// <summary>The flags of the call. With a provider choice it asks for the whole ranking, and the first ones from those
    /// providers are kept (<see cref="PicksFromFit.KeepProviders"/>).</summary>
    public RecommendOptions ToRecommendOptions() => ToRecommendOptions(wholeRanking: Providers is not null);

    private RecommendOptions ToRecommendOptions(bool wholeRanking) => new()
    {
        Limit = wholeRanking ? PicksFromFit.WholeRanking : Limit,
        UseCase = Blank(UseCase),
        MinFit = Blank(MinFit),
        Runtime = Blank(Runtime),
        ForceRuntime = Blank(ForceRuntime),
        Capabilities = Capabilities,
        Licenses = Licenses,
        OutputLlamaCpp = OutputLlamaCpp,
    };

    /// <summary>True when both ask llmfit for the same picks: the same command line, and the same number from the same
    /// providers.</summary>
    public bool SameCall(PicksQuery? other) => other is not null && Limit == other.Limit &&
        (Providers is null) == (other.Providers is null) &&
        (Providers is null || Providers.SequenceEqual(other.Providers!, StringComparer.OrdinalIgnoreCase)) &&
        LlmFitCommands.Recommend(ToRecommendOptions()).ToArgumentList()
            .SequenceEqual(LlmFitCommands.Recommend(other.ToRecommendOptions()).ToArgumentList(), StringComparer.Ordinal);

    /// <summary>True when any flag differs from llmfit's defaults.</summary>
    public bool IsCustom => ToRecommendOptions(wholeRanking: false) is var o && (o.Limit is not null || o.UseCase is not null || o.MinFit is not null
        || o.Runtime is not null || o.ForceRuntime is not null || o.Capabilities.Count > 0 || o.Licenses.Count > 0 || o.OutputLlamaCpp);

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
