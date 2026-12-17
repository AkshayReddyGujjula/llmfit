using LlmFitWindows.App;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Shell;

/// <summary>A packaged and an unpackaged copy never share the single-instance lock, while each still has one copy.</summary>
[Collection(ProcessCollection.Name)]
public sealed class SingleInstancePackageTests
{
    [Fact]
    public void Packaged_and_unpackaged_copies_have_separate_single_instance_scopes()
    {
        var key = "LlmFitWindowsTest-" + Guid.NewGuid().ToString("N")[..12];
        using var portableFirst = SingleInstance.Claim(key, packaged: false);
        Assert.True(portableFirst.IsFirst);
        using var portableSecond = SingleInstance.Claim(key, packaged: false);
        Assert.False(portableSecond.IsFirst);

        using var storeFirst = SingleInstance.Claim(key, packaged: true);
        Assert.True(storeFirst.IsFirst);
        using var storeSecond = SingleInstance.Claim(key, packaged: true);
        Assert.False(storeSecond.IsFirst);
    }
}
