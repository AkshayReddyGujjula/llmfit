using System;
using System.Collections.Generic;
using System.IO;

namespace AppLauncher
{
    /// <summary>The packed app inside the user's exe. Only the header and the file list are read here (a few KB), never
    /// the whole file.</summary>
    internal sealed class Payload
    {
        public readonly string Exe;
        public readonly List<PackedFile> Files;
        /// <summary>First part of the file list's sha256: it changes when any packed file changes.</summary>
        public readonly string Id;
        public readonly string ListHash;
        private readonly long _dataAt, _length, _needed;

        private Payload(string exe, List<PackedFile> files, string listHash, long dataAt, long length, long needed)
        {
            Exe = exe; Files = files; ListHash = listHash; Id = listHash.Substring(0, 8);
            _dataAt = dataAt; _length = length; _needed = needed;
        }

        public static Payload Open(string exe)
        {
            try
            {
                using (var s = new FileStream(Native.Long(exe), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096))
                {
                    var at = PayloadFormat.EndOfExe(s);
                    if (at + PayloadFormat.HeaderSize > s.Length) throw new DamagedFileException("The file holds no packed app.");
                    var hash = PayloadFormat.ReadHeader(PayloadFormat.ReadAt(s, at, PayloadFormat.HeaderSize),
                        out var listLength, out var dataLength, out _, out var count);
                    var dataAt = at + PayloadFormat.HeaderSize + listLength;
                    if (dataAt > s.Length) throw new DamagedFileException("The file ends too early.");
                    var list = PayloadFormat.ReadAt(s, at + PayloadFormat.HeaderSize, listLength);
                    using (var sha = PayloadFormat.NewSha256())
                        if (PayloadFormat.Hex(sha.ComputeHash(list)) != hash) throw new DamagedFileException("The packed app's file list was changed.");
                    var files = PayloadFormat.ReadList(list);
                    if (files.Count != count) throw new DamagedFileException("The packed app's file list is not complete.");
                    return new Payload(exe, files, hash, dataAt, s.Length, dataAt + dataLength);
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is FormatException || e is OverflowException)
            {
                throw new DamagedFileException("The file could not be read: " + e.Message, e);
            }
        }

        /// <summary>Found at once when the file was cut short, before anything is unpacked.</summary>
        public void CheckLength()
        {
            if (_length < _needed) throw new DamagedFileException("The file has " + _length + " bytes; it should have " + _needed + ".");
        }

        /// <summary>The packed bytes of one file. A read that fails means the user's exe cannot be read any more.</summary>
        public Stream OpenPacked(PackedFile f) => new Part(Exe, _dataAt + f.Offset, f.PackedSize);

        private sealed class Part : Stream
        {
            private readonly FileStream _s;
            private long _left;

            public Part(string file, long at, long length)
            {
                try
                {
                    _s = new FileStream(Native.Long(file), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);
                    _s.Position = at;
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    throw new DamagedFileException("The file could not be read: " + e.Message, e);
                }
                _left = length;
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                if (_left <= 0) return 0;
                try
                {
                    var n = _s.Read(buffer, offset, (int)Math.Min(count, _left));
                    _left -= n;
                    return n;
                }
                catch (IOException e) { throw new DamagedFileException("The file could not be read: " + e.Message, e); }
            }

            protected override void Dispose(bool disposing) { if (disposing) _s.Dispose(); base.Dispose(disposing); }
            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }
}
