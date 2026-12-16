using System.Text;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.GetModels;
using LlmFitWindows.Core.Wire;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Engine;

/// <summary>A program that never stops printing must not fill the app's memory, and no real answer of llmfit may be
/// cut. Small limits are given to the code under test, so the tests hold little themselves.</summary>
[Collection(ProcessCollection.Name)]
public sealed class OutputLimitsTests
{
    private static readonly string Kilo = new('x', 1023);

    // ---------------- quick commands ----------------

    private static LlmFitRunner Quick(long maxBytes, int timeoutSeconds = 8) =>
        new(FakeEngine.Exe, TimeSpan.FromSeconds(timeoutSeconds)) { MaxOutputBytes = maxBytes };

    /// <summary>Reads to the end and keeps only the number of bytes.</summary>
    private static readonly OutputParser<string> CountBytes = async (stream, ct) =>
    {
        var buf = new byte[64 * 1024];
        long total = 0;
        int n;
        while ((n = await stream.ReadAsync(buf, ct)) > 0) total += n;
        return total.ToString();
    };

    /// <summary>Is happy after the first bytes, so everything else is read by the runner's own drain.</summary>
    private static readonly OutputParser<string> FirstByteOnly = async (stream, ct) =>
        (await stream.ReadAsync(new byte[1], ct)).ToString();

    public static TheoryData<string> Parsers => ["reads-all", "returns-early", "fails-early"];

    [Theory]
    [MemberData(nameof(Parsers))]
    public async Task Quick_OutputWithoutAnEnd_IsStoppedAsBadOutput(string parser)
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { log = fake.LogFile, spawn_child = true, steps = new object[] { new { repeat = new { text = Kilo + "\n" } } }, exit = 0 });
        using var runner = Quick(256 * 1024);
        OutputParser<string> parse = parser switch
        {
            "reads-all" => CountBytes,
            "returns-early" => FirstByteOnly,
            _ => (_, _) => throw new LlmFitFormatException("not what was expected"),
        };
        var r = await runner.RunAsync(LlmFitCommands.System(), parse).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.True(r.Status == LlmFitStatus.BadOutput, $"{r.Status}: {r.Message}");
        Assert.Equal("llmfit's output could not be read: it is larger than the app reads (256 MB).", r.Message);
        Assert.Null(r.Value);
        Assert.Equal(0, runner.RunningCount);
        foreach (var pid in fake.LoggedPids("PID").Concat(fake.LoggedPids("CHILD")))
            Assert.True(FakeEngine.WaitGone(pid, TimeSpan.FromSeconds(5)), $"process {pid} still runs");

        // The slot is free again and the next call works.
        fake.Fixtures();
        var next = await Quick(LlmFitRunner.DefaultMaxOutputBytes).RunAsync(LlmFitCommands.System(), LlmFitParsers.System);
        Assert.True(next.IsOk, next.Message);
        fake.Scenario(new { steps = new object[] { new { @out = "ok" } }, exit = 0 });
        Assert.Equal("2", (await runner.RunAsync(LlmFitCommands.System(), CountBytes)).Value);
    }

    [Fact]
    public async Task Quick_ExactlyTheLimitIsRead_OneByteMoreIsNot()
    {
        const string json = """{"system":{"cpu_name":"a CPU"}}""";
        using var fake = new FakeEngine();
        fake.Scenario(new { steps = new object[] { new { @out = json } }, exit = 0 });

        using var exact = Quick(json.Length);
        var ok = await exact.RunAsync(LlmFitCommands.System(), LlmFitParsers.System);
        Assert.True(ok.IsOk, ok.Message);
        Assert.Equal("a CPU", ok.Value!.System!.CpuName);

        using var less = Quick(json.Length - 1);
        var over = await less.RunAsync(LlmFitCommands.System(), LlmFitParsers.System);
        Assert.Equal(LlmFitStatus.BadOutput, over.Status);
        Assert.Null(over.Value);
    }

    [Fact]
    public async Task Quick_AnAnswerLargerThanAnyRealOne_IsReadWhole()
    {
        // fit is 33 MB and fit --show-incompatible 43 MB in llmfit 1.1.24, and both grow when the model
        // list is updated. The normal limit must leave much room above them. Only the count is kept here.
        using var fake = new FakeEngine();
        fake.Scenario(new { steps = new object[] { new { repeat = new { text = Kilo + "\n", times = 100 * 1024 } } }, exit = 0 });
        using var runner = new LlmFitRunner(FakeEngine.Exe, TimeSpan.FromSeconds(60));
        var r = await runner.RunAsync(LlmFitCommands.System(), CountBytes);
        Assert.True(r.IsOk, r.Message);
        Assert.Equal((100L * 1024 * 1024).ToString(), r.Value);
    }

    [Fact]
    public async Task Quick_CancelDuringMuchOutput_IsStillCancelled()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { log = fake.LogFile, steps = new object[] { new { repeat = new { text = Kilo + "\n" } } }, exit = 0 });
        using var runner = Quick(long.MaxValue, timeoutSeconds: 30);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        var r = await runner.RunAsync(LlmFitCommands.System(), FirstByteOnly, cts.Token).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(LlmFitStatus.Cancelled, r.Status);
    }

    // ---------------- one line ----------------

    [Fact]
    public void ALineWithoutAnEnd_KeepsOnlyItsStart_AndTheNextLinesAreWhole()
    {
        var s = new TerminalLineSplitter(10);
        Assert.Empty(s.Feed("0123456"));
        Assert.Empty(s.Feed("\u001b[K789ABCDEF"));
        Assert.Empty(s.Feed(Kilo));
        Assert.Equal(["0123456789", "next", "", "0123456789", "0123456789"], s.Feed("\r\nnext\n\n0123456789\n0123456789A\r").Concat(s.Feed("\n")));
        Assert.Empty(s.Feed("last 789 and more"));
        Assert.Equal("last 789 a", s.Flush());
        Assert.Null(s.Flush());
    }

    [Fact]
    public async Task Long_AHugeLine_IsCut_TheLaterLinesAndTheEndStillArrive()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new
        {
            steps = new object[]
            {
                new { repeat = new { text = Kilo, times = 2000 } },
                new { @out = "\nthe last line" },
                new { repeat = new { text = Kilo, times = 2000, err = true } },
            },
            exit = 0,
        });
        using var runner = new LongCommandRunner(FakeEngine.Exe) { Limits = new LongOutputLimits { LineChars = 5000 } };
        var events = new List<LongCommandEvent>();
        Assert.True(runner.TryStart(LlmFitCommands.Update(), e => { lock (events) events.Add(e); }, out var cmd, out var why), why);
        var outcome = await cmd!.Completion.WaitAsync(TimeSpan.FromSeconds(30));
        await LlmFitRunnerTests.WaitForAsync(() => { lock (events) return events.Count > 0 && events[^1] is EndedEvent; }, 10_000);

        Assert.Equal(LongCommandState.Done, outcome.State);
        Assert.Equal([5000, "the last line".Length], outcome.StdoutLines.Select(l => l.Length));
        Assert.Equal("the last line", outcome.StdoutLines[1]);
        Assert.Equal(5000, Assert.Single(outcome.StderrLines).Length);
        lock (events)
        {
            Assert.Single(events.OfType<EndedEvent>());
            Assert.Equal(3, events.OfType<OutputLineEvent>().Count());
            Assert.All(events.OfType<OutputLineEvent>(), e => Assert.True(e.Text.Length <= 5000));
        }
    }

    [Fact]
    public async Task Long_EndlessOutput_KeepsLittle_AndCancelEndsItOnce()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { log = fake.LogFile, steps = new object[] { new { repeat = new { text = Kilo + "\n" } } }, exit = 0 });
        using var runner = new LongCommandRunner(FakeEngine.Exe) { Limits = new LongOutputLimits { HistoryChars = 100_000 } };
        var lines = 0;
        var ended = 0;
        var afterEnd = 0;
        Assert.True(runner.TryStart(LlmFitCommands.Update(), e =>
        {
            if (e is EndedEvent) ended++;
            else if (ended > 0) afterEnd++;
            else Interlocked.Increment(ref lines);
        }, out var cmd, out var why), why);
        await LlmFitRunnerTests.WaitForAsync(() => Volatile.Read(ref lines) > 3000, 20_000);
        Assert.True(cmd!.IsRunning);
        var kept = cmd.StdoutLines.Sum(l => l.Length);
        cmd.Cancel();
        var outcome = await cmd.Completion.WaitAsync(TimeSpan.FromSeconds(20));
        await LlmFitRunnerTests.WaitForAsync(() => Volatile.Read(ref ended) > 0, 20_000);
        Assert.True(kept <= 100_000, $"{kept} characters kept while it ran");
        Assert.Equal(LongCommandState.Cancelled, outcome.State);
        Assert.Equal((1, 0), (ended, afterEnd));
        Assert.False(runner.IsBusy);
    }

    // ---------------- histories ----------------

    private static LongCommand Command(LlmFitInvocation invocation, LongOutputLimits? limits = null) => new(invocation, [], limits);

    [Fact]
    public void History_DropsTheOldestLines_AndKeepsTheNewest()
    {
        var cmd = Command(LlmFitCommands.Update(), new LongOutputLimits { HistoryChars = 100 });
        for (var i = 0; i < 50; i++)
        {
            cmd.OnLine($"out {i:000000}", fromStderr: false); // 10 characters
            cmd.OnLine($"err {i:000000}", fromStderr: true);
        }
        Assert.Equal(Enumerable.Range(40, 10).Select(i => $"out {i:000000}"), cmd.StdoutLines);
        Assert.Equal(Enumerable.Range(40, 10).Select(i => $"err {i:000000}"), cmd.StderrLines);
        cmd.OnLine(Kilo, fromStderr: false); // larger than the whole limit: it stays alone, nothing loops or fails
        Assert.Equal([Kilo], cmd.StdoutLines);
        cmd.OnLine("after", fromStderr: false);
        Assert.Equal(["after"], cmd.StdoutLines);
    }

    [Fact]
    public void History_TheLineLimitStaysAsItWas()
    {
        var cmd = Command(LlmFitCommands.Update());
        for (var i = 0; i < 6000; i++) cmd.OnLine($"line {i}", fromStderr: false);
        Assert.Equal(Enumerable.Range(1000, 5000).Select(i => $"line {i}"), cmd.StdoutLines);
    }

    [Fact]
    public void PageLog_IsLimitedInCharactersToo()
    {
        IReadOnlyList<string> log = [];
        for (var i = 0; i < 50; i++) log = GetModelsSession.Append(log, $"log {i:000000}", keepChars: 100);
        Assert.Equal(Enumerable.Range(40, 10).Select(i => $"log {i:000000}"), log);
        Assert.Equal([Kilo], GetModelsSession.Append(log, Kilo, keepChars: 100));

        log = [];
        for (var i = 0; i < 500; i++) log = GetModelsSession.Append(log, $"log {i}");
        Assert.Equal(Enumerable.Range(100, 400).Select(i => $"log {i}"), log);
    }

    // ---------------- what the app reads must stay whole ----------------

    [Fact]
    public void DownloadList_ALongTable_IsReadWhole()
    {
        // 4 900 files with names of 150 characters, under the normal limits. llmfit prints 72 characters a row.
        var cmd = Command(LlmFitCommands.Download(new DownloadOptions { Model = "owner/repo", List = true }));
        foreach (var l in new[] { "", "Available GGUF files in owner/repo:", "Filename    Size", new string('-', 72) }) cmd.OnLine(l, false);
        for (var i = 0; i < 4900; i++) cmd.OnLine($"{i:0000}{new string('f', 146)}     4.1 GB", fromStderr: false);
        var (repo, rows) = GgufFileList.Parse(cmd.StdoutLines);
        Assert.Equal("owner/repo", repo);
        Assert.Equal(4900, rows.Count);
    }

    [Fact]
    public void DownloadList_WhoseStartIsGone_IsRefusedAndNotShownInPart()
    {
        var cmd = Command(LlmFitCommands.Download(new DownloadOptions { Model = "owner/repo", List = true }),
            new LongOutputLimits { HistoryChars = 2000 });
        foreach (var l in new[] { "", "Available GGUF files in owner/repo:", "Filename    Size", new string('-', 72) }) cmd.OnLine(l, false);
        for (var i = 0; i < 100; i++) cmd.OnLine($"file-{i:000}.gguf                4.1 GB", fromStderr: false);
        Assert.Throws<LlmFitFormatException>(() => GgufFileList.Parse(cmd.StdoutLines));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Bench_ADocumentOnOneLine_IsReadWhole_UnlessItIsLongerThanItsOwnLimit(bool tooLong)
    {
        // llmfit prints it on many short lines; one long line must work as well.
        var json = string.Concat(File.ReadAllLines(Path.Combine(TestPaths.ModelledFixtures, "bench", "success-ollama.stdout.json")).Select(l => l.Trim()));
        using var fake = new FakeEngine();
        fake.Scenario(new { steps = new object[] { new { @out = json + "\n" } }, exit = 0 });
        using var runner = new LongCommandRunner(FakeEngine.Exe)
        {
            Limits = new LongOutputLimits { LineChars = 50, BenchChars = tooLong ? json.Length : json.Length + 1 },
        };
        Assert.True(runner.TryStart(LlmFitCommands.Bench(), out var cmd, out var why), why);
        var outcome = await cmd!.Completion.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(50, Assert.Single(outcome.StdoutLines).Length); // only the list for reading is cut
        if (tooLong)
        {
            Assert.Equal(LongCommandState.Failed, outcome.State);
            Assert.Contains("larger than the app reads", outcome.Message);
            Assert.Null(outcome.Bench);
        }
        else
        {
            Assert.True(outcome.State == LongCommandState.Done, outcome.Message);
            Assert.Equal(3, outcome.Bench!.Result!.Runs!.Count);
        }
    }
}
