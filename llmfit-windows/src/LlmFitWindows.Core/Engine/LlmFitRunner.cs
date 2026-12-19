using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace LlmFitWindows.Core.Engine;

/// <summary>Reads llmfit's stdout while llmfit is still writing it. Throw <see cref="JsonException"/> or
/// <see cref="LlmFitFormatException"/> when the output is not what was expected.</summary>
public delegate ValueTask<T> OutputParser<T>(Stream stdout, CancellationToken ct);

/// <summary>Thrown by a parser when llmfit's output is readable but not the expected shape.</summary>
public sealed class LlmFitFormatException(string message) : Exception(message);

/// <summary>Runs quick llmfit commands. See <see cref="LlmFitRunner"/>.</summary>
public interface ILlmFitRunner
{
    /// <summary>The engine path this runner uses.</summary>
    string ExePath { get; }

    /// <summary>Runs one llmfit command and parses its stdout with <paramref name="parse"/>. Never throws for
    /// llmfit's failures; see <see cref="LlmFitResult{T}.Status"/>.</summary>
    Task<LlmFitResult<T>> RunAsync<T>(LlmFitInvocation invocation, OutputParser<T> parse, CancellationToken ct = default);
}

/// <summary>
/// Runs llmfit.exe as a child process for quick commands (everything except download, run, bench and update,
/// which go through <see cref="LongCommandRunner"/>).
/// <list type="bullet">
/// <item>Every call passes <c>--no-dashboard</c> and <c>--json</c> (built by <see cref="LlmFitInvocation"/>).</item>
/// <item>One call at a time per command kind: a second <c>fit</c> waits for the first. The caller's token cancels
/// its own call (waiting or running). At most <see cref="MaxParallel"/> llmfit processes run at once overall,
/// to keep memory use down.</item>
/// <item>stdout is parsed as a stream while llmfit writes it (the full <c>fit</c> output is over 30 MB), and the first
/// 64 KB are also kept so llmfit's <c>{"error":...}</c> document can be read whatever the parser expected.
/// stderr is drained at the same time, so neither pipe can fill.</item>
/// <item>Timeout and cancel kill the whole process tree (a Job Object, then Process.Kill with the tree).</item>
/// <item>The status is decided in this order: Cancelled, Timeout, BadOutput when llmfit was stopped for printing too
/// much (<see cref="MaxOutputBytes"/>), Failed (non-zero exit), BadOutput, Ok.</item>
/// </list>
/// </summary>
public sealed class LlmFitRunner : ILlmFitRunner, IDisposable
{
    /// <summary>The default time a quick command may take.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(300);

    /// <summary>How many llmfit processes may run at once across all command kinds.</summary>
    public const int MaxParallel = 2;

    private const int HeadBytes = 64 * 1024;

    /// <summary>The most one quick command may print on stdout (bytes). The largest real answer, <c>fit
    /// --show-incompatible</c>, is about 43 MB, and it grows by 2 to 3 KB for every model that an update of the model
    /// list adds. Past this llmfit is stopped and the call ends BadOutput, so a broken program cannot fill the memory.</summary>
    internal const long DefaultMaxOutputBytes = 256L * 1024 * 1024;

    /// <summary><see cref="DefaultMaxOutputBytes"/>, smaller in tests.</summary>
    internal long MaxOutputBytes { get; init; } = DefaultMaxOutputBytes;

    private readonly Func<string> _exePath;
    private readonly Func<EngineDefaults>? _defaults;
    private readonly TimeSpan _timeout;
    private readonly ConcurrentDictionary<LlmFitCommandKind, SemaphoreSlim> _perKind = new();
    private readonly SemaphoreSlim _overall = new(MaxParallel, MaxParallel);
    private readonly ConcurrentDictionary<EngineProcess, byte> _running = new();
    private readonly CancellationTokenSource _disposed = new();

    /// <summary>A runner for the engine at <paramref name="exePath"/>, or at <see cref="EngineLocator.Resolve"/>
    /// (read on every call) when null.</summary>
    public LlmFitRunner(string? exePath = null, TimeSpan? defaultTimeout = null)
        : this(exePath is null ? () => EngineLocator.Resolve() : () => exePath, defaultTimeout) { }

    /// <summary>A runner that asks <paramref name="exePath"/> for the engine path on every call, and
    /// <paramref name="defaults"/> (when given) for the user's settings applied to every call
    /// (see <see cref="EngineDefaults.ApplyTo"/>).</summary>
    public LlmFitRunner(Func<string> exePath, TimeSpan? defaultTimeout = null, Func<EngineDefaults>? defaults = null)
    {
        _exePath = exePath;
        _defaults = defaults;
        _timeout = defaultTimeout ?? DefaultTimeout;
    }

    public string ExePath => _exePath();

    /// <summary>How many llmfit processes this runner has running right now.</summary>
    public int RunningCount => _running.Count;

    /// <summary>The version gate, set by <see cref="EngineHost"/>: a call only starts llmfit when this says the
    /// engine at that path is Ready. Null (a runner made directly) means no gate.</summary>
    internal Func<string, CancellationToken, Task<EngineStatus>>? EngineCheck { get; set; }

    /// <summary>Cancelled when the runner is disposed (the app is closing).</summary>
    internal CancellationToken Closing => _disposed.Token;

    public async Task<LlmFitResult<T>> RunAsync<T>(LlmFitInvocation invocation, OutputParser<T> parse,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        invocation = await EngineDefaults.SettleAsync(_defaults, invocation, ct).ConfigureAwait(false);
        invocation = EngineDefaults.Read(_defaults).ApplyTo(invocation);
        var args = invocation.ToArgumentList();
        var refused = LlmFitInvocation.Check(args);
        if (refused is not null) return Done<T>(LlmFitStatus.StartFailed, args, sw, refused);

        if (_disposed.IsCancellationRequested) return Done<T>(LlmFitStatus.Cancelled, args, sw, LlmFitMessages.Closing);
        CancellationTokenSource linked;
        try { linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _disposed.Token); }
        catch (ObjectDisposedException) { return Done<T>(LlmFitStatus.Cancelled, args, sw, LlmFitMessages.Closing); }
        using var _linked = linked;
        var token = linked.Token;

        var exe = EngineLocator.SafeCall(_exePath);
        if (!EngineLocator.Exists(exe)) return Done<T>(LlmFitStatus.EngineMissing, args, sw, LlmFitMessages.Missing(exe));
        if (EngineCheck is { } check)
        {
            // The version gate, before taking a slot: the check itself may need to start llmfit.
            EngineStatus status;
            try
            {
                status = await check(exe, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return Done<T>(LlmFitStatus.Cancelled, args, sw, _disposed.IsCancellationRequested ? LlmFitMessages.Closing : LlmFitMessages.Cancelled);
            }
            if (!status.IsReady)
            {
                return Done<T>(status.State == EngineState.Missing ? LlmFitStatus.EngineMissing : LlmFitStatus.StartFailed,
                    args, sw, status.Message, kind: status.State == EngineState.TooOld ? "engine-too-old" : "engine-broken");
            }
        }

        var gate = _perKind.GetOrAdd(invocation.Kind, _ => new SemaphoreSlim(1, 1));
        var gotGate = false;
        var gotOverall = false;
        try
        {
            await gate.WaitAsync(token).ConfigureAwait(false);
            gotGate = true;
            await _overall.WaitAsync(token).ConfigureAwait(false);
            gotOverall = true;
            return await RunProcessAsync(exe, invocation, args, parse, sw, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return Done<T>(LlmFitStatus.Cancelled, args, sw, LlmFitMessages.Cancelled);
        }
        catch (ObjectDisposedException)
        {
            return Done<T>(LlmFitStatus.Cancelled, args, sw, LlmFitMessages.Cancelled);
        }
        finally
        {
            if (gotOverall) _overall.Release();
            if (gotGate) gate.Release();
        }
    }

    private async Task<LlmFitResult<T>> RunProcessAsync<T>(string exe, LlmFitInvocation invocation, IReadOnlyList<string> args,
        OutputParser<T> parse, Stopwatch sw, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        // On a worker: a scanner can hold up Windows here, and the caller can be the window's thread.
        string? failure = null;
        var proc = await Task.Run(() => EngineProcess.TryCreate(exe, args, invocation.Environment, out failure)).ConfigureAwait(false);
        if (proc is null)
        {
            ct.ThrowIfCancellationRequested();
            return Done<T>(LlmFitStatus.StartFailed, args, sw, failure ?? "llmfit did not start.");
        }
        _running[proc] = 0;
        try
        {
            ct.ThrowIfCancellationRequested(); // cancelled or closing meanwhile: llmfit never ran and is ended below
            if (!proc.TryResume(out failure)) return Done<T>(LlmFitStatus.StartFailed, args, sw, failure ?? "llmfit did not start.");

            var head = new HeadCapturingStream(proc.Stdout.BaseStream, HeadBytes, MaxOutputBytes, proc.KillTree);
            var parseTask = Task.Run(() => ParseAndDrainAsync(head, parse, ct));
            var stderrTask = EngineProcess.ReadTailAsync(proc.Stderr);

            var timeout = invocation.Timeout ?? _timeout;
            var timedOut = false;
            var cancelled = false;
            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                cts.CancelAfter(timeout);
                try
                {
                    await proc.Process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
                    proc.EndStragglers();
                }
                catch (OperationCanceledException)
                {
                    cancelled = ct.IsCancellationRequested;
                    timedOut = !cancelled;
                    proc.KillTree();
                }
            }

            (bool Ok, T? Value, string? Error, string? Detail) parsed;
            string stderr;
            try
            {
                parsed = await parseTask.WaitAsync(TimeSpan.FromSeconds(60), ct).ConfigureAwait(false);
                stderr = await stderrTask.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // Cancelled while llmfit's output was still being read: stop it and let the reads end.
                proc.KillTree();
                return Done<T>(LlmFitStatus.Cancelled, args, sw, _disposed.IsCancellationRequested ? LlmFitMessages.Closing : LlmFitMessages.Cancelled);
            }
            catch (TimeoutException)
            {
                // Something still holds a pipe open after llmfit ended: kill it and treat it as a hang.
                proc.KillTree();
                return Done<T>(LlmFitStatus.Timeout, args, sw, "llmfit's output did not close after it finished, so it was stopped.");
            }

            if (cancelled) return Done<T>(LlmFitStatus.Cancelled, args, sw, LlmFitMessages.Cancelled, stderr: stderr);
            if (timedOut) return Done<T>(LlmFitStatus.Timeout, args, sw, LlmFitMessages.Timeout(timeout), stderr: stderr);
            // Before the exit code (the app ended llmfit itself) and whatever the parser made of the part it saw.
            if (head.TooLarge) return Done<T>(LlmFitStatus.BadOutput, args, sw, LlmFitMessages.BadOutput(LlmFitMessages.TooLargePart), stderr: stderr);

            var exit = proc.Process.ExitCode;
            if (exit != 0)
            {
                var headBytes = head.Head;
                var (kind, docMessage) = ReadErrorDocument(headBytes);
                // llmfit's error document, else its stderr, else what it printed on stdout (some failures print
                // their only diagnostic there).
                var engineError = docMessage ?? LlmFitMessages.FirstLines(stderr) ?? StdoutExcerpt(headBytes);
                return Done<T>(LlmFitStatus.Failed, args, sw, LlmFitMessages.ForExit(exit, engineError), exit, stderr,
                    kind, engineError);
            }
            if (!parsed.Ok)
            {
                if (parsed.Detail is not null) EngineDiagnostics.Report($"{invocation.Kind} output", parsed.Detail);
                return Done<T>(LlmFitStatus.BadOutput, args, sw, LlmFitMessages.BadOutput(parsed.Error ?? "unknown error"),
                    exit, stderr) with { Detail = parsed.Detail };
            }
            return new LlmFitResult<T>
            {
                Status = LlmFitStatus.Ok,
                Value = parsed.Value,
                ExitCode = 0,
                Stderr = stderr,
                Arguments = args,
                Elapsed = sw.Elapsed,
            };
        }
        finally
        {
            _running.TryRemove(proc, out _);
            proc.Dispose();
        }
    }

    /// <summary>Parses, then reads the rest of the pipe to its end whatever happened, so llmfit never blocks on a
    /// full pipe.</summary>
    /// <summary>The message part says what is wrong in plain words; the serializer's own text (paths, line and byte
    /// positions, type names) goes only in Detail, which the app logs.</summary>
    private static async Task<(bool Ok, T? Value, string? Error, string? Detail)> ParseAndDrainAsync<T>(Stream stdout,
        OutputParser<T> parse, CancellationToken ct)
    {
        (bool, T?, string?, string?) result;
        try
        {
            var value = await parse(stdout, ct).ConfigureAwait(false);
            result = (true, value, null, null);
        }
        catch (OperationCanceledException)
        {
            result = (false, default, "cancelled", null);
        }
        catch (JsonException ex)
        {
            result = (false, default, LlmFitMessages.BadJsonPart, EngineDiagnostics.Describe(ex));
        }
        catch (LlmFitFormatException ex)
        {
            result = (false, default, ex.Message, null);
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or DecoderFallbackException
                                       or FormatException or ArgumentException)
        {
            result = (false, default, LlmFitMessages.BadShapePart, EngineDiagnostics.Describe(ex));
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            result = (false, default, "the output pipe closed", EngineDiagnostics.Describe(ex));
        }
        try { await stdout.CopyToAsync(Stream.Null).ConfigureAwait(false); }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException) { /* the pipe closed */ }
        catch (LlmFitFormatException) { /* too much output: llmfit was stopped, and the runner says so */ }
        return result;
    }

    /// <summary>Reads llmfit's <c>{"error":{"kind","message"}}</c> document from the start of stdout, if it is one.</summary>
    internal static (string? Kind, string? Message) ReadErrorDocument(byte[] head)
    {
        if (head.Length == 0) return (null, null);
        try
        {
            // Only the first JSON value: llmfit may print more after its error document.
            var reader = new Utf8JsonReader(head, new JsonReaderOptions { AllowMultipleValues = true });
            using var doc = JsonDocument.ParseValue(ref reader);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.Object)
            {
                string? S(string name) => err.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                return (S("kind"), S("message"));
            }
        }
        catch (JsonException) { /* not an error document */ }
        return (null, null);
    }

    /// <summary>The start of stdout as text, for a failure with no error document and no stderr. Null if blank or
    /// if it is JSON (a document that is not an error says nothing about the failure).</summary>
    internal static string? StdoutExcerpt(byte[] head)
    {
        if (head.Length == 0) return null;
        var text = Encoding.UTF8.GetString(head, 0, Math.Min(head.Length, 4096));
        var trimmed = text.TrimStart();
        if (trimmed.StartsWith('{') || trimmed.StartsWith('[')) return null;
        return LlmFitMessages.FirstLines(text);
    }

    private static LlmFitResult<T> Done<T>(LlmFitStatus status, IReadOnlyList<string> args, Stopwatch sw, string message,
        int? exit = null, string stderr = "", string? kind = null, string? engineError = null) => new()
    {
        Status = status,
        Message = message,
        ExitCode = exit,
        Stderr = stderr,
        ErrorKind = kind,
        EngineError = engineError,
        Arguments = args,
        Elapsed = sw.Elapsed,
    };

    /// <summary>Cancels every call and kills every llmfit this runner started.</summary>
    public void Dispose()
    {
        if (!_disposed.IsCancellationRequested) _disposed.Cancel();
        foreach (var p in _running.Keys) p.KillTree();
    }

    /// <summary>Passes reads through and keeps a copy of the first bytes. Past <paramref name="max"/> bytes it calls
    /// <paramref name="stop"/> and every read throws, so neither a parser nor the drain gets more.</summary>
    private sealed class HeadCapturingStream(Stream inner, int keep, long max, Action stop) : Stream
    {
        private readonly MemoryStream _head = new();
        private long _total;

        /// <summary>True once more than the allowed bytes came.</summary>
        public bool TooLarge { get; private set; }

        public byte[] Head
        {
            get { lock (_head) return _head.ToArray(); }
        }

        private void Capture(ReadOnlySpan<byte> data)
        {
            _total += data.Length;
            if (_total > max)
            {
                if (!TooLarge)
                {
                    TooLarge = true;
                    stop();
                }
                throw new LlmFitFormatException(LlmFitMessages.TooLargePart);
            }
            lock (_head)
            {
                var room = keep - (int)_head.Length;
                if (room > 0) _head.Write(data[..Math.Min(room, data.Length)]);
            }
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = inner.Read(buffer, offset, count);
            Capture(buffer.AsSpan(offset, n));
            return n;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var n = await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            Capture(buffer.Span[..n]);
            return n;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
