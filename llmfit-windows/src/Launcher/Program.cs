using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;

namespace AppLauncher
{
    /// <summary>The exe the user double-clicks. Everything about the product is in launcher.ini.</summary>
    internal static class Program
    {
        /// <summary>A later start shows nothing unless the app needs longer than this.</summary>
        private const int QuickMs = 700;

        [STAThread]
        private static int Main(string[] args)
        {
            if (TestHooks.Get("GALLERY") is string gallery) return DrawGallery(gallery);

            var exe = Native.ExePath();
            var home = TestHooks.Get("HOME") ?? Path.GetDirectoryName(exe) ?? Path.GetPathRoot(exe);
            var local = TestHooks.Get("LOCALAPPDATA") ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            // No such folder in a broken Windows profile: the user's temp folder then, never a folder beside the exe.
            if (string.IsNullOrWhiteSpace(local) || !Path.IsPathRooted(local)) local = Path.GetTempPath();
            var productFolder = Path.Combine(local, Config.LocalFolder);
            var silent = Config.HasArg(args, "args.quiet") || Config.HasArg(args, "args.tool");

            Log.Open(Config.HasArg(args, "args.owndata") ? null : home, productFolder);
            Log.Write("---- " + Config.Name + " " + Config.Version + " launcher, " + exe + (silent ? " (no window)" : ""));

            var flow = new Flow(exe, home, productFolder, Native.ArgumentsAsTyped(), silent);
            var worker = new Thread(flow.Run) { IsBackground = true, Name = "Launcher" };
            worker.Start();
            if (silent) flow.Finished.WaitOne();
            else if (WaitHandle.WaitAny(new WaitHandle[] { flow.Finished, flow.NeedWindow }, QuickMs) != 0) ShowWindow(flow);
            // Closed by the user: let the worker stop and clean up, but never hang on it.
            flow.Finished.WaitOne(10000);
            flow.Tidy();
            return flow.ExitCode;
        }

        // In methods of their own, so the window code is only loaded when a window is needed.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ShowWindow(Flow flow) => LoadingWindow.Run(flow);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int DrawGallery(string folder) { Gallery.Draw(folder); return 0; }
    }
}
