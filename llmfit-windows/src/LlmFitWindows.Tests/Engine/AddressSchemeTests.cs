using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.Settings;
using LlmFitWindows.Core.ViewState.Settings;

namespace LlmFitWindows.Tests.Engine;

/// <summary>llmfit 1.1.24 knows "http://" and "https://" only in lower case. With "HTTPS://host" it asked this PC instead
/// and sent the LM Studio key there.</summary>
public sealed class AddressSchemeTests
{
    [Fact]
    public void ASavedAddress_ReachesLlmfitWithALowerCaseScheme()
    {
        var saved = new AppSettings
        {
            LlamaServerHost = "HTTP://Box:1/A", OllamaHost = "Https://Box:2", LmStudioHost = "HTTPS://Box:3", DockerModelRunnerHost = "HTTP://Box:4",
            VllmHost = "HTTP://Box:5", MlxLmHost = "HTTP://Box:6", RamaLamaHost = "HTTP://Box:7", FerrumHost = "HTTPS://Box:8",
            LmStudioApiKey = "HTTP://key",
        };
        var env = saved.ToEngineDefaults().ApplyTo(LlmFitCommands.System()).Environment;
        Assert.Equal("http://Box:1/A", env["LLAMA_SERVER_HOST"]);
        Assert.Equal("https://Box:2", env["OLLAMA_HOST"]);
        Assert.Equal("https://Box:3", env["LMSTUDIO_HOST"]);
        Assert.Equal("http://Box:4", env["DOCKER_MODEL_RUNNER_HOST"]);
        Assert.Equal("http://Box:5", env["VLLM_HOST"]);
        Assert.Equal("http://Box:6", env["MLX_LM_HOST"]);
        Assert.Equal("http://Box:7", env["RAMALAMA_HOST"]);
        Assert.Equal("https://Box:8", env["FERRUM_HOST"]);
        Assert.Equal("HTTP://key", env["LMSTUDIO_API_KEY"]); // not an address
    }

    [Theory]
    [InlineData("HTTPS://Box.example:2345/V1", true, "https://Box.example:2345/V1")]
    [InlineData("Http://localhost:1234", false, "http://localhost:1234")]
    [InlineData("Box:1234", false, "Box:1234")]
    public void Settings_SavesTheAddressWithALowerCaseScheme(string typed, bool requireScheme, string saved) =>
        Assert.Equal(saved, SettingsValidator.ValidateEndpoint(typed, "LMSTUDIO_HOST", requireScheme).NormalizedValue);
}
