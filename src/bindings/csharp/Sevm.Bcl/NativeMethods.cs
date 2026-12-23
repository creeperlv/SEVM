using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Sevm;

/* The structures of sevm_bcl.h. Function pointers are IntPtr, because they go in both directions. */

[StructLayout(LayoutKind.Sequential)]
internal struct NativeStat
{
    public ulong Dev, Ino;
    public uint Mode, Nlink, Uid, Gid;
    public long Size, AtimeNs, MtimeNs, CtimeNs;
}

[StructLayout(LayoutKind.Sequential)]
internal struct NativeFileOps
{
    public uint StructSize, Reserved;
    public IntPtr Read, Write, Seek, Pread, Pwrite, Truncate, Sync, Stat, Isatty, Close;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct NativeFile
{
    public NativeFileOps* Ops;
    public IntPtr Data;
}

[StructLayout(LayoutKind.Sequential)]
internal struct NativeFileSystem
{
    public uint StructSize, Reserved;
    public IntPtr User;
    public IntPtr Open, Stat, Access, Opendir, Readdir, Closedir, Mkdir, Rmdir, Unlink, Rename, Link, Symlink, Readlink, Chmod, Utimens;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct NativeMount
{
    public byte* Path;
    public IntPtr Fs;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct NativeConfig
{
    public uint StructSize, Flags;
    public NativeMount* Mounts;
    public uint MountCount, Reserved;
    public byte* Directory;
    public byte** Args;
    public byte** Env;
    public NativeFile In, Out, Error;
}

/// <summary>A SEVMBcl_FileSystem*. A VM and open files hold it, so it can be disposed at any time.</summary>
internal sealed class FileSystemHandle : SafeHandleZeroOrMinusOneIsInvalid
{
    private readonly Action<IntPtr> release;

    public FileSystemHandle(IntPtr fs, Action<IntPtr> release) : base(true)
    {
        this.release = release;
        SetHandle(fs);
    }

    protected override bool ReleaseHandle()
    {
        release(handle);
        return true;
    }
}

/// <summary>Every function of sevm_bcl.h. A test compares them with the header.</summary>
internal static unsafe class BclMethods
{
    private const string Library = "sevmbcl";
    private const CallingConvention Cdecl = CallingConvention.Cdecl;
    internal const uint AbiVersion = 1;
    internal const long Fatal = long.MinValue;

    /* This library uses the one of the VM, which has to be loaded first. */
    static BclMethods() => _ = SevmVm.Version;

    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern uint SEVMBcl_GetAbiVersion();
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern SevmStatus SEVMBcl_Attach(VmHandle vm, NativeConfig* config, IntPtr* @out);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern void SEVMBcl_Free(IntPtr bcl);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern long SEVMBcl_NewDirectoryFileSystem(byte* directory, uint flags, IntPtr* @out);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern long SEVMBcl_NewMemoryFileSystem(ulong limit, IntPtr* @out);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern void SEVMBcl_FreeFileSystem(IntPtr fs);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern long SEVMBcl_WriteFile(FileSystemHandle fs, byte* path, void* bytes, nuint length);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern long SEVMBcl_ReadFile(FileSystemHandle fs, byte* path, void** @out);
    [DllImport(Library, CallingConvention = Cdecl, ExactSpelling = true)] internal static extern void SEVMBcl_FreeBytes(void* bytes);
}
