using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.GetModels;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.GetModels;

/// <summary>Start server and Chat with a models folder (or a llama.cpp folder) that does not answer: Stop works, the page
/// is free again, and what comes late starts nothing. The fake llmfit only.</summary>
[Collection(ProcessCollection.Name)]
public sealed class SlowModelsFolderTests : IDisposable
{
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(100);
    private static readonly RunRequest Model = new() { Model = "qwen" };

    private readonly FakeEngine _fake = new();
    private readonly EngineHost _host;
    private readonly RecordingTerminal _terminal = new();
    private readonly string _models;

    public SlowModelsFolderTests()
    {
        _fake.Scenario(new { log = _fake.LogFile, steps = Array.Empty<object>(), exit = 0 });
        _host = _fake.Host();
        _models = Directory.CreateDirectory(Path.Combine(_fake.Dir, "models")).FullName;
        File.WriteAllText(Path.Combine(_models, "qwen-q8_0.gguf"), "");
    }

    public void Dispose()
    {
        _host.Dispose();
        _fake.Dispose();
    }

    private GetModelsSession Session(SlowFolder folders) => new(_host, new TestNetwork(), _terminal, folders) { ModelsDir = _models };

    private string[] Runs() => _fake.LogLines().Where(l => l.StartsWith("ARGS", StringComparison.Ordinal)).ToArray();

    /// <summary>The page can be used again: nothing starts or runs, and no task is named as busy.</summary>
    private void AssertFree(GetModelsSession session)
    {
        var s = session.State;
        Assert.Null(s.Busy);
        Assert.False(s.ServerRunning);
        Assert.False(s.ChatRunning);
        Assert.Null(_host.Long.BusyKind);
    }

    // ---------------- server ----------------

    [Fact]
    public async Task Server_StopWhileTheNameIsLookedUp_FreesThePage_AndNothingStartsLater()
    {
        using var gate = new FolderGate();
        var folders = new SlowFolder(4, Long, gate.Ask);
        var session = Session(folders);
        var start = await Soon.ReturnsAsync(() => session.StartServerAsync(Model));
        await Wait.UntilAsync(() => gate.Asked == 1);
        Assert.True(session.State.ServerRunning, "Stop is not shown while the name is looked up.");
        Assert.True(session.State.Server.FindingModel);

        session.StopServer();
        session.StopServer();
        Assert.Equal(LlmFitMessages.Cancelled, (await start.WaitAsync(TimeSpan.FromSeconds(5))).Reason);
        Assert.Equal(ServerPhase.Stopped, session.State.Server.Phase);
        AssertFree(session);

        // Another start works while the first look still hangs.
        await Wait.Started(session.StartServerAsync(Model));
        await Wait.UntilAsync(() => !session.State.ServerRunning);
        Assert.Equal(ServerPhase.Ended, session.State.Server.Phase);

        gate.Open();
        await Wait.UntilAsync(() => folders.Free == 4);
        await Task.Delay(100);
        Assert.Single(Runs());
        Assert.Equal(ServerPhase.Ended, session.State.Server.Phase);
        AssertFree(session);
    }

    [Fact]
    public async Task Server_NoAnswerInTime_SaysSo_AndStartsNothing()
    {
        using var gate = new FolderGate { ThenThrow = new IOException("the network path was not found") };
        var folders = new SlowFolder(4, Short, gate.Ask);
        var session = Session(folders);
        var start = await Soon.AnswersAsync(() => session.StartServerAsync(Model));
        Assert.False(start.Started);
        Assert.Equal(GetModelsSession.ModelsNoAnswer, start.Reason);
        Assert.Equal(GetModelsSession.ModelsNoAnswer, session.State.ServerNotice);
        Assert.Equal(ServerPhase.Idle, session.State.Server.Phase);
        AssertFree(session);

        gate.Open();
        await Wait.UntilAsync(() => folders.Free == 4);
        await Task.Delay(100);
        Assert.Empty(Runs());
        Assert.Equal(GetModelsSession.ModelsNoAnswer, session.State.ServerNotice);
    }

    [Fact]
    public async Task TooManyLooksThatHang_AreRefusedInWords_UntilOneIsDone()
    {
        using var gate = new FolderGate();
        var folders = new SlowFolder(1, TimeSpan.FromSeconds(2), gate.Ask);
        var session = Session(folders);
        await _host.CheckEngineAsync(); // the version check is not part of this
        Assert.Equal(GetModelsSession.ModelsNoAnswer, (await Soon.AnswersAsync(() => session.StartServerAsync(Model))).Reason);
        Assert.Equal(SlowFolder.StillWaiting, (await Soon.AnswersAsync(() => session.StartServerAsync(Model))).Reason);
        Assert.Equal(SlowFolder.StillWaiting, (await Soon.AnswersAsync(() => session.OpenChatAsync(Model))).Reason);
        AssertFree(session);
        gate.Open();
        await Wait.UntilAsync(() => folders.Free == 1);
        await Wait.Started(session.StartServerAsync(Model));
        await Wait.UntilAsync(() => !session.State.ServerRunning);
    }

    /// <summary>The sentence about the models folder tells the user to type the full path, so that must work while
    /// every place for a look still hangs. And the window's thread never goes on to start the program.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFullPath_StartsWhileTheModelsFolderHangs_AndNotOnTheWindowsThread(bool server)
    {
        using var gate = new FolderGate();
        var folders = new SlowFolder(1, Short, gate.Ask);
        var threads = new System.Collections.Concurrent.ConcurrentQueue<string?>();
        // The settings are read for each start, right before llmfit or the terminal is started.
        using var host = _fake.Host(() =>
        {
            threads.Enqueue(Thread.CurrentThread.Name);
            return EngineDefaults.None;
        });
        var session = new GetModelsSession(host, new TestNetwork(), _terminal, folders, new SlowFolder()) { ModelsDir = _models };
        await host.CheckEngineAsync();
        Assert.Equal(GetModelsSession.ModelsNoAnswer, (await Soon.AnswersAsync(() => session.StartServerAsync(Model))).Reason);
        Assert.Equal(0, folders.Free);

        threads.Clear();
        var full = new RunRequest { Model = $"\"{Path.Combine(_models, "qwen-q8_0.gguf")}\"" };
        var reason = server
            ? (await Soon.AnswersAsync(() => session.StartServerAsync(full))).Reason
            : (await Soon.AnswersAsync(() => session.OpenChatAsync(full))).Reason;
        Assert.Null(reason);
        Assert.NotEmpty(threads);
        Assert.DoesNotContain(Soon.WindowThread, threads);
        if (server) await Wait.UntilAsync(() => Runs().Length == 1 && !session.State.ServerRunning);
        else Assert.Contains("qwen-q8_0.gguf", Assert.Single(_terminal.Opened).Arguments);
    }

    [Fact]
    public async Task AnErrorInTheLookup_ReachesThePage_AndNothingStaysOnStarting()
    {
        using var gate = new FolderGate { Holds = 0, ThenThrow = new InvalidOperationException("odd") };
        gate.Open();
        var session = Session(new SlowFolder(4, Long, gate.Ask));
        await _host.CheckEngineAsync(); // the version check is not part of this
        await Assert.ThrowsAsync<InvalidOperationException>(() => Soon.AnswersAsync(() => session.StartServerAsync(Model)));
        AssertFree(session);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Soon.AnswersAsync(() => session.OpenChatAsync(Model)));
        AssertFree(session);
    }

    [Fact]
    public async Task ANameThatFitsSeveralFiles_LeavesStartingAgain()
    {
        File.WriteAllText(Path.Combine(_models, "qwen-q4_k_m.gguf"), "");
        var session = Session(new SlowFolder());
        Assert.Equal(GetModelsSession.SeveralFiles, (await session.StartServerAsync(Model)).Reason);
        Assert.Equal(GetModelsSession.SeveralFiles, session.State.ServerNotice);
        AssertFree(session);
        Assert.Equal(GetModelsSession.SeveralFiles, (await session.OpenChatAsync(Model)).Reason);
        AssertFree(session);
    }

    [Fact]
    public async Task AnotherModelsFolderChosenMeanwhile_IsForTheNextStart()
    {
        using var gate = new FolderGate();
        var session = Session(new SlowFolder(4, Long, gate.Ask));
        var chat = await Soon.ReturnsAsync(() => session.OpenChatAsync(Model));
        await Wait.UntilAsync(() => gate.Asked == 1);
        session.ModelsDir = Path.Combine(_fake.Dir, "other");
        gate.Open();
        Assert.True((await chat.WaitAsync(TimeSpan.FromSeconds(20))).Opened);
        var opened = Assert.Single(_terminal.Opened);
        Assert.Contains(Path.Combine(_models, "qwen-q8_0.gguf"), opened.Arguments);
        Assert.Equal(_models, opened.Environment["LLMFIT_MODELS_DIR"]);
    }

    // ---------------- chat ----------------

    /// <summary>1: the models folder hangs. 2: the model file or the llama.cpp folder.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Chat_StopWhileAFolderHangs_FreesThePage_AndOpensNothingLater(int hanging)
    {
        using var gate = new FolderGate { Holds = hanging };
        var folders = new SlowFolder(4, Long, gate.Ask);
        var session = Session(folders);
        var start = await Soon.ReturnsAsync(() => session.OpenChatAsync(Model));
        await Wait.UntilAsync(() => gate.Asked == hanging);
        Assert.True(session.State.ChatRunning);

        session.StopChat();
        session.StopChat();
        Assert.Equal(LlmFitMessages.Cancelled, (await start.WaitAsync(TimeSpan.FromSeconds(5))).Reason);
        AssertFree(session);

        await Wait.Started(session.StartServerAsync(Model)); // another task, while the first look still hangs
        await Wait.UntilAsync(() => !session.State.ServerRunning);

        gate.Open();
        await Wait.UntilAsync(() => folders.Free == 4);
        await Task.Delay(100);
        Assert.Empty(_terminal.Opened);
        AssertFree(session);
    }

    [Theory]
    [InlineData(1, GetModelsSession.ModelsNoAnswer)]
    [InlineData(2, GetModelsSession.ChatNoAnswer)]
    public async Task Chat_NoAnswerInTime_SaysSo_AndOpensNothing(int hanging, string sentence)
    {
        using var gate = new FolderGate { Holds = hanging };
        var folders = new SlowFolder(4, TimeSpan.FromSeconds(2), gate.Ask);
        var session = Session(folders);
        await _host.CheckEngineAsync(); // the version check is not part of this
        Assert.Equal(sentence, (await Soon.AnswersAsync(() => session.OpenChatAsync(Model))).Reason);
        Assert.Equal(sentence, session.State.Chat.Message);
        Assert.Equal(sentence, session.State.ServerNotice);
        AssertFree(session);
        gate.Open();
        await Wait.UntilAsync(() => folders.Free == 4);
        await Task.Delay(100);
        Assert.Empty(_terminal.Opened);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheAppCloses_WhileAFolderHangs_AndNothingStartsLater(bool server)
    {
        using var gate = new FolderGate();
        var session = Session(new SlowFolder(4, Long, gate.Ask));
        var refused = server
            ? await Soon.ReturnsAsync(async () => !(await session.StartServerAsync(Model)).Started)
            : await Soon.ReturnsAsync(async () => !(await session.OpenChatAsync(Model)).Opened);
        await Wait.UntilAsync(() => gate.Asked == 1);
        _host.Long.BeginClosing();
        _host.Dispose();
        gate.Open();
        Assert.True(await refused.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Empty(_terminal.Opened);
        Assert.Empty(Runs());
        AssertFree(session);
    }
}
