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
        "Shows only models from DeepSeek, Microsoft, Google, Meta, Alibaba (Qwen), Mistral AI, NVIDIA, IBM Granite and OpenAI, "
        + "in the top picks and in the table. This is llmfit's own provider filter. Off shows everyone's models, community versions included.");

    /// <summary>True when <paramref name="providers"/> is exactly this choice, in any order.</summary>
    public static bool IsChoice(IReadOnlyList<string>? providers) => providers is not null && providers.Count == Providers.Count
        && providers.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(Providers);

    /// <summary>llmfit's own rule for <c>--providers</c> (models.rs matches_provider_filter): the model's provider or one
    /// of its GGUF providers is in the list, whatever the case.</summary>
    public static bool Matches(FitModel m, IReadOnlyList<string> providers)
    {
        bool In(string? p) => p is not null && providers.Any(x => string.Equals(x.Trim(), p, StringComparison.OrdinalIgnoreCase));
        return In(m.Provider) || (m.GgufSources?.Any(s => In(s?.Provider)) ?? false);
    }
}
