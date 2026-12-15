using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.GetModels;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Engine;

/// <summary>Programs installed after the app's opener started (llama.cpp, opened from a browser) are still found:
/// every llmfit start and the chat terminal get the PATH Windows has now, with the llama.cpp folder first.</summary>
[Collection(ProcessCollection.Name)]
public sealed class ChildPathTests
{
    private const string Folder = @"C:\tools\llama cpp";

    private static EngineDefaults SettingsWithFolder() =>
        new LlmFitWindows.Core.Settings.AppSettings { LlamaCppPath = Folder }.ToEngineDefaults();

    private static string[] Split(string? path) => (path ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Runs <paramref name="test"/> while the app has an old PATH, as when a browser opened it.</summary>
    private static async Task WithOldPath(Func<Task> test)
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        Environment.SetEnvironmentVariable("PATH", @"C:\old one;C:\Windows\system32");
        try { await test(); }
        finally { Environment.SetEnvironmentVariable("PATH", path); }
    }

    private static void IsTodaysPath(string[] folders)
    {
        Assert.Equal([Folder, @"C:\old one", @"C:\Windows\system32"], folders.Take(3));
        foreach (var target in new[] { EnvironmentVariableTarget.Machine, EnvironmentVariableTarget.User })
            foreach (var folder in Split(Environment.GetEnvironmentVariable("PATH", target)))
                Assert.Contains(folder.Trim('"').TrimEnd('\\'), folders.Select(f => f.Trim('"').TrimEnd('\\')), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public Task EveryLlmfitStart_GetsTodaysPath_WithTheSettingsFolderFirst() => WithOldPath(async () =>
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { log = fake.LogFile, log_env = new[] { "PATH" }, steps = Array.Empty<object>(), exit = 0 });
        using var host = fake.Host(SettingsWithFolder);

        await host.Client.SystemAsync();
        Assert.True(host.Long.TryStart(LlmFitCommands.Run(new RunOptions { Model = "a", Server = true }), out var run, out var why), why);
        await run!.Completion;

        var paths = fake.LogLines().Where(l => l.StartsWith("ENV PATH=", StringComparison.Ordinal)).Select(l => l["ENV PATH=".Length..]).ToList();
        Assert.Equal(2, paths.Count);
        Assert.All(paths, p => IsTodaysPath(Split(p)));
    });

    [Fact]
    public void TheLlamaCppFolderIsFirst_AndEveryFolderIsThereOnce()
    {
        var env = new Dictionary<string, string?>
        {
            ["LLAMA_CPP_PATH"] = @"C:\llama",
            ["PATH"] = @"C:\a;;C:\B\; ;""C:\c d"";C:\LLAMA\",
        };
        ChildPath.Set(env, (_, t) => t == EnvironmentVariableTarget.Machine ? @"c:\A\;C:\machine" : @"C:\b;C:\c d;C:\user;C:\machine");
        Assert.Equal(@"C:\llama;C:\a;C:\B\;""C:\c d"";C:\machine;C:\user", env["PATH"]);
    }

    [Fact]
    public void WithNoFolderAndNoPathFromWindows_TheAppsOwnPathStays()
    {
        var env = new Dictionary<string, string?> { ["PATH"] = @"C:\a;C:\b" };
        ChildPath.Set(env, (_, _) => null);
        Assert.Equal(@"C:\a;C:\b", env["PATH"]);
    }

    /// <summary>Set in Windows while the app was open, as llmfit's hint on This PC says.</summary>
    [Fact]
    public void LlamaCppPathSetInWindowsMeanwhile_IsFirst()
    {
        var env = new Dictionary<string, string?> { ["PATH"] = @"C:\a" };
        ChildPath.Set(env, (name, t) => name == "LLAMA_CPP_PATH" && t == EnvironmentVariableTarget.User ? @"C:\llama" : null);
        Assert.Equal(@"C:\llama;C:\a", env["PATH"]);
    }

    [Fact]
    public Task TheChatTerminal_GetsTheSamePath() => WithOldPath(() =>
    {
        var start = ChatTerminal.Build(FakeEngine.Exe, SettingsWithFolder(), new RunRequest { Model = "a" }, null, out var why);
        Assert.True(start is not null, why);
        IsTodaysPath(Split(start!.Environment["PATH"]));
        return Task.CompletedTask;
    });
}
