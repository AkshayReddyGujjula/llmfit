using System.Text.Json;
using LlmFitWindows.Core.Settings;
using LlmFitWindows.Core.ViewState.Settings;

namespace LlmFitWindows.Tests.Pages.Settings;

/// <summary>The Microsoft Store package keeps its settings and logs in its own LocalState folder, and the Settings
/// page says where that is without the per-user fallback sentence.</summary>
public sealed class SettingsPackageFolderTests : IDisposable
{
    private const string Family = "LLMFitWindows.StoreTest_bktcaf2969mft";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "llmfit-package-folder-" + Guid.NewGuid().ToString("N")[..8]);
    private string Local => Path.Combine(_root, "localappdata");
    private string Exe => Path.Combine(_root, "exe");
    private string PackageFolder => Path.Combine(Local, "Packages", Family, "LocalState");

    public SettingsPackageFolderTests()
    {
        Directory.CreateDirectory(Path.Combine(Exe));
        Directory.CreateDirectory(PackageFolder);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public void Packaged_app_uses_its_package_local_state_folder_before_the_exe_folder()
    {
        Assert.Null(StorePackage.PackageFamilyName);

        var folder = DataFolder.Resolve(null, Exe, Local, canWrite: _ => true, packageFamilyName: Family);

        Assert.Equal(DataFolderKind.Package, folder.Kind);
        Assert.Equal(PackageFolder, folder.Path);
        Assert.Equal(Path.Combine(PackageFolder, "settings.json"), folder.SettingsFile);
        Assert.Equal(Path.Combine(PackageFolder, "logs"), folder.LogsFolder);
    }

    [Fact]
    public void Given_folder_still_wins_over_the_package_folder()
    {
        var given = Path.Combine(_root, "given");
        var folder = DataFolder.Resolve(given, Exe, Local, canWrite: _ => true, packageFamilyName: Family);
        Assert.Equal(DataFolderKind.Given, folder.Kind);
        Assert.Equal(given, folder.Path);
    }

    [Theory]
    [InlineData(true, DataFolderKind.Portable)]
    [InlineData(false, DataFolderKind.PerUser)]
    public void Package_folder_falls_back_to_todays_rule_when_it_cannot_be_used(bool exeWritable, DataFolderKind expected)
    {
        var folder = DataFolder.Resolve(null, Exe, Local,
            canWrite: path => path == PackageFolder ? false : exeWritable,
            packageFamilyName: Family);

        Assert.Equal(expected, folder.Kind);
        Assert.Equal(expected == DataFolderKind.Portable ? Exe : Path.Combine(Local, DataFolder.PerUserFolderName), folder.Path);
    }

    [Fact]
    public void Packaged_app_creates_local_state_when_the_family_folder_exists()
    {
        var local = Path.Combine(_root, "fresh-localappdata");
        var familyFolder = Path.Combine(local, "Packages", Family);
        var packageFolder = Path.Combine(familyFolder, "LocalState");
        Directory.CreateDirectory(familyFolder);
        Directory.CreateDirectory(Exe);
        File.WriteAllText(Path.Combine(Exe, LlmFitWindows.Core.Settings.LauncherLink.UnpackedMarker), "");
        Assert.False(Directory.Exists(packageFolder));

        var folder = DataFolder.Resolve(null, Exe, local, packageFamilyName: Family);

        Assert.Equal(DataFolderKind.Package, folder.Kind);
        Assert.Equal(packageFolder, folder.Path);
        Assert.True(Directory.Exists(packageFolder));
    }

    [Fact]
    public void No_package_family_keeps_the_existing_resolution()
    {
        var folder = DataFolder.Resolve(null, Exe, Local, canWrite: _ => true, packageFamilyName: "");
        Assert.Equal(DataFolderKind.Portable, folder.Kind);
        Assert.Equal(Exe, folder.Path);
    }

    [Fact]
    public void Settings_page_says_the_package_folder_is_removed_with_the_app()
    {
        var folder = new DataFolder(PackageFolder, DataFolderKind.Package);
        var store = new JsonSettingsStore(folder.SettingsFile);
        var state = SettingsViewStateBuilder.FromStores(folder, store);

        Assert.Equal(DataFolderKind.Package, state.StorageKind);
        Assert.Equal(SettingsViewState.PackageFallbackTitle, state.StorageFallbackTitle);
        Assert.Equal($"Settings are saved in {PackageFolder}. Windows removes this folder together with the app.",
            state.StorageFallbackNote);
        Assert.DoesNotContain("per-user", state.StorageFallbackTitle!, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("cannot stay beside", state.StorageFallbackNote!, StringComparison.OrdinalIgnoreCase);

        using var doc = JsonDocument.Parse($$"""
            {
              "storageKind": "Package",
              "storagePath": "{{PackageFolder.Replace("\\", "\\\\")}}"
            }
            """);
        var parsed = SettingsViewStateBuilder.FromStateData(doc.RootElement);
        Assert.Equal(DataFolderKind.Package, parsed.StorageKind);
        Assert.Equal(state.StorageFallbackTitle, parsed.StorageFallbackTitle);
        Assert.Equal(state.StorageFallbackNote, parsed.StorageFallbackNote);
    }

    [Fact]
    public void Settings_page_per_user_fallback_keeps_its_own_title_and_sentence()
    {
        var folder = new DataFolder(Path.Combine(Local, DataFolder.PerUserFolderName), DataFolderKind.PerUser);
        var store = new JsonSettingsStore(folder.SettingsFile);
        var state = SettingsViewStateBuilder.FromStores(folder, store);

        Assert.Equal(SettingsViewState.PerUserFallbackTitle, state.StorageFallbackTitle);
        Assert.Equal($"Settings cannot stay beside the app here. They are saved in {folder.Path}.", state.StorageFallbackNote);
    }

    [Fact]
    public void Settings_page_portable_folder_has_no_fallback_note()
    {
        var folder = new DataFolder(Exe, DataFolderKind.Portable);
        var store = new JsonSettingsStore(folder.SettingsFile);
        var state = SettingsViewStateBuilder.FromStores(folder, store);

        Assert.Null(state.StorageFallbackTitle);
        Assert.Null(state.StorageFallbackNote);
    }
}
