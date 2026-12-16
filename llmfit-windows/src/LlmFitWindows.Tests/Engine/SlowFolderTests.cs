using LlmFitWindows.Core.Engine;
using LlmFitWindows.Tests.Pages.GetModels;
using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.Tests.Engine;

/// <summary>Work on a folder that may never answer.</summary>
public sealed class SlowFolderTests
{
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(300);

    [Fact]
    public async Task GivesTheAnswer_OrTheErrorOfTheWork()
    {
        var folders = new SlowFolder(1, Long);
        Assert.Equal(7, await folders.RunAsync(() => 7, "no"));
        Assert.Null(await folders.RunAsync<string?>(() => null, "no"));
        await Assert.ThrowsAsync<IOException>(() => folders.RunAsync<int>(() => throw new IOException("x"), "no"));
        Assert.Equal(8, await folders.RunAsync(() => 8, "no")); // the place is free again after an error
    }

    [Fact]
    public async Task NoAnswerInTime_GivesUp_AndKeepsThePlaceUntilWindowsIsDone()
    {
        using var gate = new FolderGate();
        var folders = new SlowFolder(1, Short, gate.Ask);
        var ex = await Assert.ThrowsAsync<FolderNoAnswerException>(() => Soon.AnswersAsync(() => folders.RunAsync(() => 1, "It does not answer.")));
        Assert.Equal("It does not answer.", ex.Message);

        // The work still hangs, so there is no place for more, and that is another sentence.
        Assert.Equal(0, folders.Free);
        ex = await Assert.ThrowsAsync<FolderNoAnswerException>(() => Soon.AnswersAsync(() => folders.RunAsync(() => 2, "It does not answer.")));
        Assert.Equal(SlowFolder.StillWaiting, ex.Message);
        await Wait.UntilAsync(() => gate.Asked > 0); // a busy PC may start the thread late
        Assert.Equal(1, gate.Asked);

        gate.Open();
        await Wait.UntilAsync(() => folders.Free == 1);
        Assert.Equal(3, await folders.RunAsync(() => 3, "no"));
    }

    [Fact]
    public async Task Cancel_EndsTheWaitAtOnce()
    {
        using var gate = new FolderGate();
        using var cts = new CancellationTokenSource();
        var folders = new SlowFolder(1, Long, gate.Ask);
        var waiting = await Soon.ReturnsAsync(() => folders.RunAsync(() => 1, "no", cts.Token));
        await Wait.UntilAsync(() => gate.Asked == 1);
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting.WaitAsync(TimeSpan.FromSeconds(5)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => folders.RunAsync(() => 1, "no", cts.Token));
        Assert.Equal(1, gate.Asked);
    }

    /// <summary>An unobserved error opens the window "Something went wrong" at a random moment.</summary>
    [Fact]
    public async Task AnErrorThatComesTooLate_IsNobodysError()
    {
        const string mark = "late error of SlowFolderTests";
        var unobserved = 0;
        void OnUnobserved(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            if (e.Exception.ToString().Contains(mark, StringComparison.Ordinal)) Interlocked.Increment(ref unobserved);
        }
        TaskScheduler.UnobservedTaskException += OnUnobserved;
        try
        {
            using var gate = new FolderGate { ThenThrow = new IOException(mark) };
            var folders = new SlowFolder(1, Short, gate.Ask);
            await Assert.ThrowsAsync<FolderNoAnswerException>(() => Soon.AnswersAsync(() => folders.RunAsync(() => 1, "no")));
            gate.Open();
            await Wait.UntilAsync(() => folders.Free == 1);
            for (var i = 0; i < 5; i++)
            {
                await Task.Delay(20);
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            Assert.Equal(0, Volatile.Read(ref unobserved));
        }
        finally { TaskScheduler.UnobservedTaskException -= OnUnobserved; }
    }
}
