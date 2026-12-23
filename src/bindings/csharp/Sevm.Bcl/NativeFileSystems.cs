using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Sevm;

/// <summary>
/// A file system of the native library. A VM uses it without going through .NET. The functions are for other file
/// systems that use this one, and for the host.
/// </summary>
public abstract unsafe class SevmNativeFileSystem : SevmFileSystem, IDisposable
{
    private readonly FileSystemHandle handle;

    private protected SevmNativeFileSystem(IntPtr fs) => handle = new FileSystemHandle(fs, BclMethods.SEVMBcl_FreeFileSystem);

    internal override FileSystemHandle Table => handle;

    /// <summary>Releases it when no VM and no open file uses it any more.</summary>
    public void Dispose()
    {
        handle.Dispose();
        GC.SuppressFinalize(this);
    }

    /* Function pointers without DllImport, so the handle has to be held here. */
    private readonly ref struct Use
    {
        private readonly FileSystemHandle handle;
        public readonly NativeFileSystem* Fs;

        public Use(FileSystemHandle handle)
        {
            bool added = false;
            handle.DangerousAddRef(ref added);
            this.handle = handle;
            Fs = (NativeFileSystem*)handle.DangerousGetHandle();
        }

        public void Dispose() => handle.DangerousRelease();
    }

    public override Stream Open(string path, SevmOpenFlags flags, int permissions)
    {
        using var use = new Use(handle);
        NativeFile file = default;
        fixed (byte* p = Text.ToNative(path))
            SevmFileException.Check(((delegate* unmanaged[Cdecl]<IntPtr, byte*, uint, uint, NativeFile*, long>)use.Fs->Open)(
                use.Fs->User, p, (uint)flags, (uint)permissions, &file), path);
        return new NativeStream(handle, file, flags);
    }

    public override SevmFileInfo GetInfo(string path, bool followLink)
    {
        using var use = new Use(handle);
        NativeStat s = default;
        fixed (byte* p = Text.ToNative(path))
            SevmFileException.Check(((delegate* unmanaged[Cdecl]<IntPtr, byte*, int, NativeStat*, long>)use.Fs->Stat)(
                use.Fs->User, p, followLink ? 1 : 0, &s), path);
        return SevmFileInfo.FromNative(s);
    }

    public override IEnumerable<string> List(string path)
    {
        using var use = new Use(handle);
        var names = new List<string>();
        var name = new byte[256];
        IntPtr dir;
        fixed (byte* p = Text.ToNative(path))
            SevmFileException.Check(((delegate* unmanaged[Cdecl]<IntPtr, byte*, IntPtr*, long>)use.Fs->Opendir)(use.Fs->User, p, &dir), path);
        try
        {
            for (;;)
            {
                long n;
                fixed (byte* p = name)
                    n = SevmFileException.Check(((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, byte*, nuint, long>)use.Fs->Readdir)(
                        use.Fs->User, dir, p, (nuint)name.Length), path);
                if (n == 0)
                    return names;
                if (n > name.Length)
                    name = new byte[n];
                else
                    names.Add(Encoding.UTF8.GetString(name, 0, (int)n));
            }
        }
        finally
        {
            ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)use.Fs->Closedir)(use.Fs->User, dir);
        }
    }

    private static IntPtr Require(IntPtr function) => function != IntPtr.Zero ? function : throw new NotSupportedException();

    private static void Call(NativeFileSystem* fs, IntPtr function, string path)
    {
        fixed (byte* p = Text.ToNative(path))
            SevmFileException.Check(((delegate* unmanaged[Cdecl]<IntPtr, byte*, long>)Require(function))(fs->User, p), path);
    }

    private static void Call(NativeFileSystem* fs, IntPtr function, string path, int mode)
    {
        fixed (byte* p = Text.ToNative(path))
            SevmFileException.Check(((delegate* unmanaged[Cdecl]<IntPtr, byte*, uint, long>)Require(function))(fs->User, p, (uint)mode), path);
    }

    private static void Call(NativeFileSystem* fs, IntPtr function, string a, string b)
    {
        fixed (byte* p = Text.ToNative(a), q = Text.ToNative(b))
            SevmFileException.Check(((delegate* unmanaged[Cdecl]<IntPtr, byte*, byte*, long>)Require(function))(fs->User, p, q), a);
    }

    public override void CreateDirectory(string path, int permissions)
    {
        using var use = new Use(handle);
        Call(use.Fs, use.Fs->Mkdir, path, permissions);
    }

    public override void DeleteDirectory(string path)
    {
        using var use = new Use(handle);
        Call(use.Fs, use.Fs->Rmdir, path);
    }

    public override void DeleteFile(string path)
    {
        using var use = new Use(handle);
        Call(use.Fs, use.Fs->Unlink, path);
    }

    public override void Rename(string from, string to)
    {
        using var use = new Use(handle);
        Call(use.Fs, use.Fs->Rename, from, to);
    }

    public override void CreateHardLink(string from, string to)
    {
        using var use = new Use(handle);
        Call(use.Fs, use.Fs->Link, from, to);
    }

    public override void CreateSymbolicLink(string target, string path)
    {
        using var use = new Use(handle);
        Call(use.Fs, use.Fs->Symlink, target, path);
    }

    public override string ReadLink(string path)
    {
        using var use = new Use(handle);
        var function = (delegate* unmanaged[Cdecl]<IntPtr, byte*, byte*, nuint, long>)Require(use.Fs->Readlink);
        for (var text = new byte[256];; text = new byte[text.Length * 2])
        {
            fixed (byte* p = Text.ToNative(path), t = text)
            {
                long n = SevmFileException.Check(function(use.Fs->User, p, t, (nuint)text.Length), path);
                if (n <= text.Length)
                    return Encoding.UTF8.GetString(text, 0, (int)n);
            }
        }
    }

    public override void SetPermissions(string path, int permissions)
    {
        using var use = new Use(handle);
        Call(use.Fs, use.Fs->Chmod, path, permissions);
    }

    public override void SetTimes(string path, DateTimeOffset lastAccess, DateTimeOffset lastWrite)
    {
        using var use = new Use(handle);
        fixed (byte* p = Text.ToNative(path))
            SevmFileException.Check(((delegate* unmanaged[Cdecl]<IntPtr, byte*, long, long, long>)Require(use.Fs->Utimens))(
                use.Fs->User, p, SevmFileInfo.ToNanoseconds(lastAccess), SevmFileInfo.ToNanoseconds(lastWrite)), path);
    }
}

/// <summary>
/// The files below a directory of the host. The guest sees the directory as "/", and cannot leave it: not with "..", not
/// through symbolic links, and not with special names of Windows. It cannot create symbolic links.
/// </summary>
public sealed unsafe class SevmDirectoryFileSystem : SevmNativeFileSystem
{
    /// <param name="directory">It must exist.</param>
    /// <param name="readOnly">Refuses all changes with <see cref="SevmFileError.ReadOnly"/>.</param>
    public SevmDirectoryFileSystem(string directory, bool readOnly = false) : base(Create(directory, readOnly)) => Directory = directory;

    public string Directory { get; }

    private static IntPtr Create(string directory, bool readOnly)
    {
        IntPtr fs;
        fixed (byte* p = Text.ToNative(directory))
        {
            long result = BclMethods.SEVMBcl_NewDirectoryFileSystem(p, readOnly ? 1u : 0, &fs);
            if (result == -(long)SevmFileError.NotFound)
                throw new DirectoryNotFoundException($"Could not find the directory '{directory}'.");
            SevmFileException.Check(result, directory);
        }
        return fs;
    }
}

/// <summary>Files in memory. They stay until this object is released, also for the next VM.</summary>
public sealed unsafe class SevmMemoryFileSystem : SevmNativeFileSystem
{
    /// <param name="limit">Bytes for contents and names; 0 for no limit. More gives <see cref="SevmFileError.NoSpace"/>.</param>
    public SevmMemoryFileSystem(long limit = 0) : base(Create(limit)) { }

    private static IntPtr Create(long limit)
    {
        if (limit < 0)
            throw new ArgumentOutOfRangeException(nameof(limit));
        IntPtr fs;
        SevmFileException.Check(BclMethods.SEVMBcl_NewMemoryFileSystem((ulong)limit, &fs));
        return fs;
    }
}

/// <summary>An open file of the native library.</summary>
internal sealed unsafe class NativeStream : Stream
{
    private readonly FileSystemHandle fs;
    private readonly SevmOpenFlags flags;
    private NativeFile file;

    public NativeStream(FileSystemHandle fs, NativeFile file, SevmOpenFlags flags)
    {
        bool added = false;
        fs.DangerousAddRef(ref added);
        (this.fs, this.file, this.flags) = (fs, file, flags);
    }

    ~NativeStream() => Dispose(false);

    public override bool CanRead => file.Ops != null && flags.CanRead();
    public override bool CanWrite => file.Ops != null && flags.CanWrite();
    public override bool CanSeek => file.Ops != null;

    private NativeFileOps* Ops => file.Ops != null ? file.Ops : throw new ObjectDisposedException(nameof(Stream));

    public override long Length
    {
        get
        {
            NativeStat s = default;
            SevmFileException.Check(((delegate* unmanaged[Cdecl]<IntPtr, NativeStat*, long>)Ops->Stat)(file.Data, &s));
            GC.KeepAlive(this);
            return s.Size;
        }
    }

    public override long Position
    {
        get => Seek(0, SeekOrigin.Current);
        set => Seek(value, SeekOrigin.Begin);
    }

    private int Read(byte* buffer, int count)
    {
        long n = ((delegate* unmanaged[Cdecl]<IntPtr, byte*, nuint, long>)Ops->Read)(file.Data, buffer, (nuint)count);
        GC.KeepAlive(this);
        return (int)SevmFileException.Check(n);
    }

    private void Write(byte* bytes, int count)
    {
        while (count > 0)
        {
            var n = (int)SevmFileException.Check(((delegate* unmanaged[Cdecl]<IntPtr, byte*, nuint, long>)Ops->Write)(file.Data, bytes, (nuint)count));
            bytes += n;
            count -= n;
        }
        GC.KeepAlive(this);
    }

    private static void CheckRange(byte[] buffer, int offset, int count)
    {
        if (buffer == null)
            throw new ArgumentNullException(nameof(buffer));
        if (offset < 0 || count < 0 || count > buffer.Length - offset)
            throw new ArgumentOutOfRangeException(nameof(count));
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        CheckRange(buffer, offset, count);
        fixed (byte* p = buffer)
            return count == 0 ? 0 : Read(p + offset, count);
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        CheckRange(buffer, offset, count);
        fixed (byte* p = buffer)
            Write(p + offset, count);
    }

#if NET
    public override int Read(Span<byte> buffer)
    {
        fixed (byte* p = buffer)
            return buffer.Length == 0 ? 0 : Read(p, buffer.Length);
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        fixed (byte* p = buffer)
            Write(p, buffer.Length);
    }
#endif

    public override long Seek(long offset, SeekOrigin origin)
    {
        long n = ((delegate* unmanaged[Cdecl]<IntPtr, long, int, long>)Ops->Seek)(file.Data, offset, (int)origin);
        GC.KeepAlive(this);
        return SevmFileException.Check(n);
    }

    /// <summary>Like other streams, moves the position back if it is behind the new end.</summary>
    public override void SetLength(long value)
    {
        SevmFileException.Check(((delegate* unmanaged[Cdecl]<IntPtr, long, long>)Ops->Truncate)(file.Data, value));
        if (Position > value)
            Position = value;
    }

    /// <summary>There is no buffer.</summary>
    public override void Flush() { }

    protected override void Dispose(bool disposing)
    {
        if (file.Ops == null)
            return;
        long result = ((delegate* unmanaged[Cdecl]<IntPtr, long>)file.Ops->Close)(file.Data);
        file = default;
        fs.DangerousRelease();
        if (disposing)
        {
            GC.SuppressFinalize(this);
            SevmFileException.Check(result);
        }
    }
}
