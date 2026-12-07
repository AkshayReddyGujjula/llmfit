using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace LlmFitWindows.App;

/// <summary>One copy of the app at a time.
/// The first copy owns a named mutex and listens on a named pipe (both scoped to this user and Windows session).
/// A second copy sends its command line through the pipe and waits for an acknowledgement, so its options
/// reach the first copy. The first copy queues the requests until its window is ready, then
/// handles them on the UI thread (bring to front).
/// If the first copy is shutting down and does not answer, the second copy waits for the mutex to be released
/// and then starts normally instead of exiting silently.</summary>
public sealed partial class SingleInstance : IDisposable
{
    private const string Ack = "ok";
    private readonly Mutex _mutex;
    private readonly string _pipeName;
    private bool _ownsMutex;
    private readonly CancellationTokenSource _stop = new();
    private Thread? _listener;
    private readonly object _gate = new();
    private readonly Queue<string[]> _pending = new();
    private Action<string[]>? _handler;
    private int _disposed;

    private SingleInstance(string key)
    {
        var scope = $"{key}.{Environment.UserName}.{System.Diagnostics.Process.GetCurrentProcess().SessionId}";
        _pipeName = scope + ".Activate";
        _mutex = new Mutex(initiallyOwned: true, $@"Local\{scope}.Instance", out _ownsMutex);
    }

    public static SingleInstance Claim(string key) => new(key);

    public bool IsFirst => _ownsMutex;

    /// <summary>First copy: start the pipe server at once (before XAML starts), so a second launch during a slow
    /// start is not lost. Requests are queued until <see cref="SetHandler"/> is called.</summary>
    public void StartListening()
    {
        if (!IsFirst || _listener is not null) return;
        _listener = new Thread(ListenLoop) { IsBackground = true, Name = "Single-instance listener" };
        _listener.Start();
    }

    /// <summary>First copy: called (on the listener thread) with each second copy's arguments. Queued requests are
    /// delivered at once.</summary>
    public void SetHandler(Action<string[]> handler)
    {
        string[][] queued;
        lock (_gate)
        {
            _handler = handler;
            queued = _pending.ToArray();
            _pending.Clear();
        }
        foreach (var args in queued) SafeInvoke(handler, args);
    }

    /// <summary>Stops answering second copies (called at the start of shutdown). A second copy then waits for the
    /// mutex instead of being told "ok" by a window that is closing.</summary>
    public void StopListening() => _stop.Cancel();

    /// <summary>Second copy: hands the arguments to the first copy. Returns true when the first copy acknowledged.
    /// Returns false when it did not answer; then <see cref="WaitToBecomeFirst"/> decides what happens.</summary>
    public bool SendToFirst(string[] args, TimeSpan timeout)
    {
        // Allow the first copy to take the foreground (Windows foreground rules).
        AllowSetForegroundWindow(AsfwAny);
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                using var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut);
                var remaining = (int)Math.Max(100, (deadline - DateTime.UtcNow).TotalMilliseconds);
                client.Connect(Math.Min(remaining, 1000));
                using var writer = new StreamWriter(client, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
                using var reader = new StreamReader(client, Encoding.UTF8, false, 1024, leaveOpen: true);
                writer.WriteLine(JsonSerializer.Serialize(args, SingleInstanceJson.Default.StringArray));
                var readTask = reader.ReadLineAsync();
                if (readTask.Wait(TimeSpan.FromSeconds(3)) && readTask.Result == Ack) return true;
            }
            catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException or AggregateException)
            {
                // The first copy is busy or closing; try again until the deadline.
            }
            Thread.Sleep(150);
        }
        return false;
    }

    /// <summary>Second copy, after <see cref="SendToFirst"/> failed: waits for the first copy to finish closing.
    /// True when this copy now owns the mutex and should start normally.</summary>
    public bool WaitToBecomeFirst(TimeSpan timeout)
    {
        try
        {
            if (_mutex.WaitOne(timeout)) { _ownsMutex = true; return true; }
        }
        catch (AbandonedMutexException)
        {
            _ownsMutex = true; // the first copy died; we own it now
            return true;
        }
        return false;
    }

    private void ListenLoop()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(_pipeName, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                server.WaitForConnectionAsync(_stop.Token).GetAwaiter().GetResult();
                using var reader = new StreamReader(server, Encoding.UTF8, false, 4096, leaveOpen: true);
                using var writer = new StreamWriter(server, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
                var lineTask = reader.ReadLineAsync(_stop.Token).AsTask();
                if (!lineTask.Wait(TimeSpan.FromSeconds(3))) continue;
                var line = lineTask.Result;
                var args = line is null ? [] : JsonSerializer.Deserialize(line, SingleInstanceJson.Default.StringArray) ?? [];
                if (_stop.IsCancellationRequested) return; // closing: do not acknowledge
                Deliver(args);
                writer.WriteLine(Ack);
            }
            catch (OperationCanceledException) { return; }
            catch (AggregateException ae) when (ae.InnerException is OperationCanceledException) { return; }
            catch (Exception ex) when (ex is IOException or JsonException or ObjectDisposedException or AggregateException)
            {
                // A broken client; keep listening.
                Thread.Sleep(50);
            }
        }
    }

    private void Deliver(string[] args)
    {
        Action<string[]>? handler;
        lock (_gate)
        {
            handler = _handler;
            if (handler is null) { _pending.Enqueue(args); return; }
        }
        SafeInvoke(handler, args);
    }

    private static void SafeInvoke(Action<string[]> handler, string[] args)
    {
        try { handler(args); }
        catch (Exception ex) { ErrorReporter.Report(ex, "second-launch request"); }
    }

    /// <summary>Releases the mutex. Must run on the thread that created it (the UI thread, which is Main's thread).</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        _stop.Cancel();
        _listener?.Join(1000);
        if (_ownsMutex)
        {
            try { _mutex.ReleaseMutex(); } catch (ApplicationException) { /* released on another thread */ }
        }
        _mutex.Dispose();
        _stop.Dispose();
    }

    private const int AsfwAny = -1;

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(int dwProcessId);
}

[System.Text.Json.Serialization.JsonSerializable(typeof(string[]))]
internal sealed partial class SingleInstanceJson : System.Text.Json.Serialization.JsonSerializerContext;
