namespace LlmFitWindows.Core.Features;

/// <summary>
/// The llmfit features implemented by the Settings page, as ids from <c>docs\feature-inventory.md</c>:
/// <c>--llama-cpp-path</c> and the environment variables llmfit reads for llama.cpp, custom models and provider endpoints.
/// </summary>
public sealed class SettingsFeatures : IPageFeatureSet
{
    public AppPage Page => AppPage.Settings;

    public IReadOnlyCollection<string> FeatureIds { get; } =
    [
        "gflag-llama-cpp-path",
        "env-ollama-host",
        "env-llama-cpp-path",
        "env-llama-server-host",
        "env-llama-server-port",
        "env-llmfit-custom-models",
        "env-docker-model-runner-host",
        "env-lmstudio-host",
        "env-lmstudio-api-key",
        "env-vllm-host",
        "env-vllm-port",
        "env-mlx-lm-host",
        "env-ramalama-host",
        "env-ferrum-host",
    ];
}
