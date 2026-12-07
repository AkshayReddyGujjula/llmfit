using LlmFitWindows.Core.Wire;

namespace LlmFitWindows.Core.ViewState.Models;

/// <summary>
/// llmfit's unrounded parameter counts, read from <c>list --json</c> (<c>parameters_raw</c>), by model name.
/// <c>fit --json</c> prints <c>params_b</c> rounded to two decimals (serve_shared.rs:48), but the terminal UI's size
/// buckets (tui_app.rs:2069) and llmfit's Params sort (fit.rs:2102-2108) use the unrounded <c>params_b()</c>. That is
/// <c>parameters_raw / 1e9</c> unless llmfit took the size from the name instead (models.rs:1427-1461), and then the
/// printed value is already exact. So a raw count is used only when it rounds to the printed <c>params_b</c>.
/// Only the name to count map is kept, never the 20 000 catalogue rows.
/// </summary>
public sealed class RawParams
{
    private readonly Dictionary<string, long> _raw;

    private RawParams(Dictionary<string, long> raw) => _raw = raw;

    /// <summary>How many catalogue rows had a raw count.</summary>
    public int Count => _raw.Count;

    /// <summary>The map from llmfit's <c>list</c> rows. The first row with a name wins.</summary>
    public static RawParams From(IEnumerable<CatalogModel?> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var raw = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var r in rows)
            if (r?.Name is { } name && r.ParametersRaw?.AsLong is long n) raw.TryAdd(name, n);
        return new RawParams(raw);
    }

    /// <summary>The map from the catalogue rows the page already holds (the Catalogue tab's <c>list</c> load).</summary>
    public static RawParams From(IEnumerable<ModelRowView> catalogueRows) =>
        From(catalogueRows.Select(r => r.CatalogSource));

    /// <summary>llmfit's <c>params_b()</c> for a fit row: the raw count in billions when it rounds to the printed
    /// <c>params_b</c> at two decimals (round2, serve_shared.rs:216-218), else the printed value. Null when llmfit
    /// printed no <c>params_b</c>.</summary>
    public double? ParamsB(FitModel m)
    {
        if (m.ParamsB is not { } printed) return null;
        var json = printed.Value;
        if (m.Name is { } name && _raw.TryGetValue(name, out var n))
        {
            var b = n / 1_000_000_000.0;
            if (Round2(b) == json) return b;
        }
        return json;
    }

    /// <summary>The parameter count a filter or sort uses: the raw one when <paramref name="raw"/> is given, else the
    /// printed (rounded) <c>params_b</c>.</summary>
    public static double? Of(FitModel m, RawParams? raw) => raw is not null ? raw.ParamsB(m) : m.ParamsB?.Value;

    /// <summary>llmfit's round2: <c>(v * 100.0).round() / 100.0</c>, halves away from zero as Rust's f64::round.</summary>
    public static double Round2(double v) => Math.Round(v * 100.0, MidpointRounding.AwayFromZero) / 100.0;
}
