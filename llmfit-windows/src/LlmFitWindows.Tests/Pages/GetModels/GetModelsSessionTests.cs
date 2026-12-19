using System.Collections.Concurrent;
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

/// <summary>A fake terminal session the test controls.</summary>
internal sealed class FakeTerminalSession : ITerminalSession
{
    private readonly TaskCompletionSource _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public bool Stopped { get; private set; }
    public Task Exited => _exited.Task;
    public void Stop() { Stopped = true; _exited.TrySetResult(); }
    public void Complete() => _exited.TrySetResult();
    public void Dispose() => _exited.TrySetResult();
}

/// <summary>Records what "Chat in a terminal" would start, and returns a controllable fake session.</summary>
internal sealed class RecordingTerminal : ITerminalLauncher
{
    public List<ProcessStartInfo> Opened { get; } = [];
    public List<FakeTerminalSession> Sessions { get; } = [];

    public ITerminalSession? TryOpen(ProcessStartInfo start, out string? reason)
    {
        Opened.Add(start);
        var session = new FakeTerminalSession();
        Sessions.Add(session);
        reason = null;
        return session;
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
    public void SearchView_OverTheRealNoResultsFixture_ExplainsBothPossibilities()
    {
        var text = File.ReadAllText(Path.Combine(TestPaths.RealFixtures, "hf-search-none.txt"));
        var s = GetModelsStateData.FromSearchText(new SearchState(), text);
        Assert.Equal(SearchPhase.NoResults, s.Phase);
        Assert.Contains("Hugging Face cannot be reached or reports an error", s.Message);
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

    [Theory]
    [InlineData("hf-search/no-results")]
    [InlineData("hf-search/no-network")]
    [InlineData("hf-search/http-error")]
    public async Task Search_NoResults_WithNetworkAvailable_ExplainsBothPossibilities(string caseId)
    {
        using var fake = new FakeEngine().Fixtures().Case(caseId);
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            await session.SearchAsync("qwen2.5 gguf", null);
            Assert.Equal(SearchPhase.NoResults, session.State.Search.Phase);
            var message = session.State.Search.Message;
            Assert.Contains("Hugging Face cannot be reached or reports an error", message);
            Assert.Contains("no GGUF models", message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("firewall or proxy", message);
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
            Assert.DoesNotContain(d.Log, l => l.Contains("brew", StringComparison.Ordinal));
            Assert.Contains("  Install llama.cpp to run this model:", d.Log);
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
            Assert.Equal("Download stopped.", session.State.Download.Message);
            Assert.DoesNotContain(".part", session.State.Download.Message, StringComparison.OrdinalIgnoreCase);
            Assert.NotEmpty(session.State.Download.Log);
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
    public async Task Download_ShardedModel_PreservesSaveLine_AndUsesPrimaryShardForRun()
    {
        var shardedOut =
            "  Saved 3 shards to: D:\\models\n" +
            "    qwen-00001-of-00003.gguf\n" +
            "    qwen-00002-of-00003.gguf\n" +
            "    qwen-00003-of-00003.gguf\n";
        using var fake = new FakeEngine().Scenario(new { steps = new object[] { new { @out = shardedOut } }, exit = 0 });
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            await Started(session.StartDownloadAsync(new DownloadRequest { Model = Repo }));
            await Wait.UntilAsync(() => session.State.Download.Phase != TaskPhase.Running);
            var d = session.State.Download;
            Assert.Equal(TaskPhase.Done, d.Phase);
            Assert.True(d.IsSharded);
            Assert.Equal("Saved 3 shards to: D:\\models", d.SavedLine);
            Assert.Equal(@"D:\models", d.SavedTo);
            Assert.Equal(@"D:\models\qwen-00001-of-00003.gguf", d.RunTarget);
        }
    }

    [Fact]
    public async Task Download_ShardedModelWithoutShardList_DoesNotUseDirAsRunTarget()
    {
        using var fake = new FakeEngine().Scenario(new { steps = new object[] { new { @out = "  Saved 2 shards to: D:\\models\n" } }, exit = 0 });
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            await Started(session.StartDownloadAsync(new DownloadRequest { Model = Repo }));
            await Wait.UntilAsync(() => session.State.Download.Phase != TaskPhase.Running);
            var d = session.State.Download;
            Assert.Equal(TaskPhase.Done, d.Phase);
            Assert.True(d.IsSharded);
            Assert.Equal("Saved 2 shards to: D:\\models", d.SavedLine);
            Assert.Null(d.RunTarget);
        }
    }

    /// <summary>The end of a download is written down under the lock the window needs, so nothing there may look at the
    /// disk: the folder can be on a network drive that went away. The path here is one that a look would turn down.</summary>
    [Fact]
    public async Task Download_End_TakesLlmfitsWord_WithoutALookAtTheDisk()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { steps = new object[] { new { @out = $"  Saved to: {fake.Dir}\n" } }, exit = 0 });
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            await Started(session.StartDownloadAsync(new DownloadRequest { Model = Repo }));
            await Wait.UntilAsync(() => session.State.Download.Phase != TaskPhase.Running);
            var d = session.State.Download;
            Assert.Equal(TaskPhase.Done, d.Phase);
            Assert.Equal("Saved to: " + fake.Dir, d.SavedLine);
            Assert.Equal(fake.Dir, d.RunTarget);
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
    public async Task FileList_CarriesResolvedRepoInsteadOfQuery()
    {
        using var fake = new FakeEngine().Scenario(new { steps = new object[] { new { @out = ListText } }, exit = 0 });
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            await Started(session.ListFilesAsync("qwen2.5"));
            await Wait.UntilAsync(() => session.State.Files.Phase != TaskPhase.Running);
            Assert.Equal(TaskPhase.Done, session.State.Files.Phase);
            Assert.Equal(Repo, session.State.Files.Repo);
            Assert.Equal(2, session.State.Files.Rows.Count);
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
            Assert.Equal(Repo, session.State.Files.RepositoryWithoutGguf);

            await Started(session.StartDownloadAsync(new DownloadRequest { Model = "qwen2.5" }));
            await Wait.UntilAsync(() => session.State.Download.Phase != TaskPhase.Running);
            Assert.Equal(Repo, session.State.Download.RepositoryWithoutGguf); // the one llmfit names, not the typed word
        }
    }

    // ---------------- run --server ----------------

    [Fact]
    public async Task Server_StartAndStop_StaysStartingUntilListening_AndLeavesNoProcess()
    {
        using var fake = new FakeEngine().Fixtures().Case("run/server-running").HangAfter().SpawnChild().Log();
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            await Started(session.StartServerAsync(new RunRequest { Model = ModelFile, Port = 8080 }));
            await Wait.UntilAsync(() => session.State.Server.StartLine is not null && fake.LoggedPids("CHILD").Count > 0);
            var s = session.State.Server;
            Assert.Equal(ServerPhase.Starting, s.Phase);
            Assert.Equal("8080", s.Port);
            Assert.Equal(@"Starting llama-server on port 8080 with C:\Users\user\AppData\Local\llmfit\models\Qwen2.5-0.5B-Instruct-Q4_K_M.gguf...", s.StartLine);
            Assert.True(session.State.ServerRunning);
            Assert.NotNull(session.State.Busy);

            // While the server starts or runs, every other long task is refused with a reason.
            var busy = await session.StartDownloadAsync(new DownloadRequest { Model = Repo });
            Assert.False(busy.Started);
            Assert.Contains("Another long task", busy.Reason);

            session.StopServer();
            await Wait.UntilAsync(() => session.State.Server.Phase != ServerPhase.Starting);
            Assert.Equal(ServerPhase.Stopped, session.State.Server.Phase);
            foreach (var pid in fake.LoggedPids("PID").Concat(fake.LoggedPids("CHILD")))
                Assert.True(FakeEngine.WaitGone(pid, TimeSpan.FromSeconds(5)), $"process {pid} was left running");
            Assert.Null(session.State.Busy);
        }
    }

    [Fact]
    public async Task Server_ListeningLine_TransitionsFromStartingToRunning()
    {
        const string startLine = @"Starting llama-server on port 8081 with C:\m\a.gguf...";
        const string listeningLine = "main: server is listening on http://127.0.0.1:8081 - starting the main loop";
        using var fake = new FakeEngine().Scenario(new
        {
            // One pipe preserves the line order, even when both arrive before the test can observe them.
            steps = new object[] { new { @out = startLine + "\n" + listeningLine + "\n" }, new { hang = true } },
            exit = 0,
        });
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            var snapshots = new ConcurrentQueue<ServerState>();
            session.Changed += () => snapshots.Enqueue(session.State.Server);

            await Started(session.StartServerAsync(new RunRequest { Model = "a", Port = 8081 }));
            await Wait.UntilAsync(() => snapshots.Any(state => state.Phase == ServerPhase.Running));

            var states = snapshots.ToArray();
            var firstRunning = Array.FindIndex(states, state => state.Phase == ServerPhase.Running);
            Assert.Contains(states.Take(firstRunning), state =>
                state.Phase == ServerPhase.Starting && state.StartLine == startLine && state.ListeningLine is null);
            Assert.Equal(listeningLine, states[firstRunning].ListeningLine);
            Assert.Equal("8081", states[firstRunning].Port);
            session.StopServer();
            await Wait.UntilAsync(() => session.State.Server.Phase == ServerPhase.Stopped);
        }
    }

    [Fact]
    public async Task Server_EarlyExitAfterStartLine_NeverShowsRunning_AndKeepsFailureOutput()
    {
        using var fake = new FakeEngine().Scenario(new
        {
            steps = new object[]
            {
                new { @out = "Starting llama-server on port 8080 with C:\\m\\a.gguf...\n" },
                new { err = "srv: failed to bind port 8080: address already in use\n" },
            },
            exit = 1,
        });
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            var sawRunning = false;
            session.Changed += () => { if (session.State.Server.Phase == ServerPhase.Running) sawRunning = true; };
            await Started(session.StartServerAsync(new RunRequest { Model = "a", Port = 8080 }));
            await Wait.UntilAsync(() => session.State.Server.Phase is not (ServerPhase.Starting or ServerPhase.Running));
            Assert.False(sawRunning);
            Assert.Equal(ServerPhase.Failed, session.State.Server.Phase);
            Assert.Contains("srv: failed to bind port 8080: address already in use", session.State.Server.ErrorLines);
            Assert.NotEmpty(session.State.Server.Log);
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
            // Every line except llmfit's hint for Homebrew, which Windows does not have.
            Assert.Equal(expected.Where(l => l.Length > 0 && !l.Contains("brew", StringComparison.Ordinal)), s.ErrorLines.Where(l => l.Length > 0));
            Assert.DoesNotContain(s.Log, l => l.Contains("brew", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Server_EndingByItself_IsEnded()
    {
        using var fake = new FakeEngine().Scenario(new
        {
            steps = new object[]
            {
                new { @out = "Starting llama-server on port 8080 with C:\\m\\a.gguf...\n" },
            },
            exit = 0,
        });
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            await Started(session.StartServerAsync(new RunRequest { Model = ModelFile }));
            await Wait.UntilAsync(() => session.State.Server.Phase is not (ServerPhase.Starting or ServerPhase.Running));
            Assert.Equal(ServerPhase.Ended, session.State.Server.Phase);
        }
    }

    [Fact]
    public void CliNumber_ValidatesAgainstCliTypesWithoutRoundingOrClamping()
    {
        // Blank leaves llmfit's default (null).
        Assert.True(CliNumber.TryParseUnsigned("", 0, uint.MaxValue, out var emptyU, out _, "runs"));
        Assert.Null(emptyU);
        Assert.True(CliNumber.TryParseInt32("   ", out var emptyI, out _, "ngl"));
        Assert.Null(emptyI);
        Assert.True(CliNumber.TryParseDouble("", out var emptyD, out _, "budget"));
        Assert.Null(emptyD);

        // Floats are rejected for integer flags instead of rounded.
        Assert.False(CliNumber.TryParseUnsigned("3.5", 0, uint.MaxValue, out _, out _, "runs"));
        Assert.False(CliNumber.TryParseInt32("3.5", out _, out _, "ngl"));

        // Zero and large valid CLI values are accepted without GUI-only caps.
        Assert.True(CliNumber.TryParseUnsigned("0", 0, uint.MaxValue, out var zeroCtx, out _, "ctx"));
        Assert.Equal(0UL, zeroCtx);
        Assert.True(CliNumber.TryParseUnsigned("3000000000", 0, uint.MaxValue, out var bigCtx, out _, "ctx"));
        Assert.Equal(3000000000UL, bigCtx);
        Assert.True(CliNumber.TryParseUnsigned("250", 0, ulong.MaxValue, out var bigLimit, out _, "limit"));
        Assert.Equal(250UL, bigLimit);
        Assert.True(CliNumber.TryParseInt32("2000", out var bigNgl, out _, "ngl"));
        Assert.Equal(2000, bigNgl);
        Assert.True(CliNumber.TryParseDouble("8192.5", out var bigBudget, out _, "budget"));
        Assert.Equal(8192.5, bigBudget);

        // Out-of-range values for u16 / u32 / negative unsigned are rejected.
        Assert.False(CliNumber.TryParseUnsigned("70000", 0, ushort.MaxValue, out _, out _, "port"));
        Assert.False(CliNumber.TryParseUnsigned("-1", 0, uint.MaxValue, out _, out _, "runs"));
        Assert.False(CliNumber.TryParseDouble("NaN", out _, out _, "budget"));
    }

    [Theory]
    [InlineData("de-DE", "8,5", 8.5)]
    [InlineData("de-DE", "8.5", 8.5)]
    [InlineData("en-GB", "8.5", 8.5)]
    [InlineData("en-GB", "1,000", null)]
    public void CliNumber_TakesTheDecimalCommaOfTheWindowsLanguage(string language, string text, double? expected)
    {
        var before = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo(language);
        try
        {
            Assert.Equal(expected is not null, CliNumber.TryParseDouble(text, out var value, out _, "budget"));
            Assert.Equal(expected, value);
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = before; }
    }

    [Fact]
    public async Task ServerAndChat_PassZeroAndFullU32CtxSize_ToFakeEngine()
    {
        using var fake = new FakeEngine();
        var log = Path.Combine(fake.Dir, "args.txt");
        fake.Scenario(new { log, steps = Array.Empty<object>(), exit = 0 });
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            await Started(session.StartServerAsync(new RunRequest { Model = ModelFile, Port = 0, Ngl = 2000, CtxSizeU32 = 0 }));
            await Wait.UntilAsync(() => session.State.Server.Phase is not (ServerPhase.Starting or ServerPhase.Running));

            await Started(session.StartServerAsync(new RunRequest { Model = ModelFile, Port = 8080, CtxSizeU32 = 3_000_000_000u }));
            await Wait.UntilAsync(() => session.State.Server.Phase is not (ServerPhase.Starting or ServerPhase.Running));

            var text = File.ReadAllText(log);
            Assert.Contains($"ARGS --no-dashboard|run|--server|--port=0|--ngl=2000|--ctx-size=0|--json|--|{ModelFile}", text);
            Assert.Contains($"ARGS --no-dashboard|run|--server|--port=8080|--ctx-size=3000000000|--json|--|{ModelFile}", text);
        }

        // Also run Chat mode through the real launcher and verify the fake engine receives literal --ctx-size=3000000000.
        using var chatFake = new FakeEngine();
        var chatLog = Path.Combine(chatFake.Dir, "chat-args.txt");
        chatFake.Scenario(new { log = chatLog, steps = Array.Empty<object>(), exit = 0 });
        var psi = ChatTerminal.Build(FakeEngine.Exe, EngineDefaults.None,
            new RunRequest { Model = ModelFile, CtxSizeU32 = 3_000_000_000u }, null, out var why);
        Assert.NotNull(psi);
        Assert.Null(why);
        Assert.Contains("\"--ctx-size=3000000000\"", psi!.Arguments);

        ConsoleTerminalLauncher.HideWindowForTests = true;
        try
        {
            using var chatSession = new ConsoleTerminalLauncher().TryOpen(psi, out var openWhy);
            Assert.NotNull(chatSession);
            Assert.Null(openWhy);
            await chatSession!.Exited.WaitAsync(TimeSpan.FromSeconds(15));
            chatSession.Stop();
            var chatText = File.ReadAllText(chatLog);
            Assert.Contains($"ARGS --no-dashboard|run|--ctx-size=3000000000|--json|--|{ModelFile}", chatText);
        }
        finally
        {
            ConsoleTerminalLauncher.HideWindowForTests = false;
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
    public async Task Chat_UsesVersionGate_SharedSlot_AndStopsOnStopOrHostDispose()
    {
        // Obsolete engine is refused by the version gate before opening any terminal.
        using (var oldFake = new FakeEngine().Version("llmfit 1.1.22"))
        {
            var (oldSession, oldHost, _, oldTerm) = Make(oldFake);
            using (oldHost)
            {
                var refused = await oldSession.OpenChatAsync(new RunRequest { Model = ModelFile });
                Assert.False(refused.Opened);
                Assert.Contains("1.1.22", refused.Reason);
                Assert.Empty(oldTerm.Opened);
            }
        }

        using var fake = new FakeEngine().Fixtures().Case("download/success").LineDelay(1);
        var (session, host, _, term) = Make(fake);
        using (host)
        {
            var started = await session.OpenChatAsync(new RunRequest { Model = ModelFile });
            Assert.True(started.Opened, started.Reason);
            Assert.Single(term.Opened);
            Assert.True(session.State.Chat.Opened);
            Assert.True(session.State.ChatRunning);
            Assert.Equal(LlmFitCommandKind.Run, host.Long.BusyKind);
            Assert.NotNull(session.State.Busy);

            // While chat is open, conflicting tasks and a second chat are refused.
            var downloadBusy = await session.StartDownloadAsync(new DownloadRequest { Model = Repo });
            Assert.False(downloadBusy.Started);
            Assert.Contains("Another long task", downloadBusy.Reason);
            var secondChat = await session.OpenChatAsync(new RunRequest { Model = ModelFile });
            Assert.False(secondChat.Opened);
            Assert.True(session.State.ChatRunning);

            session.StopChat();
            await Wait.UntilAsync(() => !session.State.ChatRunning && host.Long.BusyKind is null);
            Assert.True(term.Sessions[0].Stopped);
            Assert.Null(session.State.Busy);

            // Disposing the host (app close) stops an active chat too.
            var reopened = await session.OpenChatAsync(new RunRequest { Model = ModelFile });
            Assert.True(reopened.Opened, reopened.Reason);
            Assert.True(session.State.ChatRunning);
            host.Dispose();
            await Wait.UntilAsync(() => term.Sessions[1].Stopped);
            Assert.True(term.Sessions[1].Stopped);
        }
    }

    [Fact]
    public async Task ConsoleTerminalLauncher_ContainsProcessTreeInJob_AndStopEndsChildren()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { log = fake.LogFile, spawn_child = true, steps = new object[] { new { hang = true } }, exit = 0 });
        var psi = ChatTerminal.Build(FakeEngine.Exe, EngineDefaults.None, new RunRequest { Model = ModelFile }, null, out var why);
        Assert.NotNull(psi);
        Assert.Null(why);
        ConsoleTerminalLauncher.HideWindowForTests = true;
        try
        {
            var launcher = new ConsoleTerminalLauncher();
            using var session = launcher.TryOpen(psi!, out var openWhy);
            Assert.NotNull(session);
            Assert.Null(openWhy);
            await Wait.UntilAsync(() => fake.LoggedPids("CHILD").Count > 0, 15000);
            session!.Stop();
            await session.Exited.WaitAsync(TimeSpan.FromSeconds(10));
            foreach (var pid in fake.LoggedPids("PID").Concat(fake.LoggedPids("CHILD")))
                Assert.True(FakeEngine.WaitGone(pid, TimeSpan.FromSeconds(5)), $"chat process {pid} was left running");
        }
        finally
        {
            ConsoleTerminalLauncher.HideWindowForTests = false;
        }
    }

    private sealed class CapturingConsoleLauncher : ITerminalLauncher
    {
        private readonly ConsoleTerminalLauncher _inner = new();
        public ConsoleTerminalLauncher.ConsoleTerminalSession? Last { get; private set; }

        public ITerminalSession? TryOpen(ProcessStartInfo start, out string? reason)
        {
            var s = _inner.TryOpen(start, out reason);
            Last = s as ConsoleTerminalLauncher.ConsoleTerminalSession;
            return s;
        }
    }

    [Fact]
    public async Task ConsoleTerminalLauncher_EngineExitFreesSlotWhileConsoleStaysOpen()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new
        {
            log = fake.LogFile,
            steps = new object[] { new { err = "Model 'missing' not found.\n" } },
            exit = 1,
        });
        var launcher = new CapturingConsoleLauncher();
        ConsoleTerminalLauncher.HideWindowForTests = true;
        ConsoleTerminalLauncher.ConsoleTerminalSession? captured = null;
        try
        {
            using var host = fake.Host();
            var session = new GetModelsSession(host, new TestNetwork(), launcher);

            var chat = await session.OpenChatAsync(new RunRequest { Model = ModelFile });
            Assert.True(chat.Opened, chat.Reason);
            captured = launcher.Last;
            Assert.NotNull(captured);
            var consolePid = captured!.ProcessId;

            // llmfit exits right away while cmd /k stays open so output stays readable.
            await Wait.UntilAsync(() => !session.State.ChatRunning && host.Long.BusyKind is null, 15000);
            Assert.False(captured.HasConsoleExited);
            Assert.False(Process.GetProcessById(consolePid).HasExited);
            Assert.Null(session.State.Busy);
            Assert.Contains($"ARGS --no-dashboard|run|--json|--|{ModelFile}", File.ReadAllText(fake.LogFile));

            // With cmd /k still open, a Download is no longer blocked by the ended chat.
            fake.Scenario(new
            {
                steps = new object[] { new { @out = "  Saved to: D:\\m\\after-chat.gguf\n" } },
                exit = 0,
            });
            var dl = await session.StartDownloadAsync(new DownloadRequest { Model = Repo });
            Assert.True(dl.Started, dl.Reason);
            await Wait.UntilAsync(() => session.State.Download.Phase == TaskPhase.Done, 15000);
            Assert.False(Process.GetProcessById(consolePid).HasExited);

            // Clean up the hidden test console window.
            captured.Stop();
            captured.Dispose();
            captured = null;
            Assert.True(FakeEngine.WaitGone(consolePid, TimeSpan.FromSeconds(5)), $"console {consolePid} stayed alive");
        }
        finally
        {
            captured?.Stop();
            captured?.Dispose();
            ConsoleTerminalLauncher.HideWindowForTests = false;
        }
    }

    [Fact]
    public async Task CancelDuringColdVersionCheck_PreventsDownloadListAndServerLaunch()
    {
        using var fake = new FakeEngine().VersionDelay(3000);
        fake.Scenario(new { log = fake.LogFile, steps = new object[] { new { hang = true } }, exit = 0 });
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            var downloadTask = session.StartDownloadAsync(new DownloadRequest { Model = Repo });
            await Wait.UntilAsync(() => session.State.Download.Phase == TaskPhase.Running);
            session.CancelDownload();
            var dl = await downloadTask;
            Assert.False(dl.Started);
            Assert.Equal(TaskPhase.Cancelled, session.State.Download.Phase);

            var filesTask = session.ListFilesAsync(Repo);
            await Wait.UntilAsync(() => session.State.Files.Phase == TaskPhase.Running);
            session.CancelDownload();
            var fl = await filesTask;
            Assert.False(fl.Started);
            Assert.Equal(TaskPhase.Cancelled, session.State.Files.Phase);

            var serverTask = session.StartServerAsync(new RunRequest { Model = ModelFile });
            await Wait.UntilAsync(() => session.State.Server.Phase == ServerPhase.Starting);
            session.StopServer();
            var sv = await serverTask;
            Assert.False(sv.Started);
            Assert.Equal(ServerPhase.Stopped, session.State.Server.Phase);

            Assert.DoesNotContain(fake.LogLines(), l => l.Contains("download", StringComparison.Ordinal) || l.Contains("run", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task PendingDownloadServerAndChat_ReserveSharedSlotDuringColdVersionCheck()
    {
        using var fake = new FakeEngine().VersionDelay(1500);
        fake.Scenario(new { log = fake.LogFile, steps = new object[] { new { hang = true } }, exit = 0 });
        var (session, host, _, term) = Make(fake);
        using (host)
        {
            var dlTask = session.StartDownloadAsync(new DownloadRequest { Model = Repo });
            await Wait.UntilAsync(() => session.State.Download.Phase == TaskPhase.Running && host.Long.BusyKind is not null);
            Assert.Equal(LlmFitCommandKind.Download, host.Long.BusyKind);
            session.CancelDownload();
            Assert.False((await dlTask).Started);
            Assert.Null(host.Long.BusyKind);

            var svTask = session.StartServerAsync(new RunRequest { Model = ModelFile });
            await Wait.UntilAsync(() => session.State.Server.Phase == ServerPhase.Starting && host.Long.BusyKind is not null);
            Assert.Equal(LlmFitCommandKind.Run, host.Long.BusyKind);
            session.StopServer();
            Assert.False((await svTask).Started);
            Assert.Null(host.Long.BusyKind);

            var chatTask = session.OpenChatAsync(new RunRequest { Model = ModelFile });
            await Wait.UntilAsync(() => session.State.ChatRunning);
            Assert.Equal(LlmFitCommandKind.Run, host.Long.BusyKind);
            host.Long.BeginClosing();
            var chat = await chatTask;
            Assert.False(chat.Opened);
            Assert.Equal(LlmFitMessages.Closing, chat.Reason);
            Assert.Null(host.Long.BusyKind);
            Assert.Empty(term.Opened);
            Assert.Empty(fake.LogLines());
        }
    }

    [Fact]
    public async Task BusyReason_ReflectsHeldHfSearch_AcrossSessions()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new
        {
            steps = new object[]
            {
                new { sleep_ms = 800 },
                new { out_file = Path.Combine(TestPaths.RealFixtures, "hf-search.txt") },
            },
            exit = 0,
        });
        var (session, host, _, _) = Make(fake);
        var bench = new LlmFitWindows.Core.ViewState.Benchmark.BenchmarkSession(host);
        using (host)
        {
            var search = session.SearchAsync("qwen", 3);
            await Wait.UntilAsync(() => host.Long.BusyKind == LlmFitCommandKind.HfSearch);
            Assert.NotNull(session.State.Busy);
            Assert.NotNull(bench.State.Busy);
            Assert.Contains("Hugging Face search", session.State.Busy);
            await search;
            Assert.Null(session.State.Busy);
            Assert.Null(bench.State.Busy);
        }
    }

    [Fact]
    public async Task DelayedEventsFromEarlierDownload_DoNotOverwriteNextDownload()
    {
        using var fake = new FakeEngine().Scenario(new
        {
            steps = new object[]
            {
                new { sleep_ms = 200 },
                new { @out = "Fetching available files...\n" },
                new { @out = "  Saved to: D:\\m\\first.gguf\n" },
            },
            exit = 0,
        });
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            var barrierEntered = new ManualResetEventSlim(false);
            var releaseBarrier = new ManualResetEventSlim(false);
            var firstStart = await session.StartDownloadAsync(new DownloadRequest { Model = Repo });
            Assert.True(firstStart.Started, firstStart.Reason);
            var firstCmd = firstStart.Command!;
            // Stall the single-reader delivery loop on an OutputLineEvent BEFORE EndedEvent reaches OnDownloadEvent.
            firstCmd.Event += e =>
            {
                if (e is OutputLineEvent && !barrierEntered.IsSet)
                {
                    barrierEntered.Set();
                    releaseBarrier.Wait(TimeSpan.FromSeconds(10));
                }
            };
            await firstCmd.Completion.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(barrierEntered.Wait(TimeSpan.FromSeconds(5)));

            // Slot is free while firstCmd's EndedEvent is still queued behind the barrier; start a second download now.
            fake.Scenario(new
            {
                steps = new object[]
                {
                    new { sleep_ms = 400 },
                    new { @out = "  Saved to: D:\\m\\second.gguf\n" },
                },
                exit = 0,
            });
            var secondStart = await session.StartDownloadAsync(new DownloadRequest { Model = Repo });
            Assert.True(secondStart.Started, secondStart.Reason);
            Assert.Equal(TaskPhase.Running, session.State.Download.Phase);

            // Release the delayed EndedEvent from firstCmd; it must NOT overwrite the active second download.
            releaseBarrier.Set();
            await Task.Delay(100);
            Assert.Equal(TaskPhase.Running, session.State.Download.Phase);

            await Wait.UntilAsync(() => session.State.Download.Phase != TaskPhase.Running);
            Assert.Equal(TaskPhase.Done, session.State.Download.Phase);
            Assert.Equal(@"D:\m\second.gguf", session.State.Download.SavedTo);
        }
    }

    [Fact]
    public async Task RefusedStart_KeepsNoticeInState()
    {
        using var fake = new FakeEngine();
        var (session, host, _, _) = Make(fake);
        using (host)
        {
            session.ModelsDir = @"D:\models";
            var dl = await session.StartDownloadAsync(new DownloadRequest { Model = "" });
            Assert.False(dl.Started);
            Assert.Equal(dl.Reason, session.State.DownloadNotice);

            var sv = await session.StartServerAsync(new RunRequest { Model = "" });
            Assert.False(sv.Started);
            Assert.Equal(sv.Reason, session.State.ServerNotice);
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
