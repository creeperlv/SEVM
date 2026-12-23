using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Sevm;

/// <summary>Owns a SEVM*, and the handles that its callbacks get as `user`.</summary>
internal sealed class VmHandle : SafeHandleZeroOrMinusOneIsInvalid
{
    private readonly List<GCHandle> weak = [];
    private readonly List<Action> afterwards = [];

    public VmHandle(IntPtr vm) : base(true) => SetHandle(vm);

    /// <summary>
    /// A value for native code that does not keep the object alive. SevmVm does that, and every call
    /// keeps SevmVm alive, so a VM that nobody uses can be collected even if its functions refer to it.
    /// </summary>
    public IntPtr AddWeak(object target)
    {
        GCHandle h = GCHandle.Alloc(target, GCHandleType.Weak);
        weak.Add(h);
        return GCHandle.ToIntPtr(h);
    }

    /// <summary>Runs after the VM is destroyed, perhaps on the thread of the finalizers. It must not throw.</summary>
    public void AddRelease(Action action) => afterwards.Add(action);

    protected override bool ReleaseHandle()
    {
        NativeMethods.SEVM_DestroyVM(handle);
        foreach (Action action in afterwards)
            action();
        afterwards.Clear(); /* so that a disposed VM does not hold what they use */
        foreach (GCHandle h in weak)
            h.Free();
        return true;
    }
}

/// <summary>Owns a SEVMCpu*. It also holds the VM, because destroying that would destroy the CPU.</summary>
internal sealed class CpuHandle : SafeHandleZeroOrMinusOneIsInvalid
{
    private readonly VmHandle vm;
    private GCHandle owner;

    public CpuHandle(VmHandle vm, IntPtr cpu) : base(true)
    {
        this.vm = vm;
        bool added = false;
        vm.DangerousAddRef(ref added);
        SetHandle(cpu);
    }

    /// <summary>A CPU that the VM owns: a thread of the guest, during a callback.</summary>
    public CpuHandle(IntPtr cpu) : base(false)
    {
        vm = null!; /* only for ReleaseHandle, which is not called */
        SetHandle(cpu);
    }

    /// <summary>Lets callbacks find the object for the native CPU.</summary>
    public unsafe void SetOwner(SevmCpu cpu)
    {
        owner = GCHandle.Alloc(cpu, GCHandleType.Weak);
        NativeMethods.SEVM_SetUserData(this, (void*)GCHandle.ToIntPtr(owner));
    }

    protected override bool ReleaseHandle()
    {
        NativeMethods.SEVM_DestroyVM_CPU(handle);
        if (owner.IsAllocated)
            owner.Free();
        vm.DangerousRelease();
        return true;
    }
}
