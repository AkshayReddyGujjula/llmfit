namespace LlmFitWindows.Core.ViewState.GetModels;

/// <summary>The part of the page a change brings into view.</summary>
public enum ResultPlace { None, Download, Files, RunSetup, RunButtons }

/// <summary>
/// Which part of the Get models page to scroll to when a download or the server starts or ends: once per change, so the
/// user's own scrolling is never fought. What ended before the page was opened is no change: <see cref="Opened"/>.
/// </summary>
public sealed class ResultScroll
{
    private string? _download;
    private string? _server;

    /// <summary>The page opens: what the state shows already moves nothing.</summary>
    public void Opened(GetModelsViewState s) => (_download, _server) = Keys(s);

    /// <summary>The place to show after this change. <paramref name="downloadDone"/>: a download of this visit is done.</summary>
    public ResultPlace Changed(GetModelsViewState s, out bool downloadDone)
    {
        var (download, server) = Keys(s);
        var place = ResultPlace.None;
        if (server is not null && server != _server) place = s.ShowRunSetup ? ResultPlace.RunSetup : ResultPlace.RunButtons;
        else if (download is not null && download != _download)
            place = s.Download.Phase == TaskPhase.Idle && s.Files.Phase != TaskPhase.Running ? ResultPlace.Files : ResultPlace.Download;
        downloadDone = s.Download.Phase == TaskPhase.Done && _download is { } last && !last.StartsWith("Done|", StringComparison.Ordinal);
        (_download, _server) = (download, server);
        return place;
    }

    private static (string? Download, string? Server) Keys(GetModelsViewState s) =>
        (s.Download.Phase == TaskPhase.Idle && s.Files.Phase == TaskPhase.Idle ? null : $"{s.Download.Phase}|{s.Files.Phase}",
         // Not while the name is looked up: it may end in a question at the Model file box.
         s.Server.Phase == ServerPhase.Idle || s.Server.FindingModel ? null : s.Server.Phase.ToString());
}
