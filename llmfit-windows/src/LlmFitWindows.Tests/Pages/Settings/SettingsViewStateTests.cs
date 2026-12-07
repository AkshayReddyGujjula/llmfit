using System.Text.Json;
using LlmFitWindows.Core;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.Features;
using LlmFitWindows.Core.Settings;
using LlmFitWindows.Core.ViewState.Settings;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.Settings;

public sealed class SettingsViewStateTests : IDisposable
{
    private readonly string _tempDir;

    public SettingsViewStateTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "llmfit-settings-tests-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Fact]
    public void JsonSettingsStore_round_trips_theme_and_all_llmfit_options_and_keeps_fresh_folder_clean()
    {
        var dataFolder = new DataFolder(_tempDir, DataFolderKind.Given);
        var store = new JsonSettingsStore(dataFolder.SettingsFile);

        Assert.Null(store.Problem);
        Assert.Equal(ThemeChoice.System, store.Current.Theme);
        Assert.Null(store.Current.LlamaCppPath);
        Assert.False(File.Exists(store.FilePath));

        var llamaDir = Path.Combine(_tempDir, "llama-bin");
        Directory.CreateDirectory(llamaDir);
        var customModels = Path.Combine(_tempDir, "custom_models.json");
        File.WriteAllText(customModels, "[]");

        AppSettings? changedEvent = null;
        store.Changed += (_, next) => changedEvent = next;

        store.Update(s => s with
        {
            Theme = ThemeChoice.Dark,
            LlamaCppPath = llamaDir,
            LlamaServerHost = "http://127.0.0.1:8081",
            LlamaServerPort = "8081",
            CustomModelsPath = customModels,
            OllamaHost = "http://127.0.0.1:11434",
            LmStudioHost = "http://127.0.0.1:1234",
            LmStudioApiKey = "test-token-value",
            DockerModelRunnerHost = "http://localhost:12434",
            VllmHost = "http://localhost:8000",
            VllmPort = "8001",
            MlxLmHost = "http://localhost:8080",
            RamaLamaHost = "http://localhost:8082",
            FerrumHost = "http://localhost:8002",
        });

        Assert.Null(store.Problem);
        Assert.NotNull(changedEvent);
        Assert.True(File.Exists(store.FilePath));

        var reloaded = new JsonSettingsStore(dataFolder.SettingsFile);
        Assert.Null(reloaded.Problem);
        Assert.Equal(ThemeChoice.Dark, reloaded.Current.Theme);
        Assert.Equal(llamaDir, reloaded.Current.LlamaCppPath);
        Assert.Equal("http://127.0.0.1:8081", reloaded.Current.LlamaServerHost);
        Assert.Equal("8081", reloaded.Current.LlamaServerPort);
        Assert.Equal(customModels, reloaded.Current.CustomModelsPath);
        Assert.Equal("http://127.0.0.1:11434", reloaded.Current.OllamaHost);
        Assert.Equal("http://127.0.0.1:1234", reloaded.Current.LmStudioHost);
        Assert.Equal("test-token-value", reloaded.Current.LmStudioApiKey);
        Assert.Equal("http://localhost:12434", reloaded.Current.DockerModelRunnerHost);
        Assert.Equal("http://localhost:8000", reloaded.Current.VllmHost);
        Assert.Equal("8001", reloaded.Current.VllmPort);
        Assert.Equal("http://localhost:8080", reloaded.Current.MlxLmHost);
        Assert.Equal("http://localhost:8082", reloaded.Current.RamaLamaHost);
        Assert.Equal("http://localhost:8002", reloaded.Current.FerrumHost);
    }

    [Fact]
    public void JsonSettingsStore_ignores_unknown_fields_and_handles_corrupt_or_unwritable_files()
    {
        var futurePath = Path.Combine(_tempDir, "future-settings.json");
        File.WriteAllText(futurePath, """
            {
              "version": 1,
              "theme": "Light",
              "ollamaHost": "http://localhost:11434",
              "someFutureSetting": true
            }
            """);
        var futureStore = new JsonSettingsStore(futurePath);
        Assert.Null(futureStore.Problem);
        Assert.Equal(ThemeChoice.Light, futureStore.Current.Theme);
        Assert.Equal("http://localhost:11434", futureStore.Current.OllamaHost);

        var brokenPath = Path.Combine(_tempDir, "broken-settings.json");
        File.WriteAllText(brokenPath, "{ not json");
        var brokenStore = new JsonSettingsStore(brokenPath);
        Assert.NotNull(brokenStore.Problem);
        Assert.Equal(AppSettings.Default, brokenStore.Current);

        // Using a directory path as the target file forces an IO/UnauthorizedAccess failure on Save.
        var dirAsFile = Path.Combine(_tempDir, "locked-dir");
        Directory.CreateDirectory(dirAsFile);
        var problem = JsonSettingsStore.Save(dirAsFile, AppSettings.Default with { OllamaHost = "http://localhost:11434" });
        Assert.NotNull(problem);
        Assert.Contains("could not be saved", problem, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DataFolder_resolve_falls_back_to_per_user_when_exe_folder_is_not_writable()
    {
        var exeDir = Path.Combine(_tempDir, "exe");
        var localApp = Path.Combine(_tempDir, "localappdata");

        var portable = DataFolder.Resolve(null, exeDir, localApp, canWrite: _ => true);
        Assert.Equal(DataFolderKind.Portable, portable.Kind);
        Assert.Equal(exeDir, portable.Path);

        var perUser = DataFolder.Resolve(null, exeDir, localApp, canWrite: _ => false);
        Assert.Equal(DataFolderKind.PerUser, perUser.Kind);
        Assert.Equal(Path.Combine(localApp, DataFolder.PerUserFolderName), perUser.Path);

        var given = DataFolder.Resolve(Path.Combine(_tempDir, "custom"), exeDir, localApp, canWrite: _ => false);
        Assert.Equal(DataFolderKind.Given, given.Kind);
    }

    [Fact]
    public void Saved_llama_cpp_path_and_env_vars_flow_through_EngineHost_to_command_line()
    {
        var llamaDir = Path.Combine(_tempDir, "llama-cpp");
        Directory.CreateDirectory(llamaDir);

        var store = new JsonSettingsStore(Path.Combine(_tempDir, "settings.json"));
        using var host = new EngineHost(() => TestPaths.FakeExe);
        EngineSettingsRuntime.AttachToHost(store, host);

        Assert.Null(host.Defaults.LlamaCppPath);
        Assert.Empty(host.Defaults.Environment);

        store.Update(s => s with
        {
            LlamaCppPath = llamaDir,
            OllamaHost = "http://127.0.0.1:11434",
            VllmPort = "9000",
        });

        // EngineHost reads store.Current on every call without restarting.
        var applied = host.Defaults.ApplyTo(LlmFitCommands.System());
        var args = applied.ToArgumentList();

        Assert.Contains("--llama-cpp-path=" + llamaDir, args);
        Assert.Equal(["--llama-cpp-path=" + llamaDir], LlamaCppSetting.ToArgs(store.Current.LlamaCppPath));
        Assert.Equal(llamaDir, applied.Environment[EngineOptionMetadata.EnvLlamaCppPath]);
        Assert.Equal("http://127.0.0.1:11434", applied.Environment[EngineOptionMetadata.EnvOllamaHost]);
        Assert.Equal("9000", applied.Environment[EngineOptionMetadata.EnvVllmPort]);

        // Clearing immediately updates EngineHost.Defaults so blank fields inherit OS env.
        store.Update(s => EngineOptions.Default.ApplyTo(s));
        var cleared = host.Defaults.ApplyTo(LlmFitCommands.System());
        Assert.DoesNotContain(cleared.ToArgumentList(), a => a.StartsWith("--llama-cpp-path=", StringComparison.Ordinal));
        Assert.Empty(cleared.Environment);
    }

    [Fact]
    public async Task EngineHost_passes_saved_llama_cpp_path_when_invoking_fake_engine()
    {
        var llamaDir = Path.Combine(_tempDir, "llama-live-fake");
        Directory.CreateDirectory(llamaDir);

        var store = new JsonSettingsStore(Path.Combine(_tempDir, "settings.json"));
        using var host = new EngineHost(() => TestPaths.FakeExe);
        EngineSettingsRuntime.AttachToHost(store, host);
        store.Update(s => s with
        {
            LlamaCppPath = llamaDir,
            OllamaHost = "http://127.0.0.1:11434",
        });

        var result = await host.Client.SystemAsync();
        Assert.Contains("--llama-cpp-path=" + llamaDir, result.Arguments);
    }

    [Fact]
    public void Every_managed_setting_env_var_is_allowed_by_EngineDefaults()
    {
        foreach (var name in EngineOptionMetadata.ManagedEnvironmentVariables)
        {
            Assert.True(EngineDefaults.IsAllowedVariable(name), $"{name} must be in EngineDefaults.Variables");
        }
    }

    [Fact]
    public void Validator_rejects_missing_folder_and_file_and_bad_ports_and_urls()
    {
        var missingDir = Path.Combine(_tempDir, "does-not-exist");
        var missingFile = Path.Combine(_tempDir, "missing.json");

        var draft = new EngineOptions
        {
            LlamaCppPath = missingDir,
            CustomModelsPath = missingFile,
            LlamaServerPort = "99999",
            VllmPort = "not-a-port",
            OllamaHost = "ftp://bad-scheme:11434",
            MlxLmHost = "localhost:8080",
            FerrumHost = "http://has space:8000",
            LlamaServerHost = "127.0.0.1:8080",
        };

        var result = SettingsValidator.ValidateAll(draft);

        Assert.False(result.IsValid);
        Assert.True(result.Errors.ContainsKey(nameof(EngineOptions.LlamaCppPath)));
        Assert.True(result.Errors.ContainsKey(nameof(EngineOptions.CustomModelsPath)));
        Assert.True(result.Errors.ContainsKey(nameof(EngineOptions.LlamaServerPort)));
        Assert.True(result.Errors.ContainsKey(nameof(EngineOptions.VllmPort)));
        Assert.True(result.Errors.ContainsKey(nameof(EngineOptions.OllamaHost)));
        Assert.True(result.Errors.ContainsKey(nameof(EngineOptions.MlxLmHost)));
        Assert.True(result.Errors.ContainsKey(nameof(EngineOptions.FerrumHost)));
        Assert.True(result.Errors.ContainsKey(nameof(EngineOptions.LlamaServerHost)));
    }

    [Fact]
    public void Validator_accepts_host_port_for_flexible_providers_and_clears_blank_values()
    {
        var llamaDir = Path.Combine(_tempDir, "llama-ok");
        Directory.CreateDirectory(llamaDir);
        var customFile = Path.Combine(_tempDir, "custom.json");
        File.WriteAllText(customFile, "[]");

        var draft = new EngineOptions
        {
            LlamaCppPath = $"  \"{llamaDir}\"  ",
            CustomModelsPath = customFile,
            LlamaServerPort = "8080",
            VllmPort = "8000",
            OllamaHost = "192.168.1.50:11434",
            LmStudioHost = "http://127.0.0.1:1234",
            DockerModelRunnerHost = "localhost:12434",
            VllmHost = "myhost:8000",
            MlxLmHost = "http://localhost:8080",
            RamaLamaHost = "myhost:8080",
            FerrumHost = "https://ferrum.local:8000",
            LlamaServerHost = "http://127.0.0.1:8080",
            LmStudioApiKey = "   ",
        };

        var result = SettingsValidator.ValidateAll(draft);

        Assert.True(result.IsValid, string.Join("; ", result.Errors.Values));
        Assert.Equal(llamaDir, result.Normalized.LlamaCppPath);
        Assert.Equal(customFile, result.Normalized.CustomModelsPath);
        Assert.Null(result.Normalized.LmStudioApiKey);
    }

    [Fact]
    public void ViewStateBuilder_reports_per_user_fallback_and_parses_state_data()
    {
        var folder = new DataFolder(_tempDir, DataFolderKind.PerUser);
        var appStore = new JsonSettingsStore(folder.SettingsFile);

        var state = SettingsViewStateBuilder.FromStores(folder, appStore);
        Assert.Equal(DataFolderKind.PerUser, state.StorageKind);
        Assert.NotNull(state.StorageFallbackNote);
        Assert.Contains(_tempDir, state.StorageFallbackNote);

        var defaultTool = SettingsViewStateBuilder.FromStateData(null);
        Assert.Equal(ThemeChoice.System, defaultTool.Theme);
        Assert.Empty(defaultTool.FieldErrors);

        using var doc = JsonDocument.Parse("""
            {
              "theme": "Dark",
              "storageKind": "PerUser",
              "storagePath": "C:\\Users\\user\\AppData\\Local\\LlmFitWindows",
              "options": {
                "llamaCppPath": "C:\\missing\\llama",
                "ollamaHost": "http://localhost:11434"
              },
              "fieldErrors": {
                "LlamaCppPath": "Folder not found."
              }
            }
            """);
        var parsed = SettingsViewStateBuilder.FromStateData(doc.RootElement);
        Assert.Equal(ThemeChoice.Dark, parsed.Theme);
        Assert.Equal("Folder not found.", parsed.ErrorFor(nameof(EngineOptions.LlamaCppPath)));
        Assert.Equal("http://localhost:11434", parsed.Options.OllamaHost);
    }

    [Fact]
    public void Settings_ui_states_and_feature_set_are_valid()
    {
        var features = new SettingsFeatures();
        Assert.Equal(AppPage.Settings, features.Page);
        Assert.Equal(14, features.FeatureIds.Count);
        Assert.Contains("gflag-llama-cpp-path", features.FeatureIds);
        Assert.Contains("env-ollama-host", features.FeatureIds);
        Assert.Contains("env-llama-cpp-path", features.FeatureIds);

        var statesDir = Path.Combine(AppContext.BaseDirectory, "ui-states");
        foreach (var name in new[] { "settings-filled.json", "settings-invalid-path.json", "settings-unwritable.json" })
        {
            var path = Path.Combine(statesDir, name);
            Assert.True(File.Exists(path), $"Missing UI state file {path}");
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var data = doc.RootElement.GetProperty("data");
            var state = SettingsViewStateBuilder.FromStateData(data);
            Assert.False(string.IsNullOrWhiteSpace(state.StoragePath));
        }
    }
}
