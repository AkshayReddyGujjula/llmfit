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
              "version": "1.1.24",
              "tag": "v1.1.24",
              "commit": "bfb9fc49940a4a86ae4a548e89a707dfaf1514fd",
              "source": "official release",
              "signer": "SignPath Foundation"
            }
            """);
        File.WriteAllText(Path.Combine(engineDir, "LICENSE"), "MIT License\n\nCopyright (c) 2026 Alex Jones");
        File.WriteAllText(Path.Combine(_tempDir, "THIRD-PARTY-NOTICES.txt"), "THIRD-PARTY NOTICES\n\nllmfit by Alex Jones.");

        var state = await AboutLoader.LoadAsync(
            appVersion: "1.0.0",
            appFolder: _tempDir,
            engineExePath: Path.Combine(engineDir, "llmfit.exe"),
            probe: (_, _) => Task.FromResult(new EngineStatus
            {
                State = EngineState.Ready,
                ExePath = Path.Combine(engineDir, "llmfit.exe"),
                Version = EngineVersion.TryParse("1.1.24"),
                VersionText = "llmfit 1.1.24",
                Message = "",
            }));

        Assert.False(state.IsLoading);
        Assert.Equal(ProductInfo.ProductName, state.ProductName);
        Assert.Equal("1.0.0", state.AppVersion);
        Assert.Equal("Built on llmfit by Alex Jones", state.AuthorCredit);
        Assert.Equal(ProductInfo.LlmFitRepoUrl, state.RepoUrl);
        Assert.Equal("Community app. Not part of the llmfit project.", state.UnofficialNotice);

        Assert.Equal(EngineState.Ready, state.Engine.ProbeState);
        Assert.False(state.Engine.VersionsDisagree);
        Assert.Equal("Powered by llmfit 1.1.24, official release by Alex Jones (MIT)", state.Engine.VersionSummary);
        Assert.Equal("Signed by: SignPath Foundation\nRelease commit: bfb9fc49940a4a86ae4a548e89a707dfaf1514fd", state.Engine.Details);

        Assert.True(state.License.IsAvailable);
        Assert.Null(state.License.Text);
        Assert.Contains("Alex Jones", (await AboutLoader.ReadDocumentAsync(state.License)).Text);
        Assert.True(state.ThirdPartyNotices.IsAvailable);
        Assert.Null(state.ThirdPartyNotices.Text);
        Assert.Contains("THIRD-PARTY NOTICES", (await AboutLoader.ReadDocumentAsync(state.ThirdPartyNotices)).Text);
    }

    [Theory]
    [InlineData("WindowsAppSDK-license.txt", "Windows App SDK licence")]
    [InlineData("WindowsAppSDK-NOTICE.txt", "Windows App SDK notices")]
    [InlineData("WebView2-LICENSE.txt", "WebView2 licence")]
    [InlineData("WebView2-NOTICE.txt", "WebView2 notices")]
    public async Task Package_document_is_located_at_load_and_read_on_demand(string fileName, string title)
    {
        var folder = Path.Combine(_tempDir, "licenses");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, fileName);
        File.WriteAllText(path, "Text at page load");

        var state = await AboutLoader.LoadAsync("1.0.0", appFolder: _tempDir,
            engineExePath: Path.Combine(_tempDir, "external-engine", "llmfit.exe"));

        Assert.Equal(4, state.PackageDocuments.Count);
        var document = Assert.Single(state.PackageDocuments, document => document.IsAvailable);
        Assert.Equal(title, document.Title);
        Assert.Equal(path, document.SourcePath);
        Assert.Null(document.Text);

        const string updatedText = "  Text at expansion\nSecond line\n";
        File.WriteAllText(path, updatedText);
        Assert.Equal(updatedText, (await AboutLoader.ReadDocumentAsync(document)).Text);

        File.WriteAllText(path, "\n");
        Assert.Equal($"{fileName} is empty.", (await AboutLoader.ReadDocumentAsync(document)).MissingMessage);

        File.Delete(path);
        Assert.Equal($"Could not read {fileName}. Press Refresh to try again.",
            (await AboutLoader.ReadDocumentAsync(document)).MissingMessage);
    }

    [Fact]
    public async Task LoadAsync_shows_both_versions_when_manifest_and_probe_disagree()
    {
        var engineDir = Path.Combine(_tempDir, "engine");
        Directory.CreateDirectory(engineDir);
        File.WriteAllText(Path.Combine(engineDir, "engine.json"), """
            {
              "version": "1.1.24",
              "tag": "v1.1.24",
              "commit": "bfb9fc49940a4a86ae4a548e89a707dfaf1514fd",
              "source": "official release",
              "signer": "SignPath Foundation"
            }
            """);

        var state = await AboutLoader.LoadAsync(
            appVersion: "1.0.0",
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
        Assert.Equal("1.1.24", state.Engine.ManifestVersion);
        Assert.Contains("1.1.25", state.Engine.VersionSummary);
        Assert.Contains("1.1.24", state.Engine.VersionSummary);
        Assert.DoesNotContain("official", state.Engine.VersionSummary);
        Assert.Null(state.Engine.Details); // engine.json describes another exe, so its signer is not shown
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
            appVersion: "1.0.0",
            appFolder: _tempDir,
            engineExePath: missingExe);

        Assert.Equal(EngineState.Missing, state.Engine.ProbeState);
        Assert.Equal("1.0.0", state.AppVersion);
        Assert.Equal(ProductInfo.ProductName, state.ProductName);
        Assert.NotNull(state.Engine.ProbeMessage);
        Assert.True(state.License.IsAvailable);
        Assert.True(state.ThirdPartyNotices.IsAvailable);
        Assert.Equal("Community app. Not part of the llmfit project.", state.UnofficialNotice);
    }

    [Fact]
    public async Task LoadAsync_missing_files_produce_clear_messages_without_throwing()
    {
        var missingExe = Path.Combine(_tempDir, "engine", "llmfit.exe");
        var state = await AboutLoader.LoadAsync(
            appVersion: "1.0.0",
            appFolder: _tempDir,
            engineExePath: missingExe);

        Assert.False(state.License.IsAvailable);
        Assert.False(string.IsNullOrWhiteSpace(state.License.MissingMessage));
        Assert.False(state.ThirdPartyNotices.IsAvailable);
        Assert.False(string.IsNullOrWhiteSpace(state.ThirdPartyNotices.MissingMessage));
        Assert.Equal(4, state.PackageDocuments.Count);
        Assert.All(state.PackageDocuments, document =>
        {
            Assert.False(document.IsAvailable);
            Assert.Null(document.SourcePath);
            Assert.Contains("included in the published app", document.MissingMessage);
        });
        Assert.False(string.IsNullOrWhiteSpace(state.Engine.ManifestProblem));
        Assert.Null(state.Engine.Details);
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
        var failed = AboutViewStateBuilder.LoadFailed("1.0.0", "Unexpected I/O error.");

        Assert.False(failed.IsLoading);
        Assert.Equal(ProductInfo.ProductName, failed.ProductName);
        Assert.Equal("1.0.0", failed.AppVersion);
        Assert.Equal(EngineState.Broken, failed.Engine.ProbeState);
        Assert.Equal("Unexpected I/O error.", failed.Engine.ProbeMessage);
        Assert.Equal("Built on llmfit by Alex Jones", failed.AuthorCredit);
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
              "appVersion": "1.0.0",
              "probeState": "Ready",
              "probedVersion": "1.1.25",
              "manifest": {
                "version": "1.1.24",
                "commit": "bfb9fc49940a4a86ae4a548e89a707dfaf1514fd"
              },
              "licenseText": "MIT License",
              "noticesText": "THIRD-PARTY NOTICES"
            }
            """);
        var mismatch = AboutViewStateBuilder.FromStateData(doc.RootElement);
        Assert.True(mismatch.Engine.VersionsDisagree);
        Assert.Contains("1.1.25", mismatch.Engine.VersionSummary);
        Assert.Contains("1.1.24", mismatch.Engine.VersionSummary);
    }

    [Fact]
    public void Official_release_is_only_said_when_engine_json_says_it()
    {
        var probe = new EngineStatus { State = EngineState.Ready, ExePath = "x", Version = EngineVersion.TryParse("1.1.24"), Message = "" };
        var own = AboutViewStateBuilder.BuildEngineInfo(probe, new(new EngineManifest { Version = "1.1.24" }, "x", null));
        var none = AboutViewStateBuilder.BuildEngineInfo(probe, new(null, "x", "missing"));
        Assert.Equal("Powered by llmfit 1.1.24 by Alex Jones (MIT)", own.VersionSummary);
        Assert.Equal(own.VersionSummary, none.VersionSummary);
    }

    /// <summary>The walk never opens a link, so the targets are checked here: Help and About go to the app's
    /// website, About links to this app's source code and to llmfit's, and the support address makes a mail link.</summary>
    [Fact]
    public void Links_go_to_the_right_place()
    {
        Assert.Equal("https://www.motioninputapps.com/utils/llmfitforwindows", new Uri(ProductInfo.WebsiteUrl).AbsoluteUri);
        Assert.Equal(ProductInfo.WebsiteUrl, ProductInfo.HelpUrl);
        Assert.Equal("https://github.com/AkshayReddyGujjula/llmfit", new Uri(ProductInfo.SourceUrl).AbsoluteUri);
        Assert.Equal("https://github.com/AlexsJones/llmfit", new Uri(ProductInfo.LlmFitRepoUrl).AbsoluteUri);
        var mail = new Uri("mailto:" + ProductInfo.SupportEmail);
        Assert.Equal(ProductInfo.SupportEmail, $"{mail.UserInfo}@{mail.Host}");
    }

    /// <summary>The loading window, the notices file and the README say it in the app's own words.</summary>
    [Theory]
    [InlineData(@"src\Launcher\launcher.ini")]
    [InlineData(@"src\LlmFitWindows.App\THIRD-PARTY-NOTICES.txt")]
    [InlineData(@"src\LlmFitWindows.App\LlmFitWindows.App.csproj")]
    [InlineData("README.md")]
    public void Community_notice_is_the_same_everywhere(string file) =>
        Assert.Contains(ProductInfo.CommunityNotice, File.ReadAllText(Path.Combine(TestPaths.AppRoot, file)));

    /// <summary>The exe's details (Properties, Details in Explorer) carry the same copyright line as About, in the app
    /// and in the one-file launcher.</summary>
    [Theory]
    [InlineData("src", "Launcher", "launcher.ini")]
    [InlineData("src", "LlmFitWindows.App", "LlmFitWindows.App.csproj")]
    public void Exe_details_carry_the_copyright_line(params string[] path) =>
        Assert.Contains(ProductInfo.CopyrightLine, File.ReadAllText(Path.Combine([TestPaths.AppRoot, .. path])));

    /// <summary>Both exes name the publisher as the company, as About does.</summary>
    [Theory]
    [InlineData("company = {0}\n", "src", "Launcher", "launcher.ini")]
    [InlineData("<Company>{0}</Company>", "src", "LlmFitWindows.App", "LlmFitWindows.App.csproj")]
    public void Exe_details_name_the_publisher_as_the_company(string line, params string[] path) =>
        Assert.Contains(string.Format(line, ProductInfo.PublisherLine.Replace("Published by ", "")),
            File.ReadAllText(Path.Combine([TestPaths.AppRoot, .. path])).ReplaceLineEndings("\n"));

    /// <summary>The committed engine.json is the release tools\fetch-official-engine.ps1 pins, and the app accepts it.</summary>
    [Fact]
    public void Committed_engine_json_is_the_pinned_official_release()
    {
        var m = LiveEngines.Manifest;
        var script = File.ReadAllText(Path.Combine(TestPaths.AppRoot, "tools", "fetch-official-engine.ps1"));
        string Pinned(string name) => System.Text.RegularExpressions.Regex.Match(script, $"(?m)^\\${name} = \"([^\"]+)\"").Groups[1].Value;
        Assert.True(m.IsOfficialRelease);
        Assert.Equal(Pinned("Version"), m.Version);
        Assert.Equal("v" + m.Version, m.Tag);
        Assert.Equal(Pinned("TagCommit"), m.Commit);
        Assert.Equal(Pinned("ZipSha256"), m.ArchiveSha256);
        Assert.Equal(Pinned("ExeSha256"), m.Sha256);
        Assert.Equal(Pinned("Signer"), m.Signer);
        Assert.True(EngineVersion.TryParse(m.Version)! >= EngineVersion.TryParse(ProductInfo.MinimumEngineVersion)!);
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
            Assert.Equal("Built on llmfit by Alex Jones", state.AuthorCredit);
            Assert.Equal(ProductInfo.LlmFitRepoUrl, state.RepoUrl);
            Assert.Equal(repoLicense, state.License.Text?.Replace("\r\n", "\n").Trim());
            if (name == "about-filled.json")
            {
                Assert.Equal(4, state.PackageDocuments.Count);
                Assert.All(state.PackageDocuments, document => Assert.True(document.IsAvailable));
            }
        }
    }
}

[Collection(ProcessCollection.Name)]
public sealed class AboutLiveEngineTests
{
    [LiveEngineFact]
    public async Task LoadAsync_against_the_shipped_engine_uses_EngineHost_and_reads_real_version_and_manifest()
    {
        var exe = LiveEngines.Require();
        using var host = new EngineHost(() => exe);

        var state = await AboutLoader.LoadAsync(
            appVersion: "1.0.0",
            host: host,
            appFolder: TestPaths.AppRoot);

        Assert.Equal(EngineState.Ready, state.Engine.ProbeState);
        Assert.False(string.IsNullOrWhiteSpace(state.Engine.ProbedVersion));
        Assert.False(string.IsNullOrWhiteSpace(state.Engine.ManifestVersion));
        Assert.False(state.Engine.VersionsDisagree);
        Assert.Equal($"Powered by llmfit {LiveEngines.Manifest.Version}, official release by Alex Jones (MIT)", state.Engine.VersionSummary);
        Assert.Contains("Signed by: SignPath Foundation", state.Engine.Details);
        Assert.True(state.License.IsAvailable);
    }
}
