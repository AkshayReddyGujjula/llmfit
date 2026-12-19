using LlmFitWindows.Core.ViewState.GetModels;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.GetModels;

/// <summary>Save to folder reads a typed path as the other boxes do.</summary>
[Collection(ProcessCollection.Name)]
public sealed class SaveFolderTests
{
    [Fact]
    public async Task QuotesAndVariables_AreResolved_AndARelativePathIsRefused()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { log = fake.LogFile, steps = new object[] { new { @out = "  Saved to: D:\\m\\a.gguf\n" } }, exit = 0 });
        using var host = fake.Host();
        var session = new GetModelsSession(host, new TestNetwork(), new RecordingTerminal());

        var relative = await session.StartDownloadAsync(new DownloadRequest { Model = "a/b", OutputDir = "models" });
        Assert.False(relative.Started);
        Assert.Equal(@"Type the full path of the folder to save to, for example D:\models.", session.State.DownloadNotice);
        Assert.Empty(fake.LogLines());

        await Wait.Started(session.StartDownloadAsync(new DownloadRequest { Model = "a/b", OutputDir = " \"%SystemRoot%\\Temp\" " }));
        await Wait.UntilAsync(() => session.State.Download.Phase != TaskPhase.Running);
        Assert.Contains($"|--output-dir={Environment.GetEnvironmentVariable("SystemRoot")}\\Temp|", Assert.Single(fake.LogLines(), l => l.StartsWith("ARGS")));
    }
}
