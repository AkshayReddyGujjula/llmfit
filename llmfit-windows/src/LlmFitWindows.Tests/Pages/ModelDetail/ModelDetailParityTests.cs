using System.Diagnostics;
using System.Text;
using System.Text.Json;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.ModelDetail;
using LlmFitWindows.Core.Wire;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.ModelDetail;

[Collection(ProcessCollection.Name)]
public sealed class ModelDetailParityTests
{
    private const string TestModel = "Qwen/Qwen2.5-7B-Instruct";

    private static string? FindRealEngine()
    {
        var env = Environment.GetEnvironmentVariable(EngineLocator.OverrideVariable);
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env.Trim().Trim('"')))
            return Path.GetFullPath(env.Trim().Trim('"'));

        var bundled = Path.Combine(TestPaths.AppRoot, "engine", "llmfit.exe");
        if (File.Exists(bundled)) return bundled;

        if (File.Exists(TestPaths.BuiltEngine)) return TestPaths.BuiltEngine;
        return null;
    }

    [Fact]
    public async Task Real_engine_info_matches_view_state_values_exactly()
    {
        var exe = FindRealEngine();
        if (exe is null) return; // Skip cleanly when no real engine is present on this machine.

        // 1. Run llmfit info --json directly and read the raw JSON tokens.
        var rawJson = await RunRawAsync(exe, ["--no-dashboard", "info", TestModel, "--json"]);
        using var rawDoc = JsonDocument.Parse(rawJson);
        var rawModel = rawDoc.RootElement.GetProperty("models")[0];

        // 2. Run the app's own loader against the same real engine.
        using var runner = new LlmFitRunner(exe);
        var state = await ModelDetailLoader.LoadAsync(new LlmFitClient(runner), TestModel);

        Assert.Equal(ModelDetailStateKind.Ready, state.Kind);
        var m = state.Model!;

        Assert.Equal(RawString(rawModel, "name"), m.Name);
        Assert.Equal(RawString(rawModel, "provider"), m.Provider);
        Assert.Equal(RawString(rawModel, "parameter_count"), m.ParameterCount);
        Assert.Equal(RawString(rawModel, "fit_label") ?? RawString(rawModel, "fit_level"), m.FitLabel);
        Assert.Equal(RawString(rawModel, "run_mode_label") ?? RawString(rawModel, "run_mode"), m.RunModeLabel);
        Assert.Equal(RawString(rawModel, "runtime_label") ?? RawString(rawModel, "runtime"), m.RuntimeLabel);
        Assert.Equal(RawNumber(rawModel, "memory_required_gb"), m.MemoryRequiredGbText);
        Assert.Equal(RawNumber(rawModel, "memory_available_gb"), m.MemoryAvailableGbText);
        Assert.Equal(RawNumber(rawModel, "utilization_pct"), m.UtilizationPctText);
        Assert.Equal(RawNumber(rawModel, "estimated_tps"), m.EstimatedTpsText);
        Assert.Equal(RawNumber(rawModel, "score"), m.ScoreText);
        Assert.Equal(RawNumber(rawModel, "disk_size_gb"), m.DiskSizeGbText);
        Assert.Equal(RawString(rawModel, "best_quant") ?? "-", m.BestQuantText);
        Assert.Equal(RawString(rawModel, "quantization") ?? "-", m.QuantizationText);
        Assert.Equal(RawNumber(rawModel, "context_length"), m.ContextLengthText);
        Assert.Equal(RawNumber(rawModel, "effective_context_length"), m.EffectiveContextLengthText);
        Assert.Equal(RawNumber(rawModel, "usable_context"), m.UsableContextText);

        var rawScores = rawModel.GetProperty("score_components");
        Assert.Equal(RawNumber(rawScores, "quality"), m.QualityScoreText);
        Assert.Equal(RawNumber(rawScores, "speed"), m.SpeedScoreText);
        Assert.Equal(RawNumber(rawScores, "fit"), m.FitScoreText);
        Assert.Equal(RawNumber(rawScores, "context"), m.ContextScoreText);
    }

    [Fact]
    public void Ui_state_files_parse_cleanly_and_contain_no_em_dashes()
    {
        var statesDir = Path.Combine(TestPaths.AppRoot, "tests", "ui-states");
        var files = Directory.GetFiles(statesDir, "model-detail-*.json");
        Assert.True(files.Length >= 5, "Expected filled and error UI states for ModelDetail.");

        foreach (var file in files)
        {
            var text = File.ReadAllText(file, Encoding.UTF8);
            Assert.DoesNotContain('\u2014', text);
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            Assert.Equal("ModelDetail", root.GetProperty("page").GetString());
            var param = root.TryGetProperty("parameter", out var p) ? p.GetString() : null;
            var data = root.TryGetProperty("data", out var d) ? d : (JsonElement?)null;
            var viewState = ModelDetailViewStateBuilder.FromStateData(param, data);
            Assert.NotEqual(ModelDetailStateKind.NoModelSelected, viewState.Kind);
        }
    }

    private static async Task<string> RunRawAsync(string exe, string[] args)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetTempPath(),
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Could not start llmfit.");
        var stdoutTask = proc.StandardOutput.ReadToEndAsync();
        var stderrTask = proc.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await proc.WaitForExitAsync(cts.Token);
        var stdout = await stdoutTask;
        var stderr = await stderrTask;
        Assert.True(proc.ExitCode == 0, $"llmfit exited {proc.ExitCode}: {stderr}");
        return stdout;
    }

    private static string? RawString(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static string RawNumber(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetRawText() : LlmNumber.Missing;
}
