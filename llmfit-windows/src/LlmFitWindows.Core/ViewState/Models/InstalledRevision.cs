namespace LlmFitWindows.Core.ViewState.Models;

/// <summary>
/// Which state of the models on disk the app has seen. It advances when a download in the app finishes, so the
/// "Installed" answers read before it (the Models table, picks, search hits and the set of installed names) are not
/// reused. Shared by every page for the whole run, like <see cref="CatalogueRevision"/>.
/// </summary>
public static class InstalledRevision
{
    private static int _value;

    public static int Current => Volatile.Read(ref _value);

    public static void Advance() => Interlocked.Increment(ref _value);
}
