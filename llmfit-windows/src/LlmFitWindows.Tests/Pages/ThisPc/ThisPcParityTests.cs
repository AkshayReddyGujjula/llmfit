using System.Diagnostics;
using System.Text;
using System.Text.Json;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.ThisPc;
using LlmFitWindows.Core.Wire;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.ThisPc;

[Collection(ProcessCollection.Name)]
public sealed class ThisPcParityTests
{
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
    public async Task Real_engine_system_hardware_and_doctor_match_view_state_exactly()
    {
        var exe = FindRealEngine();
        if (exe is null) return; // Skip cleanly when no real engine is present on this machine.

        // 1. Run llmfit system --json directly and verify exact token parity on that exact document.
        var rawSystemJson = await RunRawAsync(exe, ["--no-dashboard", "system", "--json"]);
        using var rawDoc = JsonDocument.Parse(rawSystemJson);
        var rawSys = rawDoc.RootElement.GetProperty("system");

        var parsedDoc = LlmFitParsers.ParseBytes(LlmFitParsers.System, Encoding.UTF8.GetBytes(rawSystemJson));
        var fromRaw = ThisPcViewStateBuilder.BuildSystem(parsedDoc);
        Assert.Equal(RawNumber(rawSys, "available_ram_gb"), fromRaw.AvailableRamGbText);
        Assert.Equal(RawNumber(rawSys, "total_ram_gb"), fromRaw.TotalRamGbText);

        // 2. Run the app's own loader against the real engine and compare every static hardware field verbatim.
        using var runner = new LlmFitRunner(exe);
        var client = new LlmFitClient(runner);
        var liveState = await ThisPcLoader.LoadSystemAsync(client);

        Assert.Equal(ThisPcStateKind.Ready, liveState.Kind);
        var sys = liveState.System!;
        Assert.Equal(RawString(rawSys, "cpu_name"), sys.CpuName);
        Assert.Equal(RawNumber(rawSys, "cpu_cores"), sys.CpuCoresText);
        Assert.Equal(RawNumber(rawSys, "total_ram_gb"), sys.TotalRamGbText);
        Assert.NotEqual(LlmNumber.Missing, sys.AvailableRamGbText);
        Assert.Equal(RawString(rawSys, "backend"), sys.Backend);
        Assert.Equal(rawSys.GetProperty("has_gpu").GetBoolean(), sys.HasGpu);
        Assert.Equal(rawSys.GetProperty("unified_memory").GetBoolean(), sys.UnifiedMemory);
        Assert.Equal(RawNumber(rawSys, "gpu_vram_gb"), sys.GpuVramGbText);
        Assert.Equal(RawNumber(rawSys, "gpu_available_gb"), sys.GpuAvailableGbText);
        Assert.Equal(RawNumber(rawSys, "gpu_count"), sys.GpuCountText);
        if (sys.HasGpu == true)
        {
            Assert.Equal(RawString(rawSys, "gpu_name"), sys.GpuName);
        }

        // 3. Hardware profiles list, path, and show against the real engine.
        var profiles = await ThisPcLoader.LoadProfilesAsync(client);
        Assert.Equal(ThisPcSectionState.Ready, profiles.State);
        Assert.NotEmpty(profiles.Profiles);
        Assert.False(string.IsNullOrWhiteSpace(profiles.ProfilesPath));

        var firstName = profiles.Profiles[0].Name;
        var (detailState, detail, detailErr) = await ThisPcLoader.LoadProfileDetailAsync(client, firstName);
        Assert.Equal(ThisPcSectionState.Ready, detailState);
        Assert.Null(detailErr);
        Assert.NotNull(detail);
        Assert.Equal(firstName, detail!.Name);

        // 4. Doctor against the real engine (Markdown text, never JSON).
        var doctor = await ThisPcLoader.LoadDoctorAsync(client);
        Assert.Equal(ThisPcSectionState.Ready, doctor.State);
        Assert.Contains("# llmfit doctor report", doctor.Markdown);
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

    private static string? RawString(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static string RawNumber(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetRawText() : LlmNumber.Missing;
}
