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
    public void JsonSettingsStore_round_trips_options_and_encrypts_api_key_with_dpapi()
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
        const string secretKey = "lmstudio-secret-token-value-98765";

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
            LmStudioApiKey = secretKey,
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

        // Prove settings.json holds ONLY the encrypted form, never the plain key or legacy field.
        var rawJson = File.ReadAllText(store.FilePath);
        Assert.DoesNotContain(secretKey, rawJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"lmStudioApiKey\":", rawJson, StringComparison.Ordinal);
        Assert.Contains("\"lmStudioApiKeyProtected\":", rawJson, StringComparison.Ordinal);

        var reloaded = new JsonSettingsStore(dataFolder.SettingsFile);
        Assert.Null(reloaded.Problem);
        Assert.False(reloaded.Current.LmStudioApiKeyUnreadable);
        Assert.Equal(ThemeChoice.Dark, reloaded.Current.Theme);
        Assert.Equal(llamaDir, reloaded.Current.LlamaCppPath);
        Assert.Equal("http://127.0.0.1:8081", reloaded.Current.LlamaServerHost);
        Assert.Equal("8081", reloaded.Current.LlamaServerPort);
        Assert.Equal(customModels, reloaded.Current.CustomModelsPath);
        Assert.Equal("http://127.0.0.1:11434", reloaded.Current.OllamaHost);
        Assert.Equal("http://127.0.0.1:1234", reloaded.Current.LmStudioHost);
        Assert.Equal(secretKey, reloaded.Current.LmStudioApiKey);
        Assert.Equal("http://localhost:12434", reloaded.Current.DockerModelRunnerHost);
        Assert.Equal("http://localhost:8000", reloaded.Current.VllmHost);
        Assert.Equal("8001", reloaded.Current.VllmPort);
        Assert.Equal("http://localhost:8080", reloaded.Current.MlxLmHost);
        Assert.Equal("http://localhost:8082", reloaded.Current.RamaLamaHost);
        Assert.Equal("http://localhost:8002", reloaded.Current.FerrumHost);
    }

    [Fact]
    public void JsonSettingsStore_migrates_legacy_plain_api_key_once_and_removes_plain_field()
    {
        const string legacySecret = "legacy-plain-lmstudio-key-42";
        var settingsPath = Path.Combine(_tempDir, "settings.json");
        File.WriteAllText(settingsPath, $$"""
            {
              "version": 1,
              "theme": "Light",
              "lmStudioApiKey": "{{legacySecret}}",
              "ollamaHost": "http://localhost:11434"
            }
            """);

        var store = new JsonSettingsStore(settingsPath);
        Assert.Null(store.Problem);
        Assert.Equal(legacySecret, store.Current.LmStudioApiKey);
        Assert.False(store.Current.LmStudioApiKeyUnreadable);
        Assert.False(string.IsNullOrWhiteSpace(store.Current.LmStudioApiKeyProtected));

        var migratedJson = File.ReadAllText(settingsPath);
        Assert.DoesNotContain(legacySecret, migratedJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"lmStudioApiKey\":", migratedJson, StringComparison.Ordinal);
        Assert.Contains("\"lmStudioApiKeyProtected\":", migratedJson, StringComparison.Ordinal);

        // Reloading the migrated file decrypts the key cleanly.
        var reloaded = new JsonSettingsStore(settingsPath);
        Assert.Null(reloaded.Problem);
        Assert.Equal(legacySecret, reloaded.Current.LmStudioApiKey);
        Assert.False(reloaded.Current.LmStudioApiKeyUnreadable);
    }

    [Fact]
    public void JsonSettingsStore_handles_unreadable_protected_key_without_crashing_and_shows_note()
    {
        var settingsPath = Path.Combine(_tempDir, "settings.json");
        File.WriteAllText(settingsPath, """
            {
              "version": 1,
              "theme": "Dark",
              "lmStudioApiKeyProtected": "bm90LWEtdmFsaWQtZHBhcGktYmxvYi1mcm9tLWFub3RoZXItcGM="
            }
            """);

        var store = new JsonSettingsStore(settingsPath);
        Assert.Null(store.Problem);
        Assert.Null(store.Current.LmStudioApiKey);
        Assert.True(store.Current.LmStudioApiKeyUnreadable);
        Assert.False(store.Current.ToEngineDefaults().Environment.ContainsKey(EngineOptionMetadata.EnvLmStudioApiKey));

        var view = SettingsViewStateBuilder.FromStores(new DataFolder(_tempDir, DataFolderKind.Portable), store);
        Assert.Equal(SettingsViewState.UnreadableLmStudioKeyMessage, view.LmStudioApiKeyNote);

        // Saving an unrelated setting (Theme) preserves the unreadable note until the user saves/clears providers.
        store.Update(s => s with { Theme = ThemeChoice.Light });
        Assert.True(store.Current.LmStudioApiKeyUnreadable);
        Assert.Null(store.Current.LmStudioApiKey);

        // Typing a new key replaces the unreadable blob and clears the note.
        store.Update(s => s with { LmStudioApiKey = "fresh-key-on-this-pc", LmStudioApiKeyUnreadable = false });
        Assert.False(store.Current.LmStudioApiKeyUnreadable);
        Assert.Equal("fresh-key-on-this-pc", store.Current.LmStudioApiKey);
        Assert.DoesNotContain("fresh-key-on-this-pc", File.ReadAllText(settingsPath), StringComparison.Ordinal);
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
    public void The_same_save_again_is_tried_again_after_it_failed()
    {
        var path = Path.Combine(_tempDir, "read-only", "settings.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{}");
        var store = new JsonSettingsStore(path);
        static AppSettings Change(AppSettings s) => s with { OllamaHost = "http://localhost:11434" };
        File.SetAttributes(path, FileAttributes.ReadOnly);
        store.Update(Change);
        Assert.NotNull(store.Problem);
        File.SetAttributes(path, FileAttributes.Normal);
        store.Update(Change);
        Assert.Null(store.Problem);
        Assert.Equal("http://localhost:11434", new JsonSettingsStore(path).Current.OllamaHost);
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

    [Theory]
    [InlineData(@"C:\Temp\Temp1_LLMFit.zip", true)]
    [InlineData(@"c:\temp\0f1c_LLMFit.zip.d41\inner", true)]
    [InlineData(@"C:\Users\user\AppData\Local\Temp\Temp1_LLMFit.zip", true)]
    [InlineData(@"C:\Temp\7zO4A1B2C3D", true)]
    [InlineData(@"C:\Temp\Rar$EXa123.456", true)]
    [InlineData(@"C:\Temp\LLMFit", false)]
    [InlineData(@"C:\Temporary\LLMFit.zip", false)]
    [InlineData(@"D:\LLMFit.zip files", false)]
    public void An_exe_opened_inside_a_zip_keeps_its_settings_in_the_per_user_folder(string exeFolder, bool inZip)
    {
        Assert.Equal(inZip, DataFolder.OpenedInsideZip(exeFolder, @"C:\Temp\"));
        var real = Path.Combine(Path.GetTempPath(), "Temp1_LLMFit.zip");
        Assert.Equal(DataFolderKind.PerUser, DataFolder.Resolve(null, real, _tempDir, canWrite: _ => true).Kind);
    }

    [Fact]
    public void DirtyMerge_preserves_unsaved_edits_when_theme_or_another_group_saves()
    {
        var prevSaved = new EngineOptions
        {
            LlamaCppPath = @"C:\old\llama",
            OllamaHost = null,
            LmStudioApiKey = null,
        };
        var currentBoxes = new EngineOptions
        {
            LlamaCppPath = @"C:\new\llama",
            OllamaHost = "http://10.0.0.5:11434",   // unsaved edit
            LmStudioApiKey = "unsaved-token",        // unsaved edit
        };

        // Saving only Theme leaves all saved EngineOptions equal to prevSaved: unsaved edits stay intact.
        var afterTheme = SettingsDirtyMerge.MergeAll(currentBoxes, prevSaved, prevSaved);
        Assert.Equal(@"C:\new\llama", afterTheme.LlamaCppPath);
        Assert.Equal("http://10.0.0.5:11434", afterTheme.OllamaHost);
        Assert.Equal("unsaved-token", afterTheme.LmStudioApiKey);

        // Saving only LlamaCppPath updates LlamaCppPath while preserving unsaved OllamaHost and LmStudioApiKey.
        var savedLlama = prevSaved with { LlamaCppPath = @"C:\new\llama" };
        var afterLlamaSave = SettingsDirtyMerge.MergeAll(currentBoxes, prevSaved, savedLlama);
        Assert.Equal(@"C:\new\llama", afterLlamaSave.LlamaCppPath);
        Assert.Equal("http://10.0.0.5:11434", afterLlamaSave.OllamaHost);
        Assert.Equal("unsaved-token", afterLlamaSave.LmStudioApiKey);
    }

    [Fact]
    public void InheritedNoteFor_shows_values_for_all_variables_and_masks_secret_key()
    {
        var state = new SettingsViewState
        {
            Theme = ThemeChoice.System,
            Options = EngineOptions.Default,
            StorageKind = DataFolderKind.Portable,
            StoragePath = _tempDir,
            InheritedEnvironment = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [EngineOptionMetadata.EnvOllamaHost] = "http://env-host:11434",
                [EngineOptionMetadata.EnvLmStudioApiKey] = "super-secret-env-key",
            },
        };

        Assert.Equal("Inherited from OLLAMA_HOST: http://env-host:11434",
            state.InheritedNoteFor(EngineOptionMetadata.EnvOllamaHost, null));
        Assert.Null(state.InheritedNoteFor(EngineOptionMetadata.EnvOllamaHost, "http://override:11434"));

        var secretNote = state.InheritedNoteFor(EngineOptionMetadata.EnvLmStudioApiKey, null, isSecret: true);
        Assert.NotNull(secretNote);
        Assert.Contains("LMSTUDIO_API_KEY", secretNote);
        Assert.DoesNotContain("super-secret-env-key", secretNote);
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
              "lmStudioApiKeyUnreadable": true,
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
        Assert.Equal(SettingsViewState.UnreadableLmStudioKeyMessage, parsed.LmStudioApiKeyNote);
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

[Collection(ProcessCollection.Name)]
public sealed class SettingsEngineHostIntegrationTests : IDisposable
{
    private readonly string _tempDir;

    public SettingsEngineHostIntegrationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "llmfit-settings-proc-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Fact]
    public async Task All_13_managed_variables_and_llama_cpp_flag_reach_fake_child_process()
    {
        var llamaDir = Path.Combine(_tempDir, "llama-child");
        Directory.CreateDirectory(llamaDir);
        var customModels = Path.Combine(_tempDir, "custom_models.json");
        File.WriteAllText(customModels, "[]");

        var expectedByVar = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [EngineOptionMetadata.EnvLlamaCppPath] = llamaDir,
            [EngineOptionMetadata.EnvLlamaServerHost] = "http://127.0.0.1:8181",
            [EngineOptionMetadata.EnvLlamaServerPort] = "8181",
            [EngineOptionMetadata.EnvCustomModels] = customModels,
            [EngineOptionMetadata.EnvOllamaHost] = "http://127.0.0.1:11435",
            [EngineOptionMetadata.EnvLmStudioHost] = "http://127.0.0.1:1235",
            [EngineOptionMetadata.EnvLmStudioApiKey] = "child-process-token-xyz",
            [EngineOptionMetadata.EnvDockerModelRunnerHost] = "http://localhost:12435",
            [EngineOptionMetadata.EnvVllmHost] = "http://localhost:8005",
            [EngineOptionMetadata.EnvVllmPort] = "8005",
            [EngineOptionMetadata.EnvMlxLmHost] = "http://localhost:8085",
            [EngineOptionMetadata.EnvRamaLamaHost] = "http://localhost:8086",
            [EngineOptionMetadata.EnvFerrumHost] = "http://localhost:8006",
        };

        // Guard: test covers every managed Settings environment variable.
        Assert.Equal(
            EngineOptionMetadata.ManagedEnvironmentVariables.OrderBy(x => x, StringComparer.Ordinal),
            expectedByVar.Keys.OrderBy(x => x, StringComparer.Ordinal));

        var store = new JsonSettingsStore(Path.Combine(_tempDir, "settings.json"));
        store.Update(s => s with
        {
            LlamaCppPath = expectedByVar[EngineOptionMetadata.EnvLlamaCppPath],
            LlamaServerHost = expectedByVar[EngineOptionMetadata.EnvLlamaServerHost],
            LlamaServerPort = expectedByVar[EngineOptionMetadata.EnvLlamaServerPort],
            CustomModelsPath = expectedByVar[EngineOptionMetadata.EnvCustomModels],
            OllamaHost = expectedByVar[EngineOptionMetadata.EnvOllamaHost],
            LmStudioHost = expectedByVar[EngineOptionMetadata.EnvLmStudioHost],
            LmStudioApiKey = expectedByVar[EngineOptionMetadata.EnvLmStudioApiKey],
            DockerModelRunnerHost = expectedByVar[EngineOptionMetadata.EnvDockerModelRunnerHost],
            VllmHost = expectedByVar[EngineOptionMetadata.EnvVllmHost],
            VllmPort = expectedByVar[EngineOptionMetadata.EnvVllmPort],
            MlxLmHost = expectedByVar[EngineOptionMetadata.EnvMlxLmHost],
            RamaLamaHost = expectedByVar[EngineOptionMetadata.EnvRamaLamaHost],
            FerrumHost = expectedByVar[EngineOptionMetadata.EnvFerrumHost],
        });

        using var fake = new FakeEngine();
        fake.Scenario(new
        {
            log = fake.LogFile,
            log_env = EngineOptionMetadata.ManagedEnvironmentVariables,
            steps = new object[]
            {
                new { out_file = Path.Combine(TestPaths.RealFixtures, "system.json") },
            },
            exit = 0,
        });

        using var host = fake.Host(() => store.Current.ToEngineDefaults());
        var result = await host.Client.SystemAsync();

        Assert.True(result.IsOk, result.Message);
        Assert.Contains("--llama-cpp-path=" + llamaDir, result.Arguments);

        var lines = fake.LogLines();
        Assert.Contains(lines, l => l.StartsWith("ARGS ", StringComparison.Ordinal) && l.Contains("--llama-cpp-path=" + llamaDir, StringComparison.Ordinal));
        foreach (var varName in EngineOptionMetadata.ManagedEnvironmentVariables)
        {
            var expectedLine = $"ENV {varName}={expectedByVar[varName]}";
            Assert.Contains(expectedLine, lines);
        }

        // Clearing immediately stops passing the flag and env overrides on the next call.
        store.Update(s => EngineOptions.Default.ApplyTo(s));
        var cleared = host.Defaults.ApplyTo(LlmFitCommands.System());
        Assert.DoesNotContain(cleared.ToArgumentList(), a => a.StartsWith("--llama-cpp-path=", StringComparison.Ordinal));
        Assert.Empty(cleared.Environment);
    }
}
