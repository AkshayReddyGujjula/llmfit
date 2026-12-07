using System.Text.Json.Serialization;
using LlmFitWindows.Core.Engine;

namespace LlmFitWindows.Core.Settings;

/// <summary>The app's light or dark look. <see cref="System"/> follows Windows.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ThemeChoice>))]
public enum ThemeChoice
{
    System,
    Light,
    Dark,
}

/// <summary>
/// Everything the app remembers in <c>settings.json</c>: the app's light/dark theme plus the llmfit options that
/// the Settings page manages (<c>--llama-cpp-path</c> and llmfit's environment variables). Blank or null means
/// unset (llmfit uses its own default or inherits the system environment). Unknown fields in the file are ignored,
/// so a newer file still loads.
/// </summary>
public sealed record AppSettings
{
    /// <summary>The settings file format. Raised only if a field changes meaning.</summary>
    public int Version { get; init; } = 1;

    public ThemeChoice Theme { get; init; } = ThemeChoice.System;

    /// <summary><c>--llama-cpp-path</c> and <c>LLAMA_CPP_PATH</c>.</summary>
    public string? LlamaCppPath { get; init; }

    /// <summary><c>LLAMA_SERVER_HOST</c>.</summary>
    public string? LlamaServerHost { get; init; }

    /// <summary><c>LLAMA_SERVER_PORT</c>.</summary>
    public string? LlamaServerPort { get; init; }

    /// <summary><c>LLMFIT_CUSTOM_MODELS</c>.</summary>
    public string? CustomModelsPath { get; init; }

    /// <summary><c>OLLAMA_HOST</c>.</summary>
    public string? OllamaHost { get; init; }

    /// <summary><c>LMSTUDIO_HOST</c>.</summary>
    public string? LmStudioHost { get; init; }

    /// <summary><c>LMSTUDIO_API_KEY</c>.</summary>
    public string? LmStudioApiKey { get; init; }

    /// <summary><c>DOCKER_MODEL_RUNNER_HOST</c>.</summary>
    public string? DockerModelRunnerHost { get; init; }

    /// <summary><c>VLLM_HOST</c>.</summary>
    public string? VllmHost { get; init; }

    /// <summary><c>VLLM_PORT</c>.</summary>
    public string? VllmPort { get; init; }

    /// <summary><c>MLX_LM_HOST</c>.</summary>
    public string? MlxLmHost { get; init; }

    /// <summary><c>RAMALAMA_HOST</c>.</summary>
    public string? RamaLamaHost { get; init; }

    /// <summary><c>FERRUM_HOST</c>.</summary>
    public string? FerrumHost { get; init; }

    public static AppSettings Default { get; } = new();

    /// <summary>
    /// Converts the saved llmfit options into <see cref="EngineDefaults"/> for <see cref="EngineHost"/>.
    /// Blank or null fields are omitted so llmfit inherits the process environment and uses its own defaults;
    /// non-empty values are passed to every child llmfit process.
    /// </summary>
    public EngineDefaults ToEngineDefaults()
    {
        var env = new Dictionary<string, string?>(StringComparer.Ordinal);
        AddIfSet(env, "LLAMA_CPP_PATH", LlamaCppPath);
        AddIfSet(env, "LLAMA_SERVER_HOST", LlamaServerHost);
        AddIfSet(env, "LLAMA_SERVER_PORT", LlamaServerPort);
        AddIfSet(env, "LLMFIT_CUSTOM_MODELS", CustomModelsPath);
        AddIfSet(env, "OLLAMA_HOST", OllamaHost);
        AddIfSet(env, "LMSTUDIO_HOST", LmStudioHost);
        AddIfSet(env, "LMSTUDIO_API_KEY", LmStudioApiKey);
        AddIfSet(env, "DOCKER_MODEL_RUNNER_HOST", DockerModelRunnerHost);
        AddIfSet(env, "VLLM_HOST", VllmHost);
        AddIfSet(env, "VLLM_PORT", VllmPort);
        AddIfSet(env, "MLX_LM_HOST", MlxLmHost);
        AddIfSet(env, "RAMALAMA_HOST", RamaLamaHost);
        AddIfSet(env, "FERRUM_HOST", FerrumHost);

        return new EngineDefaults
        {
            LlamaCppPath = string.IsNullOrWhiteSpace(LlamaCppPath) ? null : LlamaCppPath.Trim(),
            Environment = env.Count == 0 ? LlmFitInvocation.NoEnvironment : env,
        };
    }

    private static void AddIfSet(IDictionary<string, string?> map, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value) && EngineDefaults.IsAllowedVariable(name))
        {
            map[name] = value.Trim();
        }
    }
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true,
    ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJson : JsonSerializerContext;
