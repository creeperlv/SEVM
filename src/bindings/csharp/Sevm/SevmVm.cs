using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Sevm;

public sealed class SevmVmOptions
{
    /// <summary>Bytes of stack memory for each CPU; 0 for the default of 65536.</summary>
    public uint StackSize { get; set; }

    /// <summary>The number of nested calls that ends in a stack overflow; 0 for the default of 4096.</summary>
    public uint MaxCallDepth { get; set; }

    /// <summary>
    /// Bytes that the guest may hold in allocated blocks, with their bookkeeping; 0 for no limit. Beyond it,
    /// allocations fail like those without free memory: the guest gets a null pointer.
    /// </summary>
    public ulong MemoryLimit { get; set; }

    /// <summary>Allows several CPUs of the VM to run at the same time, each on its own thread.</summary>
    public bool MultiThreaded { get; set; }
}

/// <summary>A module in a VM.</summary>
public sealed class SevmModule
{
    internal SevmModule(string name, ulong entryPoint) => (Name, EntryPoint) = (name, entryPoint);

    public string Name { get; }

    /// <summary>The address of the main function, 0 if there is none.</summary>
    public ulong EntryPoint { get; }
}

/// <summary>A function of this program that the guest can call.</summary>
/// <param name="call">Its arguments and result. An exception becomes a trap, so the call of the guest fails.</param>
public delegate void SevmHostFunction(SevmCall call);

/// <summary>
/// A virtual machine with its modules and memory. Set up host functions and modules first, then create
/// CPUs. After <see cref="Dispose"/>, the VM stays until its last CPU is disposed.
/// </summary>
public sealed unsafe class SevmVm : IDisposable
{
    private readonly VmHandle handle;
    private readonly Dictionary<(ushort, ushort), HostFunctionSlot> syscalls = [];
    private readonly Dictionary<(string, string), HostFunctionSlot> natives = [];
    private readonly IntPtr self; /* weak, so that a forgotten VM can be collected */
    private Func<string, byte[]?>? resolver;
    private Func<byte[], byte[], bool>? verifier;
    private Action<SevmCpu, SevmStatus, string>? panicHandler;
    private Exception? pending; /* of the resolver or verifier; LoadModule reports it */

    private sealed class HostFunctionSlot(SevmHostFunction function)
    {
        public SevmHostFunction Function = function;
    }

    /* These delegates are never collected. */
    private static readonly HostFunc hostFunc = OnHostCall;
    private static readonly PanicHandler panicFunc = OnPanic;
    private static readonly ModuleResolver resolverFunc = OnResolve;
    private static readonly ReleaseModuleFunc releaseFunc = OnRelease;
    private static readonly SignatureVerifier verifierFunc = OnVerify;
    private static readonly FreeMemHandler freeFunc = OnFree;
    private static readonly MutexCreate mutexCreate = _ => GCHandle.ToIntPtr(GCHandle.Alloc(new object()));
    private static readonly MutexAction mutexDestroy = (_, m) => GCHandle.FromIntPtr(m).Free();
    private static readonly MutexAction mutexLock = (_, m) => Monitor.Enter(GCHandle.FromIntPtr(m).Target!);
    private static readonly MutexAction mutexUnlock = (_, m) => Monitor.Exit(GCHandle.FromIntPtr(m).Target!);

    public SevmVm(SevmVmOptions? options = null)
    {
        uint abi = NativeMethods.SEVM_GetAbiVersion();
        if (abi != NativeMethods.AbiVersion)
            throw new NotSupportedException($"The native SEVM library {Version} has ABI version {abi}, but this package needs {NativeMethods.AbiVersion}.");
        options ??= new SevmVmOptions();
        var config = new SevmConfig
        {
            StructSize = (uint)sizeof(SevmConfig),
            StackSize = options.StackSize,
            MaxCallDepth = options.MaxCallDepth,
            MemoryLimit = new UIntPtr(UIntPtr.Size == 4 ? Math.Min(options.MemoryLimit, uint.MaxValue) : options.MemoryLimit)
        };
        if (options.MultiThreaded)
        {
            config.MutexCreate = Marshal.GetFunctionPointerForDelegate(mutexCreate);
            config.MutexDestroy = Marshal.GetFunctionPointerForDelegate(mutexDestroy);
            config.MutexLock = Marshal.GetFunctionPointerForDelegate(mutexLock);
            config.MutexUnlock = Marshal.GetFunctionPointerForDelegate(mutexUnlock);
        }
        IntPtr vm;
        SevmStatus status = NativeMethods.SEVM_CreateVMEx(&config, &vm);
        if (status != SevmStatus.Ok)
            throw new SevmException(status, "");
        handle = new VmHandle(vm);
        self = handle.AddWeak(this);
    }

    /// <summary>The version of the native library.</summary>
    public static string Version => Text.FromNative(NativeMethods.SEVM_GetVersion());

    public void Dispose() => handle.Dispose();

    /* ---- Host functions ---- */

    /// <summary>
    /// Sets the function for `syscall` instructions with these numbers; null removes it. Namespace 0 is reserved,
    /// and sevm-urt uses those below 0x0100. Call this before any CPU runs.
    /// </summary>
    public void SetSyscall(ushort namespaceId, ushort functionId, SevmHostFunction? function)
    {
        var key = (namespaceId, functionId);
        if (function == null)
        {
            Check(NativeMethods.SEVM_SetSyscall(handle, namespaceId, functionId, IntPtr.Zero, null));
            syscalls.Remove(key);
        }
        else if (syscalls.TryGetValue(key, out HostFunctionSlot? known))
            known.Function = function;
        else
        {
            var slot = new HostFunctionSlot(function);
            Check(NativeMethods.SEVM_SetSyscall(handle, namespaceId, functionId,
                Marshal.GetFunctionPointerForDelegate(hostFunc), (void*)handle.AddWeak(slot)));
            syscalls.Add(key, slot);
        }
    }

    /// <summary>Sets the function that modules import as a native symbol. Call this before loading them.</summary>
    public void RegisterNative(string library, string name, SevmHostFunction function)
    {
        if (function == null)
            throw new ArgumentNullException(nameof(function));
        if (natives.TryGetValue((library, name), out HostFunctionSlot? known))
        {
            known.Function = function;
            return;
        }
        var slot = new HostFunctionSlot(function);
        fixed (byte* l = Text.ToNative(library), n = Text.ToNative(name))
            Check(NativeMethods.SEVM_RegisterNative(handle, l, n, Marshal.GetFunctionPointerForDelegate(hostFunc), (void*)handle.AddWeak(slot)));
        natives.Add((library, name), slot);
    }

    private static SevmStatus OnHostCall(IntPtr cpu, ushort ns, ushort fn, ulong* args, byte count, ulong* ret, IntPtr user)
    {
        SevmCpu? owner = null;
        try
        {
            owner = SevmCpu.FromNative(cpu);
            var status = SevmStatus.Ok;
            var slot = (HostFunctionSlot)GCHandle.FromIntPtr(user).Target!;
            slot.Function(new SevmCall(owner, ns, fn, args, count, ret, &status));
            return status;
        }
        catch (Exception e)
        {
            if (owner != null)
                owner.Pending = e;
            SevmStatus status = e is SevmException s ? s.Status : SevmStatus.Trap;
            fixed (byte* message = Text.ToNative(Describe(e)))
                return NativeMethods.SEVM_Trap(cpu, status, message);
        }
    }

    private static string Describe(Exception e)
    {
        try
        {
            return e is SevmException ? e.Message : $"{e.GetType()}: {e.Message}";
        }
        catch (Exception)
        {
            return e.GetType().ToString(); /* Message itself threw, and that must not reach native code */
        }
    }

    /// <summary>Called when the guest fails, before the call throws its exception.</summary>
    public Action<SevmCpu, SevmStatus, string>? PanicHandler
    {
        get => panicHandler;
        set
        {
            panicHandler = value;
            NativeMethods.SEVM_SetPanicHandler(handle, value == null ? IntPtr.Zero : Marshal.GetFunctionPointerForDelegate(panicFunc), (void*)self);
        }
    }

    private static void OnPanic(IntPtr cpu, SevmStatus status, byte* message, IntPtr user)
    {
        SevmCpu? owner = null;
        try
        {
            owner = SevmCpu.FromNative(cpu);
            ((SevmVm)GCHandle.FromIntPtr(user).Target!).panicHandler?.Invoke(owner, status, Text.FromNative(message));
        }
        catch (Exception e)
        {
            if (owner != null)
                owner.Pending ??= e;
        }
    }

    /* ---- Modules ---- */

    /// <summary>Finds modules that other modules import, by name. It returns the content of the file, or null.</summary>
    public Func<string, byte[]?>? ModuleResolver
    {
        get => resolver;
        set
        {
            resolver = value;
            NativeMethods.SEVM_SetModuleResolverFunc(handle, value == null ? IntPtr.Zero : Marshal.GetFunctionPointerForDelegate(resolverFunc), (void*)self);
        }
    }

    private static SevmStatus OnResolve(IntPtr user, byte* name, void** bytes, nuint* length, IntPtr* release)
    {
        SevmVm? vm = null;
        try
        {
            vm = (SevmVm)GCHandle.FromIntPtr(user).Target!;
            if (vm.resolver?.Invoke(Text.FromNative(name)) is not { } found)
                return SevmStatus.UnresolvedSymbol;
            IntPtr copy = Marshal.AllocHGlobal(found.Length + 1);
            Marshal.Copy(found, 0, copy, found.Length);
            *bytes = (void*)copy;
            *length = (nuint)found.Length;
            *release = Marshal.GetFunctionPointerForDelegate(releaseFunc);
            return SevmStatus.Ok;
        }
        catch (Exception e)
        {
            if (vm != null)
                vm.pending = e;
            return SevmStatus.UnresolvedSymbol;
        }
    }

    private static void OnRelease(IntPtr user, void* bytes, nuint length) => Marshal.FreeHGlobal((IntPtr)bytes);

    /// <summary>Decides whether signed modules are loaded. Without a verifier, they are rejected, unless allowed here.</summary>
    /// <param name="verify">Gets the signed bytes and the signature, a detached CMS SignedData.</param>
    /// <param name="allowUnverified">Loads signed modules if there is no verifier.</param>
    public void SetSignatureVerifier(Func<byte[], byte[], bool>? verify, bool allowUnverified = false)
    {
        verifier = verify;
        NativeMethods.SEVM_SetSignatureVerifier(handle, verify == null ? IntPtr.Zero : Marshal.GetFunctionPointerForDelegate(verifierFunc),
            (void*)self, allowUnverified ? 1 : 0);
    }

    private static int OnVerify(IntPtr user, void* data, nuint dataLength, void* signature, nuint signatureLength)
    {
        SevmVm? vm = null;
        try
        {
            vm = (SevmVm)GCHandle.FromIntPtr(user).Target!;
            return vm.verifier!(Text.Copy(data, dataLength), Text.Copy(signature, signatureLength)) ? 1 : 0;
        }
        catch (Exception e)
        {
            if (vm != null)
                vm.pending = e;
            return 0;
        }
    }

    /// <summary>Loads the content of a .sevm file, and the modules it imports.</summary>
    public SevmModule LoadModule(byte[] bytes)
    {
        if (bytes == null)
            throw new ArgumentNullException(nameof(bytes));
        byte nothing = 0;
        fixed (byte* p = bytes)
            return Load(p != null ? p : &nothing, bytes.Length);
    }

#if NET
    /// <inheritdoc cref="LoadModule(byte[])"/>
    public SevmModule LoadModule(ReadOnlySpan<byte> bytes)
    {
        byte nothing = 0;
        fixed (byte* p = bytes)
            return Load(p != null ? p : &nothing, bytes.Length);
    }
#endif

    public SevmModule LoadModuleFile(string path) => LoadModule(File.ReadAllBytes(path));

    private SevmModule Load(byte* bytes, int length)
    {
        IntPtr module;
        pending = null;
        SevmStatus status = NativeMethods.SEVM_LoadModule(handle, bytes, (nuint)length, &module);
        Exception? inner = pending;
        pending = null;
        GC.KeepAlive(this);
        Check(status, inner);
        ulong entry;
        if (NativeMethods.SEVM_GetEntryPoint(module, &entry) != SevmStatus.Ok)
            entry = 0;
        var result = new SevmModule(Text.FromNative(NativeMethods.SEVM_GetModuleName(module)), entry);
        GC.KeepAlive(this);
        return result;
    }

    /// <summary>The address of an exported function or variable, named "symbol" or "module!symbol".</summary>
    public ulong FindSymbol(string name) => TryFindSymbol(name, out ulong pointer) ? pointer
        : throw new SevmException(SevmStatus.UnresolvedSymbol, $"'{name}' not found");

    public bool TryFindSymbol(string name, out ulong pointer)
    {
        ulong found = 0;
        SevmStatus status;
        fixed (byte* p = Text.ToNative(name))
            status = NativeMethods.SEVM_FindSymbol(handle, p, &found);
        pointer = found;
        return status == SevmStatus.Ok;
    }

    /* ---- Running ---- */

    /// <param name="stackSize">Bytes of stack memory; 0 for the size in the options of the VM.</param>
    public SevmCpu CreateCpu(uint stackSize = 0)
    {
        IntPtr cpu;
        SevmStatus status = stackSize == 0 ? NativeMethods.SEVM_PrepareCall(handle, &cpu)
            : NativeMethods.SEVM_PrepareCallEx(handle, stackSize, &cpu);
        return status == SevmStatus.Ok ? new SevmCpu(this, new CpuHandle(handle, cpu))
            : throw new SevmException(status, "cannot create a CPU");
    }

    /// <summary>Ends every running call soon, with this exit code. Any thread may call this.</summary>
    public void RequestStop(long exitCode) => NativeMethods.SEVM_RequestStop(handle, exitCode);

    /* ---- Shared memory ---- */

    private static readonly Dictionary<IntPtr, Stack<GCHandle>> mapped = [];

    /// <summary>
    /// Gives the guest access to an array, without a copy. The array is pinned until the guest or
    /// <see cref="SevmCpu.Free"/> releases the memory, or the VM ends.
    /// </summary>
    /// <returns>The pointer for the guest.</returns>
    public ulong Map(byte[] memory)
    {
        if (memory == null || memory.Length == 0)
            throw new ArgumentException("There is nothing to map.", nameof(memory));
        GCHandle pin = GCHandle.Alloc(memory, GCHandleType.Pinned);
        IntPtr address = pin.AddrOfPinnedObject();
        lock (mapped)
        {
            if (!mapped.TryGetValue(address, out Stack<GCHandle>? pins))
                mapped.Add(address, pins = new Stack<GCHandle>());
            pins.Push(pin);
        }
        uint slot = NativeMethods.SEVM_MemMap(handle, (void*)address, (uint)memory.Length, Marshal.GetFunctionPointerForDelegate(freeFunc));
        if (slot != 0)
            return (ulong)slot << 32;
        OnFree((void*)address, 0);
        throw new SevmException(SevmStatus.OutOfMemory, "cannot map the memory");
    }

    private static void OnFree(void* address, uint length)
    {
        lock (mapped)
        {
            Stack<GCHandle> pins = mapped[(IntPtr)address];
            pins.Pop().Free();
            if (pins.Count == 0)
                mapped.Remove((IntPtr)address);
        }
    }

    internal static int MappedCount
    {
        get
        {
            lock (mapped)
                return mapped.Count;
        }
    }

    private void Check(SevmStatus status, Exception? inner = null)
    {
        if (status != SevmStatus.Ok)
            throw new SevmException(status, Text.FromNative(NativeMethods.SEVM_GetLastError(handle)), null, inner);
    }
}
