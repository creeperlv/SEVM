using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

/* MappedCount is shared by the process. */
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Sevm.Binding.Tests;

public class ObjectTests
{
    private static byte[] File_(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name + ".sevm"));

    private static SevmVm NewVm(bool threads = false)
    {
        var vm = new SevmVm(new SevmConfig { MultiThreaded = threads })
        {
            ModuleResolver = name => name == "helper" ? File_(name) : null
        };
        vm.RegisterNative("host", "clock", c => c.Return(c.Argument<long>(0) + 1));
        vm.LoadModule(File_("guest"));
        return vm;
    }

    private static SevmException Fails(SevmStatus status, string text, Action action)
    {
        var e = Assert.Throws<SevmException>(action);
        Assert.Equal(status, e.Status);
        Assert.Contains(text, e.Message);
        return e;
    }

    [Fact]
    public void Calls()
    {
        using SevmVm vm = NewVm();
        using SevmCpu cpu = vm.CreateCpu();
        Assert.Equal(-2, cpu.Call<int>("add", 20, -22));
        Assert.Equal(3, cpu.Call<int>(vm.FindSymbol("guest!add"), 1, 2));
        Assert.Equal(4000060000.0 - 106 + 0.75, cpu.Call<double>("kinds", (sbyte)-1, (byte)200, (short)-300, (ushort)60000,
            4000000000u, -5L, 0.5f, 0.25));
        var many = new SevmValue[20];
        Array.Fill(many, 1L);
        many[15] = 10L;
        many[19] = 100L;
        uint blocks = cpu.BlockCount;
        Assert.Equal(321, cpu.Call<long>("sum20", many));
        Assert.Equal(blocks, cpu.BlockCount);
        Assert.Equal(9, cpu.Call<long>("call_clock", 8L));
        Assert.Equal(9, cpu.Call<long>("triple_twice", 1L));
        Assert.Equal(9, cpu.GetRegister<long>(0));
        cpu.Call("exit_now");
        Assert.Equal(77, cpu.ExitCode);
        Fails(SevmStatus.UnresolvedSymbol, "missing", () => cpu.Call("missing"));
        Fails(SevmStatus.UnresolvedSymbol, "missing", () => vm.FindSymbol("missing"));
        Assert.Throws<ArgumentNullException>(() => cpu.Call(null!));
        Assert.NotEqual("", SevmVm.Version);
    }

    [Fact]
    public void EmulatedThreads()
    {
        using SevmVm vm = NewVm();
        var order = new List<(int Thread, long Value)>();
        SevmCpu? seen = null;
        vm.EnableEmulatedThreads();
        vm.SetSyscall(0x100, 3, c =>
        {
            long n = c.Argument<long>(0);
            Assert.Same(vm, c.Cpu.Vm);
            Assert.Equal(n, c.Cpu.GetRegister<long>(0));
            order.Add((c.Cpu.ThreadId, n));
            seen = c.Cpu;
            if (n == 7 && order.Count == 4)
                throw new FormatException("seven");
            if (n == 8)
                c.EndProgram(88);
            else
                c.Return(n * 10);
        });
        using SevmCpu cpu = vm.CreateCpu();
        Assert.Equal(30, cpu.Call<long>("two_threads"));
        Assert.Equal([1L, 2, 1, 2, 1, 2], order.Select(o => o.Value));
        Assert.Equal(2, order.Select(o => o.Thread).Distinct().Count());
        Assert.NotSame(cpu, seen);
        Assert.Throws<ObjectDisposedException>(() => seen!.GetRegister<long>(0)); /* a CPU of the VM that is gone */

        using SevmCpu second = vm.CreateCpu();
        ulong thread = vm.FindSymbol("thread");
        foreach (SevmCpu c in new[] { cpu, second })
        {
            c.SetRegister(0, 7L);
            c.Begin(thread);
        }
        order.Clear();
        Assert.Equal(SevmStatus.Ok, vm.RunThreads(1));
        SevmException e = Fails(SevmStatus.Trap, "seven", () => vm.RunThreads());
        Assert.IsType<FormatException>(e.InnerException);
        Assert.Equal(4, order.Count);

        using SevmCpu third = vm.CreateCpu();
        third.Call(thread, 8L);
        Assert.Equal(88, third.ExitCode);
    }

    [Fact]
    public void GarbageCollector()
    {
        using SevmVm vm = NewVm();
        using SevmCpu cpu = vm.CreateCpu();
        Assert.Equal(0, cpu.Call<int>("has_gc"));
        vm.EnableGC();
        Assert.Equal(1, cpu.Call<int>("has_gc"));
        cpu.ResetGCStack();
        ulong o = cpu.Call<ulong>("new_object");
        uint h = vm.NewHandle(o);
        cpu.CollectGarbage();
        Assert.Equal((o, 1ul, 16ul), (vm.GetHandleTarget(h), vm.GCObjects, vm.GCBytes));
        Assert.True(vm.GCCollections >= 1);
        vm.FreeHandle(h);
        Fails(SevmStatus.InvalidArgument, "not a handle", () => vm.FreeHandle(h));
        cpu.CollectGarbage();
        Assert.Equal((0ul, 0ul, 0u), (vm.GetHandleTarget(h), vm.GCObjects, cpu.GetSize(o)));
    }

    [Fact]
    public void CollectionsInSteps()
    {
        using SevmVm vm = NewVm();
        using SevmCpu cpu = vm.CreateCpu();
        vm.EnableGC();
        ulong o = cpu.Call<ulong>("new_object");
        uint h = vm.NewHandle(o);
        cpu.CollectGarbage();
        vm.ConfigureGC(GCOption.Minimum, 100000);
        cpu.CollectGarbage();
        ulong before = vm.GCCollections;
        Assert.False(cpu.StepGC(10)); /* not worth it yet */
        while (vm.GCObjects < 1000)
            cpu.Call<ulong>("new_object");
        Assert.Equal(before, vm.GCCollections);
        Assert.True(cpu.StepGC(10));
        Assert.InRange(vm.GCObjects, 900ul, 1000ul); /* a small step */
        Assert.Equal(before + 1, vm.GCCollections);
        while (cpu.StepGC(TimeSpan.FromMilliseconds(0.02)))
            Assert.Equal(o, vm.GetHandleTarget(h));
        Assert.Equal((1ul, before + 1), (vm.GCObjects, vm.GCCollections));

        vm.ConfigureGC(GCOption.Work, 50);
        for (int i = 0; i < 10000; i++)
        {
            cpu.Call<ulong>("new_object");
            Assert.True(vm.GCObjects < 5000);
        }
        Assert.True(vm.GCCollections > before + 3);
        Assert.Equal(16u, cpu.GetSize(o));
        Assert.Throws<ArgumentOutOfRangeException>(() => vm.ConfigureGC((GCOption)99, 1));
    }

    [Fact]
    public void ObjectsFromTheHost()
    {
        using var vm = new SevmVm(new SevmConfig { MemoryLimit = 10000 });
        using SevmCpu cpu = vm.CreateCpu();
        ulong plain = cpu.Allocate(16), references = cpu.Allocate(20); /* an array of strings: length, then references */
        Fails(SevmStatus.InvalidArgument, "", () => cpu.AllocateObject(8, plain));
        vm.EnableGC();
        cpu.Write(references + 4, 1);
        cpu.Write(references + 8, 4);
        cpu.Write(references + 12, 8);
        ulong array = cpu.AllocateObject(20, references);
        uint h = vm.NewHandle(array);
        cpu.Write(array + 12, cpu.NewString("kept", plain));
        ulong lost = cpu.NewString("lost", plain);
        cpu.CollectGarbage();
        Assert.Equal(("kept", 0u, 2ul), (cpu.ReadString(cpu.Read<ulong>(array + 12)), cpu.GetSize(lost), vm.GCObjects));
        for (int i = 0; i < 1000; i++)
            cpu.AllocateObject(1000, plain); /* more than the limit, but nothing refers to them */
        Assert.Equal("kept", cpu.ReadString(cpu.Read<ulong>(array + 12)));
        Fails(SevmStatus.OutOfMemory, "out of memory", () => cpu.AllocateObject(20000, plain));
        Fails(SevmStatus.Trap, "invalid layout", () => cpu.AllocateObject(8, 0));
        vm.FreeHandle(h);
    }

    [Fact]
    public void GarbageCollectorWithThreads()
    {
        using SevmVm vm = NewVm(threads: true);
        vm.EnableGC();
        var results = new long[4];
        Array.Fill(results, -1);
        Thread[] threads = Enumerable.Range(0, results.Length).Select(i => new Thread(() =>
        {
            using SevmCpu cpu = vm.CreateCpu();
            results[i] = cpu.Call<long>("churn", 1000L);
        })).ToArray();
        foreach (Thread t in threads)
            t.Start();
        foreach (Thread t in threads)
            t.Join();
        Assert.All(results, r => Assert.Equal(0, r));
    }

    [Fact]
    public void MemoryLimit()
    {
        using var vm = new SevmVm(new SevmConfig { MemoryLimit = 10000 });
        using SevmCpu cpu = vm.CreateCpu();
        ulong p = cpu.Allocate(8000);
        Fails(SevmStatus.OutOfMemory, "out of memory", () => cpu.Allocate(8000));
        cpu.Free(p);
        Assert.NotEqual(0ul, cpu.Allocate(8000));
    }

    private static uint StackSize(SevmCpu cpu) => cpu.GetSize(1UL << 32); /* slot 1 */

    [Fact]
    public void StackSizeOfEachCpu()
    {
        using var standard = new SevmVm();
        using SevmCpu normal = standard.CreateCpu();
        Assert.Equal(65536u, StackSize(normal));

        using var vm = new SevmVm(new SevmConfig { StackSize = 4096 });
        using SevmCpu a = vm.CreateCpu(), b = vm.CreateCpu(), other = vm.CreateCpu(100);
        Assert.Equal((4096u, 4096u, 100u), (StackSize(a), StackSize(b), StackSize(other)));
        a.Write((1UL << 32) + 4092, 7); /* the last bytes, and not shared */
        Assert.Equal((7, 0), (a.Read<int>((1UL << 32) + 4092), b.Read<int>((1UL << 32) + 4092)));
        Fails(SevmStatus.OutOfBounds, "cannot access 4 bytes", () => a.Write((1UL << 32) + 4093, 7));
    }

    [Fact]
    public void Registers()
    {
        using SevmVm vm = NewVm();
        using SevmCpu cpu = vm.CreateCpu();
        cpu.SetRegister(3, (sbyte)-2);
        Assert.Equal((-2L, -2, (sbyte)-2, (byte)254), (cpu.GetRegister<long>(3), cpu.GetRegister<int>(3), cpu.GetRegister<sbyte>(3), cpu.GetRegister<byte>(3)));
        cpu.SetRegister(3, 1.5f);
        Assert.Equal(1.5f, cpu.GetRegister<float>(3));
        Assert.Equal(0x3FC00000uL, cpu.GetRegister<ulong>(3));
        cpu.SetRegister(3, true);
        Assert.True(cpu.GetRegister<bool>(3));
        cpu.SetRegister(3, 'x');
        Assert.Equal('x', cpu.GetRegister<char>(3));
        cpu.SetRegister(3, 7);
        Assert.Equal(SevmStatus.Trap, cpu.GetRegister<SevmStatus>(3));
        Assert.Throws<NotSupportedException>(() => cpu.GetRegister<Guid>(3));
    }

    [Fact]
    public void HostFunctions()
    {
        using SevmVm vm = NewVm();
        using SevmCpu cpu = vm.CreateCpu();
        vm.SetSyscall(0x100, 1, c =>
        {
            Assert.Equal((0x100, 1, 2), (c.NamespaceId, c.FunctionId, c.Count));
            Assert.Same(cpu, c.Cpu);
            c.Return(c.Argument<int>(0) * 100 + c.Argument<byte>(1));
        });
        Assert.Equal(-296, cpu.Call<int>("call_syscall", -3, (byte)4));
        vm.SetSyscall(0x100, 1, c => c.Return(5));
        Assert.Equal(5, cpu.Call<int>("call_syscall", 0, 0));
        vm.SetSyscall(0x100, 1, c => c.Argument<int>(2));
        Fails(SevmStatus.InvalidArgument, "argument 2 is missing", () => cpu.Call("call_syscall", 0, 0));
        vm.SetSyscall(0x100, 1, null);
        Assert.Throws<SevmException>(() => cpu.Call("call_syscall", 0, 0));

        long[] seen = [];
        vm.SetSyscall(0x100, 2, c =>
        {
            seen = new long[18];
            for (int i = 0; i < 18; i++)
                seen[i] = c.Argument<long>(i, 18);
            c.Return(seen[17]);
        });
        Assert.Equal(18, cpu.Call<long>("call_many"));
        Assert.Equal(Enumerable.Range(1, 18).Select(i => (long)i), seen);
        vm.SetSyscall(0x100, 1, c => { c.Return(12L); c.Halt(); });
        cpu.Call("call_syscall", 0, 0);
        Assert.Equal(12, cpu.ExitCode);
        Fails(SevmStatus.InvalidArgument, "reserved", () => vm.SetSyscall(0, 1, c => { }));
    }

    /// <summary>At the memory limit, there is room for the handle only after a collection.</summary>
    [Fact]
    public void HandlesCollect()
    {
        using var vm = new SevmVm(new SevmConfig { MemoryLimit = 100000 }) { ModuleResolver = File_ };
        vm.RegisterNative("host", "clock", c => c.Return(0));
        vm.LoadModule(File_("guest"));
        vm.EnableGC();
        using SevmCpu cpu = vm.CreateCpu();
        ulong o = 0;
        while (vm.GCObjects < 600) /* each with a header */
            o = cpu.Call<ulong>("new_object");
        ulong before = vm.GCCollections;
        Action fill = () => { while (true) vm.NewHandle(0); };
        Fails(SevmStatus.OutOfMemory, "", fill);
        Assert.Equal(before, vm.GCCollections);
        uint h = cpu.NewHandle(o);
        Assert.Equal(o, vm.GetHandleTarget(h));
        Assert.Equal((1ul, before + 1), (vm.GCObjects, vm.GCCollections));
        fill = () => { while (true) cpu.NewHandle(o); };
        Fails(SevmStatus.OutOfMemory, "out of memory", fill);
        Assert.Equal(1ul, vm.GCObjects);
    }

    private sealed class BadException : Exception
    {
        public override string Message => throw new InvalidOperationException();
    }

    [Fact]
    public void ExceptionsThatTheGuestCatches()
    {
        using SevmVm vm = NewVm();
        using SevmCpu cpu = vm.CreateCpu();
        string? panic = null;
        vm.PanicHandler = (c, s, m) => panic = m;
        vm.SetSyscall(0x100, 1, c =>
        {
            if (c.Argument<int>(0) == 1)
                throw new SevmGuestException("Game.BadItem", "no item \u00FC");
            c.Return(7);
        });
        Assert.Equal(7, cpu.Call<int>("catch_syscall", 0, 0));
        Assert.Equal(3, cpu.Call<int>("catch_syscall", 1, 0));
        Assert.Null(panic);
        /* What the guest caught is not the reason of a later failure. */
        SevmException e = Fails(SevmStatus.Trap, "division", () => cpu.Call("divide", 1, 0));
        Assert.Equal((null, null, null), (e.InnerException, e.UncaughtType, e.UncaughtMessage));

        e = Fails(SevmStatus.Trap, "Unhandled exception. Game.BadItem: no item \u00FC", () => cpu.Call("call_syscall", 1, 0));
        Assert.Equal(("Game.BadItem", "no item \u00FC"), (e.UncaughtType, e.UncaughtMessage));
        Assert.Equal("Unhandled exception. Game.BadItem: no item \u00FC", panic);
        Assert.Contains("at guest!call_syscall", e.GuestStackTrace);
        vm.SetSyscall(0x100, 1, _ => throw new SevmException(SevmStatus.Trap, "a trap"));
        e = Fails(SevmStatus.Trap, "a trap", () => cpu.Call("catch_syscall", 1, 0));
        Assert.Null(e.UncaughtType);

        ulong text = cpu.Allocate(8);
        cpu.WriteBytes(text, "TypeText"u8.ToArray());
        e = Fails(SevmStatus.Trap, "division by zero", () => cpu.Call("uncaught", text, 4, text + 4, 4));
        Assert.Equal(("Type", "Text"), (e.UncaughtType, e.UncaughtMessage));
        Assert.Throws<ArgumentException>(() => new SevmGuestException("", "x"));
        Assert.Equal("", new SevmGuestException("T", null!).Message);
    }

    [Fact]
    public void Errors()
    {
        using SevmVm vm = NewVm();
        using SevmCpu cpu = vm.CreateCpu();
        string panic = "";
        vm.PanicHandler = (c, s, m) => panic = $"{s} {m} {c.StackTrace}";
        SevmException e = Fails(SevmStatus.Trap, "division by zero", () => cpu.Call("divide", 1, 0));
        Assert.Contains("at guest!divide", e.GuestStackTrace);
        Assert.Null(e.InnerException);
        Assert.StartsWith("Trap integer division by zero", panic);
        Assert.Contains("at guest!divide", panic);
        Assert.Equal(2, cpu.Call<int>("divide", 6, 3)); /* the CPU is still usable */

        var thrown = new InvalidOperationException("from a handler");
        vm.SetSyscall(0x100, 1, _ => throw thrown);
        e = Fails(SevmStatus.Trap, "System.InvalidOperationException: from a handler", () => cpu.Call("call_syscall", 0, 0));
        Assert.Same(thrown, e.InnerException);
        Assert.Contains("at guest!call_syscall", e.GuestStackTrace);
        Assert.Null(Fails(SevmStatus.Trap, "division", () => cpu.Call("divide", 1, 0)).InnerException);
        vm.SetSyscall(0x100, 1, _ => throw new SevmException(SevmStatus.ReadOnlyWrite, "mine"));
        Fails(SevmStatus.ReadOnlyWrite, "mine", () => cpu.Call("call_syscall", 0, 0));
        vm.SetSyscall(0x100, 1, _ => throw new BadException());
        Fails(SevmStatus.Trap, nameof(BadException), () => cpu.Call("call_syscall", 0, 0));
        vm.SetSyscall(0x100, 1, _ => throw new SevmException(SevmStatus.Ok, "not a failure"));
        Assert.Throws<SevmException>(() => cpu.Call("call_syscall", 0, 0));

        var inPanic = new Exception("in the panic handler");
        vm.PanicHandler = (_, _, _) => throw inPanic;
        Assert.Same(inPanic, Fails(SevmStatus.Trap, "division", () => cpu.Call("divide", 1, 0)).InnerException);
        vm.PanicHandler = null;
        Assert.Null(Fails(SevmStatus.Trap, "division", () => cpu.Call("divide", 1, 0)).InnerException);
    }

    [Fact]
    public void NestedCalls()
    {
        using SevmVm vm = NewVm();
        using SevmCpu cpu = vm.CreateCpu();
        vm.SetSyscall(0x100, 3, c => c.Return(c.Cpu.CallNested<int>(c.Argument<ulong>(0), c.Argument<int>(1)) + 1));
        Assert.Equal(21, cpu.Call<int>("call_nested", 10, 0));
        SevmException e = Fails(SevmStatus.Trap, "division by zero", () => cpu.Call("call_nested", 10, 1));
        Assert.IsType<SevmException>(e.InnerException);
        ulong sum = vm.FindSymbol("sum20");
        var many = new SevmValue[20];
        Array.Fill(many, 1L);
        uint blocks = cpu.BlockCount;
        vm.SetSyscall(0x100, 1, c => c.Return(c.Cpu.CallNested<long>(sum, many)));
        Assert.Equal(6, cpu.Call<long>("call_syscall", 0, 0));
        Assert.Equal(blocks, cpu.BlockCount);
        Fails(SevmStatus.InvalidArgument, "", () => cpu.CallNested(sum));
    }

    [Fact]
    public void Coroutines()
    {
        using SevmVm vm = NewVm();
        using SevmCpu cpu = vm.CreateCpu();
        int left = 3;
        vm.SetSyscall(0x100, 4, c =>
        {
            c.Return(left);
            if (left-- > 0)
                c.Yield();
        });
        int yields = 0;
        for (SevmStatus s = cpu.CallCoroutine("coroutine"); s == SevmStatus.Yielded; s = cpu.Run())
            yields++;
        Assert.Equal(3, yields);
        Assert.Equal(6, cpu.GetRegister<long>(0));
        cpu.SetRegister(0, 5);
        cpu.SetRegister(1, 6);
        cpu.Begin(vm.FindSymbol("add"));
        Assert.Equal(SevmStatus.Ok, cpu.Step());
        Assert.Equal(SevmStatus.Halted, cpu.Run(100));
        Assert.Equal(11, cpu.GetRegister<int>(0));
        Assert.Throws<ArgumentException>(() => cpu.CallCoroutine("coroutine", new SevmValue[17]));
    }

    [Fact]
    public void Memory()
    {
        using SevmVm vm = NewVm();
        using SevmCpu cpu = vm.CreateCpu();
        ulong p = cpu.Allocate(16);
        Assert.Equal(16u, cpu.GetSize(p));
        cpu.Write(p, -2.5);
        Assert.Equal(-2.5, cpu.Read<double>(p));
        cpu.Write(p + 9, (short)-7);
        Assert.Equal(-7, cpu.Read<short>(p + 9));
        cpu.Write(p, 0x0102030405060708);
        Assert.Equal([8, 7, 6, 5, 4, 3, 2, 1], cpu.ReadBytes(p, 8));
        Fails(SevmStatus.OutOfBounds, "", () => cpu.Read<long>(p + 9));
        Fails(SevmStatus.OutOfBounds, "", () => cpu.Read<int>(0));
        Fails(SevmStatus.OutOfBounds, "", () => cpu.ReadBytes(p, int.MaxValue));
        Fails(SevmStatus.OutOfBounds, "", () => cpu.WriteBytes(p, new byte[17]));
        Fails(SevmStatus.ReadOnlyWrite, "", () => cpu.Write(vm.FindSymbol("constant"), 1));
        Assert.Equal(42, cpu.Read<int>(vm.FindSymbol("constant")));
        p = cpu.Reallocate(p, 32);
        cpu.WriteBytes(p + 20, "gr\u00fcn\0"u8.ToArray());
        Assert.Equal("gr\u00fcn", cpu.ReadCString(p + 20));
        cpu.WriteBytes(p + 28, "wxyz"u8.ToArray());
        Fails(SevmStatus.OutOfBounds, "does not end", () => cpu.ReadCString(p + 28));
        Fails(SevmStatus.OutOfBounds, "", () => cpu.ReadCString(0));
#if !SEVM_NETSTANDARD
        cpu.Write(p, [1, 2, 3]);
        Span<byte> span = stackalloc byte[3];
        cpu.Read(p, span);
        Assert.Equal([1, 2, 3], span.ToArray());
#endif
        SevmPin pin = cpu.Pin(p, 8, true);
        using (cpu.EnterBlocking())
            Marshal.WriteByte(pin.Address, 3, 10);
        Assert.Equal(8u, pin.Length);
        pin.Dispose();
        pin.Dispose();
        Assert.Equal(10, cpu.Call<int>("load_at", p + 3));
        cpu.Free(p);
        Assert.Throws<SevmException>(() => cpu.Free(p));
        Fails(SevmStatus.OutOfBounds, "", () => cpu.Reallocate(p, 8));

        Assert.Equal("gr\u00fc\u00df", cpu.ReadString(cpu.Call<ulong>("make_text")));
        Assert.Equal("text \ud83d\ude00", cpu.ReadString(cpu.NewString("text \ud83d\ude00")));
        Assert.Equal("", cpu.ReadString(cpu.NewString("")));
        Assert.Null(cpu.ReadString(0));
    }

    [Fact]
    public void MappedArrays()
    {
        byte[] shared = [1, 2, 3, 4];
        using (SevmVm vm = NewVm())
        using (SevmCpu cpu = vm.CreateCpu())
        {
            ulong first = vm.Map(shared), second = vm.Map(shared);
            GC.Collect();
            Assert.Equal(3, cpu.Call<int>("load_at", first + 2));
            cpu.Write(second, (byte)9);
            Assert.Equal(9, shared[0]);
            cpu.Free(first);
            Assert.Equal(1, SevmVm.MappedCount);
            Assert.Throws<ArgumentException>(() => vm.Map([]));
        }
        Assert.Equal(0, SevmVm.MappedCount);
    }

    [Fact]
    public void Modules()
    {
        using var vm = new SevmVm();
        Fails(SevmStatus.InvalidBinary, "", () => vm.LoadModule([]));
        Fails(SevmStatus.InvalidBinary, "", () => vm.LoadModule([1, 2, 3, 4]));
        vm.RegisterNative("host", "clock", _ => { });
        Fails(SevmStatus.UnresolvedSymbol, "helper", () => vm.LoadModule(File_("guest")));
        var thrown = new IOException("no disk");
        vm.ModuleResolver = _ => throw thrown;
        Assert.Same(thrown, Fails(SevmStatus.UnresolvedSymbol, "helper", () => vm.LoadModule(File_("guest"))).InnerException);
        vm.ModuleResolver = File_;
        SevmModule m = vm.LoadModule(File_("guest"));
        Assert.Equal("guest", m.Name);
        Assert.Equal(vm.FindSymbol("add"), m.EntryPoint);
        Assert.Equal("other", vm.LoadModuleFile(Path.Combine(AppContext.BaseDirectory, "other.sevm")).Name);
    }

    [Fact]
    public void Signatures()
    {
        /* Sets the flag, which follows the texts of the header, and appends a signature. */
        byte[] bytes = File_("helper");
        int flag = 8;
        for (int i = 0; i < 5; i++)
            flag += 4 + BitConverter.ToInt32(bytes, flag);
        bytes[flag] = 1;
        bytes = [.. bytes, 3, 0, 0, 0, .. "sig"u8];

        using var vm = new SevmVm();
        Fails(SevmStatus.InvalidSignature, "", () => vm.LoadModule(bytes));
        var thrown = new Exception("no certificate");
        vm.SetSignatureVerifier((_, _) => throw thrown);
        Assert.Same(thrown, Fails(SevmStatus.InvalidSignature, "", () => vm.LoadModule(bytes)).InnerException);
        vm.SetSignatureVerifier((_, _) => false);
        Fails(SevmStatus.InvalidSignature, "", () => vm.LoadModule(bytes));
        vm.SetSignatureVerifier((data, signature) => data.AsSpan().SequenceEqual(bytes.AsSpan(0, bytes.Length - 7)) && signature.AsSpan().SequenceEqual("sig"u8));
        SevmModule m = vm.LoadModule(bytes);
        Assert.Equal(("helper", 0uL), (m.Name, m.EntryPoint));
        using var open = new SevmVm();
        open.SetSignatureVerifier(null, allowUnverified: true);
        open.LoadModule(bytes);
    }

    [Fact]
    public void Lifetimes()
    {
        SevmVm vm = NewVm();
        SevmCpu cpu = vm.CreateCpu(1024);
        vm.Dispose();
        vm.Dispose();
        Assert.Equal(3, cpu.Call<int>("add", 1, 2)); /* the CPU keeps the VM */
        cpu.Dispose();
        cpu.Dispose();
        Assert.Throws<ObjectDisposedException>(() => cpu.Call("add", 1, 2));
        Assert.Throws<ObjectDisposedException>(() => vm.CreateCpu());
    }

    [Fact]
    public void DisposingInsideACallIsSafe()
    {
        SevmVm vm = NewVm();
        SevmCpu cpu = vm.CreateCpu();
        vm.SetSyscall(0x100, 1, c =>
        {
            cpu.Dispose();
            vm.Dispose();
            c.Return(5);
        });
        try
        {
            cpu.Call("call_syscall", 0, 0);
        }
        catch (ObjectDisposedException) { }
        Assert.Throws<ObjectDisposedException>(() => cpu.Call("add", 1, 2));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference[] Forget()
    {
        SevmVm vm = NewVm();
        SevmCpu cpu = vm.CreateCpu();
        vm.SetSyscall(0x100, 1, c => c.Return(vm.TryFindSymbol("add", out _) && cpu.BlockCount != 0)); /* a cycle */
        vm.Map(new byte[10]);
        Assert.True(cpu.Call<bool>("call_syscall", 0, 0));
        return [new WeakReference(vm), new WeakReference(cpu)];
    }

    [Fact]
    public void ForgottenObjectsAreCollected()
    {
        WeakReference[] all = Forget();
        for (int i = 0; i < 10 && (all.Any(w => w.IsAlive) || SevmVm.MappedCount != 0); i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        Assert.DoesNotContain(all, w => w.IsAlive);
        Assert.Equal(0, SevmVm.MappedCount); /* so the native VM is gone too */
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void StressOnce(int i)
    {
        SevmVm vm = NewVm(threads: i % 2 == 0);
        var captured = new byte[100];
        vm.PanicHandler = (_, _, _) => GC.Collect(0);
        vm.SetSyscall(0x100, 1, c =>
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            captured[1]++;
            if (c.Argument<int>(0) == 0)
                throw new InvalidOperationException("stress");
            c.Return(c.Argument<int>(0) + captured.Length);
        });
        vm.SetSyscall(0x100, 3, c =>
        {
            GC.Collect();
            c.Return(c.Cpu.CallNested<int>(c.Argument<ulong>(0), c.Argument<int>(1)));
        });
        ulong mapped = vm.Map(captured);
        SevmCpu cpu = vm.CreateCpu();
        GC.Collect();
        Assert.Equal(i + 101, cpu.Call<int>("call_syscall", i + 1, 0));
        Assert.Equal(2 * i, cpu.Call<int>("call_nested", i, 0));
        Assert.Throws<SevmException>(() => cpu.Call("call_syscall", 0, 0));
        Assert.Equal(2, cpu.Call<int>("load_at", mapped + 1));
        if (i % 3 == 0)
            vm.Dispose();
        if (i % 4 == 0)
            cpu.Dispose();
    }

    [Fact]
    public async Task SurvivesGarbageCollection()
    {
        using var stop = new CancellationTokenSource();
        Task collector = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                GC.Collect();
                Thread.Yield();
            }
        });
        try
        {
            Parallel.For(0, 200, new ParallelOptions { MaxDegreeOfParallelism = 4 }, StressOnce);
        }
        finally
        {
            stop.Cancel();
        }
        await collector;
        for (int i = 0; i < 10 && SevmVm.MappedCount != 0; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        Assert.Equal(0, SevmVm.MappedCount);
    }

    [Fact]
    public void Threads()
    {
        using SevmVm vm = NewVm(threads: true);
        int calls = 0;
        vm.SetSyscall(0x100, 1, c =>
        {
            Interlocked.Increment(ref calls);
            c.Return(c.Argument<int>(0));
        });
        Parallel.For(0, 4, t =>
        {
            using SevmCpu cpu = vm.CreateCpu();
            for (int i = 0; i < 500; i++)
            {
                ulong p = cpu.Allocate(8);
                Assert.Equal(t * i, cpu.Call<int>("call_syscall", t * i, 0));
                cpu.Free(p);
            }
        });
        Assert.Equal(2000, calls);
        using SevmCpu endless = vm.CreateCpu();
        using var timer = new Timer(_ => vm.RequestStop(3), null, 20, Timeout.Infinite);
        endless.Call("forever");
        Assert.Equal(3, endless.ExitCode);
    }
}
