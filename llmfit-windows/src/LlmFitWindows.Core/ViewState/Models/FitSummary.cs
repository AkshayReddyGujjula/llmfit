using System.Globalization;
using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Core.ViewState.Models;

/// <summary>
/// How many of the models llmfit scored are Perfect, Good, Marginal and Too Tight: a plain count of the
/// <c>fit_level</c> llmfit printed on each row of a <c>fit</c> call. Rows llmfit marks as not runnable at all
/// (<c>--show-incompatible</c>) and levels this app does not know are left out, so the parts always add up to
/// <see cref="Total"/>.
/// </summary>
public sealed record FitSummary(int Perfect, int Good, int Marginal, int TooTight)
{
    public int Total => Perfect + Good + Marginal + TooTight;

    public static FitSummary From(IReadOnlyList<ModelRowView> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        int perfect = 0, good = 0, marginal = 0, tight = 0;
        foreach (var r in rows)
        {
            if (r.NonRunnable) continue;
            switch (r.Fit)
            {
                case FitLevel.Perfect: perfect++; break;
                case FitLevel.Good: good++; break;
                case FitLevel.Marginal: marginal++; break;
                case FitLevel.TooTight: tight++; break;
            }
        }
        return new FitSummary(perfect, good, marginal, tight);
    }

    /// <summary>A count for the page: "9,659".</summary>
    public static string Show(int n) => n.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>What the bar counts: every model llmfit scored for this PC, or only the narrowed rows in the table.</summary>
    public string Caption(bool everyModel) => everyModel
        ? $"{Show(Total)} models checked for this PC"
        : $"{Show(Total)} models counted: only the ones in the table below, which is filtered";
}

/// <summary>What the page reads once from all of a table call's rows. Worked out on the worker thread that parsed them,
/// never on the window's.</summary>
public sealed record TableFacts(IReadOnlyList<string> ProviderOptions, IReadOnlyList<string> QuantOptions, FitSummary Summary)
{
    public static TableFacts From(IReadOnlyList<ModelRowView> rows) =>
        new(ModelsView.ProvidersIn(rows), ModelsView.QuantsIn(rows), FitSummary.From(rows));
}
