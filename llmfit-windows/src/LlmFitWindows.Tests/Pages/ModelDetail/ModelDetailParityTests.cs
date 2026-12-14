using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.ModelDetail;
using LlmFitWindows.Core.Wire;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.ModelDetail;

[Collection(ProcessCollection.Name)]
public sealed class ModelDetailParityTests
{
    private const string TestModel = "Qwen/Qwen2.5-7B-Instruct";
    private const string MoeModel = "cloudyu/Mixtral_7Bx4_MOE_DPO";

    [LiveEngineFact]
    public async Task Real_engine_info_matches_every_value_the_page_shows()
    {
        var exe = LiveEngines.Require();

        // 1. llmfit info --json: the raw tokens.
        var rawJson = await RunRawAsync(exe, ["--no-dashboard", .. PinnedArgs, "info", TestModel, "--json"]);
        using var rawDoc = JsonDocument.Parse(rawJson);
        var rawModel = rawDoc.RootElement.GetProperty("models")[0];

        // 2. llmfit info as text: labels and lines llmfit prints alongside its JSON.
        var text = await RunRawAsync(exe, ["--no-dashboard", .. PinnedArgs, "info", TestModel]);

        // 3. The app's own loader against the same engine.
        using var runner = new LlmFitRunner(exe);
        var state = await ModelDetailLoader.LoadAsync(new LlmFitClient(runner), TestModel, Pinned);

        Assert.Equal(ModelDetailStateKind.Ready, state.Kind);
        var m = state.Model!;

        Assert.Equal(RawString(rawModel, "name"), m.Name);
        Assert.Equal(RawString(rawModel, "provider"), m.Provider);
        Assert.Equal(RawString(rawModel, "parameter_count"), m.ParameterCount);
        Assert.Equal(Require(text, "Parameters"), m.ParameterCount);
        Assert.Equal(RawString(rawModel, "fit_label") ?? RawString(rawModel, "fit_level"), m.FitLabel);
        Assert.EndsWith(m.FitLabel, Require(text, "Status"));
        Assert.Equal(RawString(rawModel, "run_mode_label") ?? RawString(rawModel, "run_mode"), m.RunModeLabel);
        Assert.Equal(Require(text, "Run Mode"), m.RunModeLabel);
        Assert.Equal(RawString(rawModel, "runtime_label") ?? RawString(rawModel, "runtime"), m.RuntimeLabel);
        Assert.StartsWith(m.RuntimeLabel, Require(text, "Runtime"));

        // Every number the page shows is the one llmfit prints in its text report (display.rs), read here with
        // the test's own patterns, not the app's parser. The JSON rounds first, so it can differ by a digit.
        var stripped = StripAnsi(text);
        var overall = Regex.Match(stripped, @"Overall Score:\s*([\d.]+) / 100");
        Assert.True(overall.Success, "llmfit's overall score line is missing from its text output.");
        var parts = Regex.Match(stripped, @"Quality:\s*(\d+)\s+Speed:\s*(\d+)\s+Fit:\s*(\d+)\s+Context:\s*(\d+)");
        Assert.True(parts.Success, "llmfit's score breakdown line is missing from its text output.");
        var memory = Regex.Match(stripped, @"Memory Utilization:\s*([\d.]+)%\s*\(([\d.]+) / ([\d.]+) GB\)");
        Assert.True(memory.Success, "llmfit's memory utilization line is missing from its text output.");
        var disk = Regex.Match(stripped, @"Disk \(est\):\s*([\d.]+) GB");
        Assert.True(disk.Success, "llmfit's disk line is missing from its text output.");
        var baseline = Regex.Match(stripped, @"Baseline Est\. Speed:\s*([\d.]+) tok/s");
        Assert.True(baseline.Success, "llmfit's baseline speed line is missing from its text output.");

        Assert.Equal(overall.Groups[1].Value, m.ScoreText);
        Assert.Equal(parts.Groups[1].Value, m.QualityScoreText);
        Assert.Equal(parts.Groups[2].Value, m.SpeedScoreText);
        Assert.Equal(parts.Groups[3].Value, m.FitScoreText);
        Assert.Equal(parts.Groups[4].Value, m.ContextScoreText);
        Assert.Equal(memory.Groups[1].Value, m.UtilizationPctText);
        Assert.Equal(memory.Groups[2].Value, m.MemoryRequiredGbText);
        Assert.Equal(memory.Groups[3].Value, m.MemoryAvailableGbText);
        Assert.Equal(disk.Groups[1].Value, m.DiskSizeGbText);
        Assert.Equal(baseline.Groups[1].Value, m.EstimatedTpsText);
        // llmfit prints no total in text: the JSON token as written.
        Assert.Equal(RawNumber(rawModel, "total_memory_gb"), m.TotalMemoryGbText);
        Assert.Equal(RawString(rawModel, "best_quant") ?? "-", m.BestQuantText);
        Assert.Equal(Require(text, "Best Quant"), m.BestQuantText);
        Assert.Equal(RawString(rawModel, "quantization") ?? "-", m.QuantizationText);
        Assert.Equal(Require(text, "Quantization"), m.QuantizationText);

        // Context fields are integers in llmfit's JSON and are printed unchanged.
        Assert.Equal(RawNumber(rawModel, "context_length"), m.ContextLengthText);
        Assert.Equal(Number(Require(text, "Context Length"), "Context Length"), m.ContextLengthText);
        Assert.Equal(RawNumber(rawModel, "effective_context_length"), m.EffectiveContextLengthText);
        Assert.Equal(RawNumber(rawModel, "usable_context"), m.UsableContextText);

        // The verify command is llmfit's own line, up to the hint llmfit prints after it.
        var verify = Lines(text).Select(l => l.Trim()).First(l => l.StartsWith("llama-bench ", StringComparison.Ordinal));
        var hint = verify.IndexOf("    (", StringComparison.Ordinal);
        Assert.Equal(hint < 0 ? verify : verify[..hint], m.VerifyCommand);
        Assert.Equal(RawString(rawModel, "license") ?? "-", m.License);
        Assert.Equal(RawString(rawModel, "use_case") ?? "-", m.UseCase);
        Assert.Equal(RawString(rawModel, "category") ?? "-", m.Category);
        Assert.Equal(RawString(rawModel, "format") ?? "-", m.Format);
        Assert.Equal(RawString(rawModel, "ollama_name") ?? "-", m.OllamaName);
    }

    [LiveEngineFact]
    public async Task Real_engine_moe_block_is_shown_verbatim_and_the_json_rows_are_labelled_by_their_own_fields()
    {
        var exe = LiveEngines.Require();

        var rawJson = await RunRawAsync(exe, ["--no-dashboard", .. PinnedArgs, "info", MoeModel, "--json"]);
        using var rawDoc = JsonDocument.Parse(rawJson);
        var rawModel = rawDoc.RootElement.GetProperty("models")[0];

        var text = await RunRawAsync(exe, ["--no-dashboard", .. PinnedArgs, "info", MoeModel]);
        // Extract the MoE Architecture block independently (without calling MoeArchitectureText.ParseLines).
        var expectedLines = ExtractSectionLines(StripAnsi(text), "MoE Architecture:");
        Assert.NotEmpty(expectedLines);
        Assert.Contains(expectedLines, l => l.StartsWith("Experts:", StringComparison.Ordinal));

        using var runner = new LlmFitRunner(exe);
        var state = await ModelDetailLoader.LoadAsync(new LlmFitClient(runner), MoeModel, Pinned);

        Assert.Equal(ModelDetailStateKind.Ready, state.Kind);
        var m = state.Model!;
        Assert.True(m.IsMoe);
        Assert.Equal(expectedLines, m.MoeTextLines);

        var memory = Regex.Match(StripAnsi(text), @"Memory Utilization:\s*([\d.]+)%\s*\(([\d.]+) / ([\d.]+) GB\)");
        Assert.True(memory.Success);
        Assert.Equal(memory.Groups[1].Value, m.UtilizationPctText);
        Assert.Equal(memory.Groups[2].Value, m.MemoryRequiredGbText);
        Assert.Equal(memory.Groups[3].Value, m.MemoryAvailableGbText);
        Assert.Equal(RawNumber(rawModel, "total_memory_gb"), m.TotalMemoryGbText);

        // Verify the actual labels rendered by the MoE card: never Active VRAM or Full model for JSON fields.
        Assert.Equal(
            ["Memory required", "Required plus offloaded", "Offloaded in RAM"],
            m.MoeMemoryRows.Select(r => r.Label).ToArray());
        Assert.Equal(m.MemoryRequiredGbText + " GB", m.MoeMemoryRows[0].Value);
        Assert.Equal(m.TotalMemoryGbText + " GB", m.MoeMemoryRows[1].Value);
        Assert.DoesNotContain(m.MoeMemoryRows, r =>
            r.Label.Contains("Active VRAM", StringComparison.OrdinalIgnoreCase)
            || r.Label.Contains("Full model", StringComparison.OrdinalIgnoreCase));

        // The text block's Active VRAM and the JSON memory_required_gb are different numbers.
        var activeVram = expectedLines.FirstOrDefault(l => l.StartsWith("Active VRAM:", StringComparison.Ordinal));
        if (activeVram is not null)
        {
            var active = Regex.Match(activeVram, @"Active VRAM:\s*([\d.]+) GB");
            Assert.True(active.Success);
            Assert.NotEqual(active.Groups[1].Value, m.MemoryRequiredGbText);
        }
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

    /// <summary>The same machine for every call: llmfit's scores depend on live free RAM, which changes between
    /// the raw calls and the app's own, so the test pins memory, RAM and cores as the Compare parity test does.</summary>
    private static readonly GlobalOptions Pinned = new() { Memory = "16G", Ram = "32G", CpuCores = 8 };

    private static readonly string[] PinnedArgs = [.. Pinned.ToArgs()];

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

    private static IEnumerable<string> Lines(string text) => text.Replace("\r\n", "\n").Split('\n');

    /// <summary>The value after llmfit's <c>label:</c> on the first line carrying it.</summary>
    private static string Require(string text, string label)
    {
        var prefix = label + ":";
        var line = Lines(text).Select(l => l.Trim())
            .FirstOrDefault(l => l.StartsWith(prefix, StringComparison.Ordinal));
        Assert.True(line is not null, $"llmfit's output has no \"{label}:\" line.");
        return line![prefix.Length..].Trim();
    }

    /// <summary>A number at the start of a llmfit value (for example "32768 tokens").</summary>
    private static string Number(string value, string label)
    {
        var m = Regex.Match(value, @"^-?[\d.]+");
        Assert.True(m.Success, $"llmfit's \"{label}\" value is not a number: {value}");
        return m.Value;
    }

    private static string? RawString(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static string RawNumber(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetRawText() : LlmNumber.Missing;

    private static string StripAnsi(string text) => Regex.Replace(text, @"\x1B\[[0-9;]*[A-Za-z]", "");

    private static IReadOnlyList<string> ExtractSectionLines(string text, string heading)
    {
        var all = Lines(text).ToList();
        var start = all.FindIndex(l => string.Equals(l.Trim(), heading, StringComparison.Ordinal));
        if (start < 0) return [];
        var result = new List<string>();
        for (var i = start + 1; i < all.Count; i++)
        {
            var trimmed = all[i].Trim();
            if (trimmed.Length == 0 || trimmed.EndsWith(':')) break;
            result.Add(trimmed);
        }
        return result;
    }
}
