using System.Diagnostics;
using System.Text.Json;
using LlmFitWindows.Core.Settings;

namespace LlmFitWindows.Tests.Pages.Settings;

/// <summary>Settings must survive a file that is briefly locked at start, a newer file, a broken file and a
/// leftover temp file.</summary>
public sealed class SettingsStoreRecoveryTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "llmfit-settings-recovery-" + Guid.NewGuid().ToString("N")[..8]);

    public SettingsStoreRecoveryTests() => Directory.CreateDirectory(_tempDir);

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
        LmStudioApiKey = "lmstudio-secret-for-recovery-test",
        DockerModelRunnerHost = "http://localhost:12434",
        VllmHost = "http://localhost:8000",
        VllmPort = "8001",
        MlxLmHost = "http://localhost:8080",
        RamaLamaHost = "http://localhost:8082",
        FerrumHost = "http://localhost:8002",
    };

    [Fact]
    public void Locked_load_released_before_theme_change_keeps_every_other_setting_and_protected_key()
    {
        var initial = SampleSettings();
        Assert.Null(JsonSettingsStore.Save(SettingsPath, initial));
        string protectedRawBefore;
        string protectedValue;
        using (var beforeDoc = JsonDocument.Parse(File.ReadAllText(SettingsPath)))
        {
            protectedRawBefore = beforeDoc.RootElement.GetProperty("lmStudioApiKeyProtected").GetRawText();
            protectedValue = beforeDoc.RootElement.GetProperty("lmStudioApiKeyProtected").GetString()!;
        }

        JsonSettingsStore store;
        using (var hold = new FileStream(SettingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            store = new JsonSettingsStore(SettingsPath);
            Assert.NotNull(store.Problem);
            Assert.Equal(ThemeChoice.System, store.Current.Theme);
            Assert.Null(store.Current.LlamaCppPath);
        }

        AppSettings? changed = null;
        store.Changed += (_, next) => changed = next;
        store.Update(s => s with { Theme = ThemeChoice.Dark });

        Assert.Null(store.Problem);
        var expected = initial with { Theme = ThemeChoice.Dark, LmStudioApiKeyProtected = protectedValue };
        Assert.Equal(expected, store.Current);
        Assert.NotNull(changed);
        Assert.Equal(expected, changed);

        using var afterDoc = JsonDocument.Parse(File.ReadAllText(SettingsPath));
        var root = afterDoc.RootElement;
        Assert.Equal(protectedRawBefore, root.GetProperty("lmStudioApiKeyProtected").GetRawText());
        Assert.Equal("Dark", root.GetProperty("theme").GetString());
        Assert.Equal(initial.LlamaCppPath, root.GetProperty("llamaCppPath").GetString());
        Assert.Equal(initial.LlamaServerHost, root.GetProperty("llamaServerHost").GetString());
        Assert.Equal(initial.LlamaServerPort, root.GetProperty("llamaServerPort").GetString());
        Assert.Equal(initial.CustomModelsPath, root.GetProperty("customModelsPath").GetString());
        Assert.Equal(initial.OllamaHost, root.GetProperty("ollamaHost").GetString());
        Assert.Equal(initial.LmStudioHost, root.GetProperty("lmStudioHost").GetString());
        Assert.Equal(initial.DockerModelRunnerHost, root.GetProperty("dockerModelRunnerHost").GetString());
        Assert.Equal(initial.VllmHost, root.GetProperty("vllmHost").GetString());
        Assert.Equal(initial.VllmPort, root.GetProperty("vllmPort").GetString());
        Assert.Equal(initial.MlxLmHost, root.GetProperty("mlxLmHost").GetString());
        Assert.Equal(initial.RamaLamaHost, root.GetProperty("ramaLamaHost").GetString());
        Assert.Equal(initial.FerrumHost, root.GetProperty("ferrumHost").GetString());

        var reloaded = new JsonSettingsStore(SettingsPath);
        Assert.Null(reloaded.Problem);
        Assert.Equal(expected, reloaded.Current);
    }

    [Fact]
    public void Still_locked_at_save_leaves_the_file_alone_and_the_next_save_reads_it_first()
    {
        var initial = SampleSettings();
        Assert.Null(JsonSettingsStore.Save(SettingsPath, initial));
        var bytesBefore = File.ReadAllBytes(SettingsPath);
        string protectedRawBefore;
        string protectedValue;
        using (var beforeDoc = JsonDocument.Parse(File.ReadAllText(SettingsPath)))
        {
            protectedRawBefore = beforeDoc.RootElement.GetProperty("lmStudioApiKeyProtected").GetRawText();
            protectedValue = beforeDoc.RootElement.GetProperty("lmStudioApiKeyProtected").GetString()!;
        }

        JsonSettingsStore store;
        using (var hold = new FileStream(SettingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            store = new JsonSettingsStore(SettingsPath);
            Assert.NotNull(store.Problem);

            store.Update(s => s with { Theme = ThemeChoice.Dark });
            Assert.NotNull(store.Problem);
            Assert.Contains("until the app closes", store.Problem, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(ThemeChoice.Dark, store.Current.Theme);
            Assert.Null(store.Current.LlamaCppPath);

            hold.Position = 0;
            using var kept = new MemoryStream();
            hold.CopyTo(kept);
            Assert.Equal(bytesBefore, kept.ToArray());
        }
        Assert.Equal(bytesBefore, File.ReadAllBytes(SettingsPath));

        AppSettings? changed = null;
        store.Changed += (_, next) => changed = next;
        store.Update(s => s with { OllamaHost = "http://127.0.0.1:11434" });

        Assert.Null(store.Problem);
        var expected = initial with
        {
            Theme = ThemeChoice.Dark,
            OllamaHost = "http://127.0.0.1:11434",
            LmStudioApiKeyProtected = protectedValue,
        };
        Assert.Equal(expected, store.Current);
        Assert.NotNull(changed);
        Assert.Equal(expected, changed);

        var reloaded = new JsonSettingsStore(SettingsPath);
        Assert.Null(reloaded.Problem);
        Assert.Equal(expected, reloaded.Current);
        using var afterDoc = JsonDocument.Parse(File.ReadAllText(SettingsPath));
        Assert.Equal(protectedRawBefore, afterDoc.RootElement.GetProperty("lmStudioApiKeyProtected").GetRawText());
    }

    [Fact]
    public void Newer_version_and_unknown_fields_survive_a_load_and_a_theme_save()
    {
        File.WriteAllText(SettingsPath, """
            {
              "version": 7,
              "theme": "Light",
              "llamaCppPath": "C:\\Tools\\llama-cpp",
              "ollamaHost": "http://localhost:11434",
              "someFutureSetting": true,
              "futureObject": { "nested": [1, 2, "x"], "flag": false },
              "futureNumber": 42
            }
            """);

        var store = new JsonSettingsStore(SettingsPath);
        Assert.Null(store.Problem);
        Assert.Equal(7, store.Current.Version);
        Assert.Equal(ThemeChoice.Light, store.Current.Theme);
        Assert.Equal(@"C:\Tools\llama-cpp", store.Current.LlamaCppPath);
        Assert.Equal("http://localhost:11434", store.Current.OllamaHost);

        store.Update(s => s with { Theme = ThemeChoice.Dark });
        Assert.Null(store.Problem);

        using var doc = JsonDocument.Parse(File.ReadAllText(SettingsPath));
        var root = doc.RootElement;
        Assert.Equal(7, root.GetProperty("version").GetInt32());
        Assert.Equal("Dark", root.GetProperty("theme").GetString());
        Assert.Equal(@"C:\Tools\llama-cpp", root.GetProperty("llamaCppPath").GetString());
        Assert.Equal("http://localhost:11434", root.GetProperty("ollamaHost").GetString());
        Assert.True(root.GetProperty("someFutureSetting").GetBoolean());
        Assert.Equal(42, root.GetProperty("futureNumber").GetInt32());
        var future = root.GetProperty("futureObject");
        Assert.False(future.GetProperty("flag").GetBoolean());
        var nested = future.GetProperty("nested");
        Assert.Equal(3, nested.GetArrayLength());
        Assert.Equal(1, nested[0].GetInt32());
        Assert.Equal(2, nested[1].GetInt32());
        Assert.Equal("x", nested[2].GetString());

        var reloaded = new JsonSettingsStore(SettingsPath);
        Assert.Null(reloaded.Problem);
        Assert.Equal(7, reloaded.Current.Version);
        Assert.Equal(ThemeChoice.Dark, reloaded.Current.Theme);
        Assert.Equal(@"C:\Tools\llama-cpp", reloaded.Current.LlamaCppPath);
    }

    [Fact]
    public void Broken_file_is_copied_to_settings_broken_json_before_the_first_save_replaces_it()
    {
        const string broken = "{ not valid json";
        File.WriteAllText(SettingsPath, broken);
        var backupPath = Path.Combine(_tempDir, "settings.broken.json");
        File.WriteAllText(backupPath, "older copy");

        var store = new JsonSettingsStore(SettingsPath);
        Assert.NotNull(store.Problem);
        Assert.Equal(AppSettings.Default, store.Current);

        store.Update(s => s with { Theme = ThemeChoice.Dark });
        Assert.Null(store.Problem);
        Assert.Equal(broken, File.ReadAllText(backupPath));

        var reloaded = new JsonSettingsStore(SettingsPath);
        Assert.Null(reloaded.Problem);
        Assert.Equal(ThemeChoice.Dark, reloaded.Current.Theme);
    }

    [Fact]
    public void Broken_file_is_still_saved_when_the_broken_copy_fails()
    {
        File.WriteAllText(SettingsPath, "{ not valid json");
        Directory.CreateDirectory(Path.Combine(_tempDir, "settings.broken.json"));

        var store = new JsonSettingsStore(SettingsPath);
        Assert.NotNull(store.Problem);

        store.Update(s => s with { Theme = ThemeChoice.Dark });
        Assert.Null(store.Problem);

        var reloaded = new JsonSettingsStore(SettingsPath);
        Assert.Null(reloaded.Problem);
        Assert.Equal(ThemeChoice.Dark, reloaded.Current.Theme);
    }

    [Fact]
    public void Leftover_settings_json_tmp_does_not_block_a_save()
    {
        Directory.CreateDirectory(SettingsPath + ".tmp");
        var store = new JsonSettingsStore(SettingsPath);

        store.Update(s => s with { Theme = ThemeChoice.Dark });

        Assert.Null(store.Problem);
        var reloaded = new JsonSettingsStore(SettingsPath);
        Assert.Null(reloaded.Problem);
        Assert.Equal(ThemeChoice.Dark, reloaded.Current.Theme);
    }

    [Fact]
    public void Update_does_not_retry_with_sleep_while_the_file_stays_locked()
    {
        Assert.Null(JsonSettingsStore.Save(SettingsPath, SampleSettings()));
        using var hold = new FileStream(SettingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var store = new JsonSettingsStore(SettingsPath); // only the load at the start may wait
        Assert.NotNull(store.Problem);

        var watch = Stopwatch.StartNew();
        store.Update(s => s with { Theme = ThemeChoice.Dark });
        watch.Stop();

        Assert.NotNull(store.Problem);
        Assert.Equal(ThemeChoice.Dark, store.Current.Theme);
        Assert.True(watch.ElapsedMilliseconds < 250, $"Update waited {watch.ElapsedMilliseconds} ms on a locked file.");
    }

    [Fact]
    public void Problem_is_read_under_the_same_lock_as_Update()
    {
        var protector = new BlockingProtector();
        var store = new JsonSettingsStore(SettingsPath, protector);
        Assert.Null(store.Problem);

        // Threads of their own and no await: while the suite starts, a free worker can be more than ten seconds away.
        static Task Own(Action work) => Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        string? problem = "not read";
        Task update = Own(() => store.Update(s => s with { LmStudioApiKey = "new-key" })), read;
        try
        {
            protector.Entered.Wait();
            read = Own(() => problem = store.Problem);
            Assert.False(read.Wait(TimeSpan.FromMilliseconds(100)));
        }
        finally { protector.Release.Set(); }
        Task.WaitAll(update, read);
        Assert.Null(problem);
    }

    private sealed class BlockingProtector : ISecretProtector
    {
        public ManualResetEventSlim Entered { get; } = new(false);
        public ManualResetEventSlim Release { get; } = new(false);

        public string Protect(string plainText)
        {
            Entered.Set();
            Release.Wait(); // only the test lets go, never the clock
            return "protected:" + plainText;
        }

        public bool TryUnprotect(string protectedBase64, out string? plainText)
        {
            plainText = protectedBase64;
            return true;
        }
    }
}
