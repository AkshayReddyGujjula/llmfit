using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using LlmFitWindows.Core.Engine;

namespace LlmFitWindows.Core.ViewState.GetModels;

/// <summary>What the user asked <c>run</c> for. Null values leave llmfit's defaults (port 8080, all GPU layers,
/// 4096 context).</summary>
public sealed record RunRequest
{
    /// <summary>A GGUF path, or the name of a model in llmfit's models folder (<see cref="ModelFiles.Resolve"/>).</summary>
    public required string Model { get; init; }
    public int? Port { get; init; }
    public int? Ngl { get; init; }
    public int? CtxSize { get; init; }
    /// <summary>Full <c>u32</c> context size when provided (takes precedence over <see cref="CtxSize"/>).</summary>
    public uint? CtxSizeU32 { get; init; }

    internal LlmFitInvocation ToInvocation(bool server, string? modelsDir)
    {
        int? ctx = CtxSizeU32 is { } u && u <= int.MaxValue ? (int)u : CtxSizeU32 is null ? CtxSize : null;
        var inv = LlmFitCommands.Run(new RunOptions { Model = Model.Trim(), Server = server, Port = Port, Ngl = Ngl, CtxSize = ctx });
        if (CtxSizeU32 is { } big && big > int.MaxValue)
            inv = CliNumber.WithFlag(inv, "--ctx-size", big.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return GetModelsSession.WithModelsDir(inv, modelsDir);
    }
}

/// <summary>One running interactive terminal chat session. Closing the console or calling <see cref="Stop"/>
/// ends the console and every child process (llmfit and llama-cli). When llmfit exits while <c>cmd /k</c> stays
/// open for reading output, <see cref="Exited"/> completes so the shared long-task slot is released.</summary>
public interface ITerminalSession : IDisposable
{
    /// <summary>Completes when llmfit exits or when the terminal process exits.</summary>
    Task Exited { get; }

    /// <summary>Terminates the terminal and every child process it started. Safe to call more than once.</summary>
    void Stop();

    /// <summary>True when the window closed by itself right after it opened, before llmfit or llama.cpp ended in it.</summary>
    bool ClosedAtOnce => false;
}

/// <summary>Opens a new contained console window and returns a handle to watch and stop it.</summary>
public interface ITerminalLauncher
{
    /// <summary>Starts <paramref name="start"/> inside a kill-on-close job. Returns null with a plain reason on failure.</summary>
    ITerminalSession? TryOpen(ProcessStartInfo start, out string? reason);
}

/// <summary>The real launcher: starts a new interactive console process suspended, places it in a kill-on-close
/// <see cref="ProcessJob"/>, and only then resumes it. Closing the app or calling <see cref="ITerminalSession.Stop"/>
/// terminates the console, llmfit and llama-cli together.</summary>
public sealed class ConsoleTerminalLauncher : ITerminalLauncher
{
    /// <summary>Tests only: hides the console window so automated tests never flash a window or steal focus.</summary>
    internal static volatile bool HideWindowForTests;

    /// <summary>Tests only: makes the next job assignment fail, verifying fail-closed refusal.</summary>
    internal static volatile bool FailJobAssignmentForTests;

    private const string CmdKeepOpenPrefix = "/d /v:off /s /k \"";

    public ITerminalSession? TryOpen(ProcessStartInfo start, out string? reason)
    {
        IntPtr envBlock = IntPtr.Zero;
        var pi = default(PROCESS_INFORMATION);
        var created = false;
        ProcessJob? job = null;
        Process? process = null;
        string? signalPath = null;
        try
        {
            var si = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>() };
            if (HideWindowForTests)
            {
                si.dwFlags = STARTF_USESHOWWINDOW;
                si.wShowWindow = SW_HIDE;
            }

            var launchArgs = start.Arguments;
            if (!string.IsNullOrEmpty(launchArgs)
                && launchArgs.StartsWith(CmdKeepOpenPrefix, StringComparison.Ordinal)
                && launchArgs.EndsWith('"')
                && launchArgs.Length > CmdKeepOpenPrefix.Length + 1)
            {
                // Append a silent no-op redirection after llmfit finishes so the app learns llmfit exited while
                // cmd /k stays open with all output readable.
                signalPath = Path.Combine(Path.GetTempPath(), $"llmfit-chat-{Guid.NewGuid():N}.done");
                var inner = launchArgs[CmdKeepOpenPrefix.Length..^1];
                launchArgs = $"{CmdKeepOpenPrefix}{inner} & break> \"{signalPath}\"\"";
            }

            envBlock = Marshal.StringToHGlobalUni(EnvironmentBlock(start));
            var cmdLine = new StringBuilder();
            cmdLine.Append('"').Append(start.FileName).Append('"');
            if (!string.IsNullOrEmpty(launchArgs)) cmdLine.Append(' ').Append(launchArgs);

            var cwd = string.IsNullOrWhiteSpace(start.WorkingDirectory) ? null : start.WorkingDirectory;
            if (!CreateProcessW(start.FileName, cmdLine, IntPtr.Zero, IntPtr.Zero, false,
                    CREATE_SUSPENDED | CREATE_NEW_CONSOLE | CREATE_UNICODE_ENVIRONMENT,
                    envBlock, cwd, ref si, out pi))
                throw new Win32Exception();
            created = true;

            job = FailJobAssignmentForTests ? null : ProcessJob.Create();
            if (job is null || !job.TryAssign(pi.hProcess))
            {
                TerminateProcess(pi.hProcess, 1);
                reason = "Chat was not started: Windows did not let the app put the terminal in a process group it can stop, "
                       + "so llmfit could be left running.";
                return null;
            }

            process = Process.GetProcessById(pi.dwProcessId);
            _ = process.Handle; // keep handle open so exit detection stays valid
            if (ResumeThread(pi.hThread) == uint.MaxValue) throw new Win32Exception();

            var session = new ConsoleTerminalSession(process, job, signalPath);
            process = null;
            job = null;
            signalPath = null;
            reason = null;
            return session;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException
                                       or ArgumentException or ExternalException)
        {
            if (created && pi.hProcess != IntPtr.Zero) TerminateProcess(pi.hProcess, 1);
            reason = "Windows did not open the terminal window: " + ex.Message;
            return null;
        }
        finally
        {
            job?.Dispose();
            process?.Dispose();
            TryDeleteSignal(signalPath);
            if (pi.hThread != IntPtr.Zero) CloseHandle(pi.hThread);
            if (pi.hProcess != IntPtr.Zero) CloseHandle(pi.hProcess);
            if (envBlock != IntPtr.Zero) Marshal.FreeHGlobal(envBlock);
        }
    }

    private static string EnvironmentBlock(ProcessStartInfo start)
    {
        var env = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in start.Environment)
        {
            if (!string.IsNullOrEmpty(k) && v is not null) env[k] = v;
        }
        var sb = new StringBuilder();
        foreach (var (k, v) in env) sb.Append(k).Append('=').Append(v).Append('\0');
        sb.Append('\0');
        return sb.ToString();
    }

    private static void TryDeleteSignal(string? path)
    {
        if (string.IsNullOrEmpty(path)) return;
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
    }

    internal sealed class ConsoleTerminalSession : ITerminalSession
    {
        private readonly Lock _gate = new();
        private readonly Process _process;
        private readonly int _processId;
        private readonly string? _signalPath;
        private readonly CancellationTokenSource _consoleCts = new();
        private ProcessJob? _job;
        private readonly TaskCompletionSource _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private static readonly TimeSpan AtOnce = TimeSpan.FromSeconds(2);
        private readonly long _opened = Stopwatch.GetTimestamp();
        private volatile bool _consoleExited;
        private volatile bool _closedAtOnce;
        private volatile bool _stopped;
        private bool _disposed;

        public ConsoleTerminalSession(Process process, ProcessJob job, string? signalPath)
        {
            _process = process;
            _processId = process.Id;
            _job = job;
            _signalPath = signalPath;
            _ = Task.Run(WatchConsoleAsync);
            if (signalPath is not null) _ = Task.Run(WatchEngineExitAsync);
        }

        public int ProcessId => _processId;
        public bool HasConsoleExited => _consoleExited;
        public bool ClosedAtOnce => _closedAtOnce;
        public Task Exited => _exited.Task;

        public void Stop()
        {
            lock (_gate)
            {
                if (_disposed) return;
                _stopped = true;
                _job?.Terminate(1);
                try
                {
                    if (!_process.HasExited) _process.Kill(entireProcessTree: true);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException) { }
            }
        }

        public void Dispose()
        {
            var ownCleanup = false;
            lock (_gate)
            {
                if (!_disposed)
                {
                    _disposed = true;
                    ownCleanup = true;
                    _job?.Terminate(1);
                    _job?.Dispose();
                    _job = null;
                }
            }
            try { _consoleCts.Cancel(); } catch (ObjectDisposedException) { }
            if (ownCleanup)
            {
                try
                {
                    if (!_process.HasExited) _process.Kill(entireProcessTree: true);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException) { }
                try { _process.Dispose(); } catch (Exception ex) when (ex is not OutOfMemoryException) { }
            }
            TryDeleteSignal(_signalPath);
            _exited.TrySetResult();
        }

        private async Task WatchEngineExitAsync()
        {
            try
            {
                while (!_consoleCts.IsCancellationRequested)
                {
                    if (_signalPath is not null && File.Exists(_signalPath))
                    {
                        TryDeleteSignal(_signalPath);
                        // Release the shared long-task slot while leaving cmd /k open so output stays readable.
                        _exited.TrySetResult();
                        return;
                    }
                    await Task.Delay(40, _consoleCts.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
            catch (Exception ex) when (ex is not OutOfMemoryException) { }
        }

        private async Task WatchConsoleAsync()
        {
            try
            {
                await _process.WaitForExitAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { }
            finally
            {
                _closedAtOnce = !_stopped && !_exited.Task.IsCompleted && Stopwatch.GetElapsedTime(_opened) < AtOnce;
                _consoleExited = true;
                try { _consoleCts.Cancel(); } catch (ObjectDisposedException) { }
                var ownCleanup = false;
                lock (_gate)
                {
                    if (!_disposed)
                    {
                        _disposed = true;
                        ownCleanup = true;
                        _job?.Terminate(0);
                        _job?.Dispose();
                        _job = null;
                    }
                }
                if (ownCleanup)
                {
                    try { _process.Dispose(); } catch (Exception ex) when (ex is not OutOfMemoryException) { }
                }
                TryDeleteSignal(_signalPath);
                _exited.TrySetResult();
            }
        }
    }

    private const uint CREATE_SUSPENDED = 0x00000004;
    private const uint CREATE_NEW_CONSOLE = 0x00000010;
    private const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400;
    private const int STARTF_USESHOWWINDOW = 0x00000001;
    private const short SW_HIDE = 0;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int cb;
        public IntPtr lpReserved;
        public IntPtr lpDesktop;
        public IntPtr lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute;
        public int dwFlags;
        public short wShowWindow;
        public short cbReserved2;
        public IntPtr lpReserved2;
        public IntPtr hStdInput;
        public IntPtr hStdOutput;
        public IntPtr hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess;
        public IntPtr hThread;
        public int dwProcessId;
        public int dwThreadId;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessW(string lpApplicationName, StringBuilder lpCommandLine,
        IntPtr lpProcessAttributes, IntPtr lpThreadAttributes, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandles,
        uint dwCreationFlags, IntPtr lpEnvironment, string? lpCurrentDirectory, ref STARTUPINFO lpStartupInfo,
        out PROCESS_INFORMATION lpProcessInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint ResumeThread(IntPtr hThread);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateProcess(IntPtr hProcess, uint uExitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);
}

/// <summary>
/// "Chat in a terminal": a new console window running llama-cli, llama.cpp's own chat, on the model file. The app starts
/// it itself, with what <c>llmfit run &lt;model&gt;</c> would pass except "-cnv": llmfit 1.1.24 always adds that, and
/// llama-cli (seen in build 13171) no longer takes it and stops at once. Chat is on by itself there. A llama.cpp that is
/// one single llama.exe has the same program as <c>llama cli</c>. When llama.cpp's chat or the model file is not found,
/// the window runs <c>llmfit run</c> as on the command line, and llmfit says what is
/// missing. The window is <c>cmd.exe /k</c>, so it stays open afterwards and every message stays readable. The user's
/// settings are applied by <see cref="EngineDefaults.ApplyTo"/> and <see cref="ChildPath"/>, the same as for every other
/// llmfit call.
/// </summary>
public static class ChatTerminal
{
    /// <summary>Characters cmd.exe would read even inside double quotes, refused in any argument.</summary>
    private static readonly char[] Refused = ['"', '%', '\r', '\n', '\0'];

    /// <summary>The invocation for the chat: <c>run &lt;model&gt;</c> with the optional GPU layers and context, and
    /// <c>LLMFIT_MODELS_DIR</c> when the page sets a models folder.</summary>
    public static LlmFitInvocation Invocation(RunRequest r, string? modelsDir) =>
        r.ToInvocation(server: false, modelsDir);

    /// <summary>The process to start, or null with a reason (engine missing, an argument cmd.exe cannot carry).</summary>
    public static ProcessStartInfo? Build(string exePath, EngineDefaults defaults, RunRequest r, string? modelsDir,
        out string? reason) => Build(exePath, defaults, r, modelsDir, singleProgram: true, out reason);

    /// <param name="singleProgram">As for <see cref="ChatProgram"/>.</param>
    internal static ProcessStartInfo? Build(string exePath, EngineDefaults defaults, RunRequest r, string? modelsDir,
        bool singleProgram, out string? reason)
    {
        if (string.IsNullOrWhiteSpace(r.Model))
        {
            reason = "Type a model file name or path first.";
            return null;
        }
        if (!File.Exists(exePath))
        {
            reason = LlmFitMessages.Missing(exePath);
            return null;
        }
        var inv = defaults.ApplyTo(Invocation(r, modelsDir));
        var args = inv.ToArgumentList();
        reason = LlmFitInvocation.Check(args);
        if (reason is not null) return null;

        var start = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            UseShellExecute = false,
            CreateNoWindow = false,
            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        };
        foreach (var (k, v) in inv.Environment)
        {
            if (v is null) start.Environment.Remove(k);
            else start.Environment[k] = v;
        }
        ChildPath.Set(start.Environment);

        var model = r.Model.Trim();
        IEnumerable<string> command = Path.IsPathFullyQualified(model) && File.Exists(model) && ChatProgram(start.Environment["PATH"], singleProgram) is { } chat
            ? [.. chat, "-m", model, "-ngl", Number(r.Ngl ?? -1), "-c", Number((long?)r.CtxSizeU32 ?? r.CtxSize ?? 4096)]
            : args.Prepend(exePath);
        foreach (var a in command)
        {
            if (a.IndexOfAny(Refused) >= 0)
            {
                reason = $"The terminal window cannot pass \"{a}\" on: it holds a quote, a percent sign or a line break.";
                return null;
            }
        }
        // cmd /s /k "<line>": with /s, cmd removes the first and the last quote and runs the rest as typed.
        start.Arguments = "/d /v:off /s /k \"" + string.Join(' ', command.Select(a => $"\"{a}\"")) + "\"";
        return start;
    }

    /// <summary>What starts llama.cpp's chat with this PATH: the first llama-cli.exe, else "llama.exe cli", else null.
    /// The same choice as llmfit: llama.exe counts only when there is no llama-server.exe either.</summary>
    /// <param name="singleProgram">True only when llmfit itself found llama.cpp: without that, a llama.exe can be another
    /// program with the same name.</param>
    internal static IReadOnlyList<string>? ChatProgram(string? path, bool singleProgram) =>
        LlamaCli(path) is { } cli ? [cli]
        : singleProgram && First(path, "llama-server.exe") is null && First(path, "llama.exe") is { } llama ? [llama, "cli"]
        : null;

    /// <summary>The first llama-cli.exe on this PATH, or null.</summary>
    internal static string? LlamaCli(string? path) => First(path, "llama-cli.exe");

    /// <summary>The first file with this name on this PATH, or null.</summary>
    private static string? First(string? path, string program) => (path ?? "").Split(';')
        .Select(folder => Path.Combine(folder.Trim().Trim('"'), program))
        .FirstOrDefault(file => Path.IsPathFullyQualified(file) && File.Exists(file));

    private static string Number(long value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
