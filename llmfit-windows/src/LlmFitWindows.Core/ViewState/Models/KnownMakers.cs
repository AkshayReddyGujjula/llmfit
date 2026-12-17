using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Core.ViewState.Models;

/// <summary>
/// The "Well-known makers" switch: a ready-made choice for llmfit's own provider filter
/// (<c>fit --providers</c>), nothing more. The names are llmfit's provider names (llmfit compares them without case).
/// </summary>
public static class KnownMakers
{
    public static IReadOnlyList<string> Providers { get; } =
        ["DeepSeek", "Microsoft", "Google", "Meta", "Alibaba", "Mistral AI", "nvidia", "ibm-granite", "OpenAI"];

    /// <summary>The list for the (i), in the makers' usual spelling.</summary>
    public static PlainWord Help { get; } = new("Well-known makers",
        "On: the top picks and the table show only models from DeepSeek, Microsoft, Google, Meta, Alibaba (Qwen), Mistral AI, NVIDIA, "
        + "IBM Granite and OpenAI. Off: they show the models of everyone, also the many versions made by the community. "
        + "It is llmfit's own filter by maker.");

    /// <summary>True when <paramref name="providers"/> is exactly this choice, in any order.</summary>
    public static bool IsChoice(IReadOnlyList<string>? providers) => providers is not null && providers.Count == Providers.Count
        && providers.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(Providers);

    /// <summary>The llmfit call that answers <paramref name="query"/>. With only the switch on it is the plain <c>fit</c> over
    /// every model: its rows hold the makers' rows (<see cref="From"/>), the counts are of all models, and turning the switch
    /// off needs no new call. Any other query is its own call.</summary>
    public static ModelsQuery CallFor(ModelsQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return query.IsPlainFit && IsChoice(query.Providers) ? query with { Providers = null } : query;
    }

    /// <summary>The line over the table while the switch is on, or null. <paramref name="every"/> is how many models llmfit
    /// scored in all, when that is known. No numbers while a search or a filter hides some of the rows.</summary>
    public static string? TableLine(ModelsQuery query, int returned, int? every)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.Source != ModelsSource.Fit || !IsChoice(query.Providers)) return null;
        return every is { } all && all >= returned && query.IsPlainFit && !query.HasSearch && !query.Filters.IsActive
            ? $"Well-known makers is on. The table has {FitSummary.Show(returned)} of {FitSummary.Show(all)} models."
            : "Well-known makers is on. The table has only their models.";
    }

    /// <summary>The rows <c>fit --providers</c> would print for this choice, read from a finished <c>fit</c> over every
    /// model: llmfit scores every model first, then drops the others, then ranks what is left in an order that never
    /// varies (main.rs run_fit), so the rows and their order are the same. A live test compares the two.</summary>
    public static ModelsLoad From(ModelsLoad every)
    {
        ArgumentNullException.ThrowIfNull(every);
        var rows = every.Rows.Where(r => r.Source is { } m && Matches(m, Providers)).ToList();
        return every with { Rows = rows, Facts = TableFacts.From(rows) };
    }

    /// <summary>llmfit's own rule for <c>--providers</c> (models.rs matches_provider_filter): the model's provider or one
    /// of its GGUF providers is in the list, whatever the case.</summary>
    public static bool Matches(FitModel m, IReadOnlyList<string> providers)
    {
        bool In(string? p) => p is not null && providers.Any(x => string.Equals(x.Trim(), p, StringComparison.OrdinalIgnoreCase));
        return In(m.Provider) || (m.GgufSources?.Any(s => In(s?.Provider)) ?? false);
    }
}
