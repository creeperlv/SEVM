using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Sevm;

/// <summary>How a guest opens a file. One of the first three, with any of the others.</summary>
[Flags]
public enum SevmOpenFlags
{
    Read = 0,
    Write = 1,
    ReadWrite = 2,
    /// <summary>Creates the file if it does not exist.</summary>
    Create = 0x40,
    /// <summary>With Create: fails with <see cref="SevmFileError.Exists"/> if it does.</summary>
    Exclusive = 0x80,
    Truncate = 0x200,
    /// <summary>Every write goes to the end. The library moves the position of the stream before it writes.</summary>
    Append = 0x400
}

public static class SevmOpenFlagsExtensions
{
    public static bool CanRead(this SevmOpenFlags flags) => ((int)flags & 3) != (int)SevmOpenFlags.Write;
    public static bool CanWrite(this SevmOpenFlags flags) => ((int)flags & 3) != 0;

    /// <summary>For the constructor of <see cref="FileStream"/>.</summary>
    public static FileAccess ToFileAccess(this SevmOpenFlags flags) =>
        !flags.CanWrite() ? FileAccess.Read : flags.CanRead() ? FileAccess.ReadWrite : FileAccess.Write;

    /// <summary>For the constructor of <see cref="FileStream"/>.</summary>
    public static FileMode ToFileMode(this SevmOpenFlags flags)
    {
        bool create = (flags & SevmOpenFlags.Create) != 0;
        return create && (flags & SevmOpenFlags.Exclusive) != 0 ? FileMode.CreateNew
            : (flags & SevmOpenFlags.Truncate) != 0 ? create ? FileMode.Create : FileMode.Truncate
            : create ? FileMode.OpenOrCreate : FileMode.Open;
    }
}

public enum SevmFileType { File, Directory, SymbolicLink, Device, Pipe, Other }

/// <summary>What a guest can know about a file.</summary>
public sealed class SevmFileInfo
{
    /// <summary>A file or directory with the usual permissions.</summary>
    public SevmFileInfo(SevmFileType type, long size = 0)
    {
        Type = type;
        Size = size;
        Permissions = type == SevmFileType.Directory ? 0x1ED : 0x1A4; /* 0755, 0644 */
    }

    public SevmFileType Type { get; }
    public long Size { get; set; }
    /// <summary>The bits of POSIX, such as 0x1A4 (octal 0644).</summary>
    public int Permissions { get; set; }
    public DateTimeOffset LastAccess { get; set; } = DateTimeOffset.FromUnixTimeSeconds(0);
    public DateTimeOffset LastWrite { get; set; } = DateTimeOffset.FromUnixTimeSeconds(0);
    /// <summary>The last change of the properties.</summary>
    public DateTimeOffset LastChange { get; set; } = DateTimeOffset.FromUnixTimeSeconds(0);

    private static readonly long epoch = DateTimeOffset.FromUnixTimeSeconds(0).Ticks;
    internal static DateTimeOffset ToTime(long ns) => new(epoch + ns / 100, TimeSpan.Zero);
    internal static long ToNanoseconds(DateTimeOffset time) => checked((time.UtcTicks - epoch) * 100);

    internal static SevmFileInfo FromNative(in NativeStat s) => new((s.Mode & 0xF000) switch
    {
        0x8000 => SevmFileType.File, 0x4000 => SevmFileType.Directory, 0xA000 => SevmFileType.SymbolicLink,
        0x2000 => SevmFileType.Device, 0x1000 => SevmFileType.Pipe, _ => SevmFileType.Other
    }, s.Size)
    {
        Permissions = (int)s.Mode & 0xFFF, LastAccess = ToTime(s.AtimeNs), LastWrite = ToTime(s.MtimeNs), LastChange = ToTime(s.CtimeNs)
    };

    internal NativeStat ToNative() => new()
    {
        Mode = Type switch
        {
            SevmFileType.File => 0x8000u, SevmFileType.Directory => 0x4000u, SevmFileType.SymbolicLink => 0xA000u,
            SevmFileType.Device => 0x2000u, SevmFileType.Pipe => 0x1000u, _ => 0
        } | (uint)Permissions & 0xFFF,
        Nlink = 1, Size = Size, AtimeNs = ToNanoseconds(LastAccess), MtimeNs = ToNanoseconds(LastWrite), CtimeNs = ToNanoseconds(LastChange)
    };
}

/// <summary>
/// The files of a guest. Derive from it to decide what is behind a path: other directories, changed content, or no
/// files at all. Functions that are not overridden give the guest "not implemented".
/// </summary>
/// <remarks>
/// Paths start with '/', and have no empty, "." or ".." parts and no '/' at the end. "/" is the root of this file system,
/// wherever it is mounted. Do not append such a path to a directory of your own: names like "a\\b" or "NUL" and symbolic links
/// can lead out of it. <see cref="SevmDirectoryFileSystem"/> takes care of that, and others can call it.
/// Several VMs, or several threads of one, can call the functions at the same time.
/// </remarks>
public abstract unsafe class SevmFileSystem
{
    /// <summary>
    /// Opens a file. The stream is closed when the guest closes the file. Its position, length and <see cref="Stream.CanSeek"/>
    /// are those that the guest sees.
    /// </summary>
    /// <param name="path">See the remarks of the class.</param>
    /// <param name="flags">What the guest wants to do.</param>
    /// <param name="permissions">Of a file that this creates, like 0x1A4 (octal 0644).</param>
    public abstract Stream Open(string path, SevmOpenFlags flags, int permissions);

    /// <param name="path">See the remarks of the class.</param>
    /// <param name="followLink">False for a symbolic link itself.</param>
    /// <exception cref="FileNotFoundException">There is nothing with this path.</exception>
    public virtual SevmFileInfo GetInfo(string path, bool followLink) => throw new NotSupportedException();

    /// <summary>The names in a directory, without "." and "..".</summary>
    public virtual IEnumerable<string> List(string path) => throw new NotSupportedException();
    public virtual void CreateDirectory(string path, int permissions) => throw new NotSupportedException();
    /// <summary>Removes an empty directory.</summary>
    public virtual void DeleteDirectory(string path) => throw new NotSupportedException();
    public virtual void DeleteFile(string path) => throw new NotSupportedException();
    /// <summary>Of a file or directory. Replaces an existing file.</summary>
    public virtual void Rename(string from, string to) => throw new NotSupportedException();
    public virtual void CreateHardLink(string from, string to) => throw new NotSupportedException();
    /// <param name="target">As the guest gave it.</param>
    /// <param name="path">See the remarks of the class.</param>
    public virtual void CreateSymbolicLink(string target, string path) => throw new NotSupportedException();
    public virtual string ReadLink(string path) => throw new NotSupportedException();
    public virtual void SetPermissions(string path, int permissions) => throw new NotSupportedException();
    public virtual void SetTimes(string path, DateTimeOffset lastAccess, DateTimeOffset lastWrite) => throw new NotSupportedException();

    /* ---- For the host ---- */

    /// <summary>The content of a file.</summary>
    public byte[] ReadAllBytes(string path)
    {
        using Stream stream = Open(CheckPath(path), SevmOpenFlags.Read, 0);
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    /// <summary>Creates or replaces a file.</summary>
    public void WriteAllBytes(string path, byte[] bytes)
    {
        if (bytes == null)
            throw new ArgumentNullException(nameof(bytes));
        using Stream stream = Open(CheckPath(path), SevmOpenFlags.Write | SevmOpenFlags.Create | SevmOpenFlags.Truncate, 0x1A4);
        stream.Write(bytes, 0, bytes.Length);
    }

    /// <summary>Text in UTF-8.</summary>
    public string ReadAllText(string path)
    {
        using var reader = new StreamReader(new MemoryStream(ReadAllBytes(path)), Encoding.UTF8);
        return reader.ReadToEnd();
    }

    public void WriteAllText(string path, string text) => WriteAllBytes(path, Encoding.UTF8.GetBytes(text));

    /* The functions of file systems get only clean paths, also from the host. */
    private static string CheckPath(string path)
    {
        if (path == null)
            throw new ArgumentNullException(nameof(path));
        if (path.Length < 2 || path[0] != '/' || path.IndexOf('\0') >= 0 || path.Substring(1).Split('/').Any(p => p is "" or "." or ".."))
            throw new ArgumentException($"'{path}' is not a clean absolute path.", nameof(path));
        return path;
    }

    /* ---- The table for native code ---- */

    private FileSystemHandle? table;

    /// <summary>Valid while a VM holds it. The VM also keeps this object alive.</summary>
    internal virtual FileSystemHandle Table
    {
        get
        {
            lock (functions)
                return table ??= CreateTable();
        }
    }

    private FileSystemHandle CreateTable()
    {
        GCHandle self = GCHandle.Alloc(this, GCHandleType.Weak);
        var t = (NativeFileSystem*)Marshal.AllocHGlobal(sizeof(NativeFileSystem));
        *t = default;
        t->StructSize = (uint)sizeof(NativeFileSystem);
        t->User = GCHandle.ToIntPtr(self);
        t->Open = Pointer(open);
        t->Stat = Pointer(stat);
        t->Opendir = Pointer(opendir);
        t->Readdir = Pointer(readdir);
        t->Closedir = Pointer(closedir);
        t->Mkdir = Pointer(mkdir);
        t->Rmdir = Pointer(rmdir);
        t->Unlink = Pointer(unlink);
        t->Rename = Pointer(rename);
        t->Link = Pointer(link);
        t->Symlink = Pointer(symlink);
        t->Readlink = Pointer(readlink);
        t->Chmod = Pointer(chmod);
        t->Utimens = Pointer(utimens);
        return new FileSystemHandle((IntPtr)t, p =>
        {
            Marshal.FreeHGlobal(p);
            self.Free();
        });
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate long OpenFunc(IntPtr fs, byte* path, uint flags, uint mode, NativeFile* @out);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate long StatFunc(IntPtr fs, byte* path, int follow, NativeStat* @out);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate long OpendirFunc(IntPtr fs, byte* path, IntPtr* @out);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate long ReaddirFunc(IntPtr fs, IntPtr dir, byte* name, nuint capacity);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void ClosedirFunc(IntPtr fs, IntPtr dir);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate long PathFunc(IntPtr fs, byte* path);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate long ModeFunc(IntPtr fs, byte* path, uint mode);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate long TwoPathsFunc(IntPtr fs, byte* a, byte* b);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate long ReadlinkFunc(IntPtr fs, byte* path, byte* buffer, nuint capacity);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate long UtimensFunc(IntPtr fs, byte* path, long atime, long mtime);

    /* These delegates are never collected. */
    private static readonly OpenFunc open = OnOpen;
    private static readonly StatFunc stat = OnStat;
    private static readonly OpendirFunc opendir = OnOpendir;
    private static readonly ReaddirFunc readdir = OnReaddir;
    private static readonly ClosedirFunc closedir = OnClosedir;
    private static readonly ModeFunc mkdir = (fs, path, mode) => Call(fs, f => f.CreateDirectory(Text.FromNative(path), (int)mode));
    private static readonly PathFunc rmdir = (fs, path) => Call(fs, f => f.DeleteDirectory(Text.FromNative(path)));
    private static readonly PathFunc unlink = (fs, path) => Call(fs, f => f.DeleteFile(Text.FromNative(path)));
    private static readonly TwoPathsFunc rename = (fs, a, b) => Call(fs, f => f.Rename(Text.FromNative(a), Text.FromNative(b)));
    private static readonly TwoPathsFunc link = (fs, a, b) => Call(fs, f => f.CreateHardLink(Text.FromNative(a), Text.FromNative(b)));
    private static readonly TwoPathsFunc symlink = (fs, a, b) => Call(fs, f => f.CreateSymbolicLink(Text.FromNative(a), Text.FromNative(b)));
    private static readonly ReadlinkFunc readlink = OnReadlink;
    private static readonly ModeFunc chmod = (fs, path, mode) => Call(fs, f => f.SetPermissions(Text.FromNative(path), (int)mode));
    private static readonly UtimensFunc utimens = (fs, path, a, m) =>
        Call(fs, f => f.SetTimes(Text.FromNative(path), SevmFileInfo.ToTime(a), SevmFileInfo.ToTime(m)));
    private static readonly object functions = new();

    private static IntPtr Pointer<T>(T function) where T : Delegate => Marshal.GetFunctionPointerForDelegate(function);

    private static SevmFileSystem From(IntPtr fs) => (SevmFileSystem)GCHandle.FromIntPtr(fs).Target!;

    private static long Call(IntPtr fs, Action<SevmFileSystem> action)
    {
        try
        {
            action(From(fs));
            return 0;
        }
        catch (Exception e)
        {
            return SevmFileException.ToResult(e);
        }
    }

    private static long OnOpen(IntPtr fs, byte* path, uint flags, uint mode, NativeFile* file)
    {
        try
        {
            SevmFileSystem self = From(fs);
            string name = Text.FromNative(path);
            Stream stream = self.Open(name, (SevmOpenFlags)flags, (int)mode) ?? throw new InvalidOperationException("Open returned null.");
            *file = OpenStream.ToNative(new OpenStream(stream, self, name, ((SevmOpenFlags)flags & SevmOpenFlags.Append) != 0, true));
            return 0;
        }
        catch (Exception e)
        {
            return SevmFileException.ToResult(e);
        }
    }

    private static long OnStat(IntPtr fs, byte* path, int follow, NativeStat* result)
    {
        try
        {
            *result = From(fs).GetInfo(Text.FromNative(path), follow != 0).ToNative();
            return 0;
        }
        catch (Exception e)
        {
            return SevmFileException.ToResult(e);
        }
    }

    private sealed class Names(List<byte[]> list)
    {
        public readonly List<byte[]> List = list;
        public int Next;
    }

    private static long OnOpendir(IntPtr fs, byte* path, IntPtr* result)
    {
        try
        {
            var names = new Names([.. From(fs).List(Text.FromNative(path)).Select(Encoding.UTF8.GetBytes)]);
            *result = GCHandle.ToIntPtr(GCHandle.Alloc(names));
            return 0;
        }
        catch (Exception e)
        {
            return SevmFileException.ToResult(e);
        }
    }

    private static long OnReaddir(IntPtr fs, IntPtr dir, byte* name, nuint capacity)
    {
        var names = (Names)GCHandle.FromIntPtr(dir).Target!;
        if (names.Next == names.List.Count)
            return 0;
        long length = CopyText(names.List[names.Next], name, capacity);
        if ((nuint)length <= capacity)
            names.Next++;
        return length;
    }

    private static void OnClosedir(IntPtr fs, IntPtr dir) => GCHandle.FromIntPtr(dir).Free();

    private static long OnReadlink(IntPtr fs, byte* path, byte* buffer, nuint capacity)
    {
        try
        {
            return CopyText(Encoding.UTF8.GetBytes(From(fs).ReadLink(Text.FromNative(path))), buffer, capacity);
        }
        catch (Exception e)
        {
            return SevmFileException.ToResult(e);
        }
    }

    private static long CopyText(byte[] text, byte* to, nuint capacity)
    {
        if ((nuint)text.Length <= capacity && text.Length != 0)
            Marshal.Copy(text, 0, (IntPtr)to, text.Length);
        return text.Length;
    }
}

/// <summary>A stream of the host as a file of the guest.</summary>
internal sealed unsafe class OpenStream(Stream stream, SevmFileSystem? fs, string path, bool append, bool close)
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate long TransferFunc(IntPtr file, byte* buffer, nuint length);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate long SeekFunc(IntPtr file, long offset, int whence);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate long LengthFunc(IntPtr file, long length);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate long StatFunc(IntPtr file, NativeStat* @out);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate long FileFunc(IntPtr file);

    /* These delegates and the table are never released. */
    private static readonly TransferFunc read = OnRead, write = OnWrite;
    private static readonly SeekFunc seek = OnSeek;
    private static readonly LengthFunc truncate = OnTruncate;
    private static readonly StatFunc stat = OnStat;
    private static readonly FileFunc sync = OnSync, closeFile = OnClose;
    private static readonly NativeFileOps* ops = CreateOps();

    private readonly Stream stream = stream;

    private static NativeFileOps* CreateOps()
    {
        var t = (NativeFileOps*)Marshal.AllocHGlobal(sizeof(NativeFileOps));
        *t = default; /* without pread and pwrite, the library uses seek */
        t->StructSize = (uint)sizeof(NativeFileOps);
        t->Read = Marshal.GetFunctionPointerForDelegate(read);
        t->Write = Marshal.GetFunctionPointerForDelegate(write);
        t->Seek = Marshal.GetFunctionPointerForDelegate(seek);
        t->Truncate = Marshal.GetFunctionPointerForDelegate(truncate);
        t->Sync = Marshal.GetFunctionPointerForDelegate(sync);
        t->Stat = Marshal.GetFunctionPointerForDelegate(stat);
        t->Close = Marshal.GetFunctionPointerForDelegate(closeFile);
        return t;
    }

    public static NativeFile ToNative(OpenStream file) => new() { Ops = ops, Data = GCHandle.ToIntPtr(GCHandle.Alloc(file)) };

    private static OpenStream From(IntPtr file) => (OpenStream)GCHandle.FromIntPtr(file).Target!;

#if !NET
    /* Taken while in use, because the stream can lead to another VM on this thread. */
    [ThreadStatic] private static byte[]? spare;
#endif

    private static long OnRead(IntPtr file, byte* buffer, nuint length)
    {
        try
        {
            OpenStream f = From(file);
            if (!f.stream.CanRead)
                return -(long)SevmFileError.BadFile;
            int count = (int)Math.Min(length, 65536);
            lock (f)
            {
#if NET
                return f.stream.Read(new Span<byte>(buffer, count));
#else
                byte[] bytes = spare ?? new byte[65536];
                spare = null;
                int n = f.stream.Read(bytes, 0, count);
                if (n > 0)
                    Marshal.Copy(bytes, 0, (IntPtr)buffer, n);
                spare = bytes;
                return n;
#endif
            }
        }
        catch (Exception e)
        {
            return SevmFileException.ToResult(e);
        }
    }

    private static long OnWrite(IntPtr file, byte* buffer, nuint length)
    {
        try
        {
            OpenStream f = From(file);
            if (!f.stream.CanWrite)
                return -(long)SevmFileError.BadFile;
            int count = (int)Math.Min(length, 65536);
            lock (f)
            {
                if (f.IsAppending)
                    f.stream.Seek(0, SeekOrigin.End);
#if NET
                f.stream.Write(new ReadOnlySpan<byte>(buffer, count));
#else
                byte[] bytes = spare ?? new byte[65536];
                spare = null;
                Marshal.Copy((IntPtr)buffer, bytes, 0, count);
                f.stream.Write(bytes, 0, count);
                spare = bytes;
#endif
                return count;
            }
        }
        catch (Exception e)
        {
            return SevmFileException.ToResult(e);
        }
    }

    private bool IsAppending => append && stream.CanSeek;

    private static long OnSeek(IntPtr file, long offset, int whence)
    {
        try
        {
            OpenStream f = From(file);
            if (!f.stream.CanSeek)
                return -(long)SevmFileError.NotSeekable;
            lock (f)
            {
                long start = whence switch { 0 => 0, 1 => f.stream.Position, _ => f.stream.Length };
                if (offset < -start || offset > long.MaxValue - start)
                    return -(long)SevmFileError.Invalid;
                return f.stream.Position = start + offset;
            }
        }
        catch (Exception e)
        {
            return SevmFileException.ToResult(e);
        }
    }

    private static long OnTruncate(IntPtr file, long length)
    {
        try
        {
            OpenStream f = From(file);
            if (!f.stream.CanWrite || !f.stream.CanSeek)
                return -(long)SevmFileError.Invalid;
            lock (f)
            {
                /* On POSIX, the position stays, even if it is behind the end. */
                long position = f.stream.Position;
                f.stream.SetLength(length);
                f.stream.Position = position;
            }
            return 0;
        }
        catch (Exception e)
        {
            return SevmFileException.ToResult(e);
        }
    }

    private static long OnSync(IntPtr file)
    {
        try
        {
            OpenStream f = From(file);
            lock (f)
            {
                if (f.stream is FileStream onDisk)
                    onDisk.Flush(true);
                else
                    f.stream.Flush();
            }
            return 0;
        }
        catch (Exception e)
        {
            return SevmFileException.ToResult(e);
        }
    }

    private static long OnStat(IntPtr file, NativeStat* result)
    {
        try
        {
            *result = From(file).GetInfo().ToNative();
            return 0;
        }
        catch (Exception e)
        {
            return SevmFileException.ToResult(e);
        }
    }

    private SevmFileInfo GetInfo()
    {
        SevmFileInfo info;
        try
        {
            info = fs?.GetInfo(path, true) ?? new SevmFileInfo(SevmFileType.Pipe);
        }
        catch (Exception e) when (e is NotSupportedException or FileNotFoundException or DirectoryNotFoundException)
        {
            info = new SevmFileInfo(SevmFileType.File); /* for example, if the guest has deleted the file */
        }
        lock (this)
            if (stream.CanSeek)
                info.Size = stream.Length;
        return info;
    }

    private static long OnClose(IntPtr file)
    {
        try
        {
            GCHandle handle = GCHandle.FromIntPtr(file);
            var f = (OpenStream)handle.Target!;
            handle.Free();
            f.Close();
            return 0;
        }
        catch (Exception e)
        {
            return SevmFileException.ToResult(e);
        }
    }

    private void Close()
    {
        if (close)
            stream.Dispose();
        else if (stream.CanWrite)
            stream.Flush();
    }
}
