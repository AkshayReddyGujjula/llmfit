using LlmFitWindows.Core.Settings;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Shell;

/// <summary>Start-up edge cases that live in Core: data folder choice, odd paths and a settings path that is a folder.</summary>
public sealed class StartPathTests
{
    private static string NewScratch(string name) => Path.Combine(TestPaths.Scratch, name + "-" + Guid.NewGuid().ToString("N")[..8]);

    [Fact]
    public void UnicodeUserAndDataFolders_CanBeWrittenAndSaveSettings()
    {
        var root = Path.Combine(NewScratch("unicode"), "Kullanıcı-ü-ş-日");
        var exe = Path.Combine(root, "Program");
        var local = Path.Combine(root, "AppData-日本");
        try
        {
            Directory.CreateDirectory(exe);
            var data = DataFolder.Resolve(null, exe, local, canWrite: _ => false);
            Assert.Equal(DataFolderKind.PerUser, data.Kind);
            Assert.Contains("Kullanıcı-ü-ş-日", data.Path);
            Directory.CreateDirectory(data.Path);
            Assert.True(DataFolder.CanWriteTo(data.Path));

            var store = new JsonSettingsStore(data.SettingsFile);
            store.Update(s => s with { OllamaHost = "http://127.0.0.1:11434" });
            Assert.Null(store.Problem);
            Assert.Equal("http://127.0.0.1:11434", new JsonSettingsStore(data.SettingsFile).Current.OllamaHost);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public void LongPaths_ResolveWithoutThrowing()
    {
        var longExe = @"C:\Program Files\" + new string('a', 120) + @"\" + new string('b', 120) + @"\LLMFit";
        var longLocal = @"C:\Users\" + new string('c', 120) + @"\" + new string('d', 120) + @"\AppData\Local";
        var data = DataFolder.Resolve(null, longExe, longLocal, canWrite: _ => false);
        Assert.Equal(DataFolderKind.PerUser, data.Kind);
        Assert.True(data.Path.Length > 260, $"Path length {data.Path.Length} was not over 260.");
        Assert.EndsWith(DataFolder.PerUserFolderName, data.Path);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(@"relative\Local")]
    public void MissingOrRelativeLocalAppData_WithReadOnlyExeFolder_SaysWhyItCannotStart(string? local)
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            DataFolder.Resolve(null, @"C:\Program Files\LLMFit", local, canWrite: _ => false));
        Assert.Equal("The app's folder is read-only and Windows gave no local app data folder. Start the app with --data-dir.", ex.Message);
    }

    [Fact]
    public void MissingLocalAppData_WithWritableExeFolder_StartsPortable()
    {
        var data = DataFolder.Resolve(null, @"C:\Apps\LLMFit", null, canWrite: _ => true);
        Assert.Equal(DataFolderKind.Portable, data.Kind);
        Assert.Equal(@"C:\Apps\LLMFit", data.Path);
    }

    [Fact]
    public void SettingsPathThatIsAFolder_LoadsDefaultsAndSaveFailsWithoutReplacingIt()
    {
        var folder = NewScratch("settings-folder");
        try
        {
            Directory.CreateDirectory(folder);
            var store = new JsonSettingsStore(folder);
            Assert.Null(store.Problem);
            Assert.Equal(AppSettings.Default, store.Current);

            store.Update(s => s with { Theme = ThemeChoice.Dark });
            Assert.Equal(ThemeChoice.Dark, store.Current.Theme);
            Assert.NotNull(store.Problem);
            Assert.Contains("could not be saved", store.Problem!, StringComparison.OrdinalIgnoreCase);
            Assert.True(Directory.Exists(folder));
            Assert.False(File.Exists(folder + ".tmp"));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }
}
