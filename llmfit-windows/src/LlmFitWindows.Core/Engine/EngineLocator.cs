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
    /// The file may not exist; <see cref="EngineProbe"/> checks that.</summary>
    public static string Resolve(string? appFolder = null)
    {
        var fromEnv = Environment.GetEnvironmentVariable(OverrideVariable);
        if (!string.IsNullOrWhiteSpace(fromEnv)) return Path.GetFullPath(fromEnv.Trim().Trim('"'));
        return BundledPath(appFolder ?? AppContext.BaseDirectory);
    }

    /// <summary><c>&lt;appFolder&gt;\engine\llmfit.exe</c>.</summary>
    public static string BundledPath(string appFolder) => Path.Combine(appFolder, EngineFolderName, EngineFileName);
}
