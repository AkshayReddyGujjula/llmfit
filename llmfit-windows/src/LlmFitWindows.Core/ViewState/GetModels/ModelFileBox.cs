namespace LlmFitWindows.Core.ViewState.GetModels;

/// <summary>Who wrote the name in the Model file box.</summary>
public enum ModelNameFrom
{
    /// <summary>The app, from the model the page was opened for. There may be no file yet.</summary>
    Page,
    /// <summary>The app: the model just downloaded, or the only one in the models folder.</summary>
    Folder,
    /// <summary>The person: typed, picked from the list, or Run on a model's page.</summary>
    Person,
}

/// <summary>The Model file box. The app fills it when it is empty, and a finished download also replaces a name the app
/// wrote there itself. A name the person typed or picked is never replaced.</summary>
public sealed record ModelFileBox(string Text = "", ModelNameFrom From = ModelNameFrom.Page)
{
    /// <summary>The finished download the box has taken its name from. Only a later one replaces that name.</summary>
    public DownloadState? Taken { get; init; }

    public ModelFileBox Typed(string text) => this with { Text = text, From = ModelNameFrom.Person };

    /// <summary>The box after a look at the last download and the models folder. <paramref name="running"/>: a server or
    /// a chat starts or runs, so its name stays.</summary>
    public ModelFileBox Look(DownloadState download, IReadOnlyList<ModelFile> files, bool running)
    {
        if (Text.Length > 0 && (running || From == ModelNameFrom.Person)) return this;
        if (download is { Phase: TaskPhase.Done, RunTarget: { } file } && !ReferenceEquals(download, Taken))
            return new(file, ModelNameFrom.Folder) { Taken = download };
        return Text.Length > 0 ? this : this with { Text = files.Count == 1 ? files[0].Name : "", From = ModelNameFrom.Folder };
    }
}
