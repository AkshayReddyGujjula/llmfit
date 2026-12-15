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

}

/// <summary>What the fit bar shows: the counts (null = none yet), the sentence beside them, and whether llmfit is working
/// on the counts now.</summary>
public sealed record FitBarView(FitSummary? Counts, string Caption, bool Checking)
{
    /// <param name="every">The counts of the last <c>fit</c> over every model, or null when there is none.</param>
    /// <param name="shown">The rows the table below shows now, after every filter and the search; null when it shows no
    /// rows of a <c>fit</c> call. They are counted only while <paramref name="every"/> is missing.</param>
    /// <param name="fitRunning">True while a <c>fit</c> call runs.</param>
    /// <param name="someMakers">True when the table and the picks hold only some makers: the counts are still of all.</param>
    public static FitBarView From(FitSummary? every, IReadOnlyList<ModelRowView>? shown, bool fitRunning, bool someMakers = false)
    {
        static string Models(int n) => FitSummary.Show(n) + (n == 1 ? " model" : " models");
        if (every is not null) return new(every, Models(every.Total) + " checked for this PC" + (someMakers ? ", from all makers" : ""), false);
        if (shown is not null)
        {
            var some = FitSummary.From(shown);
            return new(some, Models(some.Total) + " counted: only the ones in the table below, which is filtered", false);
        }
        return new(null, fitRunning ? "Checking every model for this PC..." : "The models have not been counted yet.", fitRunning);
    }
}

/// <summary>What the page reads once from all of a table call's rows. Worked out on the worker thread that parsed them,
/// never on the window's.</summary>
public sealed record TableFacts(IReadOnlyList<string> ProviderOptions, IReadOnlyList<string> QuantOptions, FitSummary Summary,
    IReadOnlySet<string> Names, IReadOnlySet<string> Installed)
{
    public static TableFacts From(IReadOnlyList<ModelRowView> rows) =>
        new(ModelsView.ProvidersIn(rows), ModelsView.QuantsIn(rows), FitSummary.From(rows), rows.Where(r => !r.NonRunnable).Select(r => r.Name).ToHashSet(StringComparer.Ordinal),
            rows.Where(r => r.Installed).Select(r => r.Name).ToHashSet(StringComparer.Ordinal));

    /// <summary>The installed models after this call: it is newer for its own rows, and says nothing about the rest.</summary>
    public IReadOnlySet<string> InstalledAfter(IReadOnlySet<string>? before) =>
        (before ?? new HashSet<string>()).Where(n => !Names.Contains(n)).Concat(Installed).ToHashSet(StringComparer.Ordinal);
}
