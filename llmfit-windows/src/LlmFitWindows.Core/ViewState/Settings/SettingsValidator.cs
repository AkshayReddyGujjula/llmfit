using System.Globalization;
using LlmFitWindows.Core.ViewState.GetModels;

namespace LlmFitWindows.Core.ViewState.Settings;

/// <summary>Result of validating a single Settings input.</summary>
public sealed record ValidationOutcome(bool IsValid, string? NormalizedValue, string? Error)
{
    public static ValidationOutcome Ok(string? value) => new(true, value, null);
    public static ValidationOutcome Fail(string error) => new(false, null, error);
}

/// <summary>Result of validating a complete <see cref="EngineOptions"/> draft.</summary>
public sealed record EngineOptionsValidation(EngineOptions Normalized, IReadOnlyDictionary<string, string> Errors)
{
    public bool IsValid => Errors.Count == 0;
}

/// <summary>
/// Validates Settings inputs before saving. Matches llmfit's own directory, file, port and URL parsing rules
/// (providers.rs, models.rs, bench.rs). Blank values always clear an option.
/// </summary>
public static class SettingsValidator
{
    public static ValidationOutcome ValidateCustomModelsFile(string? rawPath, Func<string, bool>? fileExists = null)
    {
        var path = ModelFiles.CleanPath(rawPath);
        if (path.Length == 0) return ValidationOutcome.Ok(null);
        if (!Path.IsPathFullyQualified(path)) return ValidationOutcome.Fail(@"Type the full path of the file, for example C:\models.json.");

        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return ValidationOutcome.Fail($"The path \"{path}\" is not a valid Windows file path.");
        }

        var check = fileExists ?? File.Exists;
        if (!check(full))
        {
            return ValidationOutcome.Fail(
                $"File not found: {full}. Pick an existing custom models JSON file, or leave blank for llmfit's default.");
        }
        return ValidationOutcome.Ok(full);
    }

    public static ValidationOutcome ValidatePort(string? rawPort, string envName)
    {
        if (string.IsNullOrWhiteSpace(rawPort)) return ValidationOutcome.Ok(null);
        var trimmed = rawPort.Trim();
        if (!int.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out var port) || port is < 1 or > 65535)
        {
            return ValidationOutcome.Fail($"{envName} must be a port number between 1 and 65535.");
        }
        return ValidationOutcome.Ok(port.ToString(CultureInfo.InvariantCulture));
    }

    public static ValidationOutcome ValidateEndpoint(string? rawValue, string envName, bool requireScheme)
    {
        if (string.IsNullOrWhiteSpace(rawValue)) return ValidationOutcome.Ok(null);
        var trimmed = rawValue.Trim();

        if (trimmed.Any(char.IsWhiteSpace))
        {
            return ValidationOutcome.Fail($"{envName} cannot contain spaces.");
        }

        if (requireScheme)
        {
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
                || string.IsNullOrWhiteSpace(uri.Host))
            {
                return ValidationOutcome.Fail($"{envName} must start with http:// or https:// followed by a host.");
            }
            return ValidationOutcome.Ok(trimmed);
        }

        // Matches llmfit's normalize_*_host: accepts http(s)://host[:port] or host[:port], rejects other schemes.
        var candidate = trimmed.Contains("://", StringComparison.Ordinal) ? trimmed : "http://" + trimmed;
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var parsed)
            || (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps)
            || string.IsNullOrWhiteSpace(parsed.Host))
        {
            return ValidationOutcome.Fail($"Could not parse {envName}. Expected host:port or http(s)://host:port.");
        }
        return ValidationOutcome.Ok(trimmed);
    }

    public static EngineOptionsValidation ValidateAll(
        EngineOptions draft,
        Func<string, bool>? directoryExists = null,
        Func<string, bool>? fileExists = null)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);

        string? Check(string field, ValidationOutcome outcome)
        {
            if (!outcome.IsValid && outcome.Error is not null)
            {
                errors[field] = outcome.Error;
            }
            return outcome.NormalizedValue;
        }

        var normalized = new EngineOptions
        {
            Version = draft.Version,
            LlamaCppPath = Check(nameof(EngineOptions.LlamaCppPath), LlamaCppSetting.Validate(draft.LlamaCppPath, directoryExists)),
            LlamaServerHost = Check(nameof(EngineOptions.LlamaServerHost), ValidateEndpoint(draft.LlamaServerHost, EngineOptionMetadata.EnvLlamaServerHost, requireScheme: true)),
            LlamaServerPort = Check(nameof(EngineOptions.LlamaServerPort), ValidatePort(draft.LlamaServerPort, EngineOptionMetadata.EnvLlamaServerPort)),
            CustomModelsPath = Check(nameof(EngineOptions.CustomModelsPath), ValidateCustomModelsFile(draft.CustomModelsPath, fileExists)),
            OllamaHost = Check(nameof(EngineOptions.OllamaHost), ValidateEndpoint(draft.OllamaHost, EngineOptionMetadata.EnvOllamaHost, requireScheme: false)),
            LmStudioHost = Check(nameof(EngineOptions.LmStudioHost), ValidateEndpoint(draft.LmStudioHost, EngineOptionMetadata.EnvLmStudioHost, requireScheme: false)),
            LmStudioApiKey = string.IsNullOrWhiteSpace(draft.LmStudioApiKey) ? null : draft.LmStudioApiKey.Trim(),
            DockerModelRunnerHost = Check(nameof(EngineOptions.DockerModelRunnerHost), ValidateEndpoint(draft.DockerModelRunnerHost, EngineOptionMetadata.EnvDockerModelRunnerHost, requireScheme: false)),
            VllmHost = Check(nameof(EngineOptions.VllmHost), ValidateEndpoint(draft.VllmHost, EngineOptionMetadata.EnvVllmHost, requireScheme: false)),
            VllmPort = Check(nameof(EngineOptions.VllmPort), ValidatePort(draft.VllmPort, EngineOptionMetadata.EnvVllmPort)),
            MlxLmHost = Check(nameof(EngineOptions.MlxLmHost), ValidateEndpoint(draft.MlxLmHost, EngineOptionMetadata.EnvMlxLmHost, requireScheme: true)),
            RamaLamaHost = Check(nameof(EngineOptions.RamaLamaHost), ValidateEndpoint(draft.RamaLamaHost, EngineOptionMetadata.EnvRamaLamaHost, requireScheme: false)),
            FerrumHost = Check(nameof(EngineOptions.FerrumHost), ValidateEndpoint(draft.FerrumHost, EngineOptionMetadata.EnvFerrumHost, requireScheme: true)),
        };

        return new EngineOptionsValidation(normalized, errors);
    }
}
