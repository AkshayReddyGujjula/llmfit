using System.Text.Json;
using LlmFitWindows.Core.Settings;

namespace LlmFitWindows.Tests.Pages.Settings;

/// <summary>A save built from blank boxes after a locked start must only change what the user changed.</summary>
public sealed class SettingsStoreLockedStartTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "llmfit-locked-start-" + Guid.NewGuid().ToString("N")[..8]);

    public SettingsStoreLockedStartTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private string SettingsPath => Path.Combine(_tempDir, "settings.json");

    private static AppSettings SampleSettings() => new()
    {
        Version = 1,
        Theme = ThemeChoice.System,
        LlamaCppPath = @"C:\Tools\llama-cpp",
        LlamaServerHost = "http://127.0.0.1:8080",
        LlamaServerPort = "8080",
        CustomModelsPath = @"C:\Data\llmfit\custom_models.json",
        OllamaHost = "http://localhost:11434",
        LmStudioHost = "http://127.0.0.1:1234",
        LmStudioApiKey = "lmstudio-secret-for-locked-start",
        DockerModelRunnerHost = "http://localhost:12434",
        VllmHost = "http://localhost:8000",
        VllmPort = "8001",
        MlxLmHost = "http://localhost:8080",
        RamaLamaHost = "http://localhost:8082",
        FerrumHost = "http://localhost:8002",
    };

    // The change SettingsPage builds for Save provider settings from boxes that show only the defaults.
    private static AppSettings ProviderSave(AppSettings s, string? typedKey, string ollama) =>
        s.WithLmStudioKeyFromBox(typedKey) with
        {
            OllamaHost = ollama,
            LmStudioHost = null,
            DockerModelRunnerHost = null,
            VllmHost = null,
            VllmPort = null,
            MlxLmHost = null,
            RamaLamaHost = null,
            FerrumHost = null,
        };

    private static string ProtectedValue(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return doc.RootElement.GetProperty("lmStudioApiKeyProtected").GetString()!;
    }

    private static string ProtectedRaw(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return doc.RootElement.GetProperty("lmStudioApiKeyProtected").GetRawText();
    }

    private static AppSettings ClearProviders(AppSettings s) => s with
    {
        OllamaHost = null,
        LmStudioHost = null,
        LmStudioApiKey = null,
        LmStudioApiKeyProtected = null,
        LmStudioApiKeyUnreadable = false,
        DockerModelRunnerHost = null,
        VllmHost = null,
        VllmPort = null,
        MlxLmHost = null,
        RamaLamaHost = null,
        FerrumHost = null,
    };

    private static AppSettings WithoutProviders(AppSettings s) => ClearProviders(s) with
    {
        LlamaCppPath = s.LlamaCppPath,
        LlamaServerHost = s.LlamaServerHost,
        LlamaServerPort = s.LlamaServerPort,
        CustomModelsPath = s.CustomModelsPath,
        Theme = s.Theme,
    };

    [Fact]
    public void Clear_providers_after_lock_release_removes_unseen_endpoints_and_key_and_keeps_other_settings()
    {
        var initial = SampleSettings();
        Assert.Null(JsonSettingsStore.Save(SettingsPath, initial));

        JsonSettingsStore store;
        using (new FileStream(SettingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            store = new JsonSettingsStore(SettingsPath);
            Assert.NotNull(store.Problem);
            Assert.Equal(AppSettings.Default, store.Current);
        }

        store.Update(ClearProviders, clears: true);

        Assert.Null(store.Problem);
        var expected = WithoutProviders(initial);
        Assert.Equal(expected, store.Current);
        var reloaded = new JsonSettingsStore(SettingsPath);
        Assert.Null(reloaded.Problem);
        Assert.Equal(expected, reloaded.Current);
        using var doc = JsonDocument.Parse(File.ReadAllText(SettingsPath));
        var root = doc.RootElement;
        Assert.False(root.TryGetProperty("lmStudioApiKeyProtected", out _));
        Assert.False(root.TryGetProperty("lmStudioApiKey", out _));
        Assert.False(root.TryGetProperty("lmStudioHost", out _));
        Assert.False(root.TryGetProperty("ollamaHost", out _));
        Assert.False(root.TryGetProperty("vllmHost", out _));
        Assert.Equal(initial.LlamaCppPath, root.GetProperty("llamaCppPath").GetString());
        Assert.Equal(initial.LlamaServerHost, root.GetProperty("llamaServerHost").GetString());
        Assert.Equal(initial.LlamaServerPort, root.GetProperty("llamaServerPort").GetString());
        Assert.Equal(initial.CustomModelsPath, root.GetProperty("customModelsPath").GetString());
    }

    [Fact]
    public void Clear_providers_while_the_file_stays_locked_is_applied_after_the_lock_is_released()
    {
        var initial = SampleSettings();
        Assert.Null(JsonSettingsStore.Save(SettingsPath, initial));

        JsonSettingsStore store;
        using (var hold = new FileStream(SettingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            store = new JsonSettingsStore(SettingsPath);
            Assert.NotNull(store.Problem);
            store.Update(ClearProviders, clears: true);
            Assert.NotNull(store.Problem);
        }

        store.Update(s => s with { Theme = ThemeChoice.Dark });

        Assert.Null(store.Problem);
        var expected = WithoutProviders(initial) with { Theme = ThemeChoice.Dark };
        Assert.Equal(expected, store.Current);
        var reloaded = new JsonSettingsStore(SettingsPath);
        Assert.Null(reloaded.Problem);
        Assert.Equal(expected, reloaded.Current);
    }

    [Fact]
    public void Provider_save_after_lock_release_keeps_unseen_endpoints_and_key()
    {
        var initial = SampleSettings();
        Assert.Null(JsonSettingsStore.Save(SettingsPath, initial));
        var protectedRawBefore = ProtectedRaw(SettingsPath);
        var protectedValue = ProtectedValue(SettingsPath);

        JsonSettingsStore store;
        using (new FileStream(SettingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            store = new JsonSettingsStore(SettingsPath);
            Assert.NotNull(store.Problem);
            Assert.Equal(AppSettings.Default, store.Current);
        }

        store.Update(s => ProviderSave(s, typedKey: null, ollama: "http://127.0.0.1:11434"));

        Assert.Null(store.Problem);
        var expected = initial with
        {
            OllamaHost = "http://127.0.0.1:11434",
            LmStudioApiKeyProtected = protectedValue,
        };
        Assert.Equal(expected, store.Current);
        Assert.Equal(ProtectedRaw(SettingsPath), protectedRawBefore);
        var reloaded = new JsonSettingsStore(SettingsPath);
        Assert.Null(reloaded.Problem);
        Assert.Equal(expected, reloaded.Current);
    }

    [Fact]
    public void Provider_save_with_still_locked_file_applies_only_changed_fields_after_release()
    {
        var initial = SampleSettings();
        Assert.Null(JsonSettingsStore.Save(SettingsPath, initial));
        var protectedRawBefore = ProtectedRaw(SettingsPath);
        var protectedValue = ProtectedValue(SettingsPath);

        JsonSettingsStore store;
        using (var hold = new FileStream(SettingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            store = new JsonSettingsStore(SettingsPath);
            Assert.NotNull(store.Problem);

            store.Update(s => ProviderSave(s, typedKey: null, ollama: "http://127.0.0.1:11434"));
            Assert.NotNull(store.Problem);
            Assert.Equal("http://127.0.0.1:11434", store.Current.OllamaHost);
        }

        store.Update(s => s with { Theme = ThemeChoice.Dark });

        Assert.Null(store.Problem);
        var expected = initial with
        {
            Theme = ThemeChoice.Dark,
            OllamaHost = "http://127.0.0.1:11434",
            LmStudioApiKeyProtected = protectedValue,
        };
        Assert.Equal(expected, store.Current);
        Assert.Equal(ProtectedRaw(SettingsPath), protectedRawBefore);
        var reloaded = new JsonSettingsStore(SettingsPath);
        Assert.Null(reloaded.Problem);
        Assert.Equal(expected, reloaded.Current);
    }
}
