using LlmFitWindows.Core.Settings;

namespace LlmFitWindows.Tests.Shell;

public sealed class StorePackageTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("store-package-").FullName;
    private string Local => Path.Combine(_root, "local");
    private string User => Path.Combine(_root, "user");
    private string Own => Path.Combine(User, "llmfit", "models");

    public void Dispose() => Directory.Delete(_root, true);

    private void MakeDefault() => Directory.CreateDirectory(Path.Combine(Local, "llmfit", "models"));

    [Fact]
    public void The_tests_do_not_run_from_a_package() => Assert.False(StorePackage.IsPackaged);

    [Fact]
    public void The_normal_app_keeps_llmfits_default()
    {
        Directory.CreateDirectory(Own);
        Assert.Null(StorePackage.ModelsFolder(false, null, Local, User));
    }

    [Fact]
    public void A_folder_the_user_chose_wins() => Assert.Null(StorePackage.ModelsFolder(true, @"D:\models", Local, User));

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void A_package_on_a_clean_pc_gets_a_folder_outside_AppData(string? chosen) =>
        Assert.Equal(Own, StorePackage.ModelsFolder(true, chosen, Local, User));

    [Fact]
    public void A_package_uses_llmfits_default_folder_that_is_already_there()
    {
        MakeDefault();
        Assert.Null(StorePackage.ModelsFolder(true, null, Local, User));
    }

    [Fact]
    public void A_package_keeps_its_own_folder_when_the_default_one_comes_later()
    {
        Directory.CreateDirectory(Own);
        MakeDefault();
        Assert.Equal(Own, StorePackage.ModelsFolder(true, null, Local, User));
    }
}
