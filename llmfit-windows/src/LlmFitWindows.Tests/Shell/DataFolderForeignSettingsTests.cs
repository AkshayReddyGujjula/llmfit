using LlmFitWindows.Core.Settings;

namespace LlmFitWindows.Tests.Shell;

/// <summary>A portable folder that holds a settings.json of another program is not used for the app's settings.</summary>
public sealed class DataFolderForeignSettingsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("llmfit-foreign-settings-").FullName;

    public void Dispose()
    {
        try { if (Directory.Exists(_root)) Directory.Delete(_root, true); } catch { }
    }

    private string ExeFolder
    {
        get
        {
            var folder = Path.Combine(_root, "apps", "tools");
            Directory.CreateDirectory(folder);
            return folder;
        }
    }

    private string LocalFolder => Path.Combine(_root, "local");

    [Fact]
    public void Foreign_settings_file_moves_the_data_folder_and_is_left_untouched()
    {
        var exe = ExeFolder;
        var path = Path.Combine(exe, "settings.json");
        const string foreign = """{"theme":"midnight","port":1234}""";
        File.WriteAllText(path, foreign);

        var data = DataFolder.Resolve(null, exe, LocalFolder, canWrite: _ => true);

        Assert.Equal(DataFolderKind.PerUser, data.Kind);
        Assert.Equal(Path.Combine(LocalFolder, DataFolder.PerUserFolderName), data.Path);
        Assert.NotEqual(path, data.SettingsFile);

        var store = new JsonSettingsStore(data.SettingsFile);
        store.Update(s => s with { Theme = ThemeChoice.Dark });
        Assert.Null(store.Problem);
        Assert.Equal(foreign, File.ReadAllText(path));
        Assert.True(File.Exists(data.SettingsFile));
    }

    [Theory]
    [InlineData("""{"otherProgram":true}""")]
    [InlineData("""{"theme":"midnight","port":1234}""")]
    [InlineData("{}")]
    [InlineData("[1, 2]")]
    public void Valid_json_without_both_of_our_always_fields_is_foreign(string content)
    {
        var exe = ExeFolder;
        File.WriteAllText(Path.Combine(exe, "settings.json"), content);

        var data = DataFolder.Resolve(null, exe, LocalFolder, canWrite: _ => true);

        Assert.Equal(DataFolderKind.PerUser, data.Kind);
        Assert.Equal(Path.Combine(LocalFolder, DataFolder.PerUserFolderName), data.Path);
    }

    [Theory]
    [InlineData("""{"version":1,"theme":"System"}""")]
    [InlineData("""{"version":2,"theme":"Dark","llamaCppPath":"C:\\Tools\\llama.cpp","someFutureSetting":true}""")]
    [InlineData("""{ "version": 1, "theme": "Light", }""")]
    [InlineData("""{"version":1,"theme":"Light","llamaCppPath":"C:\\x","llamaServerHost":"http://x","llamaServerPort":"8080","customModelsPath":"C:\\m.json","ollamaHost":"http://o","lmStudioHost":"http://l","lmStudioApiKey":"key","lmStudioApiKeyProtected":"blob","dockerModelRunnerHost":"http://d","vllmHost":"http://v","vllmPort":"8000","mlxLmHost":"http://m","ramaLamaHost":"http://r","ferrumHost":"http://f"}""")]
    public void Our_settings_file_stays_portable(string content)
    {
        var exe = ExeFolder;
        File.WriteAllText(Path.Combine(exe, "settings.json"), content);

        var data = DataFolder.Resolve(null, exe, LocalFolder, canWrite: _ => true);

        Assert.Equal(DataFolderKind.Portable, data.Kind);
        Assert.Equal(exe, data.Path);
    }

    [Theory]
    [InlineData("{ not valid json")]
    [InlineData("")]
    [InlineData("   ")]
    public void Damaged_or_empty_settings_file_stays_portable(string content)
    {
        var exe = ExeFolder;
        File.WriteAllText(Path.Combine(exe, "settings.json"), content);

        var data = DataFolder.Resolve(null, exe, LocalFolder, canWrite: _ => true);

        Assert.Equal(DataFolderKind.Portable, data.Kind);
        Assert.Equal(exe, data.Path);
    }

    [Fact]
    public void Locked_settings_file_stays_portable()
    {
        var exe = ExeFolder;
        var path = Path.Combine(exe, "settings.json");
        File.WriteAllText(path, """{"otherProgram":true}""");
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var data = DataFolder.Resolve(null, exe, LocalFolder, canWrite: _ => true);
            Assert.Equal(DataFolderKind.Portable, data.Kind);
            Assert.Equal(exe, data.Path);
        }
    }
}
