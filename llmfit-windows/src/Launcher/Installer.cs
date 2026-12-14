using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace AppLauncher
{
    internal sealed class NotEnoughSpaceException : Exception
    {
        public readonly long Needed, Free;
        public NotEnoughSpaceException(long needed, long free, string message) : base(message) { Needed = needed; Free = free; }
    }

    internal enum InstallState
    {
        /// <summary>The finished marker is there and every file is present with the right size.</summary>
        Ready,
        /// <summary>As Ready, but Windows was restarted since it was unpacked: read every file once, because a power cut
        /// can leave a file with the right size and no content.</summary>
        CheckOnce,
        /// <summary>The folder is there but something is off.</summary>
        Damaged,
        Missing,
    }

    /// <summary>The unpacked copy of the app: %LOCALAPPDATA%\[product]\app\[version]-[id]\.
    /// <para>First time: unpack to app\.unpack-xxxx, then rename, then (after the checks) write the finished marker.
    /// Stopped at any point, the next start finds no marker and puts it right: a leftover .unpack- folder is deleted, a
    /// folder without a marker is read through and only bad files are unpacked again.</para>
    /// Only folders inside app\ with these two kinds of names are ever changed or deleted.</summary>
    internal sealed class Installer
    {
        public const string MarkerName = ".launcher-ready";
        private const string TempPrefix = ".unpack-";

        private readonly Payload _payload;
        private readonly Flow _flow;
        public readonly string Root;    // ...\app
        public readonly string Folder;  // ...\app\<version>-<id>
        private string Marker => Path.Combine(Folder, MarkerName);

        public Installer(Payload payload, string productFolder, Flow flow)
        {
            _payload = payload;
            _flow = flow;
            Root = Path.Combine(productFolder, "app");
            Folder = Path.Combine(Root, Config.Version + "-" + payload.Id);
        }

        // ---- What is there now ----

        public InstallState Look()
        {
            if (!Directory.Exists(Native.Long(Folder))) return InstallState.Missing;
            var marker = ReadMarker();
            if (marker == null) return InstallState.Damaged;
            if (WrongSizes().Count > 0) return InstallState.Damaged;
            if (marker.TryGetValue("settled", out var settled) && settled == "yes") return InstallState.Ready;
            return marker.TryGetValue("boot", out var boot) && SameBoot(boot) ? InstallState.Ready : InstallState.CheckOnce;
        }

        public bool AnyWrongSize() => WrongSizes().Count > 0;

        /// <summary>Takes the marker away, so the next start reads every file.</summary>
        public void Distrust() => TryDelete(Marker);

        private List<PackedFile> WrongSizes()
        {
            var root = Native.AlwaysLong(Folder);
            var sizes = new Dictionary<string, long>(_payload.Files.Count + 8, StringComparer.OrdinalIgnoreCase);
            foreach (var f in new DirectoryInfo(root).EnumerateFiles("*", SearchOption.AllDirectories))
                sizes[f.FullName.Substring(root.Length + 1)] = f.Length;
            var wrong = new List<PackedFile>();
            foreach (var f in _payload.Files)
                if (!sizes.TryGetValue(f.Path, out var size) || size != f.Size) wrong.Add(f);
            return wrong;
        }

        private Dictionary<string, string> ReadMarker()
        {
            try
            {
                var values = new Dictionary<string, string>();
                foreach (var line in File.ReadAllLines(Native.Long(Marker)))
                {
                    var eq = line.IndexOf('=');
                    if (eq > 0) values[line.Substring(0, eq)] = line.Substring(eq + 1);
                }
                return values.TryGetValue("key", out var key) && key == Config.Key
                    && values.TryGetValue("files", out var hash) && hash == _payload.ListHash ? values : null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return null; }
        }

        /// <summary>The last step. Written to a new file first and then renamed, so it is never half there.</summary>
        public void WriteMarker(bool settled)
        {
            var text = "key=" + Config.Key + "\r\nversion=" + Config.Version + "\r\nfiles=" + _payload.ListHash
                + "\r\nboot=" + BootTime().ToString(CultureInfo.InvariantCulture) + "\r\nsettled=" + (settled ? "yes" : "no") + "\r\n";
            var temp = Native.Long(Marker + NewName());
            using (var s = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var b = Encoding.UTF8.GetBytes(text);
                s.Write(b, 0, b.Length);
                s.Flush(true);
            }
            MoveOver(temp, Native.Long(Marker));
        }

        /// <summary>When Windows was started, in seconds since 2000.</summary>
        private static long BootTime() =>
            (long)(DateTime.UtcNow - new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds - (long)(Native.GetTickCount64() / 1000);

        // A few minutes of room for a corrected clock. A wrong "no" only costs one read of the files.
        private static bool SameBoot(string boot) =>
            long.TryParse(boot, NumberStyles.Integer, CultureInfo.InvariantCulture, out var t) && Math.Abs(BootTime() - t) < 180;

        // ---- Making it right ----

        /// <summary>First time: unpacks everything to a temp folder and renames it.</summary>
        public void Unpack()
        {
            CreateRoot();
            _payload.CheckLength();
            NeedSpace(_payload.Files);
            var temp = Path.Combine(Root, TempPrefix + Guid.NewGuid().ToString("N").Substring(0, 8));
            // Held open while we work, so another Windows session does not take this folder for a leftover. Windows
            // removes it when this process ends for any reason.
            using (new FileStream(Native.Long(temp + ".lock"), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
            {
                try
                {
                    UnpackFiles(_payload.Files, temp, replace: false);
                    Finish(temp);
                }
                catch
                {
                    DeleteFolder(temp);
                    throw;
                }
            }
        }

        private void Finish(string temp)
        {
            var wait = 50;
            for (var sw = System.Diagnostics.Stopwatch.StartNew(); ;)
            {
                try { Directory.Move(Native.Long(temp), Native.Long(Folder)); return; }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    // Another session may have finished the same version meanwhile: Repair (called next) checks it.
                    if (Directory.Exists(Native.Long(Folder))) { DeleteFolder(temp); Repair(); return; }
                    // An antivirus may still be reading the new files: give it time.
                    // A slow disk needs longer, and giving up means unpacking everything again.
                    _flow.ThrowIfCancelled();
                    if (sw.ElapsedMilliseconds > 60000) throw;
                    Thread.Sleep(wait);
                    wait = Math.Min(wait * 2, 250);
                }
            }
        }

        /// <summary>Reads every file in the folder and unpacks the bad ones again, in place, so it also works while the
        /// app runs from it. Returns how many were bad.</summary>
        public int Repair()
        {
            var sizes = WrongSizes();
            var bad = new List<PackedFile>(sizes);
            var rest = new List<PackedFile>();
            foreach (var f in _payload.Files) if (!sizes.Contains(f)) rest.Add(f);
            long total = 0;
            foreach (var f in rest) total += f.Size;
            _flow.Begin(Step.Checking, total);
            Parallel(rest, () => new byte[Buffer], (f, buffer) =>
            {
                var path = Native.Long(Path.Combine(Folder, f.Path));
                try
                {
                    using (var sha = PayloadFormat.NewSha256())
                    using (var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan))
                    {
                        int n;
                        while ((n = s.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            sha.TransformBlock(buffer, 0, n, null, 0);
                            _flow.Advance(n);
                        }
                        sha.TransformFinalBlock(buffer, 0, 0);
                        if (PayloadFormat.Hex(sha.Hash) != f.Sha256) lock (bad) bad.Add(f);
                    }
                }
                // A bad spot on the disk: unpack the file again. A file that is only in use is not bad.
                catch (IOException e) when ((e.HResult & 0xFFFF) is var error && (error == 23 || error == 1117 || error == 1392)) { lock (bad) bad.Add(f); }
            });
            if (bad.Count == 0) return 0;
            Log.Write("Unpacking " + bad.Count + " of " + _payload.Files.Count + " files again. First: " + bad[0].Path);
            TryDelete(Marker);
            _payload.CheckLength();
            NeedSpace(bad);
            UnpackFiles(bad, Folder, replace: true);
            return bad.Count;
        }

        private const int Buffer = 1 << 17;

        /// <summary>The end of a temporary file's name. Different each time: another Windows session may do the same work.</summary>
        private static string NewName() => ".new-" + Guid.NewGuid().ToString("N").Substring(0, 8);

        private void UnpackFiles(List<PackedFile> files, string to, bool replace)
        {
            long total = 0;
            var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { to };
            foreach (var f in files)
            {
                total += f.Size;
                folders.Add(Path.GetDirectoryName(Path.Combine(to, f.Path)));
            }
            foreach (var d in folders) Directory.CreateDirectory(Native.Long(d));
            _flow.Begin(Step.Unpacking, total);
            var delay = TestHooks.Number("DELAY_MS", 0);
            Parallel(files, () => new byte[Buffer], (f, buffer) =>
            {
                var final = Native.Long(Path.Combine(to, f.Path));
                var path = replace ? final + NewName() : final;
                try
                {
                    using (var sha = PayloadFormat.NewSha256())
                    using (var packed = _payload.OpenPacked(f))
                    using (var plain = f.Deflated ? new DeflateStream(packed, CompressionMode.Decompress) : packed)
                    using (var o = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read, 1))
                    {
                        if (f.Size > 0) o.SetLength(f.Size); // room for the whole file at once: less scattered, and a full disk shows early
                        long done = 0;
                        while (true)
                        {
                            _flow.ThrowIfCancelled();
                            int n;
                            try { n = plain.Read(buffer, 0, buffer.Length); }
                            catch (InvalidDataException e) { throw new DamagedFileException("A packed file was changed: " + f.Path, e); }
                            if (n <= 0) break;
                            done += n;
                            if (done > f.Size) break;
                            sha.TransformBlock(buffer, 0, n, null, 0);
                            o.Write(buffer, 0, n);
                            _flow.Advance(n);
                        }
                        sha.TransformFinalBlock(buffer, 0, 0);
                        if (done != f.Size || PayloadFormat.Hex(sha.Hash) != f.Sha256)
                            throw new DamagedFileException("A packed file was changed: " + f.Path);
                    }
                    if (replace) MoveOver(path, final);
                }
                catch when (replace)
                {
                    TryDelete(path); // a half-written file must not stay in the app's folder
                    throw;
                }
                if (delay > 0) Thread.Sleep(delay);
            });
        }

        /// <summary>Works through the files on a few threads, the largest first. Each thread holds one 128 KB buffer.
        /// The first error stops all of them and is thrown here.</summary>
        private void Parallel(List<PackedFile> files, Func<byte[]> newBuffer, Action<PackedFile, byte[]> work)
        {
            var order = files.ToArray();
            Array.Sort(order, (a, b) => b.Size != a.Size ? b.Size.CompareTo(a.Size) : string.CompareOrdinal(a.Path, b.Path));
            var next = -1;
            Exception first = null;
            ThreadStart run = () =>
            {
                var buffer = newBuffer();
                while (Volatile.Read(ref first) == null)
                {
                    var i = Interlocked.Increment(ref next);
                    if (i >= order.Length) return;
                    try { _flow.ThrowIfCancelled(); work(order[i], buffer); }
                    catch (Exception e) { Interlocked.CompareExchange(ref first, e, null); return; }
                }
            };
            var threads = new Thread[Math.Min(TestHooks.Number("THREADS", Math.Min(4, Environment.ProcessorCount)), Math.Max(1, order.Length)) - 1];
            for (var i = 0; i < threads.Length; i++) (threads[i] = new Thread(run) { IsBackground = true }).Start();
            run();
            foreach (var t in threads) t.Join();
            if (first != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
        }

        private void CreateRoot() => Directory.CreateDirectory(Native.Long(Root));

        private void NeedSpace(List<PackedFile> files)
        {
            long needed = Config.Number("space.spare", 50) * 1048576L;
            foreach (var f in files) needed += (f.Size + 4095) / 4096 * 4096;
            if (TestHooks.Get("FREE_BYTES") is string fake) { if (long.Parse(fake) < needed) throw Space(needed, long.Parse(fake)); return; }
            if (Native.GetDiskFreeSpaceExW(Root, out var free, out _, out _) && (long)Math.Min(free, long.MaxValue) < needed)
                throw Space(needed, (long)free);
        }

        private static NotEnoughSpaceException Space(long needed, long free) =>
            new NotEnoughSpaceException(needed, free, "Needed " + needed + " bytes, free " + free + " bytes.");

        /// <summary>The disk became full while unpacking: the same message as when it is seen before.</summary>
        public NotEnoughSpaceException SpaceRanOut(Exception e)
        {
            long needed = Config.Number("space.spare", 50) * 1048576L;
            foreach (var f in _payload.Files) needed += (f.Size + 4095) / 4096 * 4096;
            Native.GetDiskFreeSpaceExW(Root, out var free, out _, out _);
            return new NotEnoughSpaceException(needed, (long)free, e.Message);
        }

        // ---- Tidying ----

        /// <summary>Deletes unpack folders that a stopped launcher left behind.</summary>
        public void DeleteLeftovers()
        {
            if (!Directory.Exists(Root)) return;
            foreach (var d in Directory.GetDirectories(Root, TempPrefix + "*"))
            {
                var lockFile = d + ".lock";
                // The lock file goes away with its process. Still there: in use, or left by a power cut (then it can be deleted).
                if (File.Exists(lockFile)) { try { File.Delete(lockFile); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { continue; } }
                Log.Write("Deleting a leftover folder: " + Path.GetFileName(d));
                DeleteFolder(d);
            }
            foreach (var f in Directory.GetFiles(Root, TempPrefix + "*.lock"))
                if (!Directory.Exists(f.Substring(0, f.Length - 5))) TryDelete(f);
        }

        /// <summary>After this version started well: deletes older versions of this app that nothing runs from. A newer
        /// version is left alone.</summary>
        public void DeleteOldVersions()
        {
            try
            {
                System.Version.TryParse(Config.Version, out var ours);
                foreach (var d in Directory.GetDirectories(Root))
                {
                    var m = Regex.Match(Path.GetFileName(d), @"^(\d+(?:\.\d+){1,3})-[0-9a-f]{8}$");
                    if (!m.Success || string.Equals(d, Folder, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!System.Version.TryParse(m.Groups[1].Value, out var theirs) || ours == null || theirs > ours) continue;
                    if (!IsOurs(d) || RunsFrom(d)) continue;
                    // Renamed first: if anything in it is still open Windows refuses, and the folder stays whole.
                    var trash = Path.Combine(Root, TempPrefix + "old-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                    try { Directory.Move(Native.Long(d), Native.Long(trash)); }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { continue; }
                    Log.Write("Deleting an older version: " + Path.GetFileName(d));
                    DeleteFolder(trash);
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Log.Write("Tidying stopped: " + e.Message); }
        }

        /// <summary>A finished version carries our marker. One without a marker (stopped before its checks) is ours too
        /// when its app exe is there, but another session may be working on it, so it must be a day old.</summary>
        private static bool IsOurs(string folder)
        {
            try
            {
                var marker = Path.Combine(folder, MarkerName);
                if (File.Exists(marker)) return File.ReadAllText(marker).StartsWith("key=" + Config.Key + "\r\n", StringComparison.Ordinal);
                return File.Exists(Path.Combine(folder, Config.AppExe)) && Directory.GetLastWriteTimeUtc(folder) < DateTime.UtcNow.AddDays(-1);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return false; }
        }

        private static bool RunsFrom(string folder)
        {
            var start = folder.TrimEnd('\\') + "\\";
            return AnyProcess(file => file.StartsWith(start, StringComparison.OrdinalIgnoreCase)) ?? true;
        }

        /// <summary>The app runs from another version's folder.</summary>
        public bool OtherVersionRuns()
        {
            string root = Root.TrimEnd('\\') + "\\", ours = Folder + "\\", exe = "\\" + Config.AppExe;
            return AnyProcess(file => file.StartsWith(root, StringComparison.OrdinalIgnoreCase) && file.EndsWith(exe, StringComparison.OrdinalIgnoreCase)
                && !file.StartsWith(ours, StringComparison.OrdinalIgnoreCase)) ?? false;
        }

        /// <summary>Null when Windows gives no list.</summary>
        private static bool? AnyProcess(Func<string, bool> match)
        {
            var ids = new int[4096];
            if (!Native.EnumProcesses(ids, ids.Length * 4, out var bytes)) return null;
            var name = new StringBuilder(32768);
            for (var i = 0; i < bytes / 4; i++)
            {
                var h = Native.OpenProcess(0x1000 /* query, limited */, false, ids[i]);
                if (h == IntPtr.Zero) continue;
                try
                {
                    name.Length = 0;
                    var size = (uint)name.Capacity;
                    if (Native.QueryFullProcessImageNameW(h, 0, name, ref size) && match(name.ToString())) return true;
                }
                finally { Native.CloseHandle(h); }
            }
            return false;
        }

        private static void MoveOver(string from, string to)
        {
            for (var tries = 0; !Native.MoveFileExW(from, to, Native.MoveReplace | Native.MoveWriteThrough); tries++)
            {
                var error = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
                if (tries >= 10)
                {
                    TryDelete(from);
                    throw new IOException(new Win32Exception(error).Message + " (" + to + ")", unchecked((int)0x80070000) | error);
                }
                Thread.Sleep(100);
            }
        }

        private static void TryDelete(string file)
        {
            try { File.Delete(Native.Long(file)); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }

        private static void DeleteFolder(string folder)
        {
            for (var tries = 0; tries < 5 && Directory.Exists(Native.Long(folder)); tries++)
            {
                try { Directory.Delete(Native.Long(folder), true); return; }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Thread.Sleep(100 << tries); }
            }
        }
    }
}
