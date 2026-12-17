using System.Text.Json;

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

    /// <summary>%LOCALAPPDATA%\Packages\&lt;package family name&gt;\LocalState, for the Microsoft Store package. Windows
    /// removes this folder together with the app.</summary>
    Package,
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

    /// <summary>The rule, in one place so it is easy to change: a given folder wins; else the Store package's own
    /// LocalState folder; else beside the exe when that folder can be written to; else
    /// %LOCALAPPDATA%\LlmFitWindows. <paramref name="canWrite"/> is passed in so tests need no read-only folder, and
    /// <paramref name="packageFamilyName"/> lets tests name a package family instead of asking Windows.</summary>
    public static DataFolder Resolve(string? given, string exeFolder, string? localAppData,
        Func<string, bool>? canWrite = null, string? packageFamilyName = null)
    {
        if (!string.IsNullOrWhiteSpace(given))
            return new DataFolder(System.IO.Path.GetFullPath(Environment.ExpandEnvironmentVariables(given.Trim())), DataFolderKind.Given);
        var defaultProbe = canWrite is null;
        canWrite ??= CanWriteTo;

        var family = (packageFamilyName ?? StorePackage.PackageFamilyName)?.Trim();
        if (!string.IsNullOrWhiteSpace(family)
            && !string.IsNullOrWhiteSpace(localAppData)
            && System.IO.Path.IsPathFullyQualified(localAppData))
        {
            var familyFolder = System.IO.Path.Combine(localAppData, "Packages", family);
            var packageFolder = System.IO.Path.Combine(familyFolder, "LocalState");
            if (defaultProbe && !Directory.Exists(packageFolder) && Directory.Exists(familyFolder))
            {
                try { Directory.CreateDirectory(packageFolder); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) { }
            }
            if (canWrite(packageFolder)) return new DataFolder(packageFolder, DataFolderKind.Package);
        }

        var exe = System.IO.Path.GetFullPath(exeFolder);
        if (!OpenedInsideZip(exe, System.IO.Path.GetTempPath()) && canWrite(exe) && !HasForeignSettingsFile(exe))
            return new DataFolder(exe, DataFolderKind.Portable);
        if (string.IsNullOrWhiteSpace(localAppData) || !System.IO.Path.IsPathFullyQualified(localAppData))
            throw new InvalidOperationException("The app's folder is read-only and Windows gave no local app data folder. Start the app with --data-dir.");
        return new DataFolder(System.IO.Path.Combine(localAppData, PerUserFolderName), DataFolderKind.PerUser);
    }

    /// <summary>True when <paramref name="folder"/> holds a settings.json that can be read as JSON but does not
    /// have both <c>version</c> and <c>theme</c>, which every file of ours has had since 1.0.0: clearly another
    /// program's file, so the folder is not ours to write in. A missing, damaged, empty, locked or unreadable file
    /// is not clearly foreign.</summary>
    private static bool HasForeignSettingsFile(string folder)
    {
        var path = System.IO.Path.Combine(folder, "settings.json");
        try
        {
            if (!File.Exists(path)) return false;
            var json = File.ReadAllText(path);
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            });
            return !(doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("version", out _)
                && doc.RootElement.TryGetProperty("theme", out _));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                                       or NotSupportedException or System.Security.SecurityException)
        {
            return false;
        }
    }

    /// <summary>True for the folder Windows makes under the temp folder when someone double-clicks the exe inside a zip
    /// ("Temp1_LLMFit.zip"), and those of 7-Zip and WinRAR. It may be deleted later, so settings are not kept there.</summary>
    public static bool OpenedInsideZip(string exeFolder, string tempFolder)
    {
        var start = -1;
        // Windows may give the temp folder with a short user name, so its usual place counts too.
        foreach (var temp in new[] { System.IO.Path.GetFullPath(tempFolder).TrimEnd('\\') + "\\", @"\AppData\Local\Temp\" })
        {
            var at = exeFolder.IndexOf(temp, StringComparison.OrdinalIgnoreCase);
            if (at >= 0) { start = at + temp.Length; break; }
        }
        return start >= 0 && exeFolder[start..].Split('\\').Any(part => part.Contains(".zip", StringComparison.OrdinalIgnoreCase)
            || part.StartsWith("7zO", StringComparison.Ordinal) || part.StartsWith("Rar$", StringComparison.Ordinal)); // 7-Zip, WinRAR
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
