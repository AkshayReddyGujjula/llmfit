using System.Text.Json;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Models;
using LlmFitWindows.Core.Wire;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.Models;

/// <summary>
/// Gate 4, "same numbers as llmfit", for the Models page: one real <c>fit --json</c> run (every model, about 33 MB),
/// read twice from the same bytes: as raw JSON tokens (the reference, never through the app's wire types) and through
/// the page's own pipeline (parser, rows, default view). Every row's name, fit level, memory, speed, score and run mode
/// must be exactly what llmfit printed, in llmfit's order. Skips cleanly when no real engine is on this machine.
/// </summary>
[Collection(ProcessCollection.Name)]
public sealed class ModelsParityTests
{
    private static string? FindRealEngine()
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

    [Fact]
    public async Task Every_fit_row_shows_llmfits_values_exactly()
    {
        var exe = FindRealEngine();
        if (exe is null) return; // Skip cleanly: no real engine on this machine.

        using var runner = new LlmFitRunner(exe, TimeSpan.FromMinutes(3));
        // The page's own call (plain fit --json, the default query), captured as bytes.
        var inv = LlmFitCommands.Fit(ModelsQuery.Default.ToFitOptions());
        Assert.Equal("--no-dashboard fit --json", string.Join(' ', inv.ToArgumentList()));
        var r = await runner.RunAsync(inv, Bytes);
        Assert.True(r.IsOk, r.Message);
        var bytes = r.Value!;

        // The app's side: the same parser and pipeline the page uses.
        var rows = ModelsLoad.FitRows(LlmFitParsers.ParseBytes(LlmFitParsers.Fit, bytes));
        var shown = ModelsView.Build(ModelsQuery.Default, rows, null).Rows;

        // The reference: llmfit's raw tokens.
        using var raw = JsonDocument.Parse(bytes);
        var models = raw.RootElement.GetProperty("models");
        Assert.Equal(models.GetArrayLength(), shown.Count);
        Assert.True(shown.Count > 100, "a full fit run returns the whole compatible catalogue");

        var i = 0;
        foreach (var m in models.EnumerateArray())
        {
            var row = shown[i++];
            var where = $"row {i - 1} ({row.Name})";
            Assert.True(m.GetProperty("name").GetString() == row.Name, where + " name");
            var unsupported = Str(m, "runtime") == "unsupported";
            Assert.True((unsupported ? "Non-runnable" : Str(m, "fit_label") ?? Str(m, "fit_level")) == row.FitText, where + " fit");
            Assert.True(Num(m, "memory_required_gb") == row.MemoryGb, where + " memory");
            Assert.True(Num(m, "memory_available_gb") == row.AvailableGb, where + " available memory");
            Assert.True(Num(m, "utilization_pct") == row.MemPct, where + " mem %");
            Assert.True(Num(m, "score") == row.Score, where + " score");
            Assert.True(Speed(m) == row.Tps, where + " speed");
            Assert.True((unsupported ? "-" : Str(m, "run_mode_label") ?? Str(m, "run_mode")) == row.Mode, where + " run mode");
            Assert.True((Str(m, "best_quant") ?? "-") == row.Quant, where + " quant");
            Assert.True(m.GetProperty("installed").GetBoolean() == row.Installed, where + " installed");
        }
    }

    private static string? Str(JsonElement m, string key) =>
        m.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static string Num(JsonElement m, string key) =>
        m.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetRawText() : "-";

    /// <summary>display.rs:751-757: measured tok_s, "-" for a refused layout, else estimated_tps.</summary>
    private static string Speed(JsonElement m)
    {
        if (m.TryGetProperty("measured_tps", out var mt) && mt.ValueKind == JsonValueKind.Object) return Num(mt, "tok_s");
        if (m.TryGetProperty("layout_refusal", out var lr) && lr.ValueKind != JsonValueKind.Null) return "-";
        return Num(m, "estimated_tps");
    }
}
