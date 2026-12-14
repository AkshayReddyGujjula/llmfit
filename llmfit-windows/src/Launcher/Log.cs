using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace AppLauncher
{
    /// <summary>logs\launcher.log, in the same place as the app's own logs: beside the user's exe when that folder can be
    /// written to, else in the product's folder under %LOCALAPPDATA%. Lines are kept until the place is known. A failed
    /// write never stops the launcher.</summary>
    internal static class Log
    {
        private const long MaxBytes = 256 * 1024;
        private static readonly object Gate = new object();
        private static readonly StringBuilder Waiting = new StringBuilder();
        private static string _file;

        public static void Write(string line)
        {
            lock (Gate)
            {
                Waiting.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture))
                    .Append(' ').Append(line).Append("\r\n");
                if (_file != null) Flush(_file);
            }
        }

        /// <summary>Uses the first of these folders that can be written to.</summary>
        public static void Open(params string[] dataFolders)
        {
            lock (Gate)
            {
                if (_file != null) return;
                foreach (var f in dataFolders)
                {
                    if (f == null) continue;
                    var file = Path.Combine(f, "logs", "launcher.log");
                    if (!Flush(file)) continue;
                    _file = file;
                    return;
                }
            }
        }

        private static bool Flush(string file)
        {
            try
            {
                Directory.CreateDirectory(Native.Long(Path.GetDirectoryName(file)));
                file = Native.Long(file);
                var info = new FileInfo(file);
                if (info.Exists && info.Length > MaxBytes) info.Delete();
                using (var s = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
                {
                    var b = Encoding.UTF8.GetBytes(Waiting.ToString());
                    s.Write(b, 0, b.Length);
                }
                Waiting.Length = 0;
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is NotSupportedException)
            {
                return false;
            }
        }
    }
}
