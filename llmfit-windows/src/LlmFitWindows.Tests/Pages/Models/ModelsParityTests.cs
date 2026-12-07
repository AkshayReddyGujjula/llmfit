using System.Text.Json;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Models;
using LlmFitWindows.Core.Wire;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.Models;

/// <summary>
/// Gate 4, "same numbers as llmfit", for the Models page: real <c>fit --json</c> runs (every model, about 33 MB),
/// each read twice from the same bytes: as raw JSON tokens (the reference, never through the app's wire types) and
/// through the page's own pipeline (parser, rows, default view). Every row's shown text and the fields the filters read
/// must be exactly what llmfit printed, in llmfit's order. The plain run is the page's default table; the
/// <c>--show-incompatible</c> run adds llmfit's backend-incompatible rows. Reported as skipped, with the reason, when
/// no real engine is on this machine.
/// </summary>
[Collection(ProcessCollection.Name)]
public sealed class ModelsParityTests
{
    internal static string? FindRealEngine()
    {
        var env = Environment.GetEnvironmentVariable(EngineLocator.OverrideVariable);
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env.Trim().Trim('"'))) return Path.GetFullPath(env.Trim().Trim('"'));
        var bundled = Path.Combine(TestPaths.AppRoot, "engine", "llmfit.exe");
        if (File.Exists(bundled)) return bundled;
        return File.Exists(TestPaths.BuiltEngine) ? TestPaths.BuiltEngine : null;
    }

    private static readonly OutputParser<byte[]> Bytes = async (s, ct) =>
    {
        var ms = new MemoryStream();
        await s.CopyToAsync(ms, ct);
        return ms.ToArray();
    };

    [RealEngineFact]
    public async Task Every_fit_row_shows_llmfits_values_exactly()
    {
        var q = ModelsQuery.Default;
        Assert.Equal("--no-dashboard fit --json", string.Join(' ', LlmFitCommands.Fit(q.ToFitOptions()).ToArgumentList()));
        var count = await CompareAsync(q);
        Assert.True(count > 100, "a full fit run returns the whole compatible catalogue");
    }

    [RealEngineFact]
    public async Task Backend_incompatible_rows_show_llmfits_values_exactly()
    {
        var nonRunnable = 0;
        await CompareAsync(ModelsQuery.Default with { ShowIncompatible = true }, row => { if (row.NonRunnable) nonRunnable++; });
        Assert.True(nonRunnable > 0, "fit --show-incompatible prints backend-incompatible rows on this machine");
    }

    /// <summary>Runs the page's own call, then checks every row against llmfit's raw tokens. Returns the row count.</summary>
    private static async Task<int> CompareAsync(ModelsQuery query, Action<ModelRowView>? seen = null)
    {
        using var runner = new LlmFitRunner(FindRealEngine()!, TimeSpan.FromMinutes(3));
        var r = await runner.RunAsync(LlmFitCommands.Fit(query.ToFitOptions()), Bytes);
        Assert.True(r.IsOk, r.Message);
        var bytes = r.Value!;

        // The app's side: the same parser and pipeline the page uses.
        var shown = ModelsView.Build(query, ModelsLoad.FitRows(LlmFitParsers.ParseBytes(LlmFitParsers.Fit, bytes)), null).Rows;

        // The reference: llmfit's raw tokens.
        using var raw = JsonDocument.Parse(bytes);
        var models = raw.RootElement.GetProperty("models");
        Assert.Equal(models.GetArrayLength(), shown.Count);

        var i = 0;
        foreach (var m in models.EnumerateArray())
        {
            var row = shown[i++];
            seen?.Invoke(row);
            var where = $"row {i - 1} ({row.Name})";
            var unsupported = Str(m, "runtime") == "unsupported";
            Same(Str(m, "name"), row.Name, where, "name");
            Same(Str(m, "provider") ?? "-", row.Provider, where, "provider");
            Same(Str(m, "parameter_count") ?? "-", row.Params, where, "params");
            Same(Str(m, "category") ?? "-", row.UseCase, where, "use case");
            Same(Str(m, "release_date") ?? "-", row.Date, where, "date");
            Same(unsupported ? "Non-runnable" : Str(m, "fit_label") ?? Str(m, "fit_level"), row.FitText, where, "fit");
            Same(unsupported, row.NonRunnable, where, "non-runnable");
            Same(Level(Str(m, "fit_level")), row.Fit, where, "fit level (the filters' value)");
            Same(Num(m, "memory_required_gb"), row.MemoryGb, where, "memory");
            Same(Num(m, "memory_available_gb"), row.AvailableGb, where, "available memory");
            Same(Num(m, "utilization_pct"), row.MemPct, where, "mem %");
            Same(Num(m, "disk_size_gb"), row.DiskGb, where, "disk");
            Same(Num(m, "score"), row.Score, where, "score");
            Same(Speed(m, out var measured), row.Tps, where, "speed");
            Same(measured, row.TpsMeasured, where, "measured");
            Same(unsupported ? "-" : Str(m, "run_mode_label") ?? Str(m, "run_mode"), row.Mode, where, "run mode");
            Same(Str(m, "runtime_label") ?? "-", row.Runtime, where, "runtime");
            Same(Str(m, "best_quant") ?? "-", row.Quant, where, "quant");
            Same(Context(m), row.Context, where, "context");
            Same(Str(m, "estimate_confidence_label") ?? Str(m, "estimate_confidence") ?? "-", row.Confidence, where, "confidence");
            Same(m.GetProperty("installed").GetBoolean(), row.Installed, where, "installed");
            // The fields the filters read, as printed.
            Same(Num(m, "params_b"), Text(row.Source!.ParamsB), where, "params_b");
            Same(Str(m, "best_quant"), row.Source.BestQuant, where, "filter quant");
            Same(m.TryGetProperty("gguf_sources", out var gs) && gs.ValueKind == JsonValueKind.Array ? gs.GetArrayLength() : 0,
                row.Source.GgufSources?.Count ?? 0, where, "gguf sources");
        }
        return shown.Count;
    }

    private static void Same<T>(T expected, T actual, string where, string what) =>
        Assert.True(EqualityComparer<T>.Default.Equals(expected, actual), $"{where} {what}: llmfit '{expected}', page '{actual}'");

    private static string? Str(JsonElement m, string key) =>
        m.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;

    private static string Num(JsonElement m, string key) =>
        m.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetRawText() : "-";

    private static string Text(LlmNumber? n) => n?.Text ?? "-";

    /// <summary>llmfit's fit_level words (fit.rs fit_text) and --codes forms, read here without the app's parser.</summary>
    private static FitLevel? Level(string? s) => s switch
    {
        "Perfect" or "perfect" => FitLevel.Perfect,
        "Good" or "good" => FitLevel.Good,
        "Marginal" or "marginal" => FitLevel.Marginal,
        "Too Tight" or "too_tight" => FitLevel.TooTight,
        _ => null,
    };

    /// <summary>display.rs:751-757: measured tok_s, "-" for a refused layout, else estimated_tps.</summary>
    private static string Speed(JsonElement m, out bool measured)
    {
        measured = false;
        if (m.TryGetProperty("measured_tps", out var mt) && mt.ValueKind == JsonValueKind.Object && Num(mt, "tok_s") is not "-" and var tok)
        {
            measured = true;
            return tok;
        }
        if (m.TryGetProperty("layout_refusal", out var lr) && lr.ValueKind != JsonValueKind.Null) return "-";
        return Num(m, "estimated_tps");
    }

    /// <summary>fit.rs:1677 context_display with fit.rs:3082 fmt_ctx_tokens, from the raw tokens.</summary>
    private static string Context(JsonElement m)
    {
        if (!m.TryGetProperty("context_length", out var c) || c.ValueKind != JsonValueKind.Number) return "-";
        static string T(long t) => t >= 1000 ? $"{t / 1000}k" : t.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var native = c.GetInt64();
        var text = T(native);
        if (m.TryGetProperty("usable_context", out var u) && u.ValueKind == JsonValueKind.Number && u.GetInt64() < native) text += "→" + T(u.GetInt64());
        return text;
    }
}

/// <summary>A gate 4 test that needs the real llmfit engine. With none on this machine it is reported as skipped with
/// the reason, never as passed.</summary>
public sealed class RealEngineFactAttribute : FactAttribute
{
    public RealEngineFactAttribute()
    {
        if (ModelsParityTests.FindRealEngine() is null)
            Skip = $"No real llmfit engine on this machine (set {EngineLocator.OverrideVariable}, or put llmfit.exe in engine\\ or build it), so gate 4 did not run.";
    }
}
