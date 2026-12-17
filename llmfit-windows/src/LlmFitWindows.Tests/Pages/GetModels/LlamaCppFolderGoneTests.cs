using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.GetModels;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.GetModels;

/// <summary>llama.cpp is missing because the folder saved in Settings is gone: the page names that folder.</summary>
[Collection(ProcessCollection.Name)]
public sealed class LlamaCppFolderGoneTests
{
    [Fact]
    public async Task TheSetupNote_NamesTheSavedFolder()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { steps = new[] { new { @out = """{"system":{},"providers":{"llama.cpp":{"available":false}}}""" } }, exit = 0 });
        var folder = Path.Combine(fake.Dir, "usb-llama");
        using var host = fake.Host(() => new EngineDefaults { LlamaCppPath = folder }, llamaCppFolder: new LlamaCppFolder());
        var session = new GetModelsSession(host, new TestNetwork(), new RecordingTerminal());
        await session.RefreshRunToolsAsync(CancellationToken.None);
        Assert.True(session.State.ShowRunSetup);
        Assert.Equal(LlamaCppFolder.MissingMessage(folder), session.State.LlamaCppFolderProblem);

        Directory.CreateDirectory(folder); // the drive is back
        await Wait.UntilAsync(() => host.Defaults.LlamaCppPath is not null);
        await session.RefreshRunToolsAsync(CancellationToken.None);
        Assert.Null(session.State.LlamaCppFolderProblem);
    }
}
