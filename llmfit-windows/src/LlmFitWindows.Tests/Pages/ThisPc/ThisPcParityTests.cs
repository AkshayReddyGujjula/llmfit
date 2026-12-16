using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.ThisPc;
using LlmFitWindows.Core.Wire;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.ThisPc;

[Collection(ProcessCollection.Name)]
public sealed class ThisPcParityTests
{
    [LiveEngineFact]
    public async Task Real_engine_system_hardware_profiles_and_doctor_match_every_shown_value()
    {
        var exe = LiveEngines.Require();
        using var runner = new LlmFitRunner(exe);
        var client = new LlmFitClient(runner);

        // ---- System: the app's view against the same llmfit system capture, field by field ----
        var rawSystemJson = await RunRawAsync(exe, ["--no-dashboard", "system", "--json"]);
        using var rawDoc = JsonDocument.Parse(rawSystemJson);
        var rawSys = rawDoc.RootElement.GetProperty("system");
        var systemText = await RunRawAsync(exe, ["--no-dashboard", "system"]);

        var parsedSystem = LlmFitParsers.ParseBytes(LlmFitParsers.System, Encoding.UTF8.GetBytes(rawSystemJson));
        var sys = ThisPcViewStateBuilder.BuildSystem(parsedSystem);

        var cpu = Regex.Match(systemText, @"^CPU: (.+) \((\d+) cores\)$", RegexOptions.Multiline);
        Assert.True(cpu.Success, "llmfit system prints no CPU line.");
        Assert.Equal(cpu.Groups[1].Value, sys.CpuName);
        Assert.Equal(cpu.Groups[2].Value, sys.CpuCoresText);
        Assert.Equal(Number(Field(systemText, "Total RAM")), sys.TotalRamGbText);
        // Available RAM changes between two llmfit runs on a live machine, so compare the format llmfit prints.
        Assert.Matches(@"^\d+\.\d{2}$", Number(Field(systemText, "Available RAM")));
        Assert.Equal(RawNumber(rawSys, "available_ram_gb"), sys.AvailableRamGbText);

        if (sys.HasGpu == true && sys.Gpus.Count == 1)
        {
            var gpuLine = Lines(systemText).Select(l => l.Trim()).First(l => l.StartsWith("GPU: ", StringComparison.Ordinal));
            Assert.Equal(gpuLine["GPU: ".Length..], sys.GpuSummary);
            Assert.Equal(sys.GpuSummary, sys.GpuBarSummary);
        }
        Assert.Equal(rawSys.GetProperty("has_gpu").GetBoolean(), sys.HasGpu);
        Assert.Equal(rawSys.GetProperty("unified_memory").GetBoolean(), sys.UnifiedMemory);
        Assert.Equal(RawNumber(rawSys, "total_ram_gb"), sys.TotalRamGbText);
        Assert.Equal(RawNumber(rawSys, "gpu_vram_gb"), sys.GpuVramGbText);
        Assert.Equal(RawNumber(rawSys, "gpu_available_gb"), sys.GpuAvailableGbText);
        Assert.Equal(RawNumber(rawSys, "gpu_count"), sys.GpuCountText);
        Assert.Equal(RawString(rawSys, "backend") ?? "-", sys.Backend);
        Assert.Equal(rawSys.GetProperty("has_gpu").GetBoolean()
            ? RawString(rawSys, "gpu_name") ?? LlmNumber.Missing
            : "None that llmfit can use", sys.GpuName);
        Assert.Equal(RawBool(rawSys, "unified_memory"), sys.UnifiedMemoryText);

        var rawGpus = rawSys.GetProperty("gpus");
        Assert.Equal(rawGpus.GetArrayLength(), sys.Gpus.Count);
        for (var i = 0; i < sys.Gpus.Count; i++)
        {
            var raw = rawGpus[i];
            var view = sys.Gpus[i];
            Assert.Equal(RawString(raw, "name") ?? "-", view.Name);
            Assert.Equal(RawString(raw, "backend") ?? "-", view.Backend);
            Assert.Equal(RawNumber(raw, "count"), view.CountText);
            Assert.Equal(RawNumber(raw, "vram_gb"), view.VramGbText);
            Assert.Equal(RawNumber(raw, "free_vram_gb"), view.FreeVramGbText);
            Assert.Equal(RawNumber(raw, "memory_bandwidth_gbps"), view.MemoryBandwidthGbpsText);
            Assert.Equal(RawBool(raw, "unified_memory"), view.UnifiedMemoryText);
            var expectedLinks = new List<string>();
            if (raw.TryGetProperty("pcie_links", out var links))
            {
                foreach (var l in links.EnumerateArray())
                {
                    var idx = l.TryGetProperty("index", out var idxEl) && idxEl.ValueKind == JsonValueKind.Number
                        ? $"#{idxEl.GetRawText()}: "
                        : "";
                    var gen = l.TryGetProperty("generation", out var g) && g.ValueKind == JsonValueKind.Number
                        ? $"Gen {g.GetRawText()}"
                        : "-";
                    var width = l.TryGetProperty("width", out var w) && w.ValueKind == JsonValueKind.Number
                        ? $" x{w.GetRawText()}"
                        : "";
                    var max = l.TryGetProperty("max_generation", out var mg) && l.TryGetProperty("max_width", out var mw)
                        ? $" (max Gen {mg.GetRawText()} x{mw.GetRawText()})"
                        : "";
                    expectedLinks.Add($"{idx}{gen}{width}{max}");
                }
            }
            Assert.Equal(expectedLinks, view.PcieLinks);
        }

        if (rawDoc.RootElement.TryGetProperty("providers", out var rawProviders))
        {
            Assert.Equal(rawProviders.EnumerateObject().Count(), sys.Providers.Count);
            foreach (var p in sys.Providers)
            {
                var raw = rawProviders.GetProperty(p.Name);
                Assert.Equal(RawAvailable(raw), p.AvailableText);
                Assert.Equal(RawString(raw, "binary_style") ?? "-", p.BinaryStyle);
                Assert.Equal(RawString(raw, "detection_hint") ?? "-", p.DetectionHint);
                Assert.Equal(RawString(raw, "llama_cli_path") ?? "-", p.LlamaCliPath);
                Assert.Equal(RawString(raw, "llama_server_path") ?? "-", p.LlamaServerPath);
                Assert.Equal(RawRunning(raw), p.ServerRunningText);
            }
        }

        // The loader runs its own llmfit system call: compare the stable fields with the same capture.
        var liveState = await ThisPcLoader.LoadSystemAsync(client);
        Assert.Equal(ThisPcStateKind.Ready, liveState.Kind);
        var live = liveState.System!;
        Assert.Equal(sys.CpuName, live.CpuName);
        Assert.Equal(sys.CpuCoresText, live.CpuCoresText);
        Assert.Equal(sys.TotalRamGbText, live.TotalRamGbText);
        Assert.Equal(sys.Backend, live.Backend);
        Assert.Equal(sys.HasGpu, live.HasGpu);
        Assert.Equal(sys.UnifiedMemory, live.UnifiedMemory);
        Assert.Equal(sys.GpuName, live.GpuName);
        Assert.Equal(sys.GpuVramGbText, live.GpuVramGbText);
        Assert.Equal(sys.GpuCountText, live.GpuCountText);
        Assert.Equal(sys.GpuSummary, live.GpuSummary);

        // ---- Hardware profiles: every row against the list JSON and llmfit's printed table ----
        var rawListJson = await RunRawAsync(exe, ["--no-dashboard", "hardware", "list", "--json"]);
        var listText = await RunRawAsync(exe, ["--no-dashboard", "hardware", "list"]);
        using var listDoc = JsonDocument.Parse(rawListJson);

        var profiles = await ThisPcLoader.LoadProfilesAsync(client);
        Assert.Equal(ThisPcSectionState.Ready, profiles.State);
        Assert.NotEmpty(profiles.Profiles);
        var rawRows = listDoc.RootElement.GetProperty("profiles");
        Assert.Equal(rawRows.GetArrayLength(), profiles.Profiles.Count);

        for (var i = 0; i < profiles.Profiles.Count; i++)
        {
            var raw = rawRows[i];
            var row = profiles.Profiles[i];
            Assert.Equal(RawString(raw, "name") ?? "-", row.Name);
            Assert.Equal(RawString(raw, "origin") ?? "-", row.Origin);
            Assert.Equal(RawBool(raw, "unified_memory"), row.UnifiedMemoryText);
            Assert.Equal(RawNumber(raw, "calibration_entries"), row.CalibrationEntriesText);

            // The printed table is the authority for the values it shows, with llmfit's own rounding.
            var line = Lines(listText).First(l => l.TrimStart().StartsWith(row.Name + " ", StringComparison.Ordinal));
            Assert.Contains(row.TotalRamGbText + " GB", line);
            Assert.Contains(row.UnifiedMemoryText.ToLowerInvariant(), line);
            Assert.Contains(row.GpuBandwidthGbpsText == "-" ? "-" : row.GpuBandwidthGbpsText + " GB/s", line);
            Assert.Contains(row.GpuComputeTflopsFp16Text, line);
            Assert.Contains(row.Origin, line);

            // Each shown number is the JSON value at llmfit's printed rounding, never a different value.
            AssertClose(raw, "total_ram_gb", row.TotalRamGbText, 0.5);
            AssertClose(raw, "gpu_memory_bandwidth_gbps", row.GpuBandwidthGbpsText, 0.5);
            AssertClose(raw, "ddr_bandwidth_gbps", row.DdrBandwidthGbpsText, 0.5);
            AssertClose(raw, "gpu_compute_tflops_fp16", row.GpuComputeTflopsFp16Text, 0.05 + 1e-9);
        }

        // ---- Each profile's detail against llmfit hardware show (JSON and text) ----
        foreach (var row in profiles.Profiles)
        {
            var showJson = await RunRawAsync(exe, ["--no-dashboard", "hardware", "show", row.Name, "--json"]);
            using var showDoc = JsonDocument.Parse(showJson);
            var showText = await RunRawAsync(exe, ["--no-dashboard", "hardware", "show", row.Name]);
            var detail = ThisPcViewStateBuilder.BuildProfileDetailFromDocument(
                LlmFitParsers.ParseBytes(LlmFitParsers.HardwareShow, Encoding.UTF8.GetBytes(showJson)));

            Assert.Equal(row.Name, detail.Name);
            Assert.Equal(RawString(showDoc.RootElement, "origin") ?? "-", detail.Origin);
            var rawProfile = showDoc.RootElement.GetProperty("profile");
            Assert.Equal(RawNumber(rawProfile, "schema_version"), detail.SchemaVersionText);
            Assert.Equal("Hardware profile: " + row.Name, Lines(showText).Select(l => l.Trim()).First(l => l.StartsWith("===", StringComparison.Ordinal))[3..^3].Trim());

            var hardware = Section(showText, "Hardware");
            var expectedHardwareLabels = new[]
            {
                "Total RAM", "Unified memory", "GPU bandwidth", "DDR bandwidth", "GPU fp16 throughput",
            };
            foreach (var label in expectedHardwareLabels)
                Assert.Contains(detail.HardwareEntries, e => e.Label == label);
            foreach (var entry in detail.HardwareEntries)
            {
                var textValue = entry.Label switch
                {
                    "Total RAM" => Field(hardware, "Total RAM"),
                    "Unified memory" => Field(hardware, "Unified memory"),
                    "GPU bandwidth" => Field(hardware, "GPU bandwidth"),
                    "DDR bandwidth" => Field(hardware, "DDR bandwidth"),
                    "GPU fp16 throughput" => Field(hardware, "GPU fp16 throughput"),
                    _ => null,
                };
                if (textValue is null) continue;
                // llmfit's own "not set (...)" sentence stays exactly as printed; yes/no becomes the app's case.
                var expected = textValue == "yes" || textValue == "no"
                    ? char.ToUpperInvariant(textValue[0]) + textValue[1..]
                    : textValue;
                Assert.Equal(expected, entry.Value);
            }

            var estimation = SectionOrEmpty(showText, "Estimation");
            if (rawProfile.TryGetProperty("estimation", out var rawEst) && rawEst.ValueKind == JsonValueKind.Object)
            {
                if (rawEst.TryGetProperty("efficiency", out _))
                    Assert.Contains(detail.EstimationEntries, e => e.Label == "Bandwidth efficiency");
                if (rawEst.TryGetProperty("run_mode_factors", out var rawFactors) && rawFactors.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in rawFactors.EnumerateObject())
                    {
                        if (prop.Value.ValueKind == JsonValueKind.Number)
                            Assert.Contains(detail.EstimationEntries, e => e.Label == "Run mode " + prop.Name);
                    }
                }
            }
            foreach (var entry in detail.EstimationEntries)
            {
                if (entry.Label == "Bandwidth efficiency")
                    Assert.Equal(Number(Field(estimation, "Bandwidth efficiency")), entry.Value);
                else if (entry.Label.StartsWith("Run mode ", StringComparison.Ordinal))
                {
                    var key = entry.Label["Run mode ".Length..];
                    var line = estimation.Select(l => l.Trim())
                        .First(l => l.StartsWith("Run mode " + key + " ", StringComparison.Ordinal));
                    Assert.StartsWith("x", entry.Value);
                    Assert.Contains(entry.Value, line);
                }
            }

            var calibrationLines = Lines(showText)
                .Where(l => l.Contains(" tok/s (", StringComparison.Ordinal)).ToList();
            Assert.Equal(calibrationLines.Count, detail.CalibrationEntries.Count);
            for (var i = 0; i < detail.CalibrationEntries.Count; i++)
            {
                var entry = detail.CalibrationEntries[i];
                Assert.Contains(entry.Model, calibrationLines[i]);
                Assert.Contains(entry.Quant, calibrationLines[i]);
                Assert.Contains(entry.RunMode, calibrationLines[i]);
                Assert.Contains(entry.MeasuredTpsText + " tok/s", calibrationLines[i]);
                Assert.Contains(entry.Source, calibrationLines[i]);
            }

            var onThisMachine = Section(showText, "On this machine");
            Assert.Equal(Number(Field(onThisMachine, "RAM")), detail.Effective.TotalRamGbText);
            Assert.Equal(Number(Field(onThisMachine, "VRAM pool")), detail.Effective.GpuVramGbText);
            Assert.Equal(Number(Field(onThisMachine, "GPU bandwidth used")), detail.Effective.GpuBandwidthGbpsText);
            var noteLine = onThisMachine.Select(l => l.Trim())
                .FirstOrDefault(l => l.StartsWith("Note:", StringComparison.Ordinal));
            Assert.Equal(noteLine, detail.EffectiveNote);
            Assert.Equal(RawBool(showDoc.RootElement.GetProperty("effective"), "unified_memory"),
                detail.Effective.UnifiedMemoryText);
            var rawEfficiency = RawNumber(showDoc.RootElement.GetProperty("effective"), "efficiency");
            if (rawEfficiency != LlmNumber.Missing)
                AssertClose(showDoc.RootElement.GetProperty("effective"), "efficiency", detail.Effective.EfficiencyText, 0.005 + 1e-9);
        }

        // The loader uses the same builder: spot-check the first profile end to end.
        var firstName = profiles.Profiles[0].Name;
        var (detailState, loadedDetail, detailErr) = await ThisPcLoader.LoadProfileDetailAsync(client, firstName);
        Assert.Equal(ThisPcSectionState.Ready, detailState);
        Assert.Null(detailErr);
        Assert.NotNull(loadedDetail);
        Assert.Equal(firstName, loadedDetail!.Name);

        // ---- Doctor: llmfit's Markdown, verbatim apart from the live memory figures that change per run ----
        var doctorText = await RunRawAsync(exe, ["--no-dashboard", "doctor"]);
        var doctor = await ThisPcLoader.LoadDoctorAsync(client);
        Assert.Equal(ThisPcSectionState.Ready, doctor.State);
        Assert.StartsWith("# llmfit doctor report", doctor.Markdown);
        Assert.Equal(MaskNumbers(doctorText), MaskNumbers(doctor.Markdown!));
    }

    [Fact]
    public void Validation_takes_llmfits_ok_verdict_not_a_recomputed_one()
    {
        var doc = new HardwareValidateDocument
        {
            Ok = false,
            Results = [new HardwareValidateEntry { Path = "one.json", Ok = true, Name = "one" }],
        };
        var view = ThisPcViewStateBuilder.BuildValidation(doc, new LlmFitResult<HardwareValidateDocument>
        {
            Status = LlmFitStatus.Failed,
            Value = doc,
            ExitCode = 1,
        });

        Assert.False(view.Ok);
        Assert.Equal(ThisPcSectionState.Ready, view.State);
        Assert.Equal("0 of 1 file(s) failed validation", view.Summary);
    }

    [Fact]
    public void Ui_state_files_parse_cleanly_and_contain_no_em_dashes()
    {
        var statesDir = Path.Combine(TestPaths.AppRoot, "tests", "ui-states");
        var files = Directory.GetFiles(statesDir, "this-pc-*.json");
        Assert.True(files.Length >= 4, "Expected filled and error UI states for ThisPc.");

        foreach (var file in files)
        {
            var text = File.ReadAllText(file, Encoding.UTF8);
            Assert.DoesNotContain('\u2014', text);
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            Assert.Equal("ThisPc", root.GetProperty("page").GetString());
            var data = root.TryGetProperty("data", out var d) ? d : (JsonElement?)null;
            var viewState = ThisPcViewStateBuilder.FromStateData(data);
            Assert.NotEqual(ThisPcStateKind.Loading, viewState.Kind);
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

    private static IEnumerable<string> Lines(string text) => text.Replace("\r\n", "\n").Split('\n');

    /// <summary>The lines of one llmfit section, up to the next blank line.</summary>
    private static IReadOnlyList<string> Section(string text, string heading) =>
        SectionOrEmpty(text, heading);

    private static IReadOnlyList<string> SectionOrEmpty(string text, string heading)
    {
        var all = Lines(text).ToList();
        var start = all.FindIndex(l => string.Equals(l.Trim(), heading, StringComparison.Ordinal));
        if (start < 0) return [];
        var lines = new List<string>();
        for (var i = start + 1; i < all.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(all[i])) break;
            lines.Add(all[i]);
        }
        return lines;
    }

    /// <summary>The value after <c>label:</c> in the given lines (padding ignored).</summary>
    private static string Field(IReadOnlyList<string> lines, string label)
    {
        var prefix = label + ":";
        var line = lines.Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith(prefix, StringComparison.Ordinal));
        Assert.True(line is not null, $"llmfit's output has no \"{label}:\" line.");
        return line![prefix.Length..].Trim();
    }

    private static string Field(string text, string label) => Field(Lines(text).ToList(), label);

    /// <summary>Digits masked, for reports that carry live memory figures which change between runs.</summary>
    private static string MaskNumbers(string text) => Regex.Replace(text.Replace("\r\n", "\n"), @"[-+]?\d[\d.,]*", "#");

    private static string Number(string value)
    {
        var m = Regex.Match(value, @"-?[\d.]+");
        Assert.True(m.Success, $"not a number: {value}");
        return m.Value;
    }

    private static string? RawString(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;

    private static string RawNumber(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetRawText() : LlmNumber.Missing;

    /// <summary>The shown text is the JSON value at llmfit's printed rounding (within half of the last digit).</summary>
    private static void AssertClose(JsonElement raw, string prop, string displayed, double tolerance)
    {
        var token = RawNumber(raw, prop);
        if (token == LlmNumber.Missing)
        {
            Assert.Equal(LlmNumber.Missing, displayed);
            return;
        }
        Assert.True(double.TryParse(displayed, NumberStyles.Float, CultureInfo.InvariantCulture, out var shown),
            $"{prop}: the app shows {displayed}, which is not a number.");
        var value = double.Parse(token, CultureInfo.InvariantCulture);
        Assert.True(Math.Abs(value - shown) <= tolerance,
            $"{prop}: llmfit printed {token}, the app shows {displayed}.");
    }

    private static string RawBool(JsonElement obj, string prop)
    {
        var b = obj.TryGetProperty(prop, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : (bool?)null;
        return b switch
        {
            true => "Yes",
            false => "No",
            _ => LlmNumber.Missing,
        };
    }

    private static string RawAvailable(JsonElement obj)
    {
        var b = obj.TryGetProperty("available", out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : (bool?)null;
        return b switch
        {
            true => "Available",
            false => "Not detected",
            _ => LlmNumber.Missing,
        };
    }

    private static string RawRunning(JsonElement obj)
    {
        var b = obj.TryGetProperty("server_running", out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : (bool?)null;
        return b switch
        {
            true => "Running",
            false when !string.IsNullOrWhiteSpace(RawString(obj, "llama_cli_path"))
                || !string.IsNullOrWhiteSpace(RawString(obj, "llama_server_path")) => "Not checked by llmfit",
            false => "Not running",
            _ => LlmNumber.Missing,
        };
    }
}
