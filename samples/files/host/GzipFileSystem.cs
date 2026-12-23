using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using Sevm;

/// <summary>
/// Keeps the files of another file system compressed. The guest does not notice it, and "gunzip" can read the files.
/// An open file is in memory, and closing it writes it back. If a file is open twice, the last one that closes wins.
/// </summary>
sealed class GzipFileSystem(SevmFileSystem inner) : SevmFileSystem
{
    public override Stream Open(string path, SevmOpenFlags flags, int permissions)
    {
        // Changing a compressed file needs its old content, and the library handles Append.
        SevmOpenFlags innerFlags = flags & (SevmOpenFlags.Create | SevmOpenFlags.Exclusive | SevmOpenFlags.Truncate);
        if (flags.CanWrite())
            innerFlags |= SevmOpenFlags.ReadWrite;
        Stream packed = inner.Open(path, innerFlags, permissions);
        try
        {
            return new Content(packed, flags);
        }
        catch
        {
            packed.Dispose();
            throw;
        }
    }

    public override SevmFileInfo GetInfo(string path, bool followLink)
    {
        SevmFileInfo info = inner.GetInfo(path, followLink);
        if (info.Type == SevmFileType.File && info.Size >= 4)
        {
            // The last four bytes of the format are the length of the content.
            using Stream packed = inner.Open(path, SevmOpenFlags.Read, 0);
            packed.Seek(-4, SeekOrigin.End);
            var length = new byte[4];
            packed.ReadExactly(length);
            info.Size = BitConverter.ToUInt32(length);
        }
        return info;
    }

    // Names and directories are the same as inside.
    public override IEnumerable<string> List(string path) => inner.List(path);
    public override void CreateDirectory(string path, int permissions) => inner.CreateDirectory(path, permissions);
    public override void DeleteDirectory(string path) => inner.DeleteDirectory(path);
    public override void DeleteFile(string path) => inner.DeleteFile(path);
    public override void Rename(string from, string to) => inner.Rename(from, to);
    public override void SetPermissions(string path, int permissions) => inner.SetPermissions(path, permissions);
    public override void SetTimes(string path, DateTimeOffset lastAccess, DateTimeOffset lastWrite) => inner.SetTimes(path, lastAccess, lastWrite);

    private sealed class Content : MemoryStream
    {
        private readonly Stream packed;
        private readonly SevmOpenFlags flags;
        private bool filled, closed;

        public Content(Stream packed, SevmOpenFlags flags)
        {
            (this.packed, this.flags) = (packed, flags);
            if (packed.Length != 0) // a new file is empty
            {
                using var unpack = new GZipStream(packed, CompressionMode.Decompress, leaveOpen: true);
                unpack.CopyTo(this);
                Position = 0;
            }
            filled = true;
        }

        public override bool CanRead => base.CanRead && flags.CanRead();
        public override bool CanWrite => base.CanWrite && (flags.CanWrite() || !filled); // the constructor writes too

        protected override void Dispose(bool disposing)
        {
            if (!disposing || closed)
                return;
            closed = true;
            using (packed)
            {
                if (flags.CanWrite())
                {
                    packed.SetLength(0);
                    packed.Position = 0;
                    using var pack = new GZipStream(packed, CompressionLevel.Optimal, leaveOpen: true);
                    WriteTo(pack);
                }
            }
            base.Dispose(disposing);
        }
    }
}
