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
    [InlineData(null, GetModelsSession.NoModelTyped, "Type a model file name or path first.")]
    [InlineData(true, GetModelsSession.NoModelTyped, "Type a model file name or path first.")]
    [InlineData(false, GetModelsSession.NoModelTyped, "This needs llama.cpp on this PC. Set it up as described above, then type a model file name or path.")]
    [InlineData(false, GetModelsSession.SeveralFiles, "This needs llama.cpp on this PC. Set it up as described above. Several of your model files fit this name. Choose one in Model file.")]
    [InlineData(false, "Port must be a whole number.", "Port must be a whole number.")]
    [InlineData(false, null, null)]
    public void ModelFileComplaint_NamesAMissingLlamaCppFirst(bool? available, string? notice, string? shown)
    {
        var state = new GetModelsViewState { LlamaCppRunToolsAvailable = available, ServerNotice = notice, Chat = new ChatState { Message = notice } };
        Assert.Equal(shown, state.ServerNoticeText);
        Assert.Equal(shown, state.ChatText);
    }

    [Theory]
    [InlineData(false, true, "This needs llama.cpp on this PC. Set it up as described above. Terminal chat ended.")]
    [InlineData(false, false, "Terminal chat ended.")] // llama-cli is there, only llama-server is missing
    [InlineData(null, true, "Terminal chat ended.")]
    [InlineData(true, true, "Terminal chat ended.")]
    public void ChatWindowWithoutLlamaCli_NamesLlamaCppFirst(bool? available, bool without, string shown)
    {
        var chat = new ChatState { Opened = true, WithoutLlamaCli = without, Message = "Terminal chat ended." };
        Assert.Equal(shown, new GetModelsViewState { LlamaCppRunToolsAvailable = available, Chat = chat }.ChatText);
        // While the server runs the page does not show how to set llama.cpp up, so the text does not point there.
        var serving = new ServerState { Phase = ServerPhase.Running };
        Assert.Equal("Terminal chat ended.", new GetModelsViewState { LlamaCppRunToolsAvailable = available, Chat = chat, Server = serving }.ChatText);
    }

    [Theory]
    [InlineData(false, "Model 'a' not found.", true)]
    [InlineData(null, "Model 'a' not found.", false)]
    [InlineData(true, "Model 'a' not found.", false)]
    [InlineData(false, "llama-server not found in PATH.", false)] // llmfit names it itself
    [InlineData(false, "error loading model", false)] // llama-server runs, only llama-cli is missing
    public void ModelNotFound_NamesAMissingLlamaCppFirst(bool? available, string error, bool first)
    {
        var state = new GetModelsViewState
        {
            LlamaCppRunToolsAvailable = available,
            Server = new ServerState { Phase = ServerPhase.Failed, ErrorLines = [error] },
        };
        Assert.Equal(first, state.ModelAndLlamaCppMissing);
    }

    [Fact]
    public async Task StartAndChat_WithoutModelAndLlamaCpp_NameLlamaCppFirst()
    {
        using var fake = new FakeEngine().Scenario(new
        {
            steps = new[] { new { @out = """{"system":{},"providers":{"llama.cpp":{"available":false}}}""" } },
            exit = 0,
        });
        using var host = fake.Host();
        var session = new GetModelsSession(host, new TestNetwork(), new RecordingTerminal());
        await session.StartServerAsync(new RunRequest { Model = " " });
        Assert.Equal("Type a model file name or path first.", session.State.ServerNoticeText); // not known yet

        await session.RefreshRunToolsAsync(CancellationToken.None);
        await session.StartServerAsync(new RunRequest { Model = " " });
        Assert.StartsWith("This needs llama.cpp on this PC.", session.State.ServerNoticeText);
        await session.OpenChatAsync(new RunRequest { Model = "" });
        Assert.StartsWith("This needs llama.cpp on this PC.", session.State.ChatText);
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
