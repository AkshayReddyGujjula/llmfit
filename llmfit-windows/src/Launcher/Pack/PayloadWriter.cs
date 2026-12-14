// Used by tools\pack-launcher.ps1 only (Windows PowerShell compiles it, so C# 5). Not part of the launcher exe.
using System;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;

namespace AppLauncher
{
    public static class PayloadWriter
    {
        /// <summary>Writes launcher bytes + packed app to <paramref name="output"/>. Files are read and written as
        /// streams; nothing large is held in memory. Returns the unpacked size.</summary>
        public static long Write(string launcherExe, string folder, string[] relativePaths, string output)
        {
            var paths = (string[])relativePaths.Clone();
            Array.Sort(paths, StringComparer.OrdinalIgnoreCase); // the same input gives the same exe
            foreach (var p in paths)
                if (!PayloadFormat.IsSafePath(p)) throw new InvalidDataException("Cannot pack this path: " + p);

            var work = output + ".blocks";
            if (Directory.Exists(work)) Directory.Delete(work, true);
            Directory.CreateDirectory(work);
            try
            {
                var files = new PackedFile[paths.Length];
                Parallel.For(0, paths.Length, new ParallelOptions { MaxDegreeOfParallelism = Math.Min(6, Environment.ProcessorCount) },
                    i => files[i] = PackOne(Path.Combine(folder, paths[i]), paths[i], Path.Combine(work, i + ".bin")));

                long offset = 0, unpacked = 0;
                foreach (var f in files) { f.Offset = offset; offset += f.PackedSize; unpacked += f.Size; }
                var list = PayloadFormat.WriteList(files);
                var header = PayloadFormat.MakeHeader(list, offset, unpacked, files.Length);

                using (var o = new FileStream(output, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
                {
                    using (var l = File.OpenRead(launcherExe))
                    {
                        var end = PayloadFormat.EndOfExe(l);
                        if (end != l.Length) throw new InvalidDataException("The launcher exe already has something after its own bytes.");
                        l.Position = 0;
                        l.CopyTo(o);
                    }
                    o.Write(header, 0, header.Length);
                    o.Write(list, 0, list.Length);
                    for (var i = 0; i < files.Length; i++)
                    {
                        var block = files[i].Deflated ? Path.Combine(work, i + ".bin") : Path.Combine(folder, paths[i]);
                        using (var b = File.OpenRead(block))
                        {
                            if (b.Length != files[i].PackedSize) throw new InvalidDataException("A file changed while packing: " + paths[i]);
                            b.CopyTo(o, 1 << 20);
                        }
                    }
                    while (o.Position % 8 != 0) o.WriteByte(0); // a signature starts on a multiple of 8
                }
                return unpacked;
            }
            finally { Directory.Delete(work, true); }
        }

        private static PackedFile PackOne(string source, string relative, string block)
        {
            var f = new PackedFile { Path = relative };
            using (var sha = PayloadFormat.NewSha256())
            using (var s = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16))
            {
                using (var o = new FileStream(block, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                using (var z = new DeflateStream(o, CompressionLevel.Optimal, true))
                {
                    var buffer = new byte[1 << 16];
                    int n;
                    while ((n = s.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        sha.TransformBlock(buffer, 0, n, null, 0);
                        z.Write(buffer, 0, n);
                        f.Size += n;
                    }
                    sha.TransformFinalBlock(buffer, 0, 0);
                    f.Sha256 = PayloadFormat.Hex(sha.Hash);
                }
            }
            f.PackedSize = new FileInfo(block).Length;
            f.Deflated = f.PackedSize < f.Size;
            if (!f.Deflated) { f.PackedSize = f.Size; File.Delete(block); }
            return f;
        }
    }
}
