using System.Diagnostics;
using System.Text.Json;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.GetModels;
using LlmFitWindows.Core.Wire;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.GetModels;

/// <summary>A network state the test sets.</summary>
internal sealed class TestNetwork(bool up = true) : INetworkStatus
{
    public bool IsAvailable { get; set; } = up;
}

/// <summary>Records what "Chat in a terminal" would start, and starts nothing.</summary>
internal sealed class RecordingTerminal : ITerminalLauncher
{
    public List<ProcessStartInfo> Opened { get; } = [];

    public bool TryOpen(ProcessStartInfo start, out string? reason)
    {
        Opened.Add(start);
        reason = null;
        return true;
    }
}

internal static class Wait
{
    /// <summary>Awaits a start and checks it started.</summary>
    public static async Task Started(Task<LongStart> start)
    {
        var s = await start;
        Assert.True(s.Started, s.Reason);
    }

    public static async Task UntilAsync(Func<bool> condition, int timeoutMs = 15000)
    {
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.ElapsedMilliseconds > timeoutMs) throw new TimeoutException("The condition did not become true in time.");
            await Task.Delay(20);
        }
    }
}

/// <summary>Every Get models flow, against the fake llmfit only (download and run never run for real on the
/// development laptop). The fake plays the modelled fixtures written from llmfit's Rust source.</summary>
[Collection(ProcessCollection.Name)]
public sealed class GetModelsSessionTests
{
    private static Task Started(Task<LongStart> start) => Wait.Started(start);

    private const string Repo = "bartowski/Qwen2.5-0.5B-Instruct-GGUF";
    private const string ModelFile = "Qwen2.5-0.5B-Instruct-Q4_K_M";

    private static (GetModelsSession Session, EngineHost Host, TestNetwork Net, RecordingTerminal Term) Make(
        FakeEngine fake, TimeSpan? quickTimeout = null, Func<EngineDefaults>? defaults = null)
    {
        var host = fake.Host(defaults, quickTimeout);
        var net = new TestNetwork();
        var term = new RecordingTerminal();
        return (new GetModelsSession(host, net, term), host, net, term);
    }

    // ---------------- hf-search ----------------

    [Fact]
    public void SearchView_OverTheRealCapturedFixture_ShowsLlmfitsRows()
    {
        var text = File.ReadAllText(Path.Combine(TestPaths.RealFixtures, "hf-search.txt"));
        var parsed = HfSearchResult.Parse(text);
        var s = GetModelsStateData.FromSearchText(new SearchState(), text);
        Assert.Equal(SearchPhase.Results, s.Phase);
        Assert.Equal("qwen", s.Query);
        Assert.Equal(parsed.Rows.Count, s.Rows.Count);
        Assert.True(s.Rows.Count > 0);
        Assert.All(s.Rows, r => Assert.Contains(r.Repository, text));
        Assert.All(s.Rows, r => Assert.Contains(r.Type, text));
    }

    [Fact]
    public void SearchView_OverTheRealNoResultsFixture_ShowsLlmfitsOwnLine()
    {
        var text = File.ReadAllText(Path.Combine(TestPaths.RealFixtures, "hf-search-none.txt"));
        var s = GetModelsStateData.FromSearchText(new SearchState(), text);
        Assert.Equal(SearchPhase.NoResults, s.Phase);
        Assert.Equal(HfSearchResult.NoResultsLine, s.Message);
        Assert.Empty(s.Rows);
    }

    [Fact]
    public async Task Search_ThroughTheFake_GivesResults()
    {
        using var fake = new FakeEngine().Fixtures().Case("real/hf-search");
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            await session.SearchAsync("qwen", 3);
            var s = session.State.Search;
            Assert.Equal(SearchPhase.Results, s.Phase);
            Assert.Equal(3, s.Limit);
            Assert.NotEmpty(s.Rows);
        }
    }

    [Fact]
    public async Task Search_NoResults_ShowsLlmfitsLine()
    {
        using var fake = new FakeEngine().Fixtures().Case("hf-search/no-results");
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            await session.SearchAsync("zzzz-no-such-model", null);
            Assert.Equal(SearchPhase.NoResults, session.State.Search.Phase);
            Assert.Equal(HfSearchResult.NoResultsLine, session.State.Search.Message);
        }
    }

    [Fact]
    public async Task Search_WithNoNetwork_DoesNotRunLlmfit()
    {
        using var fake = new FakeEngine().Fixtures().Case("real/hf-search").Log();
        var (session, host, net, _) = Make(fake);
        using (host)
        {
            net.IsAvailable = false;
            await session.SearchAsync("qwen", 3);
            Assert.Equal(SearchPhase.NoNetwork, session.State.Search.Phase);
            Assert.False(session.State.NetworkAvailable);
            Assert.Empty(fake.LogLines());
        }
    }

    [Fact]
    public async Task Search_HungEngine_IsCancelled_AndBackToIdle()
    {
        // hf-search carries its own 90 s timeout (LlmFitCommands.HfSearch, tested by the runner's tests); the page
        // also cancels it (a newer search, or leaving). A cancelled search shows nothing and leaves no process.
        using var fake = new FakeEngine().Scenario(new { steps = new object[] { new { hang = true } }, exit = 0 });
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            await session.SearchAsync("qwen", null, cts.Token);
            Assert.Equal(SearchPhase.Idle, session.State.Search.Phase);
        }
    }

    [Fact]
    public async Task Search_NewerSearchWins()
    {
        using var fake = new FakeEngine().Fixtures().Case("real/hf-search").LineDelay(200);
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            var first = session.SearchAsync("qwen", 3);
            await Task.Delay(50);
            var second = session.SearchAsync("qwen", 3);
            await Task.WhenAll(first, second);
            Assert.Equal(SearchPhase.Results, session.State.Search.Phase);
        }
    }

    [Fact]
    public async Task Search_RapidTripleReplacement_DispatchesOnlyLatestAfterRelease()
    {
        using var fake = new FakeEngine().Fixtures().Case("real/hf-search").LineDelay(200).Log();
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            var first = session.SearchAsync("first", 3);
            await Wait.UntilAsync(() => host.Long.BusyKind == LlmFitCommandKind.HfSearch);
            var second = session.SearchAsync("second", 4);
            var third = session.SearchAsync("third", 5);
            await Task.WhenAll(first, second, third);
            Assert.Equal(SearchPhase.Results, session.State.Search.Phase);
            Assert.Equal("third", session.State.Search.Query);
            Assert.Equal(5, session.State.Search.Limit);
            Assert.DoesNotContain(fake.LogLines(), l => l.Contains("second", StringComparison.Ordinal));
            Assert.Contains(fake.LogLines(), l => l.Contains("third", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Search_BadOutput_Fails()
    {
        using var fake = new FakeEngine().Scenario(new { steps = new object[] { new { @out = "not llmfit's table\n" } }, exit = 0 });
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            await session.SearchAsync("qwen", null);
            Assert.Equal(SearchPhase.Failed, session.State.Search.Phase);
            Assert.Contains("could not be read", session.State.Search.Message);
        }
    }

    [Fact]
    public async Task Search_NonZeroExit_ShowsLlmfitsError()
    {
        using var fake = new FakeEngine().Fixtures().Case("hf-search/bad-arguments");
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            await session.SearchAsync("qwen", null);
            Assert.Equal(SearchPhase.Failed, session.State.Search.Phase);
            Assert.Contains("did not accept these options", session.State.Search.Message);
        }
    }

    // ---------------- download ----------------

    [Fact]
    public async Task Download_Success_StreamsProgress_AndEndsDone()
    {
        using var fake = new FakeEngine().Fixtures().Case("download/success").LineDelay(1);
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            var percents = new List<string>();
            session.Changed += () => { if (session.State.Download.PercentText is { } p) lock (percents) percents.Add(p); };
            await Started(session.StartDownloadAsync(new DownloadRequest { Model = Repo }));
            await Wait.UntilAsync(() => session.State.Download.Phase != TaskPhase.Running);
            var d = session.State.Download;
            Assert.Equal(TaskPhase.Done, d.Phase);
            Assert.Equal(@"C:\Users\user\AppData\Local\llmfit\models\Qwen2.5-0.5B-Instruct-Q4_K_M.gguf", d.SavedTo);
            Assert.Equal("100.0", d.PercentText);
            Assert.Equal("Download complete!", d.Status);
            lock (percents) Assert.Contains("50.2", percents);
            Assert.Contains(d.Log, l => l.StartsWith("Downloading Qwen2.5-0.5B-Instruct-Q4_K_M.gguf (0.4 GB) to ", StringComparison.Ordinal));
            Assert.DoesNotContain(d.Log, l => l.Contains("% - ", StringComparison.Ordinal));
            Assert.Null(session.State.Busy);
        }
    }

    [Fact]
    public async Task Download_SlowProgress_ShowsAPercentWhileRunning()
    {
        using var fake = new FakeEngine().Fixtures().Case("download/success").LineDelay(250);
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            await Started(session.StartDownloadAsync(new DownloadRequest { Model = Repo }));
            await Wait.UntilAsync(() => session.State.Download is { Phase: TaskPhase.Running, Percent: > 0 and < 100 });
            var mid = session.State;
            Assert.True(mid.DownloadRunning);
            Assert.NotNull(mid.Busy);
            Assert.StartsWith("Downloading", mid.Download.Status);
            await Wait.UntilAsync(() => session.State.Download.Phase != TaskPhase.Running, 30000);
            Assert.Equal(TaskPhase.Done, session.State.Download.Phase);
        }
    }

    [Theory]
    [InlineData("download/mid-stream-failure", "Download failed")]
    [InlineData("download/truncated", "Download failed")]
    [InlineData("download/disk-error", "Download failed")]
    [InlineData("download/network-error", "No GGUF files found in repository 'bartowski/Qwen2.5-0.5B-Instruct-GGUF'.")]
    [InlineData("download/quant-not-found", "No GGUF file found matching quantization")]
    [InlineData("download/output-dir-missing", "--output-dir")]
    [InlineData("download/search-no-results", "No GGUF models found for")]
    public async Task Download_Failures_ShowLlmfitsOwnText(string caseId, string expected)
    {
        using var fake = new FakeEngine().Fixtures().Case(caseId).LineDelay(1);
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            await Started(session.StartDownloadAsync(new DownloadRequest { Model = Repo }));
            await Wait.UntilAsync(() => session.State.Download.Phase != TaskPhase.Running);
            var d = session.State.Download;
            Assert.Equal(TaskPhase.Failed, d.Phase);
            Assert.Contains(d.ErrorLines, l => l.Contains(expected, StringComparison.Ordinal));
            Assert.Null(d.SavedTo);
        }
    }

    [Fact]
    public async Task Download_QuantNotFound_KeepsEveryListedFile()
    {
        using var fake = new FakeEngine().Fixtures().Case("download/quant-not-found");
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            await Started(session.StartDownloadAsync(new DownloadRequest { Model = Repo, Quant = "Q9" }));
            await Wait.UntilAsync(() => session.State.Download.Phase != TaskPhase.Running);
            var expected = File.ReadAllLines(Path.Combine(TestPaths.ModelledFixtures, "download", "quant-not-found.stderr.txt"))
                .Where(l => l.Trim().Length > 0).ToList();
            Assert.All(expected, l => Assert.Contains(l, session.State.Download.ErrorLines));
        }
    }

    [Fact]
    public async Task Download_ExitZeroWithoutSavedTo_IsBadOutput()
    {
        using var fake = new FakeEngine().Scenario(new { steps = new object[] { new { @out = "Fetching available files from x/y...\n" } }, exit = 0 });
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            await Started(session.StartDownloadAsync(new DownloadRequest { Model = "x/y" }));
            await Wait.UntilAsync(() => session.State.Download.Phase != TaskPhase.Running);
            Assert.Equal(TaskPhase.Failed, session.State.Download.Phase);
            Assert.Contains("could not be read", session.State.Download.Message);
        }
    }

    [Fact]
    public async Task Download_Crash_NonZeroExit_Fails()
    {
        using var fake = new FakeEngine().Scenario(new { steps = new object[] { new { err = "thread 'main' panicked\n" } }, exit = 101 });
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            await Started(session.StartDownloadAsync(new DownloadRequest { Model = Repo }));
            await Wait.UntilAsync(() => session.State.Download.Phase != TaskPhase.Running);
            Assert.Equal(TaskPhase.Failed, session.State.Download.Phase);
            Assert.Contains("crashed", session.State.Download.Message);
            Assert.Contains("thread 'main' panicked", session.State.Download.ErrorLines);
        }
    }

    [Fact]
    public async Task Download_HasNoTimeout_ButCancelKillsTheTree()
    {
        // Long commands have no timeout by design (a big download can take hours); Cancel is the way out.
        using var fake = new FakeEngine().Fixtures().Case("download/progress").LineDelay(1).HangAfter().SpawnChild().Log();
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            await Started(session.StartDownloadAsync(new DownloadRequest { Model = Repo }));
            await Wait.UntilAsync(() => fake.LoggedPids("CHILD").Count > 0 && session.State.Download.Percent is not null);
            await Task.Delay(300);
            Assert.Equal(TaskPhase.Running, session.State.Download.Phase);
            session.CancelDownload();
            await Wait.UntilAsync(() => session.State.Download.Phase != TaskPhase.Running);
            Assert.Equal(TaskPhase.Cancelled, session.State.Download.Phase);
            Assert.Contains(".part", session.State.Download.Message);
            foreach (var pid in fake.LoggedPids("PID").Concat(fake.LoggedPids("CHILD")))
                Assert.True(FakeEngine.WaitGone(pid, TimeSpan.FromSeconds(5)), $"process {pid} was left running");
            Assert.False(host.Long.IsRunning);
        }
    }

    [Fact]
    public async Task Download_PassesFlagsAndModelsDir()
    {
        using var fake = new FakeEngine();
        var log = Path.Combine(fake.Dir, "args.txt");
        fake.Scenario(new
        {
            log,
            log_env = new[] { "LLMFIT_MODELS_DIR" },
            steps = new object[] { new { @out = "  Saved to: D:\\m\\a.gguf\n" } },
            exit = 0,
        });
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            session.ModelsDir = @"D:\m";
            await Started(session.StartDownloadAsync(new DownloadRequest { Model = Repo, Quant = "Q4_K_M", Budget = 6.5, OutputDir = @"D:\out" }));
            await Wait.UntilAsync(() => session.State.Download.Phase != TaskPhase.Running);
            var text = File.ReadAllText(log);
            Assert.Contains("ARGS --no-dashboard|download|--quant=Q4_K_M|--budget=6.5|--output-dir=D:\\out|--json|--|" + Repo, text);
            Assert.Contains("ENV LLMFIT_MODELS_DIR=D:\\m", text);
            Assert.Equal(TaskPhase.Done, session.State.Download.Phase);
        }
    }

    [Fact]
    public async Task Download_WithNoNetwork_IsRefused()
    {
        using var fake = new FakeEngine().Fixtures().Case("download/success").Log();
        var (session, host, net, _) = Make(fake);
        using (host)
        {
            net.IsAvailable = false;
            var refused = await session.StartDownloadAsync(new DownloadRequest { Model = Repo });
            Assert.False(refused.Started);
            Assert.Contains("no network", refused.Reason);
            Assert.Equal(TaskPhase.Idle, session.State.Download.Phase);
            Assert.Empty(fake.LogLines());
        }
    }

    [Theory]
    [MemberData(nameof(ModelledCases), "download")]
    public async Task Download_EveryModelledCase_EndsInItsState(string caseName, string endsWith)
    {
        using var fake = new FakeEngine().Fixtures().Case("download/" + caseName).LineDelay(1);
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            await Started(session.StartDownloadAsync(new DownloadRequest { Model = Repo }));
            if (endsWith == "cancelled")
            {
                await Task.Delay(300);
                session.CancelDownload();
            }
            await Wait.UntilAsync(() => session.State.Download.Phase != TaskPhase.Running);
            var expected = endsWith switch { "done" => TaskPhase.Done, "failed" => TaskPhase.Failed, _ => TaskPhase.Cancelled };
            Assert.Equal(expected, session.State.Download.Phase);
        }
    }

    public static TheoryData<string, string> ModelledCases(string command)
    {
        var d = new TheoryData<string, string>();
        using var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(TestPaths.ModelledFixtures, "manifest.json")));
        foreach (var e in doc.RootElement.EnumerateArray())
            if (e.GetProperty("command").GetString() == command)
                d.Add(e.GetProperty("case").GetString()!, e.GetProperty("endsWith").GetString()!);
        return d;
    }

    // ---------------- download --list ----------------

    private const string ListText =
        "Fetching available files from bartowski/Qwen2.5-0.5B-Instruct-GGUF...\n\n" +
        "Available GGUF files in bartowski/Qwen2.5-0.5B-Instruct-GGUF:\n" +
        "Filename                                                           Size\n" +
        "------------------------------------------------------------------------\n" +
        "Qwen2.5-0.5B-Instruct-Q4_K_M.gguf                                       398 MB\n" +
        "Qwen2.5-0.5B-Instruct-f16.gguf                                          1.2 GB\n";

    [Fact]
    public void FileList_ParsesLlmfitsTable()
    {
        var (repo, rows) = GgufFileList.Parse(ListText.Split('\n'));
        Assert.Equal(Repo, repo);
        Assert.Equal(2, rows.Count);
        Assert.Equal(new GgufFileRow("Qwen2.5-0.5B-Instruct-Q4_K_M.gguf", "398 MB"), rows[0]);
        Assert.Equal(new GgufFileRow("Qwen2.5-0.5B-Instruct-f16.gguf", "1.2 GB"), rows[1]);
        Assert.Throws<LlmFitFormatException>(() => GgufFileList.Parse(["something else"]));
    }

    [Fact]
    public async Task FileList_ThroughTheFake_ShowsRows_AndFreesTheSlot()
    {
        using var fake = new FakeEngine().Scenario(new { steps = new object[] { new { @out = ListText } }, exit = 0 });
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            await Started(session.ListFilesAsync(Repo));
            await Wait.UntilAsync(() => session.State.Files.Phase != TaskPhase.Running);
            Assert.Equal(TaskPhase.Done, session.State.Files.Phase);
            Assert.Equal(2, session.State.Files.Rows.Count);
            Assert.False(host.Long.IsRunning);
        }
    }

    [Fact]
    public async Task FileList_RepoWithoutGguf_ShowsLlmfitsText()
    {
        using var fake = new FakeEngine().Fixtures().Case("download/network-error");
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            await Started(session.ListFilesAsync(Repo));
            await Wait.UntilAsync(() => session.State.Files.Phase != TaskPhase.Running);
            Assert.Equal(TaskPhase.Failed, session.State.Files.Phase);
            Assert.Contains("Make sure this is a valid GGUF repository on HuggingFace.", session.State.Files.ErrorLines);
        }
    }

    // ---------------- run --server ----------------

    [Fact]
    public async Task Server_StartAndStop_ShowsWhereItRuns_AndLeavesNoProcess()
    {
        using var fake = new FakeEngine().Fixtures().Case("run/server-running").HangAfter().SpawnChild().Log();
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            await Started(session.StartServerAsync(new RunRequest { Model = ModelFile, Port = 8080 }));
            await Wait.UntilAsync(() => session.State.Server.Phase == ServerPhase.Running && fake.LoggedPids("CHILD").Count > 0);
            var s = session.State.Server;
            Assert.Equal("8080", s.Port);
            Assert.Equal(@"Starting llama-server on port 8080 with C:\Users\user\AppData\Local\llmfit\models\Qwen2.5-0.5B-Instruct-Q4_K_M.gguf...", s.StartLine);
            Assert.True(session.State.ServerRunning);
            Assert.NotNull(session.State.Busy);

            // While the server runs, every other long task is refused with a reason.
            var busy = await session.StartDownloadAsync(new DownloadRequest { Model = Repo });
            Assert.False(busy.Started);
            Assert.Contains("Another long task", busy.Reason);

            session.StopServer();
            await Wait.UntilAsync(() => session.State.Server.Phase != ServerPhase.Running);
            Assert.Equal(ServerPhase.Stopped, session.State.Server.Phase);
            foreach (var pid in fake.LoggedPids("PID").Concat(fake.LoggedPids("CHILD")))
                Assert.True(FakeEngine.WaitGone(pid, TimeSpan.FromSeconds(5)), $"process {pid} was left running");
            Assert.Null(session.State.Busy);
        }
    }

    [Fact]
    public async Task Server_ListeningLine_IsShownAsLlamaServerPrintedIt()
    {
        using var fake = new FakeEngine().Scenario(new
        {
            steps = new object[]
            {
                new { @out = "Starting llama-server on port 8081 with C:\\m\\a.gguf...\n" },
                new { err = "main: server is listening on http://127.0.0.1:8081 - starting the main loop\n" },
                new { hang = true },
            },
            exit = 0,
        });
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            await Started(session.StartServerAsync(new RunRequest { Model = "a", Port = 8081 }));
            await Wait.UntilAsync(() => session.State.Server.ListeningLine is not null);
            Assert.Equal("main: server is listening on http://127.0.0.1:8081 - starting the main loop", session.State.Server.ListeningLine);
            Assert.Equal("8081", session.State.Server.Port);
            session.StopServer();
            await Wait.UntilAsync(() => session.State.Server.Phase == ServerPhase.Stopped);
        }
    }

    [Theory]
    [InlineData("run/server-missing", "llama-server not found in PATH.")]
    [InlineData("run/llamacpp-missing", "llama-cli not found in PATH.")]
    [InlineData("run/model-not-found", "Model 'llama-3.2-3b-instruct' not found.")]
    public async Task Server_Errors_ShowLlmfitsOwnLines(string caseId, string firstLine)
    {
        using var fake = new FakeEngine().Fixtures().Case(caseId);
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            await Started(session.StartServerAsync(new RunRequest { Model = "llama-3.2-3b-instruct" }));
            await Wait.UntilAsync(() => session.State.Server.Phase is not (ServerPhase.Starting or ServerPhase.Running));
            var s = session.State.Server;
            Assert.Equal(ServerPhase.Failed, s.Phase);
            Assert.Equal(firstLine, s.ErrorLines[0]);
            var expected = File.ReadAllLines(Path.Combine(TestPaths.ModelledFixtures, caseId + ".stderr.txt"));
            Assert.Equal(expected.Where(l => l.Length > 0), s.ErrorLines.Where(l => l.Length > 0));
        }
    }

    [Fact]
    public async Task Server_EndingByItself_IsEnded()
    {
        using var fake = new FakeEngine().Fixtures().Case("run/success");
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            await Started(session.StartServerAsync(new RunRequest { Model = ModelFile }));
            await Wait.UntilAsync(() => session.State.Server.Phase is not (ServerPhase.Starting or ServerPhase.Running));
            Assert.Equal(ServerPhase.Ended, session.State.Server.Phase);
        }
    }

    [Fact]
    public async Task Server_PassesPortLayersContextAndModelsDir()
    {
        using var fake = new FakeEngine();
        var log = Path.Combine(fake.Dir, "args.txt");
        fake.Scenario(new { log, log_env = new[] { "LLMFIT_MODELS_DIR" }, steps = Array.Empty<object>(), exit = 0 });
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            session.ModelsDir = @"D:\models";
            await Started(session.StartServerAsync(new RunRequest { Model = ModelFile, Port = 9000, Ngl = 20, CtxSize = 8192 }));
            await Wait.UntilAsync(() => session.State.Server.Phase is not (ServerPhase.Starting or ServerPhase.Running));
            var text = File.ReadAllText(log);
            Assert.Contains($"ARGS --no-dashboard|run|--server|--port=9000|--ngl=20|--ctx-size=8192|--json|--|{ModelFile}", text);
            Assert.Contains(@"ENV LLMFIT_MODELS_DIR=D:\models", text);
        }
    }

    // ---------------- chat in a terminal ----------------

    [Fact]
    public void Chat_BuildsCmdKeepingTheWindowOpen_WithSettingsApplied()
    {
        var exe = FakeEngine.Exe;
        var defaults = new EngineDefaults
        {
            LlamaCppPath = @"C:\tools\llama.cpp",
            Environment = new Dictionary<string, string?> { ["OLLAMA_HOST"] = "http://h:1", ["NOT_ALLOWED"] = "x" },
        };
        var start = ChatTerminal.Build(exe, defaults, new RunRequest { Model = "qwen 0.5b", Ngl = 10, CtxSize = 2048 }, @"D:\m", out var why);
        Assert.NotNull(start);
        Assert.Null(why);
        Assert.EndsWith("cmd.exe", start!.FileName, StringComparison.OrdinalIgnoreCase);
        Assert.False(start.UseShellExecute);
        Assert.False(start.CreateNoWindow);
        Assert.False(start.RedirectStandardOutput);
        Assert.StartsWith("/d /v:off /s /k \"\"" + exe + "\" \"--no-dashboard\" \"--llama-cpp-path=C:\\tools\\llama.cpp\" \"run\"", start.Arguments);
        Assert.EndsWith("\"--ngl=10\" \"--ctx-size=2048\" \"--json\" \"--\" \"qwen 0.5b\"\"", start.Arguments);
        Assert.DoesNotContain("--server", start.Arguments);
        Assert.Equal(@"D:\m", start.Environment["LLMFIT_MODELS_DIR"]);
        Assert.Equal("http://h:1", start.Environment["OLLAMA_HOST"]);
        Assert.False(start.Environment.TryGetValue("NOT_ALLOWED", out var na) && na == "x");
    }

    [Theory]
    [InlineData("a\"b")]
    [InlineData("%PATH%")]
    [InlineData("a\nb")]
    public void Chat_RefusesWhatCmdWouldRead(string model)
    {
        Assert.Null(ChatTerminal.Build(FakeEngine.Exe, EngineDefaults.None, new RunRequest { Model = model }, null, out var why));
        Assert.Contains("cannot pass", why);
    }

    [Fact]
    public void Chat_EngineMissing_SaysSo()
    {
        Assert.Null(ChatTerminal.Build(@"C:\nowhere\llmfit.exe", EngineDefaults.None, new RunRequest { Model = "a" }, null, out var why));
        Assert.Contains("was not found", why);
    }

    [Fact]
    public async Task Chat_DoesNotTakeTheLongTaskSlot()
    {
        using var fake = new FakeEngine().Fixtures().Case("download/success").LineDelay(1);
        var (session, host, _, term) = Make(fake);
        using (host)
        {
            Assert.True(session.OpenChat(new RunRequest { Model = ModelFile }, out var why), why);
            Assert.Single(term.Opened);
            Assert.True(session.State.Chat.Opened);
            Assert.False(host.Long.IsRunning);
            await Started(session.StartDownloadAsync(new DownloadRequest { Model = Repo }));
            await Wait.UntilAsync(() => session.State.Download.Phase != TaskPhase.Running);
        }
    }

    // ---------------- UI walk state data ----------------

    [Fact]
    public void StateData_EveryGetModelsWalkState_Reads()
    {
        var files = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "ui-states"), "get-models-*.json");
        Assert.NotEmpty(files);
        foreach (var f in files)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(f), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            Assert.Equal("GetModels", doc.RootElement.GetProperty("page").GetString());
            var data = doc.RootElement.TryGetProperty("data", out var d) ? d : (JsonElement?)null;
            var s = GetModelsStateData.FromJson(data);
            Assert.NotNull(s);
            if (data is { } x && x.TryGetProperty("hfSearchText", out var hf))
            {
                var parsed = HfSearchResult.Parse(hf.GetString()!);
                Assert.Equal(parsed.NoResults ? SearchPhase.NoResults : SearchPhase.Results, s.Search.Phase);
                Assert.Equal(parsed.Rows.Count, s.Search.Rows.Count);
            }
            if (data is { } y && y.TryGetProperty("downloadListText", out _)) Assert.NotEmpty(s.Files.Rows);
        }
    }
}
