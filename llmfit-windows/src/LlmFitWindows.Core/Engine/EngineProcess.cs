using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace LlmFitWindows.Core.Engine;

/// <summary>
/// One running llmfit process. It is created suspended inside a kill-on-close <see cref="ProcessJob"/> and only then
/// allowed to run, so nothing llmfit starts (llama-server, for example) can be outside the job, and an app that ends
/// in the middle leaves no suspended llmfit behind. If Windows refuses to create it in the job, it is put there
/// before it runs; if that fails too, the process is ended and the start fails. No window; stdin is an empty pipe;
/// stdout and stderr are pipes that this object owns and closes. Only those three pipe handles are inherited.
/// Used by <see cref="LlmFitRunner"/>, <see cref="LongCommandRunner"/> and <see cref="EngineProbe"/>; pages never
/// touch it.
/// </summary>
internal sealed class EngineProcess : IDisposable
{
    private readonly Lock _gate = new();
    private ProcessJob? _job;
    private IntPtr _suspendedThread;
    private bool _disposed;

    /// <summary>The running process (for waiting, the exit code and the tree kill).</summary>
    public Process Process { get; }

    /// <summary>llmfit's stdout, UTF-8.</summary>
    public StreamReader Stdout { get; }

    /// <summary>llmfit's stderr, UTF-8.</summary>
    public StreamReader Stderr { get; }

    /// <summary>Tests only: makes the next job assignment fail, to check that a start without a job is refused.</summary>
    internal static volatile bool FailJobAssignmentForTests;

    /// <summary>Tests only: as if Windows refused to create a process inside a job, so it is put there afterwards.</summary>
    internal static volatile bool RefuseJobAtCreationForTests;

    /// <summary>Tests only: the temporary folder, instead of the one of the PC.</summary>
    internal static volatile string? TempFolderForTests;

    /// <summary>Tests only: runs as soon as the process exists, before anything else is done with it.</summary>
    internal static Action<IntPtr, ProcessJob>? AfterCreateProcessForTests;

    /// <summary>Tests only: stands in for a scanner that holds up process creation (runs on the creating thread).</summary>
    internal static Action? BeforeCreateProcessForTests;

    private EngineProcess(Process process, IntPtr suspendedThread, ProcessJob job, StreamReader stdout, StreamReader stderr)
    {
        Process = process;
        _suspendedThread = suspendedThread;
        _job = job;
        Stdout = stdout;
        Stderr = stderr;
    }

    /// <summary>Starts the engine. Returns null and a plain reason if Windows refused to start it.</summary>
    public static EngineProcess? TryStart(string exePath, IReadOnlyList<string> args, out string? failure) =>
        TryStart(exePath, args, null, out failure);

    /// <summary>As above, with <paramref name="environment"/> set in the child's environment (a null value removes
    /// the variable). Everything else is inherited from the app.</summary>
    public static EngineProcess? TryStart(string exePath, IReadOnlyList<string> args,
        IReadOnlyDictionary<string, string?>? environment, out string? failure)
    {
        var proc = TryCreate(exePath, args, environment, out failure);
        if (proc is null || proc.TryResume(out failure)) return proc;
        proc.Dispose();
        return null;
    }

    /// <summary>The first half of a start: llmfit exists, in its job, but does not run before <see cref="TryResume"/>.
    /// A virus scanner can hold this up for a long time, so never call it on the window's thread or under a lock.
    /// Disposing the result ends an llmfit that never ran.</summary>
    public static EngineProcess? TryCreate(string exePath, IReadOnlyList<string> args,
        IReadOnlyDictionary<string, string?>? environment, out string? failure)
    {
        if (!EngineLocator.Exists(exePath))
        {
            failure = LlmFitMessages.Missing(exePath);
            return null;
        }

        SafeFileHandle? stdinRead = null, stdinWrite = null, stdoutRead = null, stdoutWrite = null, stderrRead = null, stderrWrite = null;
        var envBlock = IntPtr.Zero;
        var pi = default(PROCESS_INFORMATION);
        var created = false;
        ProcessJob? job = null;
        Process? process = null;
        try
        {
            CreatePipeOrThrow(out stdinRead, out stdinWrite, childEnd: ChildEnd.Read);
            CreatePipeOrThrow(out stdoutRead, out stdoutWrite, childEnd: ChildEnd.Write);
            CreatePipeOrThrow(out stderrRead, out stderrWrite, childEnd: ChildEnd.Write);

            var handles = new[] { stdinRead.DangerousGetHandle(), stdoutWrite.DangerousGetHandle(), stderrWrite.DangerousGetHandle() };
            envBlock = Marshal.StringToHGlobalUni(EnvironmentBlock(environment));
            job = ProcessJob.Create();
            if (job is null)
            {
                failure = NoJobMessage;
                return null;
            }
            BeforeCreateProcessForTests?.Invoke();
            var tryInJob = !FailJobAssignmentForTests && !RefuseJobAtCreationForTests;
            var inJob = false;
            var error = ERROR_DIRECTORY;
            foreach (var folder in WorkingFolders(exePath))
            {
                error = CreateSuspended(exePath, args, envBlock, folder, handles, tryInJob ? job : null, out pi);
                inJob = tryInJob && error == 0;
                // The way without the job in the start attributes; its error is the one to show.
                if (tryInJob && error is not (0 or ERROR_DIRECTORY))
                    error = CreateSuspended(exePath, args, envBlock, folder, handles, null, out pi);
                if (error != ERROR_DIRECTORY) break;
            }
            if (error != 0) throw new Win32Exception(error);
            created = true;
            AfterCreateProcessForTests?.Invoke(pi.hProcess, job);

            // The child holds its own copies now; the app keeps only the read ends of stdout and stderr.
            stdinRead.Dispose();
            stdinWrite.Dispose();
            stdoutWrite.Dispose();
            stderrWrite.Dispose();

            if (!inJob && (FailJobAssignmentForTests || !job.TryAssign(pi.hProcess)))
            {
                TerminateProcess(pi.hProcess, 1);
                failure = NoJobMessage;
                return null;
            }

            process = Process.GetProcessById(pi.dwProcessId);
            _ = process.Handle; // hold a handle while the process exists, so the exit code stays readable

            var stdout = new StreamReader(new FileStream(stdoutRead, FileAccess.Read, 4096, isAsync: false), new UTF8Encoding(false));
            var stderr = new StreamReader(new FileStream(stderrRead, FileAccess.Read, 4096, isAsync: false), new UTF8Encoding(false));
            stdoutRead = null;
            stderrRead = null;
            var suspended = new EngineProcess(process, pi.hThread, job, stdout, stderr);
            pi.hThread = IntPtr.Zero;
            job = null;
            process = null;
            failure = null;
            return suspended;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or ArgumentException or IOException
                                       or OutOfMemoryException or ExternalException)
        {
            if (created && pi.hProcess != IntPtr.Zero) TerminateProcess(pi.hProcess, 1);
            failure = StartFailureMessage(ex);
            return null;
        }
        finally
        {
            job?.Dispose();
            process?.Dispose();
            stdinRead?.Dispose();
            stdinWrite?.Dispose();
            stdoutRead?.Dispose();
            stdoutWrite?.Dispose();
            stderrRead?.Dispose();
            stderrWrite?.Dispose();
            if (pi.hThread != IntPtr.Zero) CloseHandle(pi.hThread);
            if (pi.hProcess != IntPtr.Zero) CloseHandle(pi.hProcess);
            if (envBlock != IntPtr.Zero) Marshal.FreeHGlobal(envBlock);
        }
    }

    /// <summary>The second half of a start: lets llmfit run. Quick. False, with a plain reason, when Windows refused or
    /// this object is disposed. Call it once.</summary>
    public bool TryResume(out string? failure)
    {
        lock (_gate)
        {
            failure = null;
            if (!_disposed && ResumeThread(_suspendedThread) != uint.MaxValue)
            {
                CloseThread();
                return true;
            }
            failure = _disposed ? "llmfit did not start." : StartFailureMessage(new Win32Exception());
            return false;
        }
    }

    /// <summary>Call under the lock.</summary>
    private void CloseThread()
    {
        if (_suspendedThread != IntPtr.Zero) CloseHandle(_suspendedThread);
        _suspendedThread = IntPtr.Zero;
    }

    private const string NoJobMessage =
        "llmfit was not started: Windows did not let the app put it in a process group it can stop, "
        + "so anything it started could be left running.";

    /// <summary>The temporary folder Windows refused. It is not offered again, because a network drive that is gone can
    /// keep Windows waiting on every start.</summary>
    private static volatile string? s_refusedTemp;

    /// <summary>Where llmfit can run, best first: the temporary folder, the engine's own folder, the folder of Windows.
    /// The next one is only asked for when Windows said that the last one is no folder. Nothing is checked here: a check
    /// could wait for a dead network drive.</summary>
    private static IEnumerable<string> WorkingFolders(string exePath)
    {
        var temp = TempFolderForTests ?? Path.GetTempPath();
        if (temp != s_refusedTemp)
        {
            yield return temp;
            s_refusedTemp = temp;
        }
        if (Path.GetDirectoryName(exePath) is { Length: > 0 } own) yield return own;
        yield return Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    }

    /// <summary>Creates llmfit suspended in <paramref name="folder"/>, with <paramref name="handles"/> (stdin, stdout,
    /// stderr) as the only handles it gets, and inside <paramref name="job"/> unless that is null. Returns 0, or the Windows error.</summary>
    private static int CreateSuspended(string exePath, IReadOnlyList<string> args, IntPtr envBlock, string folder,
        IntPtr[] handles, ProcessJob? job, out PROCESS_INFORMATION pi)
    {
        pi = default;
        IntPtr attrList = IntPtr.Zero, handleArray = IntPtr.Zero, jobArray = IntPtr.Zero;
        var listReady = false;
        try
        {
            var size = IntPtr.Zero;
            var count = job is null ? 1 : 2;
            InitializeProcThreadAttributeList(IntPtr.Zero, count, 0, ref size);
            attrList = Marshal.AllocHGlobal(size);
            if (!InitializeProcThreadAttributeList(attrList, count, 0, ref size)) return LastError();
            listReady = true;

            // Only these three handles reach the child, whatever else in the app is inheritable.
            handleArray = Marshal.AllocHGlobal(IntPtr.Size * handles.Length);
            Marshal.Copy(handles, 0, handleArray, handles.Length);
            if (!UpdateProcThreadAttribute(attrList, 0, (IntPtr)PROC_THREAD_ATTRIBUTE_HANDLE_LIST, handleArray,
                    (IntPtr)(IntPtr.Size * handles.Length), IntPtr.Zero, IntPtr.Zero))
                return LastError();
            if (job is not null)
            {
                jobArray = Marshal.AllocHGlobal(IntPtr.Size);
                Marshal.WriteIntPtr(jobArray, job.Handle);
                if (!UpdateProcThreadAttribute(attrList, 0, (IntPtr)PROC_THREAD_ATTRIBUTE_JOB_LIST, jobArray,
                        (IntPtr)IntPtr.Size, IntPtr.Zero, IntPtr.Zero))
                    return LastError();
            }

            var si = new STARTUPINFOEX();
            si.StartupInfo.cb = Marshal.SizeOf<STARTUPINFOEX>();
            si.StartupInfo.dwFlags = STARTF_USESTDHANDLES;
            si.StartupInfo.hStdInput = handles[0];
            si.StartupInfo.hStdOutput = handles[1];
            si.StartupInfo.hStdError = handles[2];
            si.lpAttributeList = attrList;
            var commandLine = new StringBuilder(CommandLine(exePath, args)); // Windows may write in it
            return CreateProcessW(exePath, commandLine, IntPtr.Zero, IntPtr.Zero, true,
                CREATE_SUSPENDED | CREATE_NO_WINDOW | EXTENDED_STARTUPINFO_PRESENT | CREATE_UNICODE_ENVIRONMENT,
                envBlock, folder, ref si, out pi)
                ? 0
                : LastError();
        }
        finally
        {
            if (listReady) DeleteProcThreadAttributeList(attrList);
            if (attrList != IntPtr.Zero) Marshal.FreeHGlobal(attrList);
            if (handleArray != IntPtr.Zero) Marshal.FreeHGlobal(handleArray);
            if (jobArray != IntPtr.Zero) Marshal.FreeHGlobal(jobArray);
        }
    }

    /// <summary>The error of the Windows call that just failed, never 0.</summary>
    private static int LastError() => Marshal.GetLastWin32Error() is var error and not 0 ? error : ERROR_GEN_FAILURE;

    /// <summary>The failure sentence when Windows refuses to start the engine. A file that is not a Windows
    /// program (ERROR_BAD_EXE_FORMAT 193 or ERROR_EXE_MACHINE_TYPE_MISMATCH 216) gets a plain sentence, because
    /// Windows' own text leaves its %1 file-name placeholder unfilled.</summary>
    internal static string StartFailureMessage(Exception ex) =>
        ex is Win32Exception { NativeErrorCode: 193 or 216 }
            ? "llmfit could not be started: the engine file is not a valid Windows program."
            : $"llmfit could not be started: {ex.Message}";

    /// <summary>Kills llmfit and every process it started. Never throws. Safe to call more than once.</summary>
    public void KillTree()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _job?.Terminate(1);
            try
            {
                if (!Process.HasExited) Process.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Already exited, or access denied: the job terminate above is the main line.
            }
        }
    }

    /// <summary>After llmfit exited by itself: end anything it left in its job (a stray child holding the pipes).</summary>
    public void EndStragglers()
    {
        lock (_gate)
        {
            if (!_disposed) _job?.Terminate(0);
        }
    }

    /// <summary>Tests only: closes the job handle without terminating it first, as happens when the app exits. The
    /// kill-on-close job then ends every process in it.</summary>
    internal void CloseJobHandleForTests()
    {
        lock (_gate)
        {
            _job?.Dispose();
            _job = null;
        }
    }

    /// <summary>Ends everything left in the job, then closes the pipes and the process handle.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _job?.Terminate(1);
            _job?.Dispose();
            _job = null;
            CloseThread();
        }
        try { Stdout.Dispose(); } catch (Exception ex) when (ex is not OutOfMemoryException) { }
        try { Stderr.Dispose(); } catch (Exception ex) when (ex is not OutOfMemoryException) { }
        try { Process.Dispose(); } catch (Exception ex) when (ex is not OutOfMemoryException) { }
    }

    /// <summary>Reads a stream to its end and keeps only the last <paramref name="keepChars"/> characters.</summary>
    public static async Task<string> ReadTailAsync(StreamReader reader, int keepChars = 16 * 1024)
    {
        var tail = new StringBuilder();
        var buf = new char[4096];
        try
        {
            int n;
            while ((n = await reader.ReadAsync(buf.AsMemory()).ConfigureAwait(false)) > 0)
            {
                tail.Append(buf, 0, n);
                if (tail.Length > 2 * keepChars) tail.Remove(0, tail.Length - keepChars);
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException) { /* the pipe closed */ }
        if (tail.Length > keepChars) tail.Remove(0, tail.Length - keepChars);
        return tail.ToString();
    }

    /// <summary>The Windows command line for <paramref name="exePath"/> and <paramref name="args"/>, quoted the way
    /// the C runtime (and Rust's std::env::args) splits it back, so llmfit receives each argument exactly.</summary>
    internal static string CommandLine(string exePath, IReadOnlyList<string> args)
    {
        var sb = new StringBuilder();
        AppendArgument(sb, exePath);
        foreach (var a in args) AppendArgument(sb, a);
        return sb.ToString();
    }

    private static void AppendArgument(StringBuilder sb, string arg)
    {
        if (sb.Length != 0) sb.Append(' ');
        if (arg.Length != 0 && !arg.Any(c => c is ' ' or '\t' or '\n' or '\v' or '"'))
        {
            sb.Append(arg);
            return;
        }
        sb.Append('"');
        for (var i = 0; i < arg.Length;)
        {
            var c = arg[i++];
            if (c == '\\')
            {
                var count = 1;
                while (i < arg.Length && arg[i] == '\\')
                {
                    i++;
                    count++;
                }
                if (i == arg.Length) sb.Append('\\', count * 2);
                else if (arg[i] == '"')
                {
                    sb.Append('\\', count * 2 + 1).Append('"');
                    i++;
                }
                else sb.Append('\\', count);
                continue;
            }
            if (c == '"') sb.Append('\\');
            sb.Append(c);
        }
        sb.Append('"');
    }

    /// <summary>The app's environment with <paramref name="changes"/> applied and PATH from <see cref="ChildPath"/>, as
    /// a sorted Windows environment block.</summary>
    internal static string EnvironmentBlock(IReadOnlyDictionary<string, string?>? changes)
    {
        var env = new SortedDictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry e in Environment.GetEnvironmentVariables())
        {
            if (e.Key is string k && e.Value is string v && k.Length > 0) env[k] = v;
        }
        if (changes is not null)
        {
            foreach (var (k, v) in changes)
            {
                if (v is null) env.Remove(k);
                else env[k] = v;
            }
        }
        ChildPath.SetForLlmFit(env);
        var sb = new StringBuilder();
        foreach (var (k, v) in env) sb.Append(k).Append('=').Append(v).Append('\0');
        sb.Append('\0');
        return sb.ToString();
    }

    private enum ChildEnd { Read, Write }

    /// <summary>A pipe whose child end is inheritable and whose app end is not.</summary>
    private static void CreatePipeOrThrow(out SafeFileHandle read, out SafeFileHandle write, ChildEnd childEnd)
    {
        var sa = new SECURITY_ATTRIBUTES { nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>(), bInheritHandle = true };
        if (!CreatePipe(out read, out write, ref sa, 0)) throw new Win32Exception();
        var appEnd = childEnd == ChildEnd.Read ? write : read;
        if (!SetHandleInformation(appEnd, HANDLE_FLAG_INHERIT, 0)) throw new Win32Exception();
    }

    private const uint CREATE_SUSPENDED = 0x00000004;
    private const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400;
    private const uint EXTENDED_STARTUPINFO_PRESENT = 0x00080000;
    private const uint CREATE_NO_WINDOW = 0x08000000;
    private const int STARTF_USESTDHANDLES = 0x00000100;
    private const int PROC_THREAD_ATTRIBUTE_HANDLE_LIST = 0x00020002;
    private const int PROC_THREAD_ATTRIBUTE_JOB_LIST = 0x0002000D; // Windows 10 and later
    private const int ERROR_GEN_FAILURE = 31;
    private const int ERROR_DIRECTORY = 267;
    private const uint HANDLE_FLAG_INHERIT = 0x00000001;

    [StructLayout(LayoutKind.Sequential)]
    private struct SECURITY_ATTRIBUTES
    {
        public int nLength;
        public IntPtr lpSecurityDescriptor;
        [MarshalAs(UnmanagedType.Bool)] public bool bInheritHandle;
    }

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
    private struct STARTUPINFOEX
    {
        public STARTUPINFO StartupInfo;
        public IntPtr lpAttributeList;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess;
        public IntPtr hThread;
        public int dwProcessId;
        public int dwThreadId;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreatePipe(out SafeFileHandle hReadPipe, out SafeFileHandle hWritePipe,
        ref SECURITY_ATTRIBUTES lpPipeAttributes, int nSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetHandleInformation(SafeFileHandle hObject, uint dwMask, uint dwFlags);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool InitializeProcThreadAttributeList(IntPtr lpAttributeList, int dwAttributeCount,
        int dwFlags, ref IntPtr lpSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UpdateProcThreadAttribute(IntPtr lpAttributeList, uint dwFlags, IntPtr attribute,
        IntPtr lpValue, IntPtr cbSize, IntPtr lpPreviousValue, IntPtr lpReturnSize);

    [DllImport("kernel32.dll")]
    private static extern void DeleteProcThreadAttributeList(IntPtr lpAttributeList);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessW(string lpApplicationName, StringBuilder lpCommandLine,
        IntPtr lpProcessAttributes, IntPtr lpThreadAttributes, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandles,
        uint dwCreationFlags, IntPtr lpEnvironment, string lpCurrentDirectory, ref STARTUPINFOEX lpStartupInfo,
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
