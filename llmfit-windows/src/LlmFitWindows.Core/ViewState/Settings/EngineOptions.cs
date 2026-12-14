using System.Text.Json;
using System.Text.Json.Serialization;
using LlmFitWindows.Core.Settings;

namespace LlmFitWindows.Core.ViewState.Settings;

/// <summary>
/// llmfit options managed by the Settings page. Every field maps directly to an llmfit global flag or
/// environment variable in docs\feature-inventory.md. Null or empty means unset (llmfit uses its own default
/// or inherits the system environment).
/// </summary>
public sealed record EngineOptions
{
    public int Version { get; init; } = 1;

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

    public static EngineOptions Default { get; } = new();

    public static EngineOptions FromAppSettings(AppSettings settings) => new()
    {
        Version = settings.Version,
        LlamaCppPath = settings.LlamaCppPath,
        LlamaServerHost = settings.LlamaServerHost,
        LlamaServerPort = settings.LlamaServerPort,
        CustomModelsPath = settings.CustomModelsPath,
        OllamaHost = settings.OllamaHost,
        LmStudioHost = settings.LmStudioHost,
        LmStudioApiKey = settings.LmStudioApiKey,
        DockerModelRunnerHost = settings.DockerModelRunnerHost,
        VllmHost = settings.VllmHost,
        VllmPort = settings.VllmPort,
        MlxLmHost = settings.MlxLmHost,
        RamaLamaHost = settings.RamaLamaHost,
        FerrumHost = settings.FerrumHost,
    };

    public AppSettings ApplyTo(AppSettings settings) => settings with
    {
        LlamaCppPath = LlamaCppPath,
        LlamaServerHost = LlamaServerHost,
        LlamaServerPort = LlamaServerPort,
        CustomModelsPath = CustomModelsPath,
        OllamaHost = OllamaHost,
        LmStudioHost = LmStudioHost,
        LmStudioApiKey = LmStudioApiKey,
        LmStudioApiKeyProtected = null,
        LmStudioApiKeyUnreadable = false,
        DockerModelRunnerHost = DockerModelRunnerHost,
        VllmHost = VllmHost,
        VllmPort = VllmPort,
        MlxLmHost = MlxLmHost,
        RamaLamaHost = RamaLamaHost,
        FerrumHost = FerrumHost,
    };

    public bool HasAnyValue =>
        !string.IsNullOrWhiteSpace(LlamaCppPath)
        || !string.IsNullOrWhiteSpace(LlamaServerHost)
        || !string.IsNullOrWhiteSpace(LlamaServerPort)
        || !string.IsNullOrWhiteSpace(CustomModelsPath)
        || !string.IsNullOrWhiteSpace(OllamaHost)
        || !string.IsNullOrWhiteSpace(LmStudioHost)
        || !string.IsNullOrWhiteSpace(LmStudioApiKey)
        || !string.IsNullOrWhiteSpace(DockerModelRunnerHost)
        || !string.IsNullOrWhiteSpace(VllmHost)
        || !string.IsNullOrWhiteSpace(VllmPort)
        || !string.IsNullOrWhiteSpace(MlxLmHost)
        || !string.IsNullOrWhiteSpace(RamaLamaHost)
        || !string.IsNullOrWhiteSpace(FerrumHost);
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(EngineOptions))]
internal sealed partial class EngineOptionsJson : JsonSerializerContext;

/// <summary>Environment variable names and llmfit defaults from llmfit's source and --help text.</summary>
public static class EngineOptionMetadata
{
    public const string EnvLlamaCppPath = "LLAMA_CPP_PATH";
    public const string EnvLlamaServerHost = "LLAMA_SERVER_HOST";
    public const string EnvLlamaServerPort = "LLAMA_SERVER_PORT";
    public const string EnvCustomModels = "LLMFIT_CUSTOM_MODELS";
    public const string EnvOllamaHost = "OLLAMA_HOST";
    public const string EnvLmStudioHost = "LMSTUDIO_HOST";
    public const string EnvLmStudioApiKey = "LMSTUDIO_API_KEY";
    public const string EnvDockerModelRunnerHost = "DOCKER_MODEL_RUNNER_HOST";
    public const string EnvVllmHost = "VLLM_HOST";
    public const string EnvVllmPort = "VLLM_PORT";
    public const string EnvMlxLmHost = "MLX_LM_HOST";
    public const string EnvRamaLamaHost = "RAMALAMA_HOST";
    public const string EnvFerrumHost = "FERRUM_HOST";

    /// <summary>Every environment variable managed by the Settings page.</summary>
    public static readonly IReadOnlyList<string> ManagedEnvironmentVariables =
    [
        EnvLlamaCppPath,
        EnvLlamaServerHost,
        EnvLlamaServerPort,
        EnvCustomModels,
        EnvOllamaHost,
        EnvLmStudioHost,
        EnvLmStudioApiKey,
        EnvDockerModelRunnerHost,
        EnvVllmHost,
        EnvVllmPort,
        EnvMlxLmHost,
        EnvRamaLamaHost,
        EnvFerrumHost,
    ];

    /// <summary>Wording from <c>llmfit --help</c> for <c>--llama-cpp-path</c>.</summary>
    public const string LlamaCppPathHelp =
        "Directory containing llama.cpp binaries (llama-cli, llama-server). Overrides LLAMA_CPP_PATH for this invocation when the directory exists.";

    public const string LlamaServerHostHelp =
        "Full llama-server URL for benchmarking (bench --provider llamacpp). Wins over LLAMA_SERVER_PORT unless --url is supplied.";

    public const string LlamaServerPortHelp =
        "Local port probed for a running llama-server in system and bench --provider llamacpp when LLAMA_SERVER_HOST is unset. Default: 8080.";

    public const string CustomModelsHelp =
        "Extra model catalogue JSON file loaded by llmfit (list and fit). Default: <AppData>\\llmfit\\custom_models.json.";

    public const string OllamaHostHelp =
        "Ollama base URL for provider detection and benchmarking. Expected host:port or http(s)://host:port. Default: http://localhost:11434.";

    public const string LmStudioHostHelp =
        "LM Studio base URL for installed model detection. Expected host:port or http(s)://host:port. Default: http://127.0.0.1:1234.";

    public const string LmStudioApiKeyHelp =
        "Bearer token for LM Studio installed model detection and benchmarking (LMSTUDIO_API_KEY). Leave blank if not required.";

    public const string DockerModelRunnerHostHelp =
        "Docker Model Runner URL for installed model detection. Expected host:port or http(s)://host:port. Default: http://localhost:12434.";

    public const string VllmHostHelp =
        "Address of the vLLM server, used to find installed models and for benchmarks. Expected host:port or http(s)://host:port. Default: http://localhost with the vLLM port below.";

    public const string VllmPortHelp =
        "Port of a vLLM server on this PC (http://localhost:<port>). Used only when the vLLM host above is empty. Default: 8000.";

    public const string MlxLmHostHelp =
        "MLX server URL for benchmarking and detection. Must start with http:// or https://. Default: http://localhost:8080.";

    public const string RamaLamaHostHelp =
        "RamaLama endpoint for installed model detection. Expected host:port or http(s)://host:port. Default: http://localhost:8080.";

    public const string FerrumHostHelp =
        "Ferrum server URL for benchmarking (bench --provider ferrum). Must start with http:// or https://. Default: http://localhost:8000.";
}
