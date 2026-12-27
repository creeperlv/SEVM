using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Sevm;

/// <summary>
/// Runs functions of the guest, and gives access to its registers and memory. Pointers of the guest are
/// <see cref="ulong"/> values. Only one thread may use a CPU at a time. A CPU keeps its VM alive.
/// </summary>
public sealed unsafe class SevmCpu : IDisposable
{
    private readonly CpuHandle handle;
    private readonly bool borrowed;
    internal Exception? Pending; /* of a host function; the failing call reports it */
    /* The same from native code that does not know the CPU: the files of Sevm.Bcl. They run on the thread of the call. */
    [ThreadStatic] internal static Exception? PendingOnThread;

    internal SevmCpu(SevmVm vm, CpuHandle handle)
    {
        Vm = vm;
        this.handle = handle;
        handle.SetOwner(this);
    }

    /* A thread of the guest, which the VM made and will destroy. */
    private SevmCpu(SevmVm vm, IntPtr cpu)
    {
        Vm = vm;
        handle = new CpuHandle(cpu);
        borrowed = true;
    }

    public SevmVm Vm { get; }

    /// <summary>Destroys the CPU, its stack and its registers.</summary>
    public void Dispose() => handle.Dispose();

    /* Call Return after the callback. */
    internal static SevmCpu FromNative(IntPtr cpu, SevmVm vm)
    {
        var owner = (IntPtr)NativeMethods.SEVM_GetUserData(cpu);
        return owner == IntPtr.Zero ? new SevmCpu(vm, cpu)
            : (SevmCpu?)GCHandle.FromIntPtr(owner).Target ?? throw new InvalidOperationException("The CPU is gone.");
    }

    /// <summary>The VM can destroy a borrowed CPU at any time from now on.</summary>
    internal void Return()
    {
        if (borrowed)
            handle.Dispose();
    }

    /* The call that fails can be on another CPU than the host function: a thread ends the call that runs it. */
    internal void Report(Exception e) => Pending = PendingOnThread = e;

    /// <summary>
    /// The number that the guest knows its thread by, after <see cref="SevmVm.EnableEmulatedThreads"/>; 0 if it has none yet.
    /// </summary>
    public int ThreadId => NativeMethods.SEVM_GetThreadId(handle);

    internal SevmStatus EndThreads(long exitCode) => NativeMethods.SEVM_EndThreads(handle, exitCode);

    /* ---- Calls ---- */

    /// <summary>
    /// Calls an exported function and waits for its end. The arguments must have the types of the parameters.
    /// Do not use this while a coroutine of this CPU is suspended.
    /// </summary>
    /// <exception cref="SevmException">The guest failed. An exception of a host function is the inner exception.</exception>
    public void Call(string function, params SevmValue[] arguments)
    {
        fixed (byte* name = Text.ToNative(function))
        {
            ulong overflow = SetArguments(arguments);
            Finish(NativeMethods.SEVM_Call(handle, name), overflow);
        }
    }

    /// <inheritdoc cref="Call(string, SevmValue[])"/>
    public T Call<T>(string function, params SevmValue[] arguments) where T : unmanaged
    {
        Call(function, arguments);
        return GetRegister<T>(0);
    }

    /// <summary>Calls a function pointer, for example from <see cref="SevmVm.FindSymbol"/>.</summary>
    /// <inheritdoc cref="Call(string, SevmValue[])"/>
    public void Call(ulong function, params SevmValue[] arguments)
    {
        ulong overflow = SetArguments(arguments);
        Finish(NativeMethods.SEVM_CallPtr(handle, function), overflow);
    }

    /// <inheritdoc cref="Call(ulong, SevmValue[])"/>
    public T Call<T>(ulong function, params SevmValue[] arguments) where T : unmanaged
    {
        Call(function, arguments);
        return GetRegister<T>(0);
    }

    /// <summary>Only from inside a host function: calls back into the guest, on the same stack.</summary>
    public void CallNested(ulong function, params SevmValue[] arguments) => Nested(function, arguments);

    /// <inheritdoc cref="CallNested"/>
    public T CallNested<T>(ulong function, params SevmValue[] arguments) where T : unmanaged =>
        SevmValue.FromBits<T>(Nested(function, arguments));

    private ulong Nested(ulong function, SevmValue[] arguments)
    {
        ulong* registers = stackalloc ulong[16];
        ulong overflow = Place(arguments, registers, out byte count), result = 0;
        SevmStatus status = NativeMethods.SEVM_CallNested(handle, function, registers, count, &result);
        if (overflow != 0)
            NativeMethods.SEVM_FreeMem(handle, overflow);
        Check(status);
        return result;
    }

    /// <summary>
    /// Like <see cref="Call(string, SevmValue[])"/>, but a host function can suspend it with <see cref="SevmCall.Yield"/>.
    /// Returns <see cref="SevmStatus.Yielded"/>, continue with <see cref="Run"/>, or <see cref="SevmStatus.Ok"/> at the end.
    /// Takes up to 16 arguments.
    /// </summary>
    public SevmStatus CallCoroutine(string function, params SevmValue[] arguments)
    {
        if (arguments.Length > 16)
            throw new ArgumentException("A coroutine takes up to 16 arguments.", nameof(arguments));
        fixed (byte* name = Text.ToNative(function))
        {
            SetArguments(arguments);
            return Progress(NativeMethods.SEVM_CallCoroutine(handle, name));
        }
    }

    /// <summary>Prepares a call for <see cref="Step"/> and <see cref="Run"/>. Set its arguments before.</summary>
    public void Begin(ulong function)
    {
        Pending = PendingOnThread = null;
        Check(NativeMethods.SEVM_BeginCall(handle, function));
    }

    /// <summary>Runs one instruction. Ok: can continue. Halted: finished. Yielded: suspended.</summary>
    public SevmStatus Step() => Progress(NativeMethods.SEVM_Step(handle));

    /// <summary>Runs up to this number of instructions, 0 for no limit. The results are those of <see cref="Step"/>.</summary>
    public SevmStatus Run(ulong maxInstructions = 0) => Progress(NativeMethods.SEVM_Run(handle, maxInstructions));

    /// <summary>The result of the last call, or the value the guest halted with.</summary>
    public long ExitCode => NativeMethods.SEVM_GetExitCode(handle);

    /// <summary>The functions of the guest that are running, or where it failed.</summary>
    public string StackTrace
    {
        get
        {
            nuint length = NativeMethods.SEVM_GetStackTrace(handle, null, 0);
            var text = new byte[(int)length + 1];
            fixed (byte* p = text)
                NativeMethods.SEVM_GetStackTrace(handle, p, (nuint)text.Length);
            return Encoding.UTF8.GetString(text, 0, (int)length);
        }
    }

    /* With more than 16 arguments, r15 points to a block with those from the 16th on. */
    private ulong Place(SevmValue[] arguments, ulong* registers, out byte count)
    {
        int length = arguments.Length;
        bool more = length > 16;
        count = (byte)(more ? 16 : length);
        for (int i = 0; i < (more ? 15 : length); i++)
            registers[i] = arguments[i].Bits;
        if (!more)
            return 0;
        ulong block = Allocate((uint)(length - 15) * 8);
        for (int i = 15; i < length; i++)
            NativeMethods.SEVM_SetMemValue_uint64(handle, block + (ulong)(i - 15) * 8, arguments[i].Bits);
        registers[15] = block;
        return block;
    }

    private ulong SetArguments(SevmValue[] arguments)
    {
        ulong* registers = stackalloc ulong[16];
        Pending = PendingOnThread = null;
        ulong overflow = Place(arguments, registers, out byte count);
        for (int i = 0; i < count; i++)
            NativeMethods.SEVM_SetRegValue_uint64(handle, (byte)i, registers[i]);
        return overflow;
    }

    private void Finish(SevmStatus status, ulong overflow)
    {
        /* Before the block is freed, because that may set another message. */
        SevmException? e = status == SevmStatus.Ok ? null : Error(status);
        if (overflow != 0)
            NativeMethods.SEVM_FreeMem(handle, overflow);
        GC.KeepAlive(this);
        if (e != null)
            throw e;
    }

    private SevmStatus Progress(SevmStatus status)
    {
        GC.KeepAlive(this);
        return status is SevmStatus.Ok or SevmStatus.Halted or SevmStatus.Yielded ? status : throw Error(status);
    }

    private void Check(SevmStatus status)
    {
        GC.KeepAlive(this);
        if (status != SevmStatus.Ok)
            throw Error(status);
    }

    private SevmException Error(SevmStatus status)
    {
        string message = Text.FromNative(NativeMethods.SEVM_GetLastErrorCPU(handle));
        Exception? inner = Pending ?? PendingOnThread;
        Pending = PendingOnThread = null;
        byte* type = NativeMethods.SEVM_GetUncaughtType(handle);
        return new SevmException(status, message, StackTrace, inner)
        {
            UncaughtType = type == null ? null : Text.FromNative(type),
            UncaughtMessage = type == null ? null : Text.FromNative(NativeMethods.SEVM_GetUncaughtMessage(handle))
        };
    }

    /* ---- Registers ---- */

    /// <summary>
    /// A register of the current frame. After a call, register 0 has the result. In a host function,
    /// this is the frame of the caller.
    /// </summary>
    public T GetRegister<T>(byte id) where T : unmanaged =>
        SevmValue.FromBits<T>(NativeMethods.SEVM_GetRegValue_uint64(handle, id));

    public void SetRegister(byte id, SevmValue value) => NativeMethods.SEVM_SetRegValue_uint64(handle, id, value.Bits);

    /* ---- Memory ---- */

    /// <summary>Allocates zeroed memory of the guest. The guest or <see cref="Free"/> releases it.</summary>
    public ulong Allocate(uint size)
    {
        ulong p = NativeMethods.SEVM_AllocMem(handle, size);
        return p != 0 ? p : throw new SevmException(SevmStatus.OutOfMemory, "out of memory");
    }

    public ulong Reallocate(ulong pointer, uint size)
    {
        ulong p = NativeMethods.SEVM_ReAllocMem(handle, pointer, size);
        return p != 0 ? p : throw Error(GetSize(pointer) != 0 ? SevmStatus.OutOfMemory : SevmStatus.OutOfBounds);
    }

    public void Free(ulong pointer) => Check(NativeMethods.SEVM_FreeMem(handle, pointer));

    /// <summary>
    /// Allocates a zeroed object that the garbage collector releases. This may collect first, so references that only
    /// the host holds need a handle before (<see cref="SevmVm.NewHandle"/>).
    /// The layout tells where the references in the object are, see GarbageCollector.md. A block of 16 zeroed bytes says
    /// that there are none.
    /// </summary>
    public ulong AllocateObject(uint size, ulong layout)
    {
        ulong p;
        SevmStatus status = NativeMethods.SEVM_AllocGCObject(handle, layout, size, &p);
        return status == SevmStatus.OutOfMemory ? throw new SevmException(status, "out of memory")
            : status == SevmStatus.Ok ? p : throw Error(status);
    }

    /// <summary>
    /// Keeps an object of the garbage collector alive for the host, until <see cref="SevmVm.FreeHandle"/>. If there is no
    /// memory for the handle, this collects and tries again. The object itself needs no other handle for that.
    /// </summary>
    public uint NewHandle(ulong pointer)
    {
        uint h;
        SevmStatus status = NativeMethods.SEVM_AllocGCHandle(handle, pointer, &h);
        return status == SevmStatus.OutOfMemory ? throw new SevmException(status, "out of memory")
            : status == SevmStatus.Ok ? h : throw Error(status);
    }

    /// <summary>Releases the objects of the garbage collector that nothing refers to.</summary>
    public void CollectGarbage() => Check(NativeMethods.SEVM_CollectGarbage(handle));

    /// <summary>
    /// Does a part of a collection, for hosts that have time to spare now and then. Begins one if the heap has grown half
    /// of the way to the next. The first step also looks at the stacks and static data, all at once.
    /// </summary>
    /// <param name="work">Limits the length. A unit is 10 to 100 ns.</param>
    /// <returns>False if there is nothing more to do now.</returns>
    public bool StepGC(ulong work)
    {
        int active;
        Check(NativeMethods.SEVM_StepGC(handle, work, &active));
        return active != 0;
    }

    /// <summary>Does a part of a collection for about this time, as <see cref="StepGC(ulong)"/>.</summary>
    /// <param name="time">Checked after every 1000 units of work, so it can take up to about 0.1 ms longer.</param>
    /// <returns>False if there is nothing more to do now.</returns>
    public bool StepGC(TimeSpan time)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        bool active;
        do
            active = StepGC(1000);
        while (active && clock.Elapsed < time);
        return active;
    }

    /// <summary>For a CPU that is used again after an error: drops what the functions that did not return refer to.</summary>
    public void ResetGCStack() => Check(NativeMethods.SEVM_ResetGCStack(handle));

    /// <summary>The size of the whole block that contains the address, 0 if there is none.</summary>
    public uint GetSize(ulong pointer) => NativeMethods.SEVM_GetMemSize(handle, pointer);

    /// <summary>The number of memory blocks in use.</summary>
    public uint BlockCount => NativeMethods.SEVM_GetMemSlotCount(handle);

    /// <summary>Reads a number. The address need not be aligned.</summary>
    public T Read<T>(ulong pointer) where T : unmanaged
    {
        int size = SevmValue.SizeOf<T>();
        ulong bits = 0;
        var bytes = (byte*)&bits;
        Check(NativeMethods.SEVM_GetMemValuePtrWrite(handle, pointer, (uint)size, BitConverter.IsLittleEndian ? bytes : bytes + 8 - size));
        return SevmValue.FromBits<T>(BitConverter.IsLittleEndian ? bits : SevmValue.Reverse(bits, size));
    }

    public void Write<T>(ulong pointer, T value) where T : unmanaged
    {
        int size = SevmValue.SizeOf<T>();
        ulong bits = SevmValue.RawBits(value);
        if (!BitConverter.IsLittleEndian)
            bits = SevmValue.Reverse(bits, size);
        var bytes = (byte*)&bits;
        Check(NativeMethods.SEVM_WriteMemValuePtr(handle, pointer, BitConverter.IsLittleEndian ? bytes : bytes + 8 - size, (uint)size));
    }

    public byte[] ReadBytes(ulong pointer, int length)
    {
        if (length < 0)
            throw new ArgumentOutOfRangeException(nameof(length));
        /* Checked first, so that a wrong length from the guest allocates nothing. */
        uint size = GetSize(pointer), offset = (uint)pointer;
        if (offset > size || (uint)length > size - offset || size == 0)
            throw new SevmException(SevmStatus.OutOfBounds, $"cannot read {length} bytes at 0x{pointer >> 32:X8}:0x{offset:X8}");
        var bytes = new byte[length];
        fixed (byte* p = bytes)
            if (length != 0)
                Check(NativeMethods.SEVM_GetMemValuePtrWrite(handle, pointer, (uint)length, p));
        return bytes;
    }

    public void WriteBytes(ulong pointer, byte[] bytes)
    {
        fixed (byte* p = bytes)
            if (bytes.Length != 0)
                Check(NativeMethods.SEVM_WriteMemValuePtr(handle, pointer, p, (uint)bytes.Length));
    }

#if NET
    public void Read(ulong pointer, Span<byte> destination)
    {
        fixed (byte* p = destination)
            if (destination.Length != 0)
                Check(NativeMethods.SEVM_GetMemValuePtrWrite(handle, pointer, (uint)destination.Length, p));
    }

    public void Write(ulong pointer, ReadOnlySpan<byte> bytes)
    {
        fixed (byte* p = bytes)
            if (bytes.Length != 0)
                Check(NativeMethods.SEVM_WriteMemValuePtr(handle, pointer, p, (uint)bytes.Length));
    }
#endif

    /// <summary>Reads UTF-8 text.</summary>
    public string ReadText(ulong pointer, int length) => Encoding.UTF8.GetString(ReadBytes(pointer, length));

    /// <summary>Reads UTF-8 text that ends with NUL.</summary>
    public string ReadCString(ulong pointer)
    {
        uint size = GetSize(pointer), offset = (uint)pointer;
        byte[] bytes = ReadBytes(pointer, offset < size ? (int)Math.Min(size - offset, int.MaxValue) : 1);
        int end = Array.IndexOf(bytes, (byte)0);
        return end >= 0 ? Encoding.UTF8.GetString(bytes, 0, end)
            : throw new SevmException(SevmStatus.OutOfBounds, "the text does not end");
    }

    /// <summary>Reads a string of a module that was written in C#. A null reference gives null.</summary>
    public string? ReadString(ulong pointer)
    {
        if (pointer == 0)
            return null;
        uint length = Read<uint>(pointer);
        return length <= int.MaxValue ? ReadText(pointer + 4, (int)length)
            : throw new SevmException(SevmStatus.OutOfBounds, "the length of the string is invalid");
    }

    /// <summary>Allocates a string for a module that was written in C#. The guest or <see cref="Free"/> releases it.</summary>
    public ulong NewString(string text) => NewString(text, 0);

    /// <summary>
    /// The same as an object of the garbage collector, with a layout without references (<see cref="AllocateObject"/>).
    /// </summary>
    public ulong NewString(string text, ulong layout)
    {
        byte[] bytes = Text.ToNative(text ?? throw new ArgumentNullException(nameof(text)));
        uint size = (uint)bytes.Length + 4;
        ulong p = layout == 0 ? Allocate(size) : AllocateObject(size, layout);
        Write(p, (uint)bytes.Length - 1);
        WriteBytes(p + 4, bytes);
        return p;
    }

    /// <summary>Keeps memory of the guest at its address until the result is disposed.</summary>
    public SevmPin Pin(ulong pointer, uint length, bool writable)
    {
        void* host;
        IntPtr pin;
        Check(NativeMethods.SEVM_PinMem(handle, pointer, length, writable ? 1 : 0, &host, &pin));
        return new SevmPin(handle, pin, (IntPtr)host, length);
    }

    /// <summary>
    /// For host functions that block in a multi-threaded VM: until the result is disposed, the CPU must not
    /// touch guest memory except pinned blocks, and other CPUs can release memory.
    /// </summary>
    public SevmBlocking EnterBlocking() => new(handle);
}

/// <summary>Memory of the guest with a fixed address in this process.</summary>
public sealed class SevmPin : IDisposable
{
    private readonly CpuHandle cpu;
    private IntPtr pin;

    internal SevmPin(CpuHandle cpu, IntPtr pin, IntPtr address, uint length)
    {
        bool added = false;
        cpu.DangerousAddRef(ref added);
        (this.cpu, this.pin, Address, Length) = (cpu, pin, address, length);
    }

    public IntPtr Address { get; }
    public uint Length { get; }

#if NET
    /// <summary>The memory. Do not use it after disposing this object, and write only if it was pinned as writable.</summary>
    public unsafe Span<byte> Span => pin != IntPtr.Zero ? new Span<byte>((void*)Address, checked((int)Length))
        : throw new ObjectDisposedException(nameof(SevmPin));
#endif

    /// <summary>Must run on the thread that uses the CPU.</summary>
    public void Dispose()
    {
        if (pin == IntPtr.Zero)
            return;
        NativeMethods.SEVM_UnpinMem(cpu, pin);
        pin = IntPtr.Zero;
        cpu.DangerousRelease();
    }
}

/// <summary>See <see cref="SevmCpu.EnterBlocking"/>.</summary>
public readonly struct SevmBlocking : IDisposable
{
    private readonly CpuHandle cpu;

    internal SevmBlocking(CpuHandle cpu)
    {
        this.cpu = cpu;
        NativeMethods.SEVM_EnterBlocking(cpu);
    }

    public void Dispose() => NativeMethods.SEVM_ExitBlocking(cpu);
}
