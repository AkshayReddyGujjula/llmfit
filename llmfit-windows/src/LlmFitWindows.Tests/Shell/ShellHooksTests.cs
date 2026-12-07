using LlmFitWindows.Core.Engine;
using LlmFitWindows.Core.Shell;

namespace LlmFitWindows.Tests.Shell;

/// <summary>The app's close checks and shutdown steps (review H1, M7, L3, L7, L8).</summary>
public sealed class ShellHooksTests
{
    /// <summary>A page that registers on Loaded and disposes on Unloaded, visited five times, leaves one check and one
    /// step while shown and none after.</summary>
    [Fact]
    public void A_page_visited_again_and_again_leaves_one_registration()
    {
        var hooks = new ShellHooks();
        IDisposable? check = null, step = null;
        for (var visit = 0; visit < 5; visit++)
        {
            var page = new object(); // a new page instance each visit
            check = hooks.AddCloseCheck(() => page is null ? "never" : null);
            step = hooks.AddShutdownStep(() => _ = page);
            Assert.Equal(1, hooks.CloseCheckCount);
            Assert.Equal(1, hooks.ShutdownStepCount);
            check.Dispose(); // Unloaded
            step.Dispose();
            Assert.Equal(0, hooks.CloseCheckCount);
            Assert.Equal(0, hooks.ShutdownStepCount);
        }
        check!.Dispose(); // disposing twice is harmless
        Assert.Equal(0, hooks.CloseCheckCount);
    }

    [Fact]
    public void The_same_delegate_added_twice_is_one_entry()
    {
        var hooks = new ShellHooks();
        Func<string?> check = () => null;
        Func<Task> step = () => Task.CompletedTask;
        var a = hooks.AddCloseCheck(check);
        var b = hooks.AddCloseCheck(check);
        hooks.AddShutdownStep(step);
        hooks.AddShutdownStep(step);
        Assert.Equal(1, hooks.CloseCheckCount);
        Assert.Equal(1, hooks.ShutdownStepCount);
        b.Dispose();
        Assert.Equal(0, hooks.CloseCheckCount);
        a.Dispose();
        Assert.Equal(0, hooks.CloseCheckCount);
    }

    [Fact]
    public async Task Nothing_running_closes_without_asking()
    {
        var hooks = new ShellHooks();
        hooks.AddCloseCheck(() => null);
        hooks.AddCloseCheck(() => ShellHooks.EngineWork(null));
        var d = await hooks.DecideAsync();
        Assert.False(d.MustAsk);
    }

    [Theory]
    [InlineData(LlmFitCommandKind.Download, "A model download is still running.")]
    [InlineData(LlmFitCommandKind.Run, "A model is still running.")]
    [InlineData(LlmFitCommandKind.Bench, "A benchmark is still running.")]
    [InlineData(LlmFitCommandKind.Update, "A catalogue update is still running.")]
    [InlineData(LlmFitCommandKind.HfSearch, "A Hugging Face search is still running.")]
    [InlineData(LlmFitCommandKind.Fit, "An llmfit command is still running.")]
    public async Task Running_work_asks_with_its_own_sentence(LlmFitCommandKind kind, string sentence)
    {
        var hooks = new ShellHooks();
        hooks.AddCloseCheck(() => ShellHooks.EngineWork(kind));
        var d = await hooks.DecideAsync();
        Assert.True(d.MustAsk);
        Assert.Equal(new[] { sentence }, d.Running);
        Assert.Empty(d.Problems);
        Assert.Equal($"{sentence}\nClosing App will stop it.", d.Message("App"));
        Assert.Equal("Stop running work and close?", CloseDecision.Title);
    }

    [Fact]
    public async Task Several_answers_are_listed_once_each()
    {
        var hooks = new ShellHooks();
        hooks.AddCloseCheck(() => "A model download is still running.");
        hooks.AddCloseCheck(() => "A model download is still running. ");
        hooks.AddCloseCheck(() => "A benchmark is still running.");
        var d = await hooks.DecideAsync();
        Assert.Equal(new[] { "A model download is still running.", "A benchmark is still running." }, d.Running);
        Assert.EndsWith("Closing App will stop anything still running.", d.Message("App"));
    }

    /// <summary>A check that throws (for example because another dialog is open) never means "close": the user is
    /// asked (L7).</summary>
    [Fact]
    public async Task A_check_that_throws_means_ask_not_close()
    {
        var hooks = new ShellHooks();
        hooks.AddCloseCheck(() => throw new InvalidOperationException("Only one ContentDialog can be open."));
        var d = await hooks.DecideAsync();
        Assert.True(d.MustAsk);
        Assert.Empty(d.Running);
        Assert.Single(d.Problems);
        Assert.Contains("could not check", d.Message("App"));
    }

    /// <summary>A check that never answers is cut off and counts as "may be running" (M7).</summary>
    [Fact]
    public async Task A_check_that_never_answers_times_out_and_asks()
    {
        var hooks = new ShellHooks();
        var cancelled = false;
        hooks.AddCloseCheck(async ct =>
        {
            try { await Task.Delay(Timeout.Infinite, ct); }
            catch (OperationCanceledException) { cancelled = true; throw; }
            return null;
        });
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var d = await hooks.DecideAsync(TimeSpan.FromMilliseconds(200));
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5));
        Assert.True(d.MustAsk);
        Assert.Contains(d.Problems, p => p.Contains("did not answer"));
        await Task.Delay(100);
        Assert.True(cancelled);
    }

    /// <summary>A step that blocks before its first await, or never ends, is bounded (L8); one that throws does not
    /// stop the next.</summary>
    [Fact]
    public async Task Shutdown_steps_are_bounded_even_when_they_block()
    {
        var hooks = new ShellHooks();
        using var release = new ManualResetEventSlim();
        var ran = new List<string>();
        hooks.AddShutdownStep(() => { release.Wait(); ran.Add("blocked"); }); // a wedged synchronous Dispose
        hooks.AddShutdownStep((Action)(() => throw new InvalidOperationException("boom")));
        hooks.AddShutdownStep(() => { lock (ran) ran.Add("last"); });
        var logged = new List<string>();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        await hooks.RunShutdownAsync((m, _) => { lock (logged) logged.Add(m); }, TimeSpan.FromMilliseconds(300));
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"took {sw.Elapsed}");
        Assert.Contains(logged, m => m.Contains("took more than"));
        Assert.Contains(logged, m => m.Contains("failed"));
        Assert.Contains("last", ran);
        release.Set();
    }

    [Fact]
    public async Task AcceptCloseAsync_CallsNotifyClosingSynchronouslyOnlyWhenAccepted()
    {
        var hooks = new ShellHooks();
        var closedCount = 0;
        hooks.AddCloseCheck(() => "A model is still running.");
        hooks.AddCloseAccepted(() => closedCount++);

        // Declined -> NotifyClosing is not called.
        Assert.False(await hooks.AcceptCloseAsync(_ => Task.FromResult(false)));
        Assert.Equal(0, closedCount);

        // Dialog failure -> treated as keep running; NotifyClosing is not called.
        Assert.False(await hooks.AcceptCloseAsync(_ => throw new InvalidOperationException("dialog open")));
        Assert.Equal(0, closedCount);

        // Accepted -> NotifyClosing runs synchronously before AcceptCloseAsync returns.
        Assert.True(await hooks.AcceptCloseAsync(_ => Task.FromResult(true)));
        Assert.Equal(1, closedCount);

        // RunShutdownAsync also invokes NotifyClosing at entry.
        await hooks.RunShutdownAsync((_, _) => { });
        Assert.Equal(2, closedCount);
    }
}
