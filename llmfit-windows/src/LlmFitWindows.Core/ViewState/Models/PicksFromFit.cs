using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Core.ViewState.Models;

/// <summary>
/// The top picks read from a finished <c>fit</c> table instead of a new <c>recommend</c> call, when the two are the same
/// answer. llmfit builds both from the same scores and puts them in the same order: <c>recommend</c> (main.rs
/// run_recommend) keeps the rows that pass its flags, ranks with the same function as <c>fit</c>
/// (fit.rs rank_models_by_fit_opts_col, whose last key is the unique name, so the order never varies) and cuts at the
/// limit. So the first rows of <c>fit</c> that pass recommend's own checks are recommend's picks. A use-case button then
/// answers at once instead of after another full run of llmfit. The live tests compare both for every use case.
/// </summary>
public static class PicksFromFit
{
    /// <summary>The limit that makes <c>recommend</c> print its whole ranking.</summary>
    public const int WholeRanking = 1_000_000;

    /// <summary>True when a <c>fit</c> table for <paramref name="table"/> holds the answer to <paramref name="picks"/>:
    /// the table is in score order with no flag that takes rows away (other than the same providers), and the picks use
    /// only options whose value llmfit prints on each row.</summary>
    public static bool CanAnswer(PicksQuery picks, ModelsQuery? table) =>
        table is { Source: ModelsSource.Fit, ToolUse: false, Limit: null }
        && string.Equals(table.Sort, SortKey.Default.Value, StringComparison.OrdinalIgnoreCase)
        && SameProviders(picks.Providers, table.Providers)
        && picks.Runtime is null or "llamacpp" && picks.ForceRuntime is null && picks.Capabilities.Count == 0 && picks.Licenses.Count == 0
        && !picks.OutputLlamaCpp;

    private static bool SameProviders(IReadOnlyList<string>? a, IReadOnlyList<string>? b) =>
        a is null || b is null ? a is null && b is null : a.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(b);

    /// <summary>The picks in <paramref name="table"/>'s rows.</summary>
    public static PicksLoad Read(PicksQuery picks, ModelsLoad table) => new()
    {
        Load = new ModelsLoad
        {
            Outcome = ModelsOutcome.Ready,
            Rows = table.Rows.Where(r => Passes(r, picks)).Take(picks.Limit ?? PicksQuery.DefaultLimit).ToList(),
            System = table.System,
            Command = table.Command,
            InstalledAt = table.InstalledAt,
        },
    };

    private static bool Passes(ModelRowView r, PicksQuery q)
    {
        if (r.NonRunnable) return false;
        // --min-fit: marginal unless another level was asked for (main.rs run_recommend, min_level).
        var fits = q.MinFit?.ToLowerInvariant() switch
        {
            "perfect" => r.Fit is FitLevel.Perfect,
            "good" => r.Fit is FitLevel.Perfect or FitLevel.Good,
            _ => r.Fit is FitLevel.Perfect or FitLevel.Good or FitLevel.Marginal,
        };
        if (!fits) return false;
        // recommend leaves out models made only for Apple's MLX (models.rs is_mlx_only).
        if (r.Name.Contains("-MLX", StringComparison.OrdinalIgnoreCase) || r.Name.StartsWith("mlx-community/", StringComparison.OrdinalIgnoreCase)) return false;
        // --runtime keeps the rows llmfit rates for that runtime (main.rs run_recommend, runtime_filter).
        if (q.Runtime is { } runtime && r.Source?.RuntimeKind != LlmFitTerms.ParseRuntime(runtime)) return false;
        // --use-case filters on the category llmfit prints (docs/json-output.md).
        return q.UseCase is null || string.Equals(r.UseCase, q.UseCase, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary><c>recommend</c> has no provider flag. For a provider choice the call asks for its whole ranking, and this
    /// keeps the first ones llmfit's own provider rule lets through.</summary>
    internal static FitDocument KeepProviders(FitDocument all, PicksQuery q) => q.Providers is not { } providers ? all
        : all with { Models = (all.Models ?? []).Where(m => m is not null && KnownMakers.Matches(m, providers)).Take(q.Limit ?? PicksQuery.DefaultLimit).ToList() };
}
