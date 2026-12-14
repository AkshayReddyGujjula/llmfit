using System;
using System.Diagnostics;
using System.Threading;

namespace AppLauncher
{
    /// <summary>One launcher unpacks at a time, for this Windows user in this session. Other users and sessions have
    /// their own lock (and other users their own folder), so they never wait for each other.</summary>
    internal sealed class OneAtATime : IDisposable
    {
        private static string WindowMark => Config.Key + ".Launcher.Window";
        private readonly Mutex _mutex;
        public bool Entered { get; private set; }

        private OneAtATime()
        {
            try { _mutex = new Mutex(false, @"Local\" + Config.Key + ".Launcher." + Environment.UserName.Replace('\\', '_')); }
            catch (UnauthorizedAccessException) { _mutex = null; } // held by a copy started as administrator
        }

        public static OneAtATime TryEnter()
        {
            var one = new OneAtATime();
            one.Take(0);
            return one;
        }

        private bool Take(int wait)
        {
            if (_mutex == null) return false;
            try { Entered = _mutex.WaitOne(wait); }
            catch (AbandonedMutexException) { Entered = true; } // the other one was stopped; its leftovers are tidied
            return Entered;
        }

        /// <summary>Waits until the other launcher is done (or the user gives up). Without a lock to wait for, goes on:
        /// each launcher unpacks to a folder of its own, so this is safe.</summary>
        public void Wait(WaitHandle cancelled)
        {
            while (_mutex != null && !Take(100) && !cancelled.WaitOne(0)) { }
        }

        public static void Mark(IntPtr window) => Native.SetPropW(window, WindowMark, new IntPtr(1));
        public static void Unmark(IntPtr window) => Native.RemovePropW(window, WindowMark);

        /// <summary>Brings the other launcher's window to the front. We may do that: the user has just started us. False
        /// when it has no window (yet) within the time given. Our own small window may be open by now: that is not it.</summary>
        public static bool ShowOther(TimeSpan limit)
        {
            var mark = WindowMark;
            var me = Process.GetCurrentProcess().Id;
            for (var sw = Stopwatch.StartNew(); sw.Elapsed < limit; Thread.Sleep(50))
            {
                var found = IntPtr.Zero;
                Native.EnumWindows((h, _) =>
                {
                    if (Native.GetPropW(h, mark) == IntPtr.Zero || !Native.IsWindowVisible(h)) return true;
                    Native.GetWindowThreadProcessId(h, out var owner);
                    if (owner == me) return true;
                    found = h;
                    return false;
                }, IntPtr.Zero);
                if (found == IntPtr.Zero) continue;
                if (Native.IsIconic(found)) Native.ShowWindow(found, Native.SwRestore);
                Native.SetForegroundWindow(found);
                return true;
            }
            return false;
        }

        public void Dispose()
        {
            if (Entered) _mutex.ReleaseMutex();
            _mutex?.Dispose();
        }
    }
}
