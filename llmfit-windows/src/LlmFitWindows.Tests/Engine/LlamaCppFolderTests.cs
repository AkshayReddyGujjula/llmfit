using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.Settings;
using LlmFitWindows.Tests.Pages.GetModels;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Engine;

/// <summary>A saved llama.cpp folder that is gone must not stop This PC and Models: llmfit ends with an error when it gets
/// one, for every command.</summary>
[Collection(ProcessCollection.Name)]
public sealed class LlamaCppFolderTests
{
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(30);

    private static FakeEngine Logging()
    {
        var fake = new FakeEngine();
        fake.Scenario(new
        {
            log = fake.LogFile,
            log_env = new[] { "LLAMA_CPP_PATH", "PATH" },
            steps = new object[] { new { out_file = Path.Combine(TestPaths.RealFixtures, "system.json") } },
            exit = 0,
        });
        return fake;
    }

    private static EngineDefaults Settings(string folder) =>
        new AppSettings { LlamaCppPath = folder, VllmPort = "9000" }.ToEngineDefaults();

    private static bool Names(string[] lines, string folder) => lines.Any(l => l.Contains(folder, StringComparison.OrdinalIgnoreCase));

    [Fact]
    public async Task AFolderThatIsGone_IsNotPassed_AndIsUsedAgainWhenItIsBack()
    {
        var folder = Path.Combine(TestPaths.Scratch, "usb llama " + Guid.NewGuid().ToString("N"));
        using var fake = Logging();
        using var host = fake.Host(() => Settings(folder), llamaCppFolder: new LlamaCppFolder());

        var gone = await host.Client.SystemAsync();
        Assert.True(gone.IsOk, gone.Message);
        Assert.False(Names(fake.LogLines(), folder), "llmfit got a folder that is not there.");
        Assert.Null(host.Defaults.LlamaCppPath);
        Assert.Equal("9000", host.Defaults.Environment["VLLM_PORT"]);
        Assert.Equal($"The saved llama.cpp folder is not there right now: {folder}. The app uses it again as soon as it is back.",
            await host.LlamaCppFolderProblemAsync());

        Directory.CreateDirectory(folder);
        try
        {
            Assert.Null(await host.LlamaCppFolderProblemAsync()); // asks again at once
            Assert.Equal(folder, host.Defaults.LlamaCppPath);
            await host.Client.SystemAsync();
            var lines = fake.LogLines();
            Assert.Contains(lines, l => l.StartsWith("ARGS ", StringComparison.Ordinal) && l.Contains("--llama-cpp-path=" + folder, StringComparison.Ordinal));
            Assert.Contains("ENV LLAMA_CPP_PATH=" + folder, lines);
        }
        finally { Directory.Delete(folder); }
    }

    /// <summary>A switched-off network drive: the window never waits for it, and the calls wait for it once.</summary>
    [Fact]
    public async Task AFolderThatDoesNotAnswer_CostsOneWait_AndItsLateAnswerCounts()
    {
        const string folder = @"\\switched-off\llama";
        using var gate = new FolderGate();
        using var fake = Logging();
        using var host = fake.Host(() => Settings(folder),
            llamaCppFolder: new LlamaCppFolder(_ => { gate.Ask(); return true; }, TimeSpan.FromSeconds(1)));

        Assert.True((await Soon.AnswersAsync(() => host.Client.SystemAsync())).IsOk);
        Assert.False(Names(fake.LogLines(), "switched-off"));
        Assert.Contains(folder, await host.LlamaCppFolderProblemAsync());
        for (var i = 0; i < 50; i++) Assert.Null(host.Defaults.LlamaCppPath);
        Assert.Equal(1, gate.Asked); // one look hangs, no second one is started

        gate.Open();
        await Wait.UntilAsync(() => host.Defaults.LlamaCppPath == folder);
    }

    /// <summary>A sleeping drive: the first call waits for the answer instead of going on without the folder.</summary>
    [Fact]
    public async Task ASlowFolder_IsWaitedFor_ButNotOnTheWindowsThread()
    {
        const string folder = @"E:\llama";
        using var gate = new FolderGate();
        using var fake = Logging();
        using var host = fake.Host(() => Settings(folder), llamaCppFolder: new LlamaCppFolder(_ => { gate.Ask(); return true; }, Long));

        var call = await Soon.ReturnsAsync(() => host.Client.SystemAsync());
        await Wait.UntilAsync(() => gate.Asked == 1);
        Assert.Empty(fake.LogLines());
        gate.Open();
        Assert.True((await call).IsOk);
        Assert.True(Names(fake.LogLines(), "--llama-cpp-path=" + folder));
    }

    [Fact]
    public async Task ALongTask_WaitsForASlowFolderToo_AndCancelEndsTheWait()
    {
        const string folder = @"E:\llama";
        using var gate = new FolderGate();
        using var fake = Logging();
        using var host = fake.Host(() => Settings(folder), llamaCppFolder: new LlamaCppFolder(_ => { gate.Ask(); return true; }, Long));

        using var cts = new CancellationTokenSource();
        var cancelled = await Soon.ReturnsAsync(() => host.Long.TryStartAsync(LlmFitCommands.Update(), ct: cts.Token));
        var call = await Soon.ReturnsAsync(() => host.Long.TryStartAsync(LlmFitCommands.Update()));
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Empty(fake.LogLines());

        gate.Open();
        var start = await call;
        Assert.True(start.Started, start.Reason);
        await start.Command!.Completion;
        Assert.True(Names(fake.LogLines(), "--llama-cpp-path=" + folder));
    }

    [Fact]
    public async Task WithoutASavedFolder_NothingIsAsked()
    {
        var asked = 0;
        using var fake = Logging();
        using var host = fake.Host(() => new AppSettings().ToEngineDefaults(),
            llamaCppFolder: new LlamaCppFolder(_ => { asked++; return false; }, Long));
        Assert.True((await host.Client.SystemAsync()).IsOk);
        Assert.Null(await host.LlamaCppFolderProblemAsync());
        Assert.Equal(0, asked);
    }
}
