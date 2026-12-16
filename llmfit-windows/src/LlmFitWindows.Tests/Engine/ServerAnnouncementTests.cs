using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Benchmark;
using LlmFitWindows.Core.ViewState.GetModels;
using LlmFitWindows.Tests.Pages.GetModels;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Engine;

/// <summary>Fault 7: only a real server announcement may mark the server ready, never a model path.</summary>
[Collection(ProcessCollection.Name)]
public sealed class ServerAnnouncementTests
{
    [Theory]
    [InlineData("main: server is listening on http://127.0.0.1:8080 - starting the main loop")]
    [InlineData("srv  main: server is listening on http://0.0.0.0:9000")]
    [InlineData("server is listening on http://192.168.1.5:8081")]
    [InlineData("server is listening on http://[::1]:8081")]
    [InlineData("main: server is listening on http://127.0.0.1:8080/")]
    [InlineData("main: server is listening on 127.0.0.1:8080")]
    [InlineData("main: HTTP server listening on 127.0.0.1:8080")]
    [InlineData("llmfit dashboard listening on http://127.0.0.1:8080/")]
    [InlineData("llmfit dashboard listening on 127.0.0.1:8080")]
    [InlineData("  main: server is listening on http://127.0.0.1:8080  ")]
    // What another llama.cpp version may print: the app must never stay on "starting" for a new word before it.
    [InlineData("HTTP server listening on port 8080")]
    [InlineData("0.01.234 I srv  llama_server: the router is now Listening on  http://127.0.0.1:8080")]
    [InlineData("main: server is listening on http://127.0.0.1 - starting the main loop")]
    [InlineData("main: server is listening on [::1]:8080")]
    [InlineData("main: server is listening on localhost:8080")]
    public void RealServerAnnouncements_Count(string line) =>
        Assert.True(LongCommandText.IsListeningLine(line), $"Not accepted: {line}");

    [Theory]
    [InlineData(@"Starting llama-server on port 8085 with C:\listening on\test.gguf...")]
    [InlineData(@"Starting llama-server on port 8085 with C:\models\a.gguf...")]
    [InlineData(@"Running C:\listening on\test.gguf with llama-cli...")]
    [InlineData(@"C:\listening on\test.gguf")]
    [InlineData(@"main: server is listening on C:\listening on\test.gguf")]
    [InlineData("main: server is listening on")]
    [InlineData("server is listening on localhost")]
    [InlineData(@"Starting llama-server on port 8085 with C:\listening on port 8080\a.gguf...")]
    [InlineData("llmfit dashboard listening on unix:///tmp/llmfit.sock")]
    [InlineData("llmfit dashboard listening on")]
    [InlineData(@"llama-server --model C:\models\listening on\test.gguf")]
    public void StartLinePathAndOtherLines_DoNotCount(string line) =>
        Assert.False(LongCommandText.IsListeningLine(line), $"Wrongly accepted: {line}");

    [Fact]
    public void StartLineWithListeningOnInTheModelPath_DoesNotSetTheListeningLine()
    {
        var cmd = new LongCommand(LlmFitCommands.Run(new RunOptions { Model = "a.gguf", Server = true, Port = 8085 }), []);
        cmd.OnLine(@"Starting llama-server on port 8085 with C:\listening on\test.gguf...", fromStderr: false);
        Assert.NotNull(cmd.RunInfo);
        Assert.Null(cmd.RunInfo!.ListeningLine);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void RealListeningLine_CountsOnEitherPipe_InEitherOrder(bool onStderr, bool listeningFirst)
    {
        const string start = @"Starting llama-server on port 8085 with C:\models\a.gguf...";
        const string listening = "main: server is listening on http://127.0.0.1:8085 - starting the main loop";
        var cmd = new LongCommand(LlmFitCommands.Run(new RunOptions { Model = "a.gguf", Server = true, Port = 8085 }), []);
        if (listeningFirst)
        {
            cmd.OnLine(listening, onStderr);
            Assert.Null(cmd.RunInfo);
        }
        cmd.OnLine(start, fromStderr: false);
        if (!listeningFirst) cmd.OnLine(listening, onStderr);
        cmd.OnLine("llama-server: request done", fromStderr: true);
        Assert.Equal((true, "8085", listening), (cmd.RunInfo!.Server, cmd.RunInfo.Port, cmd.RunInfo.ListeningLine));
    }

    [Fact]
    public async Task ServerWithListeningOnInTheModelPath_StaysStarting_AndIsNotReadyForBenchmark()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new
        {
            log = fake.LogFile,
            steps = new object[]
            {
                new { @out = @"Starting llama-server on port 8085 with C:\listening on\test.gguf..." + "\n" },
                new { hang = true },
            },
            exit = 0,
        });
        using var host = fake.Host();
        var session = new GetModelsSession(host, new TestNetwork(), new RecordingTerminal());
        var start = await session.StartServerAsync(new RunRequest { Model = @"C:\listening on\test.gguf", Port = 8085 });
        Assert.True(start.Started, start.Reason);
        await Wait.UntilAsync(() => session.State.Server.StartLine is not null);

        Assert.Equal(ServerPhase.Starting, session.State.Server.Phase);
        Assert.Null(session.State.Server.ListeningLine);
        Assert.Equal(ServerStage.Starting, host.Long.ServerStage);
        Assert.False(BenchServer.From(host.Long)!.Ready);
        Assert.Equal(LlmFitCommandKind.Run, host.Long.BlockedBy(LlmFitCommandKind.Bench));

        session.StopServer();
        await Wait.UntilAsync(() => session.State.Server.Phase is ServerPhase.Stopped or ServerPhase.Ended or ServerPhase.Failed);
    }

    [Fact]
    public async Task RealListeningLineOnStdout_AlsoMarksTheServerRunning()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new
        {
            log = fake.LogFile,
            steps = new object[]
            {
                new { @out = @"Starting llama-server on port 8085 with C:\models\a.gguf..." + "\n" },
                new { @out = "main: server is listening on http://127.0.0.1:8085 - starting the main loop\n" },
                new { hang = true },
            },
            exit = 0,
        });
        using var host = fake.Host();
        var session = new GetModelsSession(host, new TestNetwork(), new RecordingTerminal());
        var start = await session.StartServerAsync(new RunRequest { Model = "a.gguf", Port = 8085 });
        Assert.True(start.Started, start.Reason);
        await Wait.UntilAsync(() => session.State.Server.Phase == ServerPhase.Running);
        Assert.Equal("main: server is listening on http://127.0.0.1:8085 - starting the main loop",
            session.State.Server.ListeningLine);
        Assert.Equal(ServerStage.Ready, host.Long.ServerStage);

        session.StopServer();
        await Wait.UntilAsync(() => session.State.Server.Phase is ServerPhase.Stopped or ServerPhase.Ended or ServerPhase.Failed);
    }
}
