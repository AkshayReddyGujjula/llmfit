using LlmFitWindows.Core.ViewState.GetModels;
using LlmFitWindows.Core.ViewState.Models;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.GetModels;

/// <summary>A finished download tells the other pages that what is installed has changed.</summary>
[Collection(ProcessCollection.Name)]
public sealed class DownloadIsNewsTests
{
    [Theory]
    [InlineData("download/success", TaskPhase.Done)]
    [InlineData("download/truncated", TaskPhase.Failed)]
    public async Task OnlyAFinishedDownload_AdvancesWhatIsInstalled(string caseId, TaskPhase end)
    {
        using var fake = new FakeEngine().Fixtures().Case(caseId).LineDelay(1);
        using var host = fake.Host();
        var session = new GetModelsSession(host, new TestNetwork(), new RecordingTerminal());
        var before = InstalledRevision.Current;
        int? whenShown = null;
        session.Changed += () => { if (session.State.Download.Phase == end) whenShown ??= InstalledRevision.Current; };
        await Wait.Started(session.StartDownloadAsync(new DownloadRequest { Model = "a/b" }));
        await Wait.UntilAsync(() => whenShown is not null);
        Assert.Equal(end == TaskPhase.Done ? before + 1 : before, whenShown);
    }
}
