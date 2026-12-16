using System.Text.Json;
using LlmFitWindows.Core.Engine;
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
    [InlineData("llama-cli not found in PATH.", false)] // only the chat's own window ever prints this
    [InlineData("Model 'qwen2.5' not found.", false)]
    public void RunFailure_OnlyMissingLlamaCppShowsInstallHelp(string error, bool expected)
    {
        var failed = new ServerState { Phase = ServerPhase.Failed, ErrorLines = [error] };

        Assert.Equal(expected, failed.LlamaCppMissing);
        Assert.False((failed with { Phase = ServerPhase.Running }).LlamaCppMissing);
    }

    [Theory]
    // While the check is pending (null) nothing is said, and never beside a server that starts or runs.
    [InlineData(null, ServerPhase.Idle, false, false)]
    [InlineData(false, ServerPhase.Idle, false, true)]
    [InlineData(true, ServerPhase.Idle, false, false)]
    [InlineData(false, ServerPhase.Starting, false, false)]
    [InlineData(false, ServerPhase.Running, false, false)]
    [InlineData(null, ServerPhase.Failed, true, true)]
    [InlineData(null, ServerPhase.Failed, false, false)]
    [InlineData(true, ServerPhase.Failed, true, false)] // found since: the user chose the folder in Settings
    public void InstallNote_ShowsOnlyWhenLlamaCppIsKnownToBeMissing(bool? available, ServerPhase phase, bool missing, bool shown)
    {
        var state = new GetModelsViewState
        {
            LlamaCppRunToolsAvailable = available,
            Server = new ServerState { Phase = phase, ErrorLines = missing ? ["llama-server not found in PATH."] : [] },
        };
        Assert.Equal(shown, state.ShowRunSetup);
    }

    [Fact]
    public async Task RunToolsCheck_IsKeptBetweenVisits_UntilTheSettingsFolderChanges()
    {
        using var fake = new FakeEngine();
        FakeEngine System(string llamaCpp) => fake.Scenario(new
        {
            log = fake.LogFile,
            steps = new[] { new { @out = $$$"""{"system":{},"providers":{"llama.cpp":{{{llamaCpp}}}}}""" } },
            exit = 0,
        });
        int Runs() => fake.LogLines().Count(l => l.StartsWith("ARGS", StringComparison.Ordinal));
        var folder = "";
        System("""{"available":false}""");
        using var host = fake.Host(() => new EngineDefaults { LlamaCppPath = folder });
        var session = new GetModelsSession(host, new TestNetwork(), new RecordingTerminal());

        Assert.Null(session.State.LlamaCppRunToolsAvailable);
        Assert.False(session.State.ShowRunSetup);
        await session.RefreshRunToolsAsync(CancellationToken.None);
        Assert.True(session.State.ShowRunSetup);

        folder = @"C:\llama";
        Assert.Null(session.State.LlamaCppRunToolsAvailable); // another folder: the old answer no longer counts
        System("""{"available":true,"llama_cli_path":"c.exe","llama_server_path":"s.exe"}""");
        await session.RefreshRunToolsAsync(CancellationToken.None);
        Assert.True(session.State.LlamaCppRunToolsAvailable);
        var runs = Runs();
        await session.RefreshRunToolsAsync(CancellationToken.None);
        Assert.Equal(runs, Runs());
    }

    [Fact]
    public async Task CheckAgain_AfterAnInstall_HidesTheNote_AndTheLastRunsError()
    {
        using var fake = new FakeEngine();
        FakeEngine System(string llamaCpp) => fake.Scenario(new
        {
            by_command = new
            {
                run = new { steps = new[] { new { err = "llama-server not found in PATH.\n" } }, exit = 1 },
                system = new { steps = new[] { new { @out = $$$"""{"system":{},"providers":{"llama.cpp":{{{llamaCpp}}}}}""" } }, exit = 0 },
            },
        });
        System("""{"available":false}""");
        using var host = fake.Host();
        var session = new GetModelsSession(host, new TestNetwork(), new RecordingTerminal());
        await session.RefreshRunToolsAsync(CancellationToken.None);
        await Wait.Started(session.StartServerAsync(new RunRequest { Model = "a" }));
        await Wait.UntilAsync(() => session.State.Server.Phase == ServerPhase.Failed);

        await session.RefreshRunToolsAsync(CancellationToken.None);
        Assert.True(session.State.ShowRunSetup); // still not there
        Assert.True(session.State.Server.LlamaCppMissing);

        System("null"); // llmfit gives no answer: not the same as "not found"
        Assert.False(await session.RefreshRunToolsAsync(CancellationToken.None));
        Assert.True(session.State.ShowRunSetup);

        System("""{"available":true,"llama_cli_path":"c.exe","llama_server_path":"s.exe"}""");
        Assert.True(await session.RefreshRunToolsAsync(CancellationToken.None));
        Assert.False(session.State.ShowRunSetup);
        Assert.Equal((ServerPhase.Idle, "a"), (session.State.Server.Phase, session.State.Server.Model));
    }

    [Theory]
    [InlineData("get-models-run-setup", false, false)]
    [InlineData("get-models-server-running", true, false)]
    [InlineData("get-models-llamacpp-missing", null, true)]
    [InlineData("get-models-chat-open", true, false)]
    [InlineData("get-models-server-benchmark", true, false)]
    public void WalkStates_ExercisePrerequisiteCases(string name, bool? available, bool failed)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ui-states", name + ".json")));
        var state = GetModelsStateData.FromJson(json.RootElement.GetProperty("data"));

        Assert.Equal(available, state.LlamaCppRunToolsAvailable);
        Assert.Equal(failed, state.Server.LlamaCppMissing);
        if (name == "get-models-chat-open") Assert.True(state.ChatRunning && !string.IsNullOrEmpty(state.Chat.Message));
        if (name == "get-models-server-benchmark") Assert.True(state.ServerRunning && state.BenchmarkRunning);
    }
}
