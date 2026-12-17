using System.Collections.Concurrent;
using System.Diagnostics;
using LlmFitWindows.Core.Engine;

namespace LlmFitWindows.Tests.Engine;

/// <summary>A folder on PATH whose server gives no answer does not hold up every llmfit call.</summary>
public sealed class NetworkFoldersTests
{
    private readonly ConcurrentQueue<string> _asked = new();

    private NetworkFolders Folders(Func<string, bool> exists, TimeSpan? patience = null) =>
        new(NetworkFolders.IsOnNetwork, folder => { _asked.Enqueue(folder); return exists(folder); }, patience ?? TimeSpan.FromMilliseconds(400), TimeSpan.FromMinutes(1));

    [Fact]
    public void WithoutANetworkFolder_NothingIsAskedAndNothingChanges()
    {
        const string path = @"C:\Windows\system32;""C:\a;b"";;C:\Windows;\\?\C:\tools";
        Assert.Same(path, Folders(_ => throw new InvalidOperationException("asked")).WithoutSilent(path));
        Assert.Empty(_asked);
    }

    [Fact]
    public void ASilentServerIsLeftOut_TheOthersStayInTheirOrder()
    {
        using var never = new ManualResetEventSlim();
        try
        {
<<<<<<< HEAD
            var folders = Folders(folder => { if (folder.Contains("silent")) never.Wait(); return folder.Contains("good"); }, TimeSpan.FromSeconds(2));
=======
            var folders = Folders(folder => { if (folder.Contains("silent")) never.Wait(); return folder.Contains("good"); }, TimeSpan.FromSeconds(5));
>>>>>>> fix/proxy-of-windows
            const string path = @"C:\a;\\silent\one;\\good\tools;""\\silent\t;wo"";\\answers\not-there;C:\b";

            Assert.Equal(@"C:\a;\\good\tools;\\answers\not-there;C:\b", folders.WithoutSilent(path));

            // The answers count for a while: no second question and no second wait.
            var again = Stopwatch.StartNew();
            Assert.Equal(@"C:\a;\\good\tools;\\answers\not-there;C:\b", folders.WithoutSilent(path));
<<<<<<< HEAD
            Assert.True(again.ElapsedMilliseconds < 1500, $"waited again: {again.ElapsedMilliseconds} ms");
=======
            Assert.True(again.ElapsedMilliseconds < 4000, $"waited again: {again.ElapsedMilliseconds} ms");
>>>>>>> fix/proxy-of-windows
            Assert.Equal(4, _asked.Count);
        }
        finally { never.Set(); }
    }

    [Fact]
    public void AServerThatWasOnlySlowTheFirstTimeIsAskedAgain()
    {
        using var awake = new ManualResetEventSlim();
        using var answered = new ManualResetEventSlim();
        var folders = Folders(_ => { awake.Wait(); answered.Set(); return true; });
        Assert.Equal(@"C:\a", folders.WithoutSilent(@"C:\a;\\sleepy\tools"));
        awake.Set();
        Assert.True(answered.Wait(TimeSpan.FromSeconds(10)));
        Assert.True(SpinWait.SpinUntil(() => folders.WithoutSilent(@"C:\a;\\sleepy\tools") == @"C:\a;\\sleepy\tools", TimeSpan.FromSeconds(10)));
    }
}
