using LlmFitWindows.Core.Settings;

namespace LlmFitWindows.Tests.Shell;

/// <summary>The app's side of the one-file launcher. The whole path is tested with the real exe by
/// tools\test-launcher.ps1.</summary>
public sealed class LauncherLinkTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("launcher-link-").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public void Started_without_the_launcher_nothing_changes()
    {
        Assert.Null(LauncherLink.Home);
        Assert.Equal(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), LauncherLink.LocalAppData);
        LauncherLink.WindowShown(); // no launcher to tell: nothing happens
        LauncherLink.StartFailed();
        Assert.Equal(Path.GetDirectoryName(Environment.ProcessPath), AppPaths.ExeFolder);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("relative")]
    [InlineData(@"C:\this folder is not there 7f3a")]
    public void A_folder_that_cannot_be_used_is_ignored(string? folder) => Assert.Null(LauncherLink.Usable(folder));

    [Fact]
    public void A_drive_root_is_kept_whole()
    {
        var root = Path.GetPathRoot(Environment.SystemDirectory)!;
        Assert.Equal(root, LauncherLink.Usable(root));
        Assert.Equal(Path.Combine(root, "settings.json"), DataFolder.Resolve(null, root, _folder, _ => true).SettingsFile);
    }

    [Fact]
    public void Nothing_of_the_user_is_kept_in_the_launchers_unpack_folder()
    {
        Assert.Equal(DataFolderKind.Portable, DataFolder.Resolve(null, _folder, _folder).Kind);
        File.WriteAllText(Path.Combine(_folder, LauncherLink.UnpackedMarker), "");
        Assert.Equal(DataFolderKind.PerUser, DataFolder.Resolve(null, _folder, _folder).Kind);
    }
}
