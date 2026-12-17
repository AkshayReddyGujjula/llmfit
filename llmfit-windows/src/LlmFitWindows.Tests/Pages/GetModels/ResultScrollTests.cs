using LlmFitWindows.Core.ViewState.GetModels;

namespace LlmFitWindows.Tests.Pages.GetModels;

/// <summary>When Get models scrolls by itself: for news while it is open, not for what ended before it was opened.</summary>
public sealed class ResultScrollTests
{
    private static GetModelsViewState With(TaskPhase download = TaskPhase.Idle, TaskPhase files = TaskPhase.Idle,
        ServerPhase server = ServerPhase.Idle) => new()
    {
        Download = new DownloadState { Phase = download },
        Files = new FileListState { Phase = files },
        Server = new ServerState { Phase = server },
    };

    [Fact]
    public void AnEarlierResult_DoesNotMoveThePageWhenItOpensAgain()
    {
        foreach (var old in new[] { With(download: TaskPhase.Done), With(files: TaskPhase.Done), With(server: ServerPhase.Stopped) })
        {
            var scroll = new ResultScroll();
            scroll.Opened(old);
            Assert.Equal(ResultPlace.None, scroll.Changed(old, out var done));
            Assert.False(done);
        }
    }

    [Fact]
    public void AChangeWhileThePageIsOpen_IsBroughtIntoViewOnce()
    {
        var scroll = new ResultScroll();
        scroll.Opened(With(server: ServerPhase.Stopped));
        var running = With(download: TaskPhase.Running, server: ServerPhase.Stopped);
        Assert.Equal(ResultPlace.Download, scroll.Changed(running, out _));
        Assert.Equal(ResultPlace.None, scroll.Changed(running, out _));
        Assert.Equal(ResultPlace.Download, scroll.Changed(With(download: TaskPhase.Done, server: ServerPhase.Stopped), out var done));
        Assert.True(done);
        Assert.Equal(ResultPlace.RunButtons, scroll.Changed(With(download: TaskPhase.Done, server: ServerPhase.Starting), out _));
    }
}
