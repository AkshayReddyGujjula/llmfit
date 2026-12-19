namespace LlmFitWindows.Core.ViewState.Models;

/// <summary>
/// Which state of the models on disk the app has seen. It advances when a download in the app finishes, so the
/// "Installed" answers read before it (the Models table, the picks and <see cref="InstalledNames"/>) are asked again.
/// Shared by every page for the whole run, like <see cref="CatalogueRevision"/>.
/// </summary>
public static class InstalledRevision
{
    private static int _value;

    public static int Current => Volatile.Read(ref _value);

    /// <summary>Raised after <see cref="Advance"/>, on its thread.</summary>
    public static event Action? Changed;

    public static void Advance()
    {
        Interlocked.Increment(ref _value);
        Changed?.Invoke();
    }
}
