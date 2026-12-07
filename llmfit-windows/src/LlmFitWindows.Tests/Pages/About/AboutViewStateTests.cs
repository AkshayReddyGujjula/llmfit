using System.Text.Json;
using LlmFitWindows.Core;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.Features;
using LlmFitWindows.Core.ViewState.About;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.About;

public sealed class AboutViewStateTests : IDisposable
{
    private readonly string _tempDir;

    public AboutViewStateTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "llmfit-about-tests-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Fact]
    public async Task LoadAsync_reads_matching_manifest_probe_license_and_notices()
    {
        var engineDir = Path.Combine(_tempDir, "engine");
        Directory.CreateDirectory(engineDir);
        File.WriteAllText(Path.Combine(engineDir, "engine.json"), """
            {
              "version": "1.1.22",
              "commit": "a6eb435fc3b62efbb46acb8d2c6021d43b4923fa",
              "baseTag": "v1.1.22"
            }
            """);
        File.WriteAllText(Path.Combine(engineDir, "LICENSE"), "MIT License\n\nCopyright (c) 2026 Alex Jones");
        File.WriteAllText(Path.Combine(_tempDir, "THIRD-PARTY-NOTICES.txt"), "THIRD-PARTY NOTICES\n\nllmfit by Alex Jones.");

        var state = await AboutLoader.LoadAsync(
            appVersion: "0.1.0",
            appFolder: _tempDir,
            engineExePath: Path.Combine(engineDir, "llmfit.exe"),
            probe: (_, _) => Task.FromResult(new EngineStatus
            {
                State = EngineState.Ready,
                ExePath = Path.Combine(engineDir, "llmfit.exe"),
                Version = EngineVersion.TryParse("1.1.22"),
                VersionText = "llmfit 1.1.22",
                Message = "",
            }));

        Assert.False(state.IsLoading);
        Assert.Equal(ProductInfo.ProductName, state.ProductName);
        Assert.Equal("0.1.0", state.AppVersion);
        Assert.Equal("llmfit by Alex Jones", state.AuthorCredit);
        Assert.Equal(ProductInfo.LlmFitRepoUrl, state.RepoUrl);
        Assert.Contains("not an official llmfit project", state.UnofficialNotice, StringComparison.OrdinalIgnoreCase);

        Assert.Equal(EngineState.Ready, state.Engine.ProbeState);
        Assert.False(state.Engine.VersionsDisagree);
        Assert.Equal("llmfit 1.1.22", state.Engine.VersionSummary);
        Assert.Equal("a6eb435f", state.Engine.ShortCommit);
        Assert.Contains("a6eb435f", state.Engine.CommitSummary);
        Assert.Contains("v1.1.22", state.Engine.CommitSummary);

        Assert.True(state.License.IsAvailable);
        Assert.Contains("Alex Jones", state.License.Text);
        Assert.True(state.ThirdPartyNotices.IsAvailable);
        Assert.Contains("THIRD-PARTY NOTICES", state.ThirdPartyNotices.Text);
    }

    [Fact]
    public async Task LoadAsync_shows_both_versions_when_manifest_and_probe_disagree()
    {
        var engineDir = Path.Combine(_tempDir, "engine");
        Directory.CreateDirectory(engineDir);
        File.WriteAllText(Path.Combine(engineDir, "engine.json"), """
            {
              "version": "1.1.22",
              "commit": "a6eb435fc3b62efbb46acb8d2c6021d43b4923fa"
            }
            """);

        var state = await AboutLoader.LoadAsync(
            appVersion: "0.1.0",
            appFolder: _tempDir,
            engineExePath: Path.Combine(engineDir, "llmfit.exe"),
            probe: (_, _) => Task.FromResult(new EngineStatus
            {
                State = EngineState.Ready,
                ExePath = Path.Combine(engineDir, "llmfit.exe"),
                Version = EngineVersion.TryParse("1.1.25"),
                VersionText = "llmfit 1.1.25",
                Message = "",
            }));

        Assert.True(state.Engine.VersionsDisagree);
        Assert.Equal("1.1.25", state.Engine.ProbedVersion);
        Assert.Equal("1.1.22", state.Engine.ManifestVersion);
        Assert.Contains("1.1.25", state.Engine.VersionSummary);
        Assert.Contains("1.1.22", state.Engine.VersionSummary);
    }

    [Fact]
    public async Task LoadAsync_no_engine_still_shows_app_version_and_licenses()
    {
        var engineDir = Path.Combine(_tempDir, "engine");
        Directory.CreateDirectory(engineDir);
        File.WriteAllText(Path.Combine(engineDir, "LICENSE"), "MIT License\n\nCopyright (c) 2026 Alex Jones");
        File.WriteAllText(Path.Combine(_tempDir, "THIRD-PARTY-NOTICES.txt"), "THIRD-PARTY NOTICES");

        var missingExe = Path.Combine(engineDir, "llmfit.exe");
        var state = await AboutLoader.LoadAsync(
            appVersion: "0.1.0",
            appFolder: _tempDir,
            engineExePath: missingExe);

        Assert.Equal(EngineState.Missing, state.Engine.ProbeState);
        Assert.Equal("0.1.0", state.AppVersion);
        Assert.Equal(ProductInfo.ProductName, state.ProductName);
        Assert.NotNull(state.Engine.ProbeMessage);
        Assert.True(state.License.IsAvailable);
        Assert.True(state.ThirdPartyNotices.IsAvailable);
        Assert.Equal("This is not an official llmfit project.", state.UnofficialNotice);
    }

    [Fact]
    public async Task LoadAsync_missing_files_produce_clear_messages_without_throwing()
    {
        var missingExe = Path.Combine(_tempDir, "engine", "llmfit.exe");
        var state = await AboutLoader.LoadAsync(
            appVersion: "0.1.0",
            appFolder: _tempDir,
            engineExePath: missingExe);

        Assert.False(state.License.IsAvailable);
        Assert.False(string.IsNullOrWhiteSpace(state.License.MissingMessage));
        Assert.False(state.ThirdPartyNotices.IsAvailable);
        Assert.False(string.IsNullOrWhiteSpace(state.ThirdPartyNotices.MissingMessage));
        Assert.False(string.IsNullOrWhiteSpace(state.Engine.ManifestProblem));
        Assert.Equal("-", state.Engine.CommitSummary);
    }

    [Fact]
    public void EngineManifestReader_handles_malformed_json_cleanly()
    {
        var path = Path.Combine(_tempDir, "engine.json");
        File.WriteAllText(path, "{ broken json ");

        var res = EngineManifestReader.ReadFile(path);

        Assert.False(res.IsFound);
        Assert.NotNull(res.Problem);
        Assert.Contains("could not be read", res.Problem, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LoadFailed_exits_loading_state_and_reports_error_message()
    {
        var failed = AboutViewStateBuilder.LoadFailed("0.1.0", "Unexpected I/O error.");

        Assert.False(failed.IsLoading);
        Assert.Equal(ProductInfo.ProductName, failed.ProductName);
        Assert.Equal("0.1.0", failed.AppVersion);
        Assert.Equal(EngineState.Broken, failed.Engine.ProbeState);
        Assert.Equal("Unexpected I/O error.", failed.Engine.ProbeMessage);
        Assert.Equal("llmfit by Alex Jones", failed.AuthorCredit);
        Assert.Equal(ProductInfo.LlmFitRepoUrl, failed.RepoUrl);
    }

    [Fact]
    public void FromStateData_handles_null_and_mismatch_states()
    {
        var fallback = AboutViewStateBuilder.FromStateData(null);
        Assert.Equal(ProductInfo.ProductName, fallback.ProductName);
        Assert.False(fallback.IsLoading);
        Assert.True(fallback.License.IsAvailable);
        Assert.Contains("THE SOFTWARE IS PROVIDED \"AS IS\"", fallback.License.Text);

        using var doc = JsonDocument.Parse("""
            {
              "appVersion": "0.1.0",
              "probeState": "Ready",
              "probedVersion": "1.1.24",
              "manifest": {
                "version": "1.1.22",
                "commit": "a6eb435fc3b62efbb46acb8d2c6021d43b4923fa"
              },
              "licenseText": "MIT License",
              "noticesText": "THIRD-PARTY NOTICES"
            }
            """);
        var mismatch = AboutViewStateBuilder.FromStateData(doc.RootElement);
        Assert.True(mismatch.Engine.VersionsDisagree);
        Assert.Contains("1.1.24", mismatch.Engine.VersionSummary);
        Assert.Contains("1.1.22", mismatch.Engine.VersionSummary);
    }

    [Fact]
    public void About_ui_states_carry_full_repo_mit_license_and_valid_feature_set()
    {
        var features = new AboutFeatures();
        Assert.Equal(AppPage.About, features.Page);
        Assert.Contains("gflag-version", features.FeatureIds);

        var repoLicense = File.ReadAllText(Path.Combine(TestPaths.RepoRoot, "LICENSE")).Replace("\r\n", "\n").Trim();

        var statesDir = Path.Combine(AppContext.BaseDirectory, "ui-states");
        foreach (var name in new[] { "about-filled.json", "about-no-engine.json", "about-version-mismatch.json" })
        {
            var path = Path.Combine(statesDir, name);
            Assert.True(File.Exists(path), $"Missing UI state file {path}");
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var data = doc.RootElement.GetProperty("data");
            var state = AboutViewStateBuilder.FromStateData(data);
            Assert.Equal(ProductInfo.ProductName, state.ProductName);
            Assert.Equal("llmfit by Alex Jones", state.AuthorCredit);
            Assert.Equal(ProductInfo.LlmFitRepoUrl, state.RepoUrl);
            Assert.Equal(repoLicense, state.License.Text?.Replace("\r\n", "\n").Trim());
        }
    }
}

[Collection(ProcessCollection.Name)]
public sealed class AboutLiveEngineTests
{
    [LiveEngineFact("built")]
    public async Task LoadAsync_against_built_engine_uses_EngineHost_and_reads_real_version_and_manifest()
    {
        var builtExe = LiveEngines.Require("built");
        using var host = new EngineHost(() => builtExe);

        var state = await AboutLoader.LoadAsync(
            appVersion: "0.1.0",
            host: host,
            appFolder: TestPaths.AppRoot);

        Assert.Equal(EngineState.Ready, state.Engine.ProbeState);
        Assert.False(string.IsNullOrWhiteSpace(state.Engine.ProbedVersion));
        Assert.False(string.IsNullOrWhiteSpace(state.Engine.ManifestVersion));
        Assert.False(state.Engine.VersionsDisagree);
        Assert.True(state.License.IsAvailable);
    }
}
