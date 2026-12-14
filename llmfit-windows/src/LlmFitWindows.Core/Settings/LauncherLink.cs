namespace LlmFitWindows.Core.Settings;

/// <summary>What the one-file launcher (src\Launcher) tells the app, and what the app tells it back. The launcher unpacks
/// the app to a hidden folder and starts it from there, so it passes the folder of the exe the user double-clicked; it
/// closes its loading window when the app says that its own window shows. Both come as environment variables. They are
/// taken once and then removed, so no program the app starts inherits them. Started any other way, nothing here does
/// anything.</summary>
public static class LauncherLink
{
    public const string HomeVariable = "APP_LAUNCHER_HOME";
    public const string ReadyVariable = "APP_LAUNCHER_READY";

    /// <summary>Tests only: a folder to use instead of %LOCALAPPDATA%. It does not switch off the single-instance check.</summary>
    public const string LocalAppDataVariable = "APP_LAUNCHER_TEST_LOCALAPPDATA";

    /// <summary>The file the launcher leaves in its unpack folder. Nothing of the user's may be kept in such a folder: it
    /// is deleted when a newer version has started.</summary>
    public const string UnpackedMarker = ".launcher-ready";

    private static readonly string? Event = Take(ReadyVariable);
    private static readonly string? LocalOverride = Take(LocalAppDataVariable);

    /// <summary>The folder of the exe the user double-clicked, or null when the app was started directly.</summary>
    public static string? Home { get; } = Usable(Take(HomeVariable));

    /// <summary>%LOCALAPPDATA%, the place for settings and logs when the user's folder cannot be written to.</summary>
    public static string LocalAppData =>
        Usable(LocalOverride) ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>The app's window shows: the loading window can go. Safe to call more than once.</summary>
    public static void WindowShown() => Set(Event);

    /// <summary>The app cannot start and shows its own message about it: the loading window can go, and the launcher must
    /// not count this as a good start.</summary>
    public static void StartFailed() => Set(Event is null ? null : Event + ".Failed");

    /// <summary>The folder when it is a full path that exists, else null.</summary>
    public static string? Usable(string? folder) =>
        !string.IsNullOrWhiteSpace(folder) && Path.IsPathFullyQualified(folder) && Directory.Exists(folder) ? folder : null;

    private static void Set(string? name)
    {
        if (name is null) return;
        try
        {
            if (!EventWaitHandle.TryOpenExisting(name, out var e)) return; // the launcher has gone
            using (e) e.Set();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
    }

    private static string? Take(string variable)
    {
        var value = Environment.GetEnvironmentVariable(variable);
        if (value is not null) Environment.SetEnvironmentVariable(variable, null);
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }
}
