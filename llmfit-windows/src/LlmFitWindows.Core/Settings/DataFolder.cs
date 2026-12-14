namespace LlmFitWindows.Core.Settings;

/// <summary>Why the data folder is where it is.</summary>
public enum DataFolderKind
{
    /// <summary>Beside the exe (the folder can be written to): the app is portable, for example on a USB stick.</summary>
    Portable,

    /// <summary>%LOCALAPPDATA%\LlmFitWindows, because the exe's folder cannot be written to.</summary>
    PerUser,

    /// <summary>Given on the command line (--data-dir) or by the LLMFITWINDOWS_DATA_DIR variable (tests and tools).</summary>
    Given,
}

/// <summary>The one folder the app writes to: settings.json and logs\. Nothing is written there until it is needed.</summary>
public sealed record DataFolder(string Path, DataFolderKind Kind)
{
    /// <summary>The environment variable that gives the data folder (tests and tool runs).</summary>
    public const string EnvironmentVariable = "LLMFITWINDOWS_DATA_DIR";

    /// <summary>The folder name under %LOCALAPPDATA% when the exe's folder cannot be written to.</summary>
    public const string PerUserFolderName = "LlmFitWindows";

    public string SettingsFile => System.IO.Path.Combine(Path, "settings.json");

    public string LogsFolder => System.IO.Path.Combine(Path, "logs");

    /// <summary>The rule, in one place so it is easy to change: a given folder wins; else beside the exe when that folder
    /// can be written to; else %LOCALAPPDATA%\LlmFitWindows. <paramref name="canWrite"/> is passed in so tests need no
    /// read-only folder.</summary>
    public static DataFolder Resolve(string? given, string exeFolder, string? localAppData, Func<string, bool>? canWrite = null)
    {
        if (!string.IsNullOrWhiteSpace(given))
            return new DataFolder(System.IO.Path.GetFullPath(Environment.ExpandEnvironmentVariables(given.Trim())), DataFolderKind.Given);
        canWrite ??= CanWriteTo;
        var exe = System.IO.Path.GetFullPath(exeFolder);
        if (canWrite(exe)) return new DataFolder(exe, DataFolderKind.Portable);
        if (string.IsNullOrWhiteSpace(localAppData) || !System.IO.Path.IsPathFullyQualified(localAppData))
            throw new InvalidOperationException("The app's folder is read-only and Windows gave no local app data folder. Start the app with --data-dir.");
        return new DataFolder(System.IO.Path.Combine(localAppData, PerUserFolderName), DataFolderKind.PerUser);
    }

    /// <summary>True when the user's files may be kept in <paramref name="folder"/>: a file can be created there, and it is
    /// not the launcher's unpack folder (someone started the unpacked app directly). The test file is deleted when closed, so
    /// nothing is left behind.</summary>
    public static bool CanWriteTo(string folder)
    {
        if (File.Exists(System.IO.Path.Combine(folder, LauncherLink.UnpackedMarker))) return false;
        try
        {
            var probe = System.IO.Path.Combine(folder, $".write-test-{Guid.NewGuid():N}.tmp");
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException
                                       or System.Security.SecurityException or ArgumentException)
        {
            return false;
        }
    }
}
