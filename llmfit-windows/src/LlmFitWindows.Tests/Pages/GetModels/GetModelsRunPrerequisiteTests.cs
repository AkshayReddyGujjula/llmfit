using System.Text.Json;
using LlmFitWindows.Core.ViewState.GetModels;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.GetModels;

[Collection(ProcessCollection.Name)]
public sealed class GetModelsRunPrerequisiteTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData("""{"available":false}""", false)]
    [InlineData("""{"available":true,"server_running":true}""", false)]
    [InlineData("""{"available":true,"llama_server_path":"llama-server.exe"}""", false)]
    [InlineData("""{"available":true,"llama_cli_path":"llama.exe","llama_server_path":"llama.exe"}""", true)]
    public async Task RunToolsCheck_UsesLocalExecutablePaths(string? provider, bool? expected)
    {
        var providers = provider is null ? "{}" : $$"""{"llama.cpp":{{provider}}}""";
        var output = $$"""{"system":{},"providers":{{providers}}}""";
        using var fake = new FakeEngine().Scenario(new { steps = new[] { new { @out = output } }, exit = 0 });
        using var host = fake.Host();
        var session = new GetModelsSession(host, new TestNetwork(), new RecordingTerminal());

        Assert.Equal(expected, await session.CheckLlamaCppRunToolsAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData("llama-server not found in PATH.", true)]
    [InlineData("llama-cli not found in PATH.", true)]
    [InlineData("Model 'qwen2.5' not found.", false)]
    public void RunFailure_OnlyMissingLlamaCppShowsInstallHelp(string error, bool expected)
    {
        var failed = new ServerState { Phase = ServerPhase.Failed, ErrorLines = [error] };

        Assert.Equal(expected, failed.LlamaCppMissing);
        Assert.False((failed with { Phase = ServerPhase.Running }).LlamaCppMissing);
    }

    [Theory]
    [InlineData("get-models-run-setup", false, false)]
    [InlineData("get-models-server-running", true, false)]
    [InlineData("get-models-llamacpp-missing", null, true)]
    public void WalkStates_ExercisePrerequisiteCases(string name, bool? available, bool failed)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ui-states", name + ".json")));
        var state = GetModelsStateData.FromJson(json.RootElement.GetProperty("data"));

        Assert.Equal(available, state.LlamaCppRunToolsAvailable);
        Assert.Equal(failed, state.Server.LlamaCppMissing);
    }
}
