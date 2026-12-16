using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.GetModels;

namespace LlmFitWindows.Core.ViewState.Settings;

/// <summary>
/// The single place in Settings that handles the llama.cpp binaries folder (<c>--llama-cpp-path</c> and
/// <c>LLAMA_CPP_PATH</c>). Delegates command-line flag generation to <see cref="LlamaCppLocation"/> so a
/// bundled llama.cpp later requires changing only one place.
/// </summary>
public static class LlamaCppSetting
{
    public const string FieldName = nameof(EngineOptions.LlamaCppPath);

    /// <summary>Validates a candidate llama.cpp folder path before saving. Blank clears the setting.</summary>
    public static ValidationOutcome Validate(string? rawPath, Func<string, bool>? directoryExists = null)
    {
        var path = ModelFiles.CleanPath(rawPath);
        if (path.Length == 0)
        {
            return ValidationOutcome.Ok(null);
        }
        if (!Path.IsPathFullyQualified(path))
        {
            return ValidationOutcome.Fail(@"Type the full path of the folder, for example C:\llama.cpp.");
        }

        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return ValidationOutcome.Fail($"The path \"{path}\" is not a valid Windows folder path.");
        }

        var check = directoryExists ?? Directory.Exists;
        if (!check(full))
        {
            return ValidationOutcome.Fail(
                $"Folder not found: {full}. Enter an existing directory containing llama.cpp binaries, or leave blank to use PATH.");
        }

        return ValidationOutcome.Ok(full);
    }

    /// <summary>Merges the configured llama.cpp folder into <see cref="GlobalOptions"/> without overwriting an
    /// explicit per-call override.</summary>
    public static GlobalOptions ApplyTo(GlobalOptions? existing, string? configuredPath)
    {
        var baseOptions = existing ?? GlobalOptions.None;
        if (!string.IsNullOrWhiteSpace(baseOptions.LlamaCppPath)) return baseOptions;
        if (string.IsNullOrWhiteSpace(configuredPath)) return baseOptions;
        return baseOptions with { LlamaCppPath = configuredPath.Trim() };
    }

    /// <summary>Returns the exact CLI arguments produced for <paramref name="configuredPath"/> via
    /// <see cref="LlamaCppLocation.ArgsFor"/>.</summary>
    public static IReadOnlyList<string> ToArgs(string? configuredPath) => LlamaCppLocation.ArgsFor(configuredPath);

    /// <summary>Applies <c>LLAMA_CPP_PATH</c> to the child environment map when set.</summary>
    public static void ApplyToEnvironment(IDictionary<string, string> env, string? configuredPath)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            env[EngineOptionMetadata.EnvLlamaCppPath] = configuredPath.Trim();
        }
    }
}
