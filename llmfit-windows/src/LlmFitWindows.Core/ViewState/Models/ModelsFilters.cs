using System.Globalization;
using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Core.ViewState.Models;

/// <summary>The terminal UI's fit filter (tui_app.rs:759-803, key f). Perfect is passed to llmfit as
/// <c>fit --perfect</c> only together with a limit, where it changes which rows llmfit returns; else it is, like the others,
/// a filter on the rows already loaded (the same rows in the same order, without a new llmfit run). The others are the terminal UI's own rule on the returned <c>fit_level</c>
/// (tui_app.rs:2006-2014). "TQ+ Fit" is left out: it reads <c>fits_with_turboquant</c>, which llmfit's JSON does not
/// carry.</summary>
public enum FitFilter { All, Runnable, Perfect, Good, Marginal, TooTight }

/// <summary>The terminal UI's availability filter (tui_app.rs:809-837, key a).</summary>
public enum AvailabilityFilter { All, HasGguf, Installed }

/// <summary>The terminal UI's tensor-parallel filter (tui_app.rs:842-880, key T).</summary>
public enum TpFilter { All, Tp2, Tp3, Tp4 }

/// <summary>
/// The filters llmfit has no command-line flag for, applied to the rows llmfit returned with the terminal UI's own
/// rule from <c>llmfit-tui/src/tui_app.rs</c> <c>apply_filters()</c> (lines 1936-2175): same fields, same thresholds,
/// same bucket edges. A list filter (quantisation, run mode, size) is null when every value is selected (the
/// terminal UI's default: no filter). A set with nothing in it means no value is selected, so no row matches, as in
/// the terminal UI (its <c>any</c> over an all-false selection is false, tui_app.rs:2036-2088).
/// </summary>
public sealed record ModelsFilters
{
    public static readonly ModelsFilters None = new();

    public FitFilter Fit { get; init; } = FitFilter.All;
    public AvailabilityFilter Availability { get; init; } = AvailabilityFilter.All;
    public TpFilter Tp { get; init; } = TpFilter.All;

    /// <summary>Quantisations to keep (compared with <c>best_quant</c>, tui_app.rs:2036-2047). Null = all; empty = none.</summary>
    public IReadOnlySet<string>? Quants { get; init; }

    /// <summary>Run modes to keep (compared with the run mode text, tui_app.rs:2049-2061). Null = all; empty = none.</summary>
    public IReadOnlySet<string>? RunModes { get; init; }

    /// <summary>Parameter buckets to keep (indexes into <see cref="ParamsBucketLabels"/>, tui_app.rs:2063-2088).
    /// Null = all; empty = none.</summary>
    public IReadOnlySet<int>? ParamsBuckets { get; init; }

    /// <summary>The params range inputs, as typed (tui_app.rs:2147-2158). Blank = no bound.</summary>
    public string ParamsMin { get; init; } = "";
    public string ParamsMax { get; init; } = "";

    /// <summary>The Mem % range inputs, as typed (tui_app.rs:2160-2171). Blank = no bound.</summary>
    public string MemPctMin { get; init; } = "";
    public string MemPctMax { get; init; } = "";

    /// <summary>The terminal UI's run modes, in its order (tui_app.rs:1480-1488).</summary>
    public static readonly IReadOnlyList<string> RunModeOptions = ["GPU", "MoE", "CPU+GPU", "CPU", "TP", "PP", "TP+PP"];

    /// <summary>The terminal UI's parameter buckets (tui_app.rs:1491-1499).</summary>
    public static readonly IReadOnlyList<string> ParamsBucketLabels = ["<3B", "3-7B", "7-14B", "14-30B", "30-70B", "70B+"];

    /// <summary>The terminal UI's fit filter labels (tui_app.rs:770-781).</summary>
    public static string Label(FitFilter f) => f switch
    {
        FitFilter.All => "All",
        FitFilter.Runnable => "Runnable",
        FitFilter.Perfect => "Perfect",
        FitFilter.Good => "Good",
        FitFilter.Marginal => "Marginal",
        _ => "Too Tight",
    };

    /// <summary>The terminal UI's availability labels (tui_app.rs:817-823).</summary>
    public static string Label(AvailabilityFilter a) => a switch
    {
        AvailabilityFilter.All => "All",
        AvailabilityFilter.HasGguf => "GGUF Avail",
        _ => "Installed",
    };

    /// <summary>The terminal UI's TP labels (tui_app.rs:850-857).</summary>
    public static string Label(TpFilter t) => t switch
    {
        TpFilter.All => "All",
        TpFilter.Tp2 => "TP=2",
        TpFilter.Tp3 => "TP=3",
        _ => "TP=4",
    };

    /// <summary>True when an advanced (F popup) filter is set: quant, run mode, bucket, TP or a range.</summary>
    public bool HasAdvanced => Quants is not null || RunModes is not null || ParamsBuckets is not null || Tp != TpFilter.All
                               || HasRange;

    /// <summary>True when a params or Mem % range is set.</summary>
    public bool HasRange => !string.IsNullOrWhiteSpace(ParamsMin) || !string.IsNullOrWhiteSpace(ParamsMax)
                            || !string.IsNullOrWhiteSpace(MemPctMin) || !string.IsNullOrWhiteSpace(MemPctMax);

    /// <summary>True when any filter on this record hides rows.</summary>
    public bool IsActive => Fit != FitFilter.All || Availability != AvailabilityFilter.All || HasAdvanced;

    /// <summary>True when <paramref name="row"/> passes every filter. Catalogue rows (no fit fields) pass only when no
    /// filter that needs a fit field is set. <paramref name="raw"/> gives the size buckets llmfit's unrounded
    /// parameter count; without it they read the printed (rounded) <c>params_b</c>.</summary>
    public bool Matches(ModelRowView row, RawParams? raw = null)
    {
        var m = row.Source;
        if (m is null) return !IsActive;
        return MatchesFit(m) && MatchesAvailability(m) && MatchesTp(m) && MatchesQuant(m) && MatchesRunMode(m)
               && MatchesBucket(m, raw) && MatchesRanges(m);
    }

    /// <summary>tui_app.rs:2006-2014. With a limit, Perfect is also passed to llmfit as <c>--perfect</c>.</summary>
    internal bool MatchesFit(FitModel m) => Fit switch
    {
        FitFilter.All => true,
        FitFilter.Runnable => m.Fit != FitLevel.TooTight,
        FitFilter.Perfect => m.Fit == FitLevel.Perfect,
        FitFilter.Good => m.Fit == FitLevel.Good,
        FitFilter.Marginal => m.Fit == FitLevel.Marginal,
        _ => m.Fit == FitLevel.TooTight,
    };

    /// <summary>tui_app.rs:2017-2021: GGUF Avail = non-empty <c>gguf_sources</c>; Installed = <c>installed</c>.</summary>
    internal bool MatchesAvailability(FitModel m) => Availability switch
    {
        AvailabilityFilter.All => true,
        AvailabilityFilter.HasGguf => m.GgufSources is { Count: > 0 },
        _ => m.Installed == true,
    };

    /// <summary>tui_app.rs:873-879 TpFilter::matches calls <c>supports_tp(n)</c>; llmfit prints every valid degree in
    /// 1..=8 as <c>supports_tp</c> (models.rs:1235), so the rule is "n is in that list".</summary>
    internal bool MatchesTp(FitModel m)
    {
        var n = Tp switch { TpFilter.Tp2 => 2, TpFilter.Tp3 => 3, TpFilter.Tp4 => 4, _ => 0 };
        if (n == 0) return true;
        return m.SupportsTp is { } list && list.Any(x => x.AsLong == n);
    }

    /// <summary>tui_app.rs:2036-2047: the row's <c>best_quant</c> equals a selected quantisation. llmfit's JSON clears
    /// <c>best_quant</c> for a few native low-precision repos (serve_shared.rs:129-140), so those rows match no
    /// quantisation here although the terminal UI compares its internal value.</summary>
    internal bool MatchesQuant(FitModel m) =>
        Quants is null || (m.BestQuant is { } q && Quants.Contains(q));

    /// <summary>tui_app.rs:2049-2061 compares <c>run_mode_text()</c>, which llmfit prints as <c>run_mode_label</c>
    /// (serve_shared.rs:59) and, without <c>--codes</c>, as <c>run_mode</c> too (display.rs:931-932).</summary>
    internal bool MatchesRunMode(FitModel m)
    {
        if (RunModes is null) return true;
        var text = m.RunModeLabel ?? m.RunMode;
        return text is not null && RunModes.Contains(text);
    }

    /// <summary>tui_app.rs:2063-2088: the bucket of llmfit's <c>params_b()</c> with edges 3, 7, 14, 30 and 70.</summary>
    internal bool MatchesBucket(FitModel m, RawParams? raw)
    {
        if (ParamsBuckets is null) return true;
        return RawParams.Of(m, raw) is { } p && ParamsBuckets.Contains(BucketOf(p));
    }

    /// <summary>The bucket index for a parameter count in billions (tui_app.rs:2073-2085).</summary>
    public static int BucketOf(double paramsB) =>
        paramsB < 3.0 ? 0 : paramsB < 7.0 ? 1 : paramsB < 14.0 ? 2 : paramsB < 30.0 ? 3 : paramsB < 70.0 ? 4 : 5;

    /// <summary>tui_app.rs:2147-2171: a bound that is blank is ignored; a bound that does not parse falls back to
    /// 0 (min) or the largest number (max), as the terminal UI does. The page compares llmfit's printed
    /// <c>params_b</c> (2 dp) and <c>utilization_pct</c> (1 dp); the terminal UI compares the unrounded values, so a
    /// row within that rounding of a bound can fall on the other side.</summary>
    internal bool MatchesRanges(FitModel m)
    {
        if (!HasRange) return true;
        var p = m.ParamsB?.Value ?? 0.0;
        var mem = m.UtilizationPct?.Value ?? 0.0;
        return InRange(p, ParamsMin, ParamsMax) && InRange(mem, MemPctMin, MemPctMax);
    }

    private static bool InRange(double v, string min, string max)
    {
        var minOk = string.IsNullOrWhiteSpace(min) || v >= Parse(min, 0.0);
        var maxOk = string.IsNullOrWhiteSpace(max) || v <= Parse(max, double.MaxValue);
        return minOk && maxOk;
    }

    private static double Parse(string s, double fallback) =>
        double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    /// <summary>The active range filters as the terminal UI spells them (tui_app.rs:2306-2331
    /// advanced_range_labels): "7–30B", "≤2B", "mem≥50%".</summary>
    public IReadOnlyList<string> RangeLabels()
    {
        static string? Range(string min, string max, string prefix, string unit)
        {
            min = min.Trim();
            max = max.Trim();
            return (min.Length == 0, max.Length == 0) switch
            {
                (false, false) => $"{prefix}{min}–{max}{unit}",
                (false, true) => $"{prefix}≥{min}{unit}",
                (true, false) => $"{prefix}≤{max}{unit}",
                _ => null,
            };
        }
        return new[] { Range(ParamsMin, ParamsMax, "", "B"), Range(MemPctMin, MemPctMax, "mem", "%") }
            .Where(s => s is not null).Select(s => s!).ToList();
    }
}
