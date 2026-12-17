using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.ViewState.Updates;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Pages.Updates;

[Collection(ProcessCollection.Name)]
public sealed class UpdatesWorkflowTests
{
    private sealed record Network(bool IsAvailable = true) : INetworkStatus;

    [Theory]
    [InlineData("success", LongCommandState.Done, 0)]
    [InlineData("up-to-date", LongCommandState.Done, 0)]
    [InlineData("network-error", LongCommandState.Failed, 1)]
    [InlineData("write-error", LongCommandState.Failed, 1)]
    [InlineData("bad-arguments", LongCommandState.Failed, 2)]
    public async Task UpdateShowsTheExactSummaryOrError(string testCase, LongCommandState expected, int exitCode)
    {
        using var fake = new FakeEngine().Case($"update/{testCase}").LineDelay(1);
        using var host = fake.Host();
        var workflow = new UpdatesWorkflow(host, new Network());

        var start = await workflow.TryUpdateAsync(new());
        Assert.True(start.Started, start.Reason);
        var command = start.Command;
        var outcome = await FinishAsync(command!);
        var result = CatalogueResult.FromOutcome(outcome, clearing: false);

        Assert.Equal(exitCode, outcome.ExitCode);
        Assert.Equal(expected, result.State);
        if (expected == LongCommandState.Done)
        {
            var blocks = Fixture(testCase, "stdout").Split("\n\n", 3);
            Assert.Equal(blocks[2], result.Detail);
            Assert.Equal(string.Join("\n\n", blocks.Take(2)), result.Progress);
        }
        else
        {
            Assert.Equal(Fixture(testCase, "stderr"), result.Detail);
            Assert.Equal(Fixture(testCase, "stdout"), result.Progress);
        }
    }

    [Fact]
    public async Task StatusShowsTheExactCacheTextWhileOffline()
    {
        using var fake = new FakeEngine().Log();
        using var host = fake.Host();
        var workflow = new UpdatesWorkflow(host, new Network(false));

        var status = await workflow.ReadStatusAsync();

        Assert.False(status.Failed);
        Assert.Equal(Fixture("status", "stdout"), Text(status.Text));
        Assert.Contains("ARGS --no-dashboard|update|--status|--json", fake.LogLines());
    }

    [Theory]
    [InlineData("No cache found at cache.json\nRun 'llmfit update' to fetch the latest models.\n", "", false)]
    [InlineData("", "Cannot determine cache directory.\n", true)]
    public async Task StatusShowsEmptyAndExitZeroErrors(string stdout, string stderr, bool failed)
    {
        using var fake = new FakeEngine().Scenario(new { steps = new[] { new { @out = stdout, err = stderr } }, exit = 0 });
        using var host = fake.Host();

        var status = await new UpdatesWorkflow(host, new Network()).ReadStatusAsync();

        Assert.Equal(failed, status.Failed);
        Assert.Equal(Text(failed ? stderr : stdout), Text(status.Text));
    }

    [Fact]
    public void NoCacheIsExplained_WhileLlmFitsOwnTextStays()
    {
        const string said = "No cache found at cache.json\nRun 'llmfit update' to fetch the latest models.";
        var status = new CatalogueStatus(said, Failed: false);
        Assert.Contains("uses the model list that came with llmfit", status.Meaning);
        Assert.Equal(said, status.Text);
        Assert.Null(new CatalogueStatus("Cache file : cache.json\nModels     : 118", Failed: false).Meaning);
        Assert.Null(new CatalogueStatus(said, Failed: true).Meaning);
    }

    [Fact]
    public async Task ClearAlsoWorksOfflineAndShowsLlmFitsText()
    {
        using var fake = new FakeEngine().Log();
        using var host = fake.Host();
        var workflow = new UpdatesWorkflow(host, new Network(false));

        var start = await workflow.TryClearAsync();
        Assert.True(start.Started, start.Reason);
        var command = start.Command;
        Assert.True(UpdatesWorkflow.IsClear(command!));
        var result = CatalogueResult.FromOutcome(await FinishAsync(command!), clearing: true);

        Assert.Equal(new CatalogueResult(LongCommandState.Done, Fixture("clear", "stdout"), ""), result);
        Assert.Contains("ARGS --no-dashboard|update|--clear|--json", fake.LogLines());
    }

    [Fact]
    public async Task ClearTreatsStderrWithExitZeroAsFailure()
    {
        const string error = "Error: Access is denied. (os error 5)";
        using var fake = new FakeEngine().Scenario(new { steps = new[] { new { err = error + "\n" } }, exit = 0 });
        using var host = fake.Host();
        var workflow = new UpdatesWorkflow(host, new Network());

        var start = await workflow.TryClearAsync();
        Assert.True(start.Started, start.Reason);
        var command = start.Command;
        var outcome = await FinishAsync(command!);

        Assert.Equal(0, outcome.ExitCode);
        Assert.Equal(new CatalogueResult(LongCommandState.Failed, error, ""), CatalogueResult.FromOutcome(outcome, clearing: true));
    }

    [Fact]
    public async Task ProgressAppearsBeforeCompletionAndCancelKeepsIt()
    {
        using var fake = new FakeEngine().Case("update/success").LineDelay(15).HangAfter().Log();
        using var host = fake.Host();
        var workflow = new UpdatesWorkflow(host, new Network());

        var start = await workflow.TryUpdateAsync(new());
        Assert.True(start.Started, start.Reason);
        var command = start.Command;
        Assert.NotNull(command);
        var line = await WaitForProgressAsync(command);
        Assert.False(command.Completion.IsCompleted);
        command.Cancel();

        var result = CatalogueResult.FromOutcome(await FinishAsync(command), clearing: false);

        Assert.Equal(LongCommandState.Cancelled, result.State);
        Assert.Contains(line, result.Progress);
        Assert.All(fake.LoggedPids("PID"), pid => Assert.False(FakeEngine.IsRunning(pid)));
    }

    [Fact]
    public async Task AnotherLongCommandBlocksBothCacheWrites()
    {
        using var fake = new FakeEngine().Case("update/success").HangAfter();
        using var host = fake.Host();
        var workflow = new UpdatesWorkflow(host, new Network());
        var first = await host.Long.TryStartAsync(LlmFitCommands.Download(new DownloadOptions { Model = "test/model" }));
        Assert.True(first.Started, first.Reason);
        var other = first.Command;

        var update = await workflow.TryUpdateAsync(new());
        Assert.False(update.Started);
        Assert.Contains("download", update.Reason);
        var clear = await workflow.TryClearAsync();
        Assert.False(clear.Started);
        Assert.Contains("download", clear.Reason);

        other!.Cancel();
        await FinishAsync(other);
    }

    [Fact]
    public async Task OfflineUpdateDoesNotStartAnEngineProcess()
    {
        using var fake = new FakeEngine().Log();
        using var host = fake.Host();
        var workflow = new UpdatesWorkflow(host, new Network(false));

        var start = await workflow.TryUpdateAsync(new());

        Assert.False(start.Started);
        Assert.Null(start.Command);
        Assert.Equal(UpdatesWorkflow.NoNetworkMessage, start.Reason);
        Assert.Empty(fake.LogLines());
    }

    private const string DummyToken = "hf_dummy_7f3a9c_not_real";

    [Theory]
    [InlineData(null, 0)]
    [InlineData("", 0)]
    [InlineData("   ", 0)]
    [InlineData("  " + DummyToken + "  ", 0)]
    [InlineData(DummyToken, 1)]
    public async Task TypedTokenGoesToTheChildAsHfToken_NeverInArgvOrTheAppLog(string? token, int exit)
    {
        // A typed token reaches that llmfit process only, as HF_TOKEN (llmfit reads --token, HF_TOKEN, then
        // HUGGING_FACE_HUB_TOKEN). Blank input adds nothing, so the child inherits both variables as they are.
        var oldHf = Environment.GetEnvironmentVariable("HF_TOKEN");
        var oldHub = Environment.GetEnvironmentVariable("HUGGING_FACE_HUB_TOKEN");
        Environment.SetEnvironmentVariable("HF_TOKEN", "first");
        Environment.SetEnvironmentVariable("HUGGING_FACE_HUB_TOKEN", "second");
        var logged = new List<string>();
        void OnDetail(string line) { lock (logged) logged.Add(line); }
        EngineDiagnostics.Detail += OnDetail;
        try
        {
            using var fake = new FakeEngine();
            fake.Scenario(new
            {
                log = fake.LogFile,
                log_env = new[] { "HF_TOKEN", "HUGGING_FACE_HUB_TOKEN" },
                steps = new object[] { new { err = "llmfit failed" } },
                exit,
            });
            using var host = fake.Host();
            var workflow = new UpdatesWorkflow(host, new Network());

            var options = new CatalogueUpdateOptions(ulong.MaxValue, 0, token);
            var start = await workflow.TryUpdateAsync(options);
            Assert.True(start.Started, start.Reason);
            var outcome = await FinishAsync(start.Command!);

            var log = fake.LogLines();
            Assert.Contains("ARGS --no-dashboard|update|--trending=18446744073709551615|--downloads=0|--json", log);
            Assert.Contains("ENV HUGGING_FACE_HUB_TOKEN=second", log);
            var typed = !string.IsNullOrWhiteSpace(token);
            Assert.Contains(typed ? "ENV HF_TOKEN=" + DummyToken : "ENV HF_TOKEN=first", log);

            // Nowhere but the child's environment.
            Assert.DoesNotContain(log, l => l.StartsWith("ARGS", StringComparison.Ordinal) && l.Contains(DummyToken, StringComparison.Ordinal));
            Assert.DoesNotContain(start.Command!.Arguments, a => a.Contains(DummyToken, StringComparison.Ordinal));
            Assert.DoesNotContain(DummyToken, start.Command!.Invocation.ToString(), StringComparison.Ordinal);
            Assert.DoesNotContain(DummyToken, options.ToString(), StringComparison.Ordinal);
            Assert.DoesNotContain(DummyToken, outcome.Message ?? "", StringComparison.Ordinal);
            lock (logged) Assert.DoesNotContain(logged, l => l.Contains(DummyToken, StringComparison.Ordinal));

            // The app's own environment is untouched.
            Assert.Equal("first", Environment.GetEnvironmentVariable("HF_TOKEN"));
        }
        finally
        {
            EngineDiagnostics.Detail -= OnDetail;
            Environment.SetEnvironmentVariable("HF_TOKEN", oldHf);
            Environment.SetEnvironmentVariable("HUGGING_FACE_HUB_TOKEN", oldHub);
        }
    }

    private static Task<LongCommandOutcome> FinishAsync(LongCommand command) =>
        command.Completion.WaitAsync(TimeSpan.FromSeconds(20));

    private static async Task<string> WaitForProgressAsync(LongCommand command)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (true)
        {
            var line = command.StdoutLines.FirstOrDefault(l => l.StartsWith("Fetching ", StringComparison.Ordinal));
            if (line is not null) return line;
            await Task.Delay(20, cts.Token);
        }
    }

    private static string Fixture(string testCase, string stream)
    {
        var path = Path.Combine(TestPaths.ModelledFixtures, "update", $"{testCase}.{stream}.txt");
        return File.Exists(path) ? Text(File.ReadAllText(path)) : "";
    }

    private static string Text(string text) => text.ReplaceLineEndings("\n").TrimEnd('\n');
}
