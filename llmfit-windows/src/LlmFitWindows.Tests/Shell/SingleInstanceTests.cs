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
    using System.IO.Pipes;
    using System.Runtime.InteropServices;
    using System.Security.AccessControl;
    using System.Security.Principal;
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

        [Fact]
        public void SecondCopy_WhenThePipeConnectsButIsNeverRead_ReturnsWithinTheTimeout()
        {
            var key = NewKey();
            using var first = new FirstCopy(key); // owns the mutex; the raw server below stands in for the hung listener
            using var server = new NamedPipeServerStream(PipeName(key), PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            var accept = server.WaitForConnectionAsync();
            using var second = SingleInstance.Claim(key);
            Assert.False(second.IsFirst);

            var sw = Stopwatch.StartNew();
            var send = Task.Run(() => second.SendToFirst(["late.gguf"], TimeSpan.FromMilliseconds(500)));
            try
            {
                Assert.True(accept.Wait(TimeSpan.FromSeconds(2)), "The second copy did not connect to the pipe.");
                var returned = send.Wait(TimeSpan.FromSeconds(2));
                Assert.True(returned,
                    $"SendToFirst did not return within 2 s after the pipe connected and nobody read (elapsed {sw.Elapsed.TotalMilliseconds:N0} ms).");
                Assert.False(send.Result);
                Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"SendToFirst took {sw.Elapsed.TotalMilliseconds:N0} ms for a 500 ms timeout.");
            }
            finally
            {
                server.Dispose();
                try { send.Wait(TimeSpan.FromSeconds(5)); } catch { }
            }
        }

        [Fact]
        public void SecondCopy_WhenTheLineIsReadButNeverAnswered_ReturnsWithinTheTimeout()
        {
            var key = NewKey();
            using var first = new FirstCopy(key);
            using var server = new NamedPipeServerStream(PipeName(key), PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            var line = Task.Run(async () =>
            {
                await server.WaitForConnectionAsync();
                return await new StreamReader(server).ReadLineAsync();
            });
            using var second = SingleInstance.Claim(key);

            var sw = Stopwatch.StartNew();
            var send = Task.Run(() => second.SendToFirst(["late.gguf"], TimeSpan.FromMilliseconds(500)));
            try
            {
                Assert.True(line.Wait(TimeSpan.FromSeconds(2)), "The line did not arrive.");
                Assert.Equal("[\"late.gguf\"]", line.Result);
                Assert.True(send.Wait(TimeSpan.FromSeconds(2)),
                    $"SendToFirst did not return within 2 s after the line was read and nobody answered (elapsed {sw.Elapsed.TotalMilliseconds:N0} ms).");
                Assert.False(send.Result);
                Assert.False(second.AccessDenied);
            }
            finally
            {
                server.Dispose();
                try { send.Wait(TimeSpan.FromSeconds(5)); } catch { }
            }
        }

        /// <summary>A first copy that runs as administrator: the mutex opens, the pipe refuses (seen on a test PC). Here a
        /// "nobody may open this" rule stands in for the administrator.</summary>
        [Fact]
        public void SecondCopy_WhenThePipeRefusesAccess_SaysSoAtOnce()
        {
            var key = NewKey();
            using var first = new FirstCopy(key);
            var rules = new PipeSecurity();
            rules.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.WorldSid, null), PipeAccessRights.ReadWrite, AccessControlType.Deny));
            using var server = NamedPipeServerStreamAcl.Create(PipeName(key), PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, rules);
            using var second = SingleInstance.Claim(key);

            var sw = Stopwatch.StartNew();
            Assert.False(second.SendToFirst(["late.gguf"], TimeSpan.FromSeconds(5)));
            Assert.True(second.AccessDenied);
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"SendToFirst took {sw.Elapsed.TotalMilliseconds:N0} ms.");
        }

        /// <summary>The same when already the mutex refuses: Program catches this exception.</summary>
        [Fact]
        public void SecondCopy_WhenTheMutexRefusesAccess_ClaimThrowsAccessDenied()
        {
            var key = NewKey();
            var descriptor = new RawSecurityDescriptor("D:(D;;GA;;;WD)");
            var bytes = new byte[descriptor.BinaryLength];
            descriptor.GetBinaryForm(bytes, 0);
            var pinned = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try
            {
                var attributes = new SecurityAttributes
                {
                    Length = Marshal.SizeOf<SecurityAttributes>(),
                    Descriptor = pinned.AddrOfPinnedObject(),
                };
                var handle = CreateMutexW(ref attributes, false, $@"Local\{Scope(key)}.Instance");
                Assert.NotEqual(0, handle);
                try { Assert.Throws<UnauthorizedAccessException>(() => SingleInstance.Claim(key)); }
                finally { CloseHandle(handle); }
            }
            finally { pinned.Free(); }
        }

        private static string Scope(string key) => $"{key}.{AccountId()}.{Process.GetCurrentProcess().SessionId}";

        private static string AccountId()
        {
            try
            {
                var sid = WindowsIdentity.GetCurrent().User?.Value;
                if (!string.IsNullOrWhiteSpace(sid)) return sid;
            }
            catch (Exception) { }
            return Environment.UserName;
        }
        private static string PipeName(string key) => Scope(key) + ".Activate";

        [StructLayout(LayoutKind.Sequential)]
        private struct SecurityAttributes
        {
            public int Length;
            public nint Descriptor;
            public int InheritHandle;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern nint CreateMutexW(ref SecurityAttributes attributes, bool initialOwner, string name);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(nint handle);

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
