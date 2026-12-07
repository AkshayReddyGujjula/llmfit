using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace LlmFitWindows.Core.Engine;

/// <summary>
/// A Windows Job Object that kills every process in it when it is terminated or its handle closes. llmfit is put
/// in one right after it starts, so Cancel and app exit also end anything llmfit started (llama-server, for
/// example). Never throws from <see cref="Terminate"/> or <see cref="Dispose"/>.
/// </summary>
internal sealed class ProcessJob : IDisposable
{
    private readonly SafeJobHandle _handle;

    private ProcessJob(SafeJobHandle handle) => _handle = handle;

    /// <summary>Creates a kill-on-close job and puts <paramref name="process"/> in it. Null if Windows refuses;
    /// the caller then falls back to <see cref="Process.Kill(bool)"/> with the whole tree.</summary>
    public static ProcessJob? TryAttach(Process process)
    {
        SafeJobHandle? job = null;
        try
        {
            job = CreateJobObjectW(IntPtr.Zero, null);
            if (job.IsInvalid) { job.Dispose(); return null; }
            var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
            info.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
            if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, ref info,
                    (uint)Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>()))
            {
                job.Dispose();
                return null;
            }
            if (!AssignProcessToJobObject(job, process.Handle))
            {
                job.Dispose();
                return null;
            }
            return new ProcessJob(job);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or ExternalException)
        {
            job?.Dispose();
            return null;
        }
    }

    /// <summary>Ends every process in the job. Safe to call more than once.</summary>
    public void Terminate(uint exitCode = 1)
    {
        try
        {
            if (!_handle.IsClosed && !_handle.IsInvalid) TerminateJobObject(_handle, exitCode);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Nothing more can be done; Process.Kill is the second line.
        }
    }

    public void Dispose()
    {
        try { _handle.Dispose(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { /* closing the handle kills the job anyway */ }
    }

    private const int JobObjectExtendedLimitInformation = 9;
    private const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000;

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IO_COUNTERS
    {
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
        public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
        public IO_COUNTERS IoInfo;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }

    private sealed class SafeJobHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public SafeJobHandle() : base(true) { }
        protected override bool ReleaseHandle() => CloseHandle(handle);
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeJobHandle CreateJobObjectW(IntPtr lpJobAttributes, string? lpName);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(SafeJobHandle hJob, int infoClass,
        ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION info, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(SafeJobHandle hJob, IntPtr hProcess);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateJobObject(SafeJobHandle hJob, uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr h);
}
