using LlmFitWindows.Core.ViewState.GetModels;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.GetModels;

/// <summary>A reason stands once on the page, and not longer than it is true.</summary>
[Collection(ProcessCollection.Name)]
public sealed class StaleMessageTests
{
    [Fact]
    public async Task ChatRefused_SaysWhyOnce_AndNotBesideAServer()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { steps = new object[] { new { hang = true } }, exit = 0 });
        using var host = fake.Host();
        var session = new GetModelsSession(host, new TestNetwork(), new RecordingTerminal());
        await session.OpenChatAsync(new RunRequest { Model = "" });
        Assert.Equal(GetModelsSession.NoModelTyped, session.State.ServerNoticeText);
        Assert.Null(session.State.ChatLine);

        session.SetServerNotice("Port must be a whole number.");
        Assert.True(string.IsNullOrEmpty(session.State.ChatLine));

        await session.OpenChatAsync(new RunRequest { Model = "" });
        await Wait.Started(session.StartServerAsync(new RunRequest { Model = "a" }));
        Assert.Null(session.State.ServerNoticeText);
        Assert.True(string.IsNullOrEmpty(session.State.ChatLine));
        session.StopServer();
    }

    [Fact]
    public async Task ASecondClick_LeavesNoNoticeOverAGoodDownloadOrServer()
    {
        using var fake = new FakeEngine().Fixtures().Case("download/success").LineDelay(5);
        using var host = fake.Host();
        var session = new GetModelsSession(host, new TestNetwork(), new RecordingTerminal());
        await Wait.Started(session.StartDownloadAsync(new DownloadRequest { Model = "a/b" }));
        Assert.False((await session.StartDownloadAsync(new DownloadRequest { Model = "a/b" })).Started);
        Assert.False((await session.ListFilesAsync("a/b")).Started);
        await Wait.UntilAsync(() => session.State.Download.Phase == TaskPhase.Done);
        Assert.Null(session.State.DownloadNotice);

        fake.Scenario(new { steps = new object[] { new { hang = true } }, exit = 0 });
        await Wait.Started(session.StartServerAsync(new RunRequest { Model = "a" }));
        Assert.False((await session.StartServerAsync(new RunRequest { Model = "a" })).Started);
        Assert.False((await session.OpenChatAsync(new RunRequest { Model = "a" })).Opened);
        Assert.Null(session.State.ServerNotice);
        Assert.Null(session.State.Chat.Message);
        session.StopServer();
    }
}
