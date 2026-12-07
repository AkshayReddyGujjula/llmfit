using System.Diagnostics;
using System.Text;
using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.Wire;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Engine;

/// <summary>Regression tests for the Core review (core-review.md): one or more per finding, named by its id.</summary>
[Collection(ProcessCollection.Name)]
public sealed class CoreReviewTests
{
    private static readonly OutputParser<int> Ignore = static async (s, ct) =>
    {
        await s.CopyToAsync(Stream.Null, ct);
        return 0;
    };

    private static string SystemJson => Path.Combine(TestPaths.RealFixtures, "system.json");

    private static int FakeCount() => Process.GetProcessesByName("FakeLlmFit").Length;

    // H1: no llmfit child can escape the job.

    [Fact]
    public async Task H1_AChildStartedAtLaunch_IsEnded_WhenLlmfitExits()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { log = fake.LogFile, spawn_child = true, steps = new object[] { new { out_file = SystemJson } }, exit = 0 });
        using var runner = fake.Runner();
        var r = await runner.RunAsync(LlmFitCommands.System(), LlmFitParsers.System);
        Assert.True(r.IsOk, r.Message);
        var child = Assert.Single(fake.LoggedPids("CHILD"));
        Assert.True(FakeEngine.WaitGone(child, TimeSpan.FromSeconds(10)), $"child {child} still running");
    }

    [Fact]
    public async Task H1_ClosingTheJobHandle_AsAtAppExit_EndsLlmfitAndItsChildren()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { log = fake.LogFile, spawn_child = true, steps = new object[] { new { hang = true } } });
        var proc = EngineProcess.TryStart(FakeEngine.Exe, ["--no-dashboard", "run", "x"], out var failure);
        Assert.True(proc is not null, failure);
        try
        {
            await LlmFitRunnerTests.WaitForAsync(() => fake.LoggedPids("CHILD").Count == 1, 15_000);
            var parent = fake.LoggedPids("PID").Single();
            var child = fake.LoggedPids("CHILD").Single();
            proc.CloseJobHandleForTests();
            Assert.True(FakeEngine.WaitGone(parent, TimeSpan.FromSeconds(10)), "llmfit still running");
            Assert.True(FakeEngine.WaitGone(child, TimeSpan.FromSeconds(10)), "its child still running");
        }
        finally
        {
            proc.Dispose();
        }
    }

    [Fact]
    public async Task H1_WhenTheJobCannotBeSetUp_NothingRuns()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { log = fake.LogFile, steps = new object[] { new { out_file = SystemJson } }, exit = 0 });
        var before = FakeCount();
        EngineProcess.FailJobAssignmentForTests = true;
        try
        {
            using var runner = fake.Runner();
            var r = await runner.RunAsync(LlmFitCommands.System(), LlmFitParsers.System);
            Assert.Equal(LlmFitStatus.StartFailed, r.Status);
            Assert.Contains("process group", r.Message);
            using var longRunner = fake.LongRunner();
            Assert.False(longRunner.TryStart(LlmFitCommands.Update(), out _, out var why));
            Assert.Contains("process group", why);
        }
        finally
        {
            EngineProcess.FailJobAssignmentForTests = false;
        }
        Assert.Empty(fake.LogLines()); // llmfit never ran a single instruction
        await LlmFitRunnerTests.WaitForAsync(() => FakeCount() <= before, 5_000);
        Assert.True(FakeCount() <= before);
    }

    [Fact]
    public async Task H1_ArgumentsReachLlmfitExactly_SpacesQuotesAndATrailingBackslash()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { log = fake.LogFile, steps = Array.Empty<object>(), exit = 0 });
        using var runner = fake.Runner();
        var invocations = new[]
        {
            LlmFitCommands.HardwareShow(@"C:\profiles with space\"),
            LlmFitCommands.Search("say \"hi\" \\\" end\\"),
            LlmFitCommands.Fit(null, new GlobalOptions { Profile = @"D:\a b\c\\" }),
        };
        foreach (var inv in invocations) await runner.RunAsync(inv, Ignore);
        var logged = fake.LogLines().Where(l => l.StartsWith("ARGS ", StringComparison.Ordinal)).ToList();
        Assert.Equal(invocations.Select(i => "ARGS " + string.Join("|", i.ToArgumentList())), logged);
    }

    // H2: a subscriber never stalls llmfit or the outcome.

    [Fact]
    public async Task H2_ASubscriberWaitingForCompletion_DoesNotStallLlmfit()
    {
        var big = Path.Combine(TestPaths.Scratch, "big-" + Guid.NewGuid().ToString("N")[..6] + ".txt");
        File.WriteAllText(big, string.Concat(Enumerable.Range(0, 20_000).Select(i => $"line {i} of noisy output\n")));
        using var fake = new FakeEngine();
        fake.Scenario(new { steps = new object[] { new { @out = "first\n" }, new { out_file = big } }, exit = 0 });
        using var runner = fake.LongRunner();
        var waited = -1;
        Assert.True(runner.TryStart(LlmFitCommands.Update(), e =>
        {
            if (e is OutputLineEvent && Interlocked.CompareExchange(ref waited, 0, -1) == -1)
                waited = runner.Current!.Completion.Wait(TimeSpan.FromSeconds(30)) ? 1 : 0;
        }, out var cmd, out var why), why);

        var outcome = await cmd!.Completion.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(LongCommandState.Done, outcome.State);
        await LlmFitRunnerTests.WaitForAsync(() => waited == 1, 10_000);
        Assert.Equal(1, waited);
    }

    [Fact]
    public async Task H2_AnEndSubscriberWaitingForCompletion_DoesNotDeadlock()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { steps = new object[] { new { @out = "done\n" } }, exit = 0 });
        using var runner = fake.LongRunner();
        var waited = 0;
        Assert.True(runner.TryStart(LlmFitCommands.Update(), e =>
        {
            if (e is EndedEvent) waited = runner.Current!.Completion.Wait(TimeSpan.FromSeconds(10)) ? 1 : 2;
        }, out var cmd, out var why), why);
        await cmd!.Completion.WaitAsync(TimeSpan.FromSeconds(20));
        await LlmFitRunnerTests.WaitForAsync(() => waited != 0, 15_000);
        Assert.Equal(1, waited);
    }

    [Fact]
    public async Task H2_ASlowSubscriber_GetsEveryLineInOrder_AndTheEndLast()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { steps = Enumerable.Range(0, 40).Select(i => (object)new { @out = $"line {i}\n" }).ToArray(), exit = 0 });
        using var runner = fake.LongRunner();
        var seen = new List<LongCommandEvent>();
        Assert.True(runner.TryStart(LlmFitCommands.Update(), e =>
        {
            Thread.Sleep(10);
            lock (seen) seen.Add(e);
        }, out var cmd, out var why), why);
        var outcome = await cmd!.Completion.WaitAsync(TimeSpan.FromSeconds(20));
        await LlmFitRunnerTests.WaitForAsync(() => { lock (seen) return seen.Count > 0 && seen[^1] is EndedEvent; }, 15_000);
        lock (seen)
        {
            Assert.IsType<EndedEvent>(seen[^1]);
            Assert.Single(seen.OfType<EndedEvent>());
            Assert.Equal(outcome.StdoutLines, seen.OfType<OutputLineEvent>().Select(l => l.Text));
            Assert.Equal(Enumerable.Range(0, 40).Select(i => $"line {i}"), outcome.StdoutLines);
        }
    }

    // M2: cancel reaches the parser; pipes are closed.

    [Fact]
    public async Task M2_CancelWhileTheParserRuns_EndsTheCallPromptly()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { log = fake.LogFile, steps = new object[] { new { out_file = SystemJson } }, exit = 0 });
        using var runner = fake.Runner();
        OutputParser<int> stuck = static async (s, ct) =>
        {
            await s.CopyToAsync(Stream.Null, ct);
            await Task.Delay(Timeout.Infinite, ct);
            return 0;
        };
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        var sw = Stopwatch.StartNew();
        var r = await runner.RunAsync(LlmFitCommands.System(), stuck, cts.Token);
        Assert.Equal(LlmFitStatus.Cancelled, r.Status);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(8), $"took {sw.Elapsed}");
        Assert.True(FakeEngine.WaitGone(fake.LoggedPids("PID").Single(), TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task M2_RepeatedCalls_DoNotLeakHandles()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { steps = new object[] { new { out_file = SystemJson } }, exit = 0 });
        using var runner = fake.Runner();
        for (var i = 0; i < 3; i++) await runner.RunAsync(LlmFitCommands.System(), LlmFitParsers.System);
        var before = Process.GetCurrentProcess().HandleCount;
        for (var i = 0; i < 25; i++) Assert.True((await runner.RunAsync(LlmFitCommands.System(), LlmFitParsers.System)).IsOk);
        var after = Process.GetCurrentProcess().HandleCount;
        Assert.True(after - before < 50, $"handles grew from {before} to {after} over 25 calls");
    }

    // M1: one long task app-wide, hf-search included; the host's checks stop when it is disposed.

    [Fact]
    public async Task M1_HfSearchAndLongTasks_NeverOverlap()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { steps = new object[] { new { sleep_ms = 2000 }, new { out_file = Path.Combine(TestPaths.RealFixtures, "hf-search.txt") } }, exit = 0 });
        using var host = fake.Host();
        var search = host.Client.HfSearchAsync("qwen");
        string? refused = null;
        await LlmFitRunnerTests.WaitForAsync(() =>
        {
            if (host.Long.TryStart(LlmFitCommands.Update(), out var c, out var why)) { c!.Cancel(); return false; }
            refused = why;
            return why?.Contains("hf-search", StringComparison.Ordinal) == true;
        }, 10_000);
        Assert.Contains("hf-search", refused);
        var r = await search;
        Assert.True(r.IsOk, r.Message);
        Assert.Equal(3, r.Value!.Rows.Count);

        fake.Scenario(new { steps = new object[] { new { hang = true } } });
        Assert.True(host.Long.TryStart(LlmFitCommands.Update(), out var cmd, out var why2), why2);
        var busy = await host.Client.HfSearchAsync("qwen");
        Assert.Equal(LlmFitStatus.StartFailed, busy.Status);
        Assert.Equal("busy", busy.ErrorKind);
        Assert.Contains("update", busy.Message);
        cmd!.Cancel();
        Assert.Equal(LongCommandState.Cancelled, (await cmd.Completion.WaitAsync(TimeSpan.FromSeconds(20))).State);
    }

    [Fact]
    public async Task M1_AfterDispose_TheHostStartsNothing()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { log = fake.LogFile, steps = new object[] { new { out_file = SystemJson } }, exit = 0 });
        var host = fake.Host();
        host.Dispose();
        var s = await host.CheckEngineAsync();
        Assert.Equal(EngineState.Broken, s.State);
        Assert.Equal(LlmFitMessages.Closing, s.Message);
        var r = await host.Client.SystemAsync();
        Assert.Equal(LlmFitStatus.Cancelled, r.Status);
        var hf = await host.Client.HfSearchAsync("x");
        Assert.False(hf.IsOk);
        Assert.Empty(fake.LogLines());
    }

    // M3: the version gate applies to every entry point.

    [Fact]
    public async Task M3_ATooOldEngine_IsRefusedByEveryEntryPoint()
    {
        using var fake = new FakeEngine().Fixtures().Version("llmfit 1.1.21").Log();
        using var host = fake.Host();
        var fit = await host.Client.FitAsync(new FitOptions { Limit = 5 });
        Assert.Equal(LlmFitStatus.StartFailed, fit.Status);
        Assert.Equal("engine-too-old", fit.ErrorKind);
        Assert.Contains("1.1.21", fit.Message);
        Assert.False(host.Long.TryStart(LlmFitCommands.Update(), out _, out var why));
        Assert.Contains("1.1.21", why);
        Assert.Equal(EngineState.TooOld, (await host.CheckEngineAsync()).State);
        Assert.DoesNotContain(fake.LogLines(), l => l.StartsWith("ARGS ", StringComparison.Ordinal)); // only --version ran
    }

    [Fact]
    public async Task M3_ABrokenAnswer_IsCheckedAgainNextTime()
    {
        using var fake = new FakeEngine().Fixtures().Version("not a version");
        using var host = fake.Host();
        var first = await host.Client.SystemAsync();
        Assert.Equal(LlmFitStatus.StartFailed, first.Status);
        Assert.Equal("engine-broken", first.ErrorKind);
        fake.Version("llmfit 1.1.22");
        var second = await host.Client.SystemAsync();
        Assert.True(second.IsOk, second.Message);
    }

    // M4: a large bench document is read whole.

    [Fact]
    public async Task M4_ABenchDocumentLongerThanTheLineHistory_IsReadWhole()
    {
        var json = File.ReadAllText(Path.Combine(TestPaths.ModelledFixtures, "bench", "success-ollama.stdout.json"));
        var brace = json.IndexOf('{');
        var padded = json[..(brace + 1)] + new string('\n', 6000) + json[(brace + 1)..];
        var path = Path.Combine(TestPaths.Scratch, "bench-long-" + Guid.NewGuid().ToString("N")[..6] + ".json");
        File.WriteAllText(path, padded);
        using var fake = new FakeEngine();
        fake.Scenario(new { steps = new object[] { new { out_file = path } }, exit = 0 });
        using var runner = fake.LongRunner();
        Assert.True(runner.TryStart(LlmFitCommands.Bench(), out var cmd, out var why), why);
        var outcome = await cmd!.Completion.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(outcome.State == LongCommandState.Done, outcome.Message);
        Assert.NotNull(outcome.Bench);
        Assert.Equal(5000, outcome.StdoutLines.Count); // the display history is capped; the document was not
    }

    // M5: null rows are bad output.

    [Theory]
    [InlineData("system", """{"system":{"gpus":[null]}}""")]
    [InlineData("fit", """{"models":[null]}""")]
    [InlineData("diff", """{"models":[null]}""")]
    [InlineData("hardware-list", """{"profiles":[null]}""")]
    public void M5_ANullRow_IsBadOutput(string parser, string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        var ex = Assert.Throws<LlmFitFormatException>(() => parser switch
        {
            "system" => (object)LlmFitParsers.ParseBytes(LlmFitParsers.System, bytes),
            "fit" => LlmFitParsers.ParseBytes(LlmFitParsers.Fit, bytes),
            "diff" => LlmFitParsers.ParseBytes(LlmFitParsers.Diff, bytes),
            _ => LlmFitParsers.ParseBytes(LlmFitParsers.HardwareList, bytes),
        });
        Assert.Contains("empty entry", ex.Message);
    }

    [Fact]
    public void M5_EmptyListsAndMissingKeys_AreStillFine()
    {
        var s = LlmFitParsers.ParseBytes(LlmFitParsers.System, """{"system":{"gpus":[]}}"""u8.ToArray());
        Assert.Empty(s.System!.Gpus!);
        var f = LlmFitParsers.ParseBytes(LlmFitParsers.Fit, """{"models":[{"name":"m"}]}"""u8.ToArray());
        Assert.Single(f.Models!);
    }

    [Fact]
    public async Task M5_ThroughTheRunner_ANullRowIsBadOutput()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { steps = new object[] { new { @out = """{"system":{"gpus":[null]}}""" } }, exit = 0 });
        using var runner = fake.Runner();
        var r = await runner.RunAsync(LlmFitCommands.System(), LlmFitParsers.System);
        Assert.Equal(LlmFitStatus.BadOutput, r.Status);
    }

    // M6: llmfit's only diagnostic is kept.

    [Fact]
    public async Task M6_AStdoutOnlyDiagnostic_IsShown()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { steps = new object[] { new { @out = "\u001b[31mModel lookup could not read the catalogue\u001b[0m\n" } }, exit = 1 });
        using var runner = fake.Runner();
        var r = await runner.RunAsync(LlmFitCommands.System(), LlmFitParsers.System);
        Assert.Equal(LlmFitStatus.Failed, r.Status);
        Assert.Equal("Model lookup could not read the catalogue", r.EngineError);
        Assert.Contains("Model lookup could not read the catalogue", r.Message);
    }

    [Fact]
    public async Task M6_AnErrorDocumentFollowedByMoreOutput_IsStillRead()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { steps = new object[] { new { @out = "{\"error\":{\"kind\":\"model_not_found\",\"message\":\"boom\"}}\nmore text\n" } }, exit = 1 });
        using var runner = fake.Runner();
        var r = await runner.RunAsync(LlmFitCommands.Info("x"), LlmFitParsers.Fit);
        Assert.Equal("model_not_found", r.ErrorKind);
        Assert.Equal("boom", r.EngineError);
    }

    // H4: hf-search output cut off part way is never a result.

    private const string HfHead = "Searching HuggingFace for GGUF models matching 'qwen'...\n\nRepository                                         Type\n-----------------------------------------------------------------\n";
    private const string HfFooter = "\nTo download: llmfit download <repository>\nTo list files: llmfit download <repository> --list\n";

    [Theory]
    [InlineData(HfHead + "bartowski/Qwe")]
    [InlineData(HfHead + "Qwen/Qwen4-35B-A3B                                 image-text-to-text\nbartowski/Qwe")]
    [InlineData(HfHead + "Qwen/Qwen4-35B-A3B                                 image-text-to-text\n")]
    [InlineData(HfHead + "not a repository                                   model\n" + HfFooter)]
    [InlineData(HfHead + "owner/name\n" + HfFooter)]
    [InlineData("Searching HuggingFace for GGUF models matching 'qwen'...\n\nNo GGUF mod")]
    public void H4_IncompleteOrMalformedTables_AreRefused(string text) =>
        Assert.Throws<LlmFitFormatException>(() => HfSearchResult.Parse(text));

    [Fact]
    public void H4_CompleteTables_AndTheNoResultsLine_StillParse()
    {
        var full = HfSearchResult.Parse(File.ReadAllText(Path.Combine(TestPaths.RealFixtures, "hf-search.txt")));
        Assert.Equal(3, full.Rows.Count);
        Assert.Equal(new HfSearchRow("Qwen/Qwen4-35B-A3B", "image-text-to-text"), full.Rows[0]);
        var empty = HfSearchResult.Parse(HfHead + HfFooter);
        Assert.Empty(empty.Rows);
        Assert.False(empty.NoResults);
        var none = HfSearchResult.Parse(File.ReadAllText(Path.Combine(TestPaths.RealFixtures, "hf-search-none.txt")));
        Assert.True(none.NoResults);
    }

    [Fact]
    public async Task H4_ThroughTheRunner_ACutOffTableIsBadOutput()
    {
        using var fake = new FakeEngine();
        fake.Scenario(new { steps = new object[] { new { @out = HfHead + "bartowski/Qwe" } }, exit = 0 });
        using var runner = fake.Runner();
        var r = await new LlmFitClient(runner).HfSearchAsync("qwen");
        Assert.Equal(LlmFitStatus.BadOutput, r.Status);
        Assert.Null(r.Value);
    }
}
