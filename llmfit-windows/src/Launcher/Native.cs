using System;
using System.Runtime.InteropServices;
using System.Text;

namespace AppLauncher
{
    internal static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        public struct MARGINS { public int Left, Right, Top, Bottom; }

        public delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr l);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetCommandLineW();
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern uint GetModuleFileNameW(IntPtr module, StringBuilder name, uint size);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetDiskFreeSpaceExW(string folder, out ulong free, out ulong total, out ulong totalFree);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool MoveFileExW(string from, string to, uint flags);
        [DllImport("kernel32.dll")] public static extern ulong GetTickCount64();
        [DllImport("kernel32.dll", SetLastError = true)] public static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, StringBuilder name, ref uint size);
        [DllImport("psapi.dll", SetLastError = true)] public static extern bool EnumProcesses([Out] int[] ids, int bytes, out int needed);

        [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int pid);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hwnd, int cmd);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc proc, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool SetPropW(IntPtr hwnd, string name, IntPtr value);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetPropW(IntPtr hwnd, string name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr RemovePropW(IntPtr hwnd, string name);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
        [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);

        /// <summary>1 for 100%, 1.5 for 150%. Never 0, also when Windows gives no answer.</summary>
        public static double Scale(IntPtr hwnd)
        {
            try { return Scale(GetDpiForWindow(hwnd)); }
            catch (EntryPointNotFoundException) { return 1; }
        }
        public static double Scale(long dpi) => dpi < 48 ? 1 : dpi / 96.0;

        [DllImport("user32.dll")]
        public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
        [DllImport("user32.dll")] public static extern bool SystemParametersInfoW(uint action, uint p, ref int value, uint f);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
        [DllImport("dwmapi.dll")] public static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS m);

        public const uint MoveReplace = 1, MoveWriteThrough = 8;
        public const uint SwpNoZOrder = 4, SwpNoActivate = 0x10, SwpFrameChanged = 0x20, SwpNoMove = 2, SwpNoSize = 1;
        public const int SwRestore = 9;

        /// <summary>The path of the exe the user started.</summary>
        public static string ExePath()
        {
            var sb = new StringBuilder(32768);
            GetModuleFileNameW(IntPtr.Zero, sb, (uint)sb.Capacity);
            var p = sb.ToString();
            return p.StartsWith(@"\\?\UNC\", StringComparison.Ordinal) ? @"\\" + p.Substring(8)
                : p.StartsWith(@"\\?\", StringComparison.Ordinal) ? p.Substring(4) : p;
        }

        /// <summary>Everything after the exe's own name on the command line, exactly as it was typed.</summary>
        public static string ArgumentsAsTyped() => ArgumentsAsTyped(Marshal.PtrToStringUni(GetCommandLineW()) ?? "");

        public static string ArgumentsAsTyped(string line)
        {
            // As Windows reads it: the name ends at the first space outside quotes, and the quotes may be anywhere in it.
            line = line.TrimStart(' ', '\t');
            var i = 0;
            for (var quoted = false; i < line.Length && (quoted || line[i] > ' '); i++)
                if (line[i] == '"') quoted = !quoted;
            return line.Substring(i).TrimStart(' ', '\t');
        }

        /// <summary>Adds the prefix Windows needs for very long paths.</summary>
        public static string Long(string path) => path.Length < 240 ? path : AlwaysLong(path);

        /// <summary>The same for a folder whose own path may be short while the files in it are not.</summary>
        public static string AlwaysLong(string path) =>
            path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path
            : path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path.Substring(2)
            : @"\\?\" + path;
    }
}
