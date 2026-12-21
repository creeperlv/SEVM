using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace Sevm;

/// <summary>
/// The settings of a VM. This is an unmanaged struct with the layout of SEVM_Config in sevm.h.
/// Every member may stay 0, which means its default.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct SevmConfig
{
    internal uint StructSize; /* set by SevmVm */

    /// <summary>
    /// Bytes of stack memory that each CPU gets, if <see cref="SevmVm.CreateCpu"/> does not say otherwise;
    /// 0 for 65536. This is slot 1 of the CPU, its own memory. Calls and registers do not use it.
    /// </summary>
    public uint StackSize;

    /// <summary>The number of nested calls that ends in a stack overflow; 0 for 4096.</summary>
    public uint MaxCallDepth;

    private readonly uint reserved;
    private readonly IntPtr user, alloc, free;
    private IntPtr mutexCreate, mutexDestroy, mutexLock, mutexUnlock;

    /// <summary>
    /// Bytes that the guest may hold in allocated blocks, with their bookkeeping; 0 for no limit. Beyond it,
    /// allocations fail like those without free memory: the guest gets a null pointer.
    /// </summary>
    public nuint MemoryLimit;

    private IntPtr mutexWait, mutexWake;

    /// <summary>Allows several CPUs of the VM to run at the same time, each on its own thread.</summary>
    public bool MultiThreaded
    {
        readonly get => mutexCreate != IntPtr.Zero;
        set
        {
            mutexCreate = value ? Marshal.GetFunctionPointerForDelegate(create) : IntPtr.Zero;
            mutexDestroy = value ? Marshal.GetFunctionPointerForDelegate(destroy) : IntPtr.Zero;
            mutexLock = value ? Marshal.GetFunctionPointerForDelegate(enter) : IntPtr.Zero;
            mutexUnlock = value ? Marshal.GetFunctionPointerForDelegate(exit) : IntPtr.Zero;
            mutexWait = value ? Marshal.GetFunctionPointerForDelegate(wait) : IntPtr.Zero;
            mutexWake = value ? Marshal.GetFunctionPointerForDelegate(wake) : IntPtr.Zero;
        }
    }

    /* These delegates are never collected. */
    private static readonly MutexCreate create = _ => GCHandle.ToIntPtr(GCHandle.Alloc(new object()));
    private static readonly MutexAction destroy = (_, m) => GCHandle.FromIntPtr(m).Free();
    private static readonly MutexAction enter = (_, m) => Monitor.Enter(GCHandle.FromIntPtr(m).Target!);
    private static readonly MutexAction exit = (_, m) => Monitor.Exit(GCHandle.FromIntPtr(m).Target!);
    private static readonly MutexAction wait = (_, m) => Monitor.Wait(GCHandle.FromIntPtr(m).Target!);
    private static readonly MutexAction wake = (_, m) => Monitor.PulseAll(GCHandle.FromIntPtr(m).Target!);
}
