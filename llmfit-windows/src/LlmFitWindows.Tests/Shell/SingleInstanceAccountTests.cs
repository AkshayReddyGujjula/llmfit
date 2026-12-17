using System.Diagnostics;
using System.Security.Principal;
using LlmFitWindows.App;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Shell;

/// <summary>The single-instance mutex and pipe name use the account SID, not the short user name two accounts can share.</summary>
[Collection(ProcessCollection.Name)]
public sealed class SingleInstanceAccountTests
{
    [Fact]
    public void Single_instance_scope_uses_the_account_sid_instead_of_the_short_user_name()
    {
        var key = "LlmFitWindowsTest-" + Guid.NewGuid().ToString("N")[..12];
        var session = Process.GetCurrentProcess().SessionId;
        var sid = WindowsIdentity.GetCurrent().User!.Value;
        Assert.NotEqual(Environment.UserName, sid);

        using var claimed = SingleInstance.Claim(key);
        Assert.True(claimed.IsFirst);

        using var bySid = new Mutex(false, $@"Local\{key}.{sid}.{session}.Instance", out var sidCreatedNew);
        Assert.False(sidCreatedNew);
        using var byShortName = new Mutex(false, $@"Local\{key}.{Environment.UserName}.{session}.Instance", out var shortNameCreatedNew);
        Assert.True(shortNameCreatedNew);
    }
}
