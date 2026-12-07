namespace LlmFitWindows.Core.Engine;

/// <summary>
/// Finds llmfit.exe. The app ships it at <c>&lt;app folder&gt;\engine\llmfit.exe</c>. The environment variable
/// <see cref="OverrideVariable"/> points somewhere else (the tests and the fake engine use it).
/// </summary>
public static class EngineLocator
{
    /// <summary>Set this to a full path of an llmfit.exe to use it instead of the bundled one.</summary>
    public const string OverrideVariable = "LLMFIT_WINDOWS_ENGINE";

    /// <summary>The engine folder name next to the app's exe.</summary>
    public const string EngineFolderName = "engine";

    /// <summary>The engine file name.</summary>
    public const string EngineFileName = "llmfit.exe";

    /// <summary>The path the app will run: the override variable when set, else the bundled engine.
    /// The file may not exist; <see cref="EngineProbe"/> checks that. Never throws: an override that is not a
    /// usable path (only quotes, bad characters) comes back as written, so the engine shows as missing with that
    /// text in the message.</summary>
    public static string Resolve(string? appFolder = null)
    {
        var fromEnv = Environment.GetEnvironmentVariable(OverrideVariable);
        if (!string.IsNullOrWhiteSpace(fromEnv)) return Normalise(fromEnv);
        return BundledPath(appFolder ?? AppContext.BaseDirectory);
    }

    /// <summary>A full path for <paramref name="path"/>, or the trimmed text itself when it is not a usable path.</summary>
    public static string Normalise(string path)
    {
        var p = path.Trim().Trim('"').Trim();
        if (p.Length == 0) return "";
        try
        {
            return Path.GetFullPath(p);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException
                                       or System.Security.SecurityException)
        {
            return p;
        }
    }

    /// <summary>Calls an engine path provider without letting it throw: a failing provider gives "" (missing).</summary>
    public static string SafeCall(Func<string> exePath)
    {
        try
        {
            return exePath() ?? "";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return "";
        }
    }

    /// <summary>True when <paramref name="path"/> names an existing file. Never throws.</summary>
    public static bool Exists(string? path) => !string.IsNullOrWhiteSpace(path) && File.Exists(path);

    /// <summary><c>&lt;appFolder&gt;\engine\llmfit.exe</c>.</summary>
    public static string BundledPath(string appFolder) => Path.Combine(appFolder, EngineFolderName, EngineFileName);
}
