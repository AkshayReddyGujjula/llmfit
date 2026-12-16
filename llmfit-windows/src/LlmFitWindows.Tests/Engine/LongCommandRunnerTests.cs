using System.Collections.Concurrent;
using System.Text.Json;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Engine;

/// <summary>Every long-command flow, against the fake only (download, run, bench and update never run for real
/// on the development laptop). The fake plays the modelled fixtures written from llmfit's Rust source.</summary>
[Collection(ProcessCollection.Name)]
public sealed class LongCommandRunnerTests
{
    private const string Repo = "bartowski/Qwen2.5-0.5B-Instruct-GGUF";
    private const string ModelFile = @"C:\Users\user\AppData\Local\llmfit\models\Qwen2.5-0.5B-Instruct-Q4_K_M.gguf";

    private static LlmFitInvocation InvocationFor(string command) => command switch
    {
        "download" => LlmFitCommands.Download(new DownloadOptions { Model = Repo }),
        "run" => LlmFitCommands.Run(new RunOptions { Model = ModelFile, Server = true, Port = 8080 }),
        "bench" => LlmFitCommands.Bench(new BenchOptions { Model = "qwen2.5:0.5b" }),
        "update" => LlmFitCommands.Update(),
        _ => throw new ArgumentException(command),
    };

    private static (LongCommand Cmd, ConcurrentQueue<LongCommandEvent> Events) Start(LongCommandRunner runner, LlmFitInvocation inv)
    {
        var events = new ConcurrentQueue<LongCommandEvent>();
        Assert.True(runner.TryStart(inv, events.Enqueue, out var cmd, out var why), why);
        return (cmd!, events);
    }

    /// <summary>Completion resolves before the end event is delivered (subscribers never hold it up), so a test that
    /// reads the events after awaiting Completion waits for the end event first.</summary>
    private static Task EndedAsync(ConcurrentQueue<LongCommandEvent> events) =>
        LlmFitRunnerTests.WaitForAsync(() => events.Any(e => e is EndedEvent), 10_000);

    public static TheoryData<string, string, string> ModelledLongCases
    {
        get
        {
            var d = new TheoryData<string, string, string>();
            using var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(TestPaths.ModelledFixtures, "manifest.json")));
            foreach (var e in doc.RootElement.EnumerateArray())
            {
                var command = e.GetProperty("command").GetString()!;
                if (command == "hf-search") continue; // a quick command; covered by the contract tests
                // bench/success-text is bench without --json, which the app never runs (it always passes --json).
                if (command == "bench" && e.GetProperty("case").GetString() == "success-text") continue;
                d.Add(command, e.GetProperty("case").GetString()!, e.GetProperty("endsWith").GetString()!);
            }
            return d;
        }
    }

    /// <summary>Every modelled case ends in the state the fixture says: done, failed or cancelled.</summary>
    [Theory]
    [MemberData(nameof(ModelledLongCases))]
    public async Task EveryModelledCase_EndsInItsState(string command, string caseName, string endsWith)
    {
        using var fake = new FakeEngine().Fixtures().Case($"{command}/{caseName}").LineDelay(1);
        using var runner = fake.LongRunner();
        var (cmd, events) = Start(runner, InvocationFor(command));
        if (endsWith == "cancelled")
        {
            // A running server or a bench the user stops: it waits until Cancel.
            await LlmFitRunnerTests.WaitForAsync(() => !events.IsEmpty || cmd.StdoutLines.Count + cmd.StderrLines.Count > 0, 10_000)
                .ContinueWith(_ => { });
            await Task.Delay(200);
            Assert.True(cmd.IsRunning);
            cmd.Cancel();
        }
        var outcome = await cmd.Completion.WaitAsync(TimeSpan.FromSeconds(30));
        var expected = endsWith switch
        {
            "done" => LongCommandState.Done,
            "failed" => LongCommandState.Failed,
            _ => LongCommandState.Cancelled,
        };
        Assert.True(expected == outcome.State, $"{command}/{caseName}: {outcome.State} {outcome.Message}");
        Assert.Equal(outcome.State, cmd.State);
        await EndedAsync(events);
        var ended = Assert.Single(events, e => e is EndedEvent);
        Assert.IsType<EndedEvent>(events.Last());
        Assert.Same(outcome, ((EndedEvent)ended).Outcome);
        if (outcome.State == LongCommandState.Failed) Assert.False(string.IsNullOrWhiteSpace(outcome.Message));
        Assert.False(runner.IsRunning);
    }

    [Fact]
    public async Task Download_StreamsProgress_AndEndsDone_WithTheSavedPath()
    {
        using var fake = new FakeEngine().Fixtures().Case("download/success").LineDelay(5);
        using var runner = fake.LongRunner();
        var (cmd, events) = Start(runner, InvocationFor("download"));
        var outcome = await cmd.Completion.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(LongCommandState.Done, outcome.State);
        Assert.Equal(ModelFile, outcome.SavedTo);
        await EndedAsync(events);
        var progress = events.OfType<ProgressEvent>().Select(p => p.Progress).ToList();
        Assert.Contains(progress, p => p.PercentText == "12.4" && p.Status == "Downloading 0.0/0.4 GB");
        Assert.Equal("100.0", progress[^1].PercentText);
        Assert.Equal(progress.Select(p => p.Percent).Order(), progress.Select(p => p.Percent));
        Assert.Equal("100.0", cmd.LastProgress!.PercentText);
        // Escape codes are gone; llmfit's text is otherwise kept.
        Assert.DoesNotContain(outcome.StdoutLines, l => l.Contains('\u001b') || l.Contains('\r'));
        Assert.Contains(outcome.StdoutLines, l => l.Contains("Download complete!"));
    }

    [Fact]
    public async Task Download_MidStreamFailure_IsFailed_WithLlmFitsText()
    {
        using var fake = new FakeEngine().Fixtures().Case("download/mid-stream-failure").LineDelay(1);
        using var runner = fake.LongRunner();
        var (cmd, events) = Start(runner, InvocationFor("download"));
        var outcome = await cmd.Completion.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(LongCommandState.Failed, outcome.State);
        Assert.Equal(1, outcome.ExitCode);
        Assert.Contains("Download failed: Download error", outcome.Message);
        await EndedAsync(events);
        Assert.NotEmpty(events.OfType<ProgressEvent>());
        Assert.Null(outcome.SavedTo);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LongCommandPipeReads_DoNotOccupyAThreadPoolWorker(bool fromStderr)
    {
        var pipe = new PipeReadProbe();
        using var reader = new StreamReader(pipe);
        var command = new LongCommand(InvocationFor("download"), []);
        await Task.Run(() => LongCommandRunner.PumpAsync(reader, command, fromStderr));
        Assert.Equal(false, pipe.UsedThreadPool);
    }

    // A synchronous pipe can occupy its calling thread until llmfit writes or exits.
    private sealed class PipeReadProbe : Stream
    {
        public bool? UsedThreadPool { get; private set; }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            UsedThreadPool = Thread.CurrentThread.IsThreadPoolThread;
            return 0;
        }
    }

    [Fact]
    public async Task Download_CancelDuringProgress_KillsTheTree_AndEndsCancelled()
    {
        // The test may observe progress late. Keep the process alive until it actually receives Cancel.
        using var fake = new FakeEngine().Fixtures().Case("download/progress").LineDelay(300).SpawnChild().HangAfter().Log();
        using var runner = fake.LongRunner();
        var (cmd, events) = Start(runner, InvocationFor("download"));
        await LlmFitRunnerTests.WaitForAsync(() => events.Any(e => e is ProgressEvent));
        Assert.True(runner.IsRunning);
        await LlmFitRunnerTests.WaitForAsync(() => fake.LoggedPids("CHILD").Count > 0);
        cmd.Cancel();
        var outcome = await cmd.Completion.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(LongCommandState.Cancelled, outcome.State);
        Assert.Equal(LlmFitMessages.Cancelled, outcome.Message);
        foreach (var pid in fake.LoggedPids("PID").Concat(fake.LoggedPids("CHILD")))
            Assert.True(FakeEngine.WaitGone(pid, TimeSpan.FromSeconds(5)), $"process {pid} is still running");
        Assert.False(runner.IsRunning);
    }

    [Fact]
    public async Task Run_SaysWhereItRuns_AndStopKillsTheModelProcessToo()
    {
        // llmfit starts llama-server with status() and waits; killing llmfit alone would leave the server
        // running. The fake's sleeping child stands in for llama-server.
        using var fake = new FakeEngine().Fixtures().Case("run/server-running").SpawnChild().Log();
        using var runner = fake.LongRunner();
        var (cmd, events) = Start(runner, InvocationFor("run"));
        await LlmFitRunnerTests.WaitForAsync(() => cmd.RunInfo is not null);
        var info = cmd.RunInfo!;
        Assert.True(info.Server);
        Assert.Equal("8080", info.Port);
        Assert.Equal(ModelFile, info.ModelPath);
        Assert.StartsWith("Starting llama-server on port 8080", info.StartLine);
        await LlmFitRunnerTests.WaitForAsync(() => events.Any(e => e is RunStartedEvent));
        Assert.Contains(events, e => e is RunStartedEvent);
        Assert.True(cmd.IsRunning);
        await LlmFitRunnerTests.WaitForAsync(() => fake.LoggedPids("CHILD").Count > 0);

        cmd.Stop();
        var outcome = await cmd.Completion.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(LongCommandState.Cancelled, outcome.State);
        Assert.Equal(info, outcome.Run);
        foreach (var pid in fake.LoggedPids("PID").Concat(fake.LoggedPids("CHILD")))
            Assert.True(FakeEngine.WaitGone(pid, TimeSpan.FromSeconds(5)), $"process {pid} is still running");
    }

    [Fact]
    public async Task Run_LlamaCppMissing_ShowsLlmFitsMessage()
    {
        using var fake = new FakeEngine().Fixtures().Case("run/llamacpp-missing");
        using var runner = fake.LongRunner();
        var (cmd, _) = Start(runner, LlmFitCommands.Run(new RunOptions { Model = ModelFile }));
        var outcome = await cmd.Completion.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(LongCommandState.Failed, outcome.State);
        Assert.Contains("llama-cli not found in PATH.", outcome.Message);
    }

    [Fact]
    public async Task Bench_ReadsTheFinalJsonDocument_AndKeepsTheSaveHint()
    {
        using var fake = new FakeEngine().Fixtures().Case("bench/success-ollama");
        using var runner = fake.LongRunner();
        var (cmd, _) = Start(runner, InvocationFor("bench"));
        var outcome = await cmd.Completion.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(LongCommandState.Done, outcome.State);
        var r = outcome.Bench!.Result!;
        Assert.Equal("qwen2.5:0.5b", r.Model);
        Assert.Equal("41.5", r.Summary!.AvgTps!.Value.Text);
        Assert.Equal("39.1", r.Summary.AvgTtftMs!.Value.Text);
        Assert.Equal(3, r.Runs!.Count);
        Assert.Contains(outcome.StderrLines, l => l.Contains("Results saved locally"));
    }

    [Fact]
    public async Task Bench_AllWithNoResults_IsDoneWithAnEmptyList()
    {
        using var fake = new FakeEngine().Fixtures().Case("bench/all-empty");
        using var runner = fake.LongRunner();
        var (cmd, _) = Start(runner, LlmFitCommands.Bench(new BenchOptions { All = true }));
        var outcome = await cmd.Completion.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(LongCommandState.Done, outcome.State);
        Assert.Empty(outcome.Bench!.Results!);
    }

    [Fact]
    public async Task Bench_BadJsonAtExitZero_IsFailed()
    {
        using var fake = new FakeEngine().Scenario(new { steps = new object[] { new { @out = "{\"result\": {\"model\": " } }, exit = 0 });
        using var runner = fake.LongRunner();
        var (cmd, _) = Start(runner, InvocationFor("bench"));
        var outcome = await cmd.Completion.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(LongCommandState.Failed, outcome.State);
        Assert.StartsWith("llmfit's output could not be read:", outcome.Message);
    }

    [Fact]
    public async Task Update_StreamsItsLines_AndEndsDone()
    {
        using var fake = new FakeEngine().Fixtures().Case("update/success").LineDelay(2);
        using var runner = fake.LongRunner();
        var (cmd, events) = Start(runner, InvocationFor("update"));
        var outcome = await cmd.Completion.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(LongCommandState.Done, outcome.State);
        await EndedAsync(events);
        Assert.Contains(events.OfType<OutputLineEvent>(), e => e.Text == "  Total cached: 118");
        Assert.Contains(outcome.StdoutLines, l => l.StartsWith("Fetching 100 trending models", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Update_NetworkError_IsFailed_WithLlmFitsText()
    {
        using var fake = new FakeEngine().Fixtures().Case("update/network-error");
        using var runner = fake.LongRunner();
        var (cmd, _) = Start(runner, InvocationFor("update"));
        var outcome = await cmd.Completion.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(LongCommandState.Failed, outcome.State);
        Assert.Contains("Update failed: No models fetched", outcome.Message);
    }

    [Fact]
    public async Task BadArguments_AreAUsageError()
    {
        using var fake = new FakeEngine().Fixtures().Case("update/bad-arguments");
        using var runner = fake.LongRunner();
        var (cmd, _) = Start(runner, InvocationFor("update"));
        var outcome = await cmd.Completion.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(LongCommandState.Failed, outcome.State);
        Assert.Equal(2, outcome.ExitCode);
        Assert.StartsWith("llmfit did not accept these options:", outcome.Message);
    }

    [Fact]
    public async Task OnlyOneLongCommand_AtATime()
    {
        using var fake = new FakeEngine().Fixtures().Case("download/progress").HangAfter();
        using var runner = fake.LongRunner();
        var (first, _) = Start(runner, InvocationFor("download"));
        Assert.True(runner.IsRunning);
        Assert.Same(first, runner.Current);
        Assert.False(runner.TryStart(InvocationFor("update"), out var second, out var why));
        Assert.Null(second);
        Assert.Contains("Another long task is running (download)", why);

        first.Cancel();
        Assert.Equal(LongCommandState.Cancelled, (await first.Completion.WaitAsync(TimeSpan.FromSeconds(20))).State);
        Assert.False(runner.IsRunning);
        fake.HangAfter(false).Case("update/up-to-date");
        var (third, _) = Start(runner, InvocationFor("update"));
        Assert.Equal(LongCommandState.Done, (await third.Completion.WaitAsync(TimeSpan.FromSeconds(30))).State);
    }

    [Fact]
    public async Task RunningChanged_FiresOnStartAndEnd()
    {
        using var fake = new FakeEngine().Fixtures().Case("update/up-to-date");
        using var runner = fake.LongRunner();
        var seen = new ConcurrentQueue<LongCommandState>();
        runner.RunningChanged += c => seen.Enqueue(c.State);
        var (cmd, _) = Start(runner, InvocationFor("update"));
        await cmd.Completion.WaitAsync(TimeSpan.FromSeconds(30));
        await LlmFitRunnerTests.WaitForAsync(() => seen.Count >= 2);
        Assert.Equal([LongCommandState.Running, LongCommandState.Done], seen.ToArray());
    }

    [Fact]
    public async Task Timeout_EndsFailed_AndKillsIt()
    {
        using var fake = new FakeEngine().Fixtures().Case("download/progress").HangAfter().Log();
        using var runner = fake.LongRunner();
        var (cmd, _) = Start(runner, InvocationFor("download") with { Timeout = TimeSpan.FromSeconds(2) });
        var outcome = await cmd.Completion.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(LongCommandState.Failed, outcome.State);
        Assert.Contains("2 seconds", outcome.Message);
        Assert.True(FakeEngine.WaitGone(fake.LoggedPids("PID")[0], TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Dispose_CancelsTheRunningCommand()
    {
        using var fake = new FakeEngine().Fixtures().Case("run/server-running").Log();
        var runner = fake.LongRunner();
        var (cmd, _) = Start(runner, InvocationFor("run"));
        await LlmFitRunnerTests.WaitForAsync(() => fake.LoggedPids("PID").Count > 0);
        runner.Dispose();
        Assert.Equal(LongCommandState.Cancelled, (await cmd.Completion.WaitAsync(TimeSpan.FromSeconds(20))).State);
        Assert.False(runner.TryStart(InvocationFor("update"), out _, out var why));
        Assert.Equal("The app is closing.", why);
    }

    [Fact]
    public void QuickCommands_AreRefused()
    {
        using var fake = new FakeEngine();
        using var runner = fake.LongRunner();
        Assert.False(runner.TryStart(LlmFitCommands.Fit(), out _, out var why));
        Assert.Contains("not a long command", why);
    }

    [Fact]
    public void MissingEngine_IsAReason_NotAnException()
    {
        using var runner = new LongCommandRunner(Path.Combine(TestPaths.Scratch, "none", "llmfit.exe"));
        Assert.False(runner.TryStart(InvocationFor("update"), out _, out var why));
        Assert.Contains("was not found", why);
    }

    [Fact]
    public async Task AThrowingEventHandler_DoesNotBreakTheCommand()
    {
        using var fake = new FakeEngine().Fixtures().Case("update/up-to-date");
        using var runner = fake.LongRunner();
        Assert.True(runner.TryStart(InvocationFor("update"), out var cmd, out _));
        cmd!.Event += _ => throw new InvalidOperationException("page bug");
        Assert.Equal(LongCommandState.Done, (await cmd.Completion.WaitAsync(TimeSpan.FromSeconds(30))).State);
    }
}

public sealed class TerminalTextTests
{
    [Fact]
    public void Splitter_HandlesRedrawsEscapesAndChunkEdges()
    {
        var s = new TerminalLineSplitter();
        var lines = new List<string>();
        lines.AddRange(s.Feed("Downloading x\n\r\u001b[K  0.0% - Conn"));
        lines.AddRange(s.Feed("ecting...\r\u001b[K  12.4% - Downloading 0.0/0.4 GB\r"));
        lines.AddRange(s.Feed("\u001b[K  100.0% - Download complete!\r\n\n\u2713 Download complete!\n  Saved to: C:\\m.gguf"));
        if (s.Flush() is { } last) lines.Add(last);
        Assert.Equal(
        [
            "Downloading x", "", "  0.0% - Connecting...", "  12.4% - Downloading 0.0/0.4 GB",
            "  100.0% - Download complete!", "", "\u2713 Download complete!", "  Saved to: C:\\m.gguf",
        ], lines);
    }

    [Fact]
    public void Splitter_CrLfIsOneLineEnd_EvenAcrossChunks()
    {
        var s = new TerminalLineSplitter();
        // A CR at the end of a chunk waits for the next character, so a CRLF split across reads is one line end.
        Assert.Empty(s.Feed("a\r"));
        Assert.Equal(["a"], s.Feed("\n"));
        Assert.Equal(["b"], s.Feed("b\r\n"));
        Assert.Null(s.Flush());
    }

    [Theory]
    [InlineData("  12.4% - Downloading 0.0/0.4 GB", "12.4", "Downloading 0.0/0.4 GB")]
    [InlineData("  100.0% - Saved x.gguf", "100.0", "Saved x.gguf")]
    [InlineData("  0.0% - [1/3] Downloading part (2.0 GB)...", "0.0", "[1/3] Downloading part (2.0 GB)...")]
    public void Progress_KeepsLlmFitsPercentText(string line, string percent, string status)
    {
        var p = LongCommandText.ParseProgress(line)!;
        Assert.Equal(percent, p.PercentText);
        Assert.Equal(status, p.Status);
    }

    [Fact]
    public void OtherLines_AreNotProgress()
    {
        Assert.Null(LongCommandText.ParseProgress("Fetching available files from x..."));
        Assert.Null(LongCommandText.ParseRunStart("Fetching"));
        Assert.Null(LongCommandText.ParseSavedTo("Downloading x"));
    }

    [Fact]
    public void RunStart_ServerAndChat()
    {
        var s = LongCommandText.ParseRunStart(@"Starting llama-server on port 8081 with C:\m\a b.gguf...")!;
        Assert.True(s.Server);
        Assert.Equal("8081", s.Port);
        Assert.Equal(@"C:\m\a b.gguf", s.ModelPath);
        var c = LongCommandText.ParseRunStart(@"Running C:\m\x.gguf with llama-cli...")!;
        Assert.False(c.Server);
        Assert.Null(c.Port);
        Assert.Equal(@"C:\m\x.gguf", c.ModelPath);
    }

    [Fact]
    public void SavedTo_SingleFileAndShards()
    {
        Assert.Equal(@"C:\m\x.gguf", LongCommandText.ParseSavedTo(@"  Saved to: C:\m\x.gguf"));
        Assert.Equal(@"C:\m", LongCommandText.ParseSavedTo(@"  Saved 3 shards to: C:\m"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Run_IsListening_WhicheverPipeIsReadFirst(bool listeningFirst)
    {
        const string start = @"Starting llama-server on port 8085 with C:\models\a.gguf...";
        const string listening = "main: server is listening on http://127.0.0.1:8085 - starting the main loop";
        var cmd = new LongCommand(LlmFitCommands.Run(new RunOptions { Model = "a.gguf", Server = true, Port = 8085 }), []);
        if (listeningFirst) cmd.OnLine(listening, fromStderr: true);
        Assert.Null(cmd.RunInfo);
        cmd.OnLine(start, fromStderr: false);
        if (!listeningFirst) cmd.OnLine(listening, fromStderr: true);
        cmd.OnLine("llama-server: request done", fromStderr: true);
        Assert.Equal((true, "8085", listening), (cmd.RunInfo!.Server, cmd.RunInfo.Port, cmd.RunInfo.ListeningLine));
    }
}
