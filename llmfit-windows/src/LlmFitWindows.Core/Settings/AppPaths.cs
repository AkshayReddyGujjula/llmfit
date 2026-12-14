namespace LlmFitWindows.Core.Settings;

/// <summary>The app's two folders. They are the same in a plain folder copy and differ in a one-file build, where the
/// app's files are unpacked into a hidden folder. Use these two names and nothing else, so they are never mixed up.</summary>
public static class AppPaths
{
    /// <summary>The folder of the exe the user started, which is the launcher's folder in the one-file app. Only for what
    /// belongs to the user: settings.json and logs\.</summary>
    public static string ExeFolder { get; } = LauncherLink.Home ??
        (Path.GetDirectoryName(Environment.ProcessPath) is { Length: > 0 } folder ? folder : AppContext.BaseDirectory);

    /// <summary>The folder of the app's own files: engine\, Assets\, licences.</summary>
    public static string Payload => AppContext.BaseDirectory;
}
