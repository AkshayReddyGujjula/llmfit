// Shared by the launcher (reads) and tools\pack-launcher.ps1 (writes). Windows PowerShell compiles this file too, with
// an old compiler, so keep to C# 5 here and in Pack\PayloadWriter.cs.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace AppLauncher
{
    /// <summary>The packed file is missing a part or was changed, or could not be read.</summary>
    public sealed class DamagedFileException : Exception
    {
        public DamagedFileException(string message) : base(message) { }
        public DamagedFileException(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>One packed file. Offset counts from the start of the data part.</summary>
    public sealed class PackedFile
    {
        public string Path;      // relative, with backslashes
        public long Size;        // unpacked bytes
        public long PackedSize;  // bytes in the exe
        public long Offset;
        public bool Deflated;    // false: stored as it is
        public string Sha256;    // of the unpacked file, lower case hex
    }

    /// <summary>The packed app sits right after the launcher's own bytes:
    /// <code>
    /// launcher exe | header (128 bytes) | file list (UTF-8 text) | data, one block per file | (a signature, added later)
    /// </code>
    /// The start is found from the exe's own section table, never from the end of the file, so a code signature can be
    /// added at the end. The header holds the length and the sha256 of the file list; the list holds the sha256 of every
    /// file. So any missing or changed byte is found.</summary>
    public static class PayloadFormat
    {
        public const int HeaderSize = 128;
        public const int Version = 1;
        private const string MagicText = "APP-LAUNCHER-PK1";
        private const int HashAt = 88;

        public static byte[] Magic { get { return Encoding.ASCII.GetBytes(MagicText); } }

        /// <summary>SHA-256 from Windows itself (the .NET Framework default is several times slower).</summary>
        public static HashAlgorithm NewSha256() { return new SHA256Cng(); }

        public static string Hex(byte[] bytes)
        {
            var c = new char[bytes.Length * 2];
            const string digits = "0123456789abcdef";
            for (var i = 0; i < bytes.Length; i++)
            {
                c[i * 2] = digits[bytes[i] >> 4];
                c[i * 2 + 1] = digits[bytes[i] & 15];
            }
            return new string(c);
        }

        /// <summary>Where the exe's own bytes end: the end of its last section.</summary>
        public static long EndOfExe(Stream s)
        {
            var dos = ReadAt(s, 0, 64);
            if (dos[0] != 'M' || dos[1] != 'Z') throw new DamagedFileException("The file is not a program.");
            long pe = BitConverter.ToInt32(dos, 0x3C);
            var head = ReadAt(s, pe, 24);
            if (head[0] != 'P' || head[1] != 'E') throw new DamagedFileException("The file is not a program.");
            int sections = BitConverter.ToUInt16(head, 6), optional = BitConverter.ToUInt16(head, 20);
            var table = ReadAt(s, pe + 24 + optional, sections * 40);
            long end = 0;
            for (var i = 0; i < sections; i++)
            {
                long size = BitConverter.ToUInt32(table, i * 40 + 16), at = BitConverter.ToUInt32(table, i * 40 + 20);
                if (size > 0) end = Math.Max(end, at + size);
            }
            return end;
        }

        public static byte[] MakeHeader(byte[] list, long dataLength, long unpackedLength, int files)
        {
            var h = new byte[HeaderSize];
            Magic.CopyTo(h, 0);
            BitConverter.GetBytes(Version).CopyTo(h, 16);
            BitConverter.GetBytes(files).CopyTo(h, 20);
            BitConverter.GetBytes((long)list.Length).CopyTo(h, 24);
            BitConverter.GetBytes(dataLength).CopyTo(h, 32);
            BitConverter.GetBytes(unpackedLength).CopyTo(h, 40);
            using (var sha = NewSha256())
            {
                sha.ComputeHash(list).CopyTo(h, 56);
                sha.ComputeHash(h, 0, HashAt).CopyTo(h, HashAt);
            }
            return h;
        }

        /// <summary>Checks the header and returns the sha256 of the file list.</summary>
        public static string ReadHeader(byte[] h, out long listLength, out long dataLength, out long unpackedLength, out int files)
        {
            var magic = Magic;
            for (var i = 0; i < magic.Length; i++)
                if (h[i] != magic[i]) throw new DamagedFileException("The packed app was not found in the file.");
            byte[] own;
            using (var sha = NewSha256()) own = sha.ComputeHash(h, 0, HashAt);
            for (var i = 0; i < own.Length; i++)
                if (h[HashAt + i] != own[i]) throw new DamagedFileException("The packed app's header was changed.");
            if (BitConverter.ToInt32(h, 16) != Version) throw new DamagedFileException("The packed app has an unknown format.");
            files = BitConverter.ToInt32(h, 20);
            listLength = BitConverter.ToInt64(h, 24);
            dataLength = BitConverter.ToInt64(h, 32);
            unpackedLength = BitConverter.ToInt64(h, 40);
            var list = new byte[32];
            Array.Copy(h, 56, list, 0, 32);
            return Hex(list);
        }

        public static byte[] WriteList(IList<PackedFile> files)
        {
            var sb = new StringBuilder();
            foreach (var f in files)
            {
                sb.Append(f.Path).Append('\t').Append(f.Size.ToString(CultureInfo.InvariantCulture))
                  .Append('\t').Append(f.PackedSize.ToString(CultureInfo.InvariantCulture))
                  .Append('\t').Append(f.Offset.ToString(CultureInfo.InvariantCulture))
                  .Append('\t').Append(f.Deflated ? "deflate" : "store").Append('\t').Append(f.Sha256).Append('\n');
            }
            return new UTF8Encoding(false).GetBytes(sb.ToString());
        }

        public static List<PackedFile> ReadList(byte[] list)
        {
            var files = new List<PackedFile>();
            foreach (var line in Encoding.UTF8.GetString(list).Split('\n'))
            {
                if (line.Length == 0) continue;
                var p = line.Split('\t');
                if (p.Length != 6 || !IsSafePath(p[0])) throw new DamagedFileException("The packed app's file list is not valid.");
                files.Add(new PackedFile
                {
                    Path = p[0],
                    Size = long.Parse(p[1], CultureInfo.InvariantCulture),
                    PackedSize = long.Parse(p[2], CultureInfo.InvariantCulture),
                    Offset = long.Parse(p[3], CultureInfo.InvariantCulture),
                    Deflated = p[4] == "deflate",
                    Sha256 = p[5],
                });
            }
            return files;
        }

        /// <summary>A path that stays inside the folder it is unpacked to.</summary>
        public static bool IsSafePath(string path)
        {
            if (string.IsNullOrEmpty(path) || path.IndexOf(':') >= 0 || path.IndexOf('/') >= 0 || path[0] == '\\') return false;
            foreach (var part in path.Split('\\'))
                if (part.Length == 0 || part == "." || part == "..") return false;
            return true;
        }

        public static byte[] ReadAt(Stream s, long at, long count)
        {
            var b = new byte[count];
            s.Position = at;
            var got = 0;
            while (got < count)
            {
                var n = s.Read(b, got, (int)count - got);
                if (n <= 0) throw new DamagedFileException("The file ends too early.");
                got += n;
            }
            return b;
        }
    }
}
