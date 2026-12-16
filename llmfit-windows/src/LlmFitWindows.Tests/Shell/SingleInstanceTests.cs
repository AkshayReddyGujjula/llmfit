using LlmFitWindows.Tests.TestSupport;

namespace LlmFitWindows.App
{
    /// <summary>Test stand-in for the App's error reporter, so SingleInstance.cs can be tested without WinUI.</summary>
    internal static class ErrorReporter
    {
        public static Exception? LastException { get; private set; }
        public static string? LastWhere { get; private set; }

        public static void Report(Exception ex, string where)
        {
            LastException = ex;
            LastWhere = where;
        }
    }
}

namespace LlmFitWindows.Tests.Shell
{
    using System.Diagnostics;
    using LlmFitWindows.App;

    /// <summary>Second starts while the first copy answers, is slow, hangs or closes.</summary>
    [Collection(ProcessCollection.Name)]
    public sealed class SingleInstanceTests
    {
        private static string NewKey() => "LlmFitWindowsTest-" + Guid.NewGuid().ToString("N")[..12];

        [Fact]
        public void SecondCopy_WhenFirstIsReady_HandsOverAndReceivesTheArguments()
        {
            var key = NewKey();
            using var first = new FirstCopy(key);
            Assert.True(first.Instance!.IsFirst);
            first.Instance.StartListening();
            var got = new TaskCompletionSource<string[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            first.Instance.SetHandler(args => got.TrySetResult(args));

            using var second = SingleInstance.Claim(key);
            Assert.False(second.IsFirst);
            var sw = Stopwatch.StartNew();
            var sent = second.SendToFirst(["model.gguf"], TimeSpan.FromSeconds(5));
            var elapsed = sw.Elapsed;

            Assert.True(sent);
            Assert.True(elapsed < TimeSpan.FromSeconds(2), $"Handover took {elapsed.TotalMilliseconds:N0} ms.");
            Assert.True(got.Task.Wait(TimeSpan.FromSeconds(2)));
            Assert.Equal(new[] { "model.gguf" }, got.Task.Result);
        }

        [Fact]
        public void SecondCopy_DuringASlowStart_IsAcknowledgedAndQueuedForLater()
        {
            var key = NewKey();
            using var first = new FirstCopy(key);
            first.Instance!.StartListening();

            using var second = SingleInstance.Claim(key);
            var sw = Stopwatch.StartNew();
            var sent = second.SendToFirst(["queued.gguf"], TimeSpan.FromSeconds(5));
            var elapsed = sw.Elapsed;

            Assert.True(sent);
            Assert.True(elapsed < TimeSpan.FromSeconds(2), $"Handover took {elapsed.TotalMilliseconds:N0} ms.");
            var got = new TaskCompletionSource<string[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            first.Instance.SetHandler(args => got.TrySetResult(args));
            Assert.True(got.Task.Wait(TimeSpan.FromSeconds(2)));
            Assert.Equal(new[] { "queued.gguf" }, got.Task.Result);
        }

        [Fact]
        public void SecondCopy_WhenFirstDoesNotAnswer_TimesOutAndWaitsForTheMutex()
        {
            var key = NewKey();
            using var first = new FirstCopy(key); // owns the mutex, but never starts the pipe listener
            using var second = SingleInstance.Claim(key);
            Assert.False(second.IsFirst);

            var sw = Stopwatch.StartNew();
            var sent = second.SendToFirst(["late.gguf"], TimeSpan.FromMilliseconds(350));
            var sendElapsed = sw.Elapsed;
            Assert.False(sent);
            Assert.True(sendElapsed >= TimeSpan.FromMilliseconds(250), $"SendToFirst returned after {sendElapsed.TotalMilliseconds:N0} ms.");
            Assert.True(sendElapsed < TimeSpan.FromSeconds(3), $"SendToFirst took {sendElapsed.TotalMilliseconds:N0} ms.");

            var wait = Stopwatch.StartNew();
            Assert.False(second.WaitToBecomeFirst(TimeSpan.FromMilliseconds(250)));
            Assert.True(wait.Elapsed >= TimeSpan.FromMilliseconds(200), $"WaitToBecomeFirst returned after {wait.Elapsed.TotalMilliseconds:N0} ms.");
            Assert.False(second.IsFirst);
        }

        [Fact]
        public void SecondCopy_WhenFirstStopsListening_WaitsThenTakesOverAfterRelease()
        {
            var key = NewKey();
            using var first = new FirstCopy(key);
            first.Instance!.StartListening();
            using var second = SingleInstance.Claim(key);
            Assert.False(second.IsFirst);

            first.Instance.StopListening();
            Thread.Sleep(150);
            var sw = Stopwatch.StartNew();
            var sent = second.SendToFirst(["while-closing.gguf"], TimeSpan.FromMilliseconds(350));
            var sendElapsed = sw.Elapsed;
            Assert.False(sent);
            Assert.True(sendElapsed >= TimeSpan.FromMilliseconds(250), $"SendToFirst returned after {sendElapsed.TotalMilliseconds:N0} ms.");

            first.Dispose();
            Assert.True(second.WaitToBecomeFirst(TimeSpan.FromSeconds(2)));
            Assert.True(second.IsFirst);
        }

        private sealed class FirstCopy : IDisposable
        {
            private readonly ManualResetEventSlim _stay = new(false);
            private readonly ManualResetEventSlim _claimed = new(false);
            private readonly Thread _thread;
            private int _disposed;

            public SingleInstance? Instance { get; private set; }
            public Exception? Error { get; private set; }

            public FirstCopy(string key)
            {
                _thread = new Thread(() =>
                {
                    try
                    {
                        Instance = SingleInstance.Claim(key);
                    }
                    catch (Exception ex)
                    {
                        Error = ex;
                    }
                    finally
                    {
                        _claimed.Set();
                    }
                    if (Error is null) _stay.Wait();
                    try { Instance?.Dispose(); }
                    catch (Exception ex) { Error ??= ex; }
                }) { IsBackground = true, Name = "First copy test" };
                _thread.Start();
                _claimed.Wait();
                if (Error is not null) throw new InvalidOperationException("Claim failed.", Error);
            }

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
                _stay.Set();
                _thread.Join(TimeSpan.FromSeconds(5));
                _stay.Dispose();
                _claimed.Dispose();
            }
        }
    }
}
