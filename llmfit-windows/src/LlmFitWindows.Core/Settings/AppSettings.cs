using System.Text.Json;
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
/// unset (llmfit uses its own default or inherits the system environment). The LM Studio API key is kept decrypted
/// only in memory and is always encrypted with Windows DPAPI (<c>lmStudioApiKeyProtected</c>) when written to disk.
/// Fields from a newer app version that this version does not know are kept in <see cref="ExtraFields"/> and
/// written back unchanged.
/// </summary>
public sealed record AppSettings
{
    /// <summary>The settings file format. Raised only if a field changes meaning.</summary>
    public int Version { get; init; } = 1;

    public ThemeChoice Theme { get; init; } = ThemeChoice.System;

    /// <summary>Blue and orange instead of green and red for the colours with a meaning. Off unless the user turns it on.</summary>
    public bool ColourBlindFriendly { get; init; }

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

    /// <summary><c>LMSTUDIO_API_KEY</c> (in-memory only; never written in plain text to settings.json).</summary>
    [JsonIgnore]
    public string? LmStudioApiKey { get; init; }

    /// <summary>DPAPI-encrypted base64 form of <see cref="LmStudioApiKey"/> persisted in settings.json.</summary>
    public string? LmStudioApiKeyProtected { get; init; }

    /// <summary>True when <c>settings.json</c> contained an encrypted LM Studio key that could not be decrypted on
    /// this PC or Windows account (for example from a portable USB copy). Not persisted.</summary>
    [JsonIgnore]
    public bool LmStudioApiKeyUnreadable { get; init; }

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

    /// <summary>Fields in <c>settings.json</c> from a newer app version that this version does not know.</summary>
    [JsonIgnore]
    public Dictionary<string, JsonElement>? ExtraFields { get; init; }

    public static AppSettings Default { get; } = new();

    /// <summary>
    /// The settings after a save from the LM Studio API key box. A typed key replaces the saved one. A blank box
    /// clears a key this PC can read. A blank box never clears a saved key that this PC or Windows user cannot read
    /// (one saved on another PC of a portable copy): it stays encrypted in settings.json, so it still works on the PC
    /// that saved it, until the user types a new key or uses Clear.
    /// </summary>
    public AppSettings WithLmStudioKeyFromBox(string? typed)
    {
        var key = string.IsNullOrWhiteSpace(typed) ? null : typed.Trim();
        if (key is null && LmStudioApiKeyUnreadable) return this;
        return this with
        {
            LmStudioApiKey = key,
            LmStudioApiKeyProtected = key is null ? null : LmStudioApiKeyProtected,
            LmStudioApiKeyUnreadable = false,
        };
    }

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

/// <summary>Read-only DTO for deserializing <c>settings.json</c>, including the legacy plain-text
/// <c>lmStudioApiKey</c> field so it can be migrated once to DPAPI and removed from disk.</summary>
internal sealed class SettingsFileReadDto
{
    public int Version { get; set; } = 1;
    public ThemeChoice Theme { get; set; } = ThemeChoice.System;
    /// <summary>Taken as it is, so a wrong value here cannot make the rest of the file unreadable: only <c>true</c> means on.</summary>
    public JsonElement? ColourBlindFriendly { get; set; }
    public string? LlamaCppPath { get; set; }
    public string? LlamaServerHost { get; set; }
    public string? LlamaServerPort { get; set; }
    public string? CustomModelsPath { get; set; }
    public string? OllamaHost { get; set; }
    public string? LmStudioHost { get; set; }
    public string? LmStudioApiKey { get; set; }
    public string? LmStudioApiKeyProtected { get; set; }
    public string? DockerModelRunnerHost { get; set; }
    public string? VllmHost { get; set; }
    public string? VllmPort { get; set; }
    public string? MlxLmHost { get; set; }
    public string? RamaLamaHost { get; set; }
    public string? FerrumHost { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtraFields { get; set; }
}

/// <summary>Write-only DTO for serializing <c>settings.json</c>. Deliberately omits any plain-text API key field.</summary>
internal sealed class SettingsFileWriteDto
{
    public int Version { get; set; } = 1;
    public ThemeChoice Theme { get; set; } = ThemeChoice.System;
    /// <summary><c>true</c>, or left out when off.</summary>
    public bool? ColourBlindFriendly { get; set; }
    public string? LlamaCppPath { get; set; }
    public string? LlamaServerHost { get; set; }
    public string? LlamaServerPort { get; set; }
    public string? CustomModelsPath { get; set; }
    public string? OllamaHost { get; set; }
    public string? LmStudioHost { get; set; }
    public string? LmStudioApiKeyProtected { get; set; }
    public string? DockerModelRunnerHost { get; set; }
    public string? VllmHost { get; set; }
    public string? VllmPort { get; set; }
    public string? MlxLmHost { get; set; }
    public string? RamaLamaHost { get; set; }
    public string? FerrumHost { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtraFields { get; set; }
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true,
    ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(SettingsFileReadDto))]
[JsonSerializable(typeof(SettingsFileWriteDto))]
internal sealed partial class SettingsJson : JsonSerializerContext;
