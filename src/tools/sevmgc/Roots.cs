using sevmciltcore;

/// <summary>Where the collector starts: shadow stacks, static data, and handles of the host.</summary>
public static class Roots
{
    [SevmSyscall(0x0001, 0x02)] private static extern long Panic(MemPtr text, long length);

    internal static MemPtr Stacks, Statics, Handles;
    internal static ulong StackCount, StaticCount, HandleCount; /* HandleCount: with free ones */
    private static ulong stackCapacity, staticCapacity, handleCapacity;
    private static ulong freeHandle; /* number of the first one, 0 if there is none */

    /* Each CPU has its own memory at this address. */
    private static MemPtr Cell => (MemPtr)(1UL << 32);

    private static void OutOfMemory()
    {
        string message = "sevmgc: out of memory";
        Panic(Memory.DataOf(message), message.Length);
    }

    private static MemPtr Grow(MemPtr list, ref ulong capacity, int size)
    {
        ulong more = capacity == 0 ? 8 : capacity * 2;
        MemPtr p = Memory.Realloc(list, more * (ulong)size);
        if (Memory.IsNull(p))
            OutOfMemory();
        capacity = more;
        return p;
    }

    [SevmExport("gc_attach")]
    public static void Attach()
    {
        if (Native.Exists())
        {
            Native.Attach();
            return;
        }
        if (!Memory.IsNull(Memory.LoadMemPtr(Cell)))
            return;
        if (StackCount == stackCapacity)
            Stacks = Grow(Stacks, ref stackCapacity, 8);
        MemPtr stack = Memory.Alloc(Collector.StackSize);
        /* No collection here: the arguments of the function that calls this are not protected yet. */
        if (Memory.IsNull(stack))
            OutOfMemory();
        Memory.Store(stack, stack + 8);
        Memory.Store(Stacks + (long)StackCount * 8, stack);
        StackCount++;
        Memory.Store(Cell, stack);
    }

    [SevmExport("gc_detach")]
    public static void Detach()
    {
        if (Native.Exists())
        {
            Native.Detach();
            return;
        }
        MemPtr stack = Memory.LoadMemPtr(Cell);
        if (Memory.IsNull(stack))
            return;
        for (ulong i = 0; i < StackCount; i++)
        {
            if (Memory.LoadUInt64(Stacks + (long)i * 8) != (ulong)stack)
                continue;
            StackCount--;
            Memory.Store(Stacks + (long)i * 8, Memory.LoadMemPtr(Stacks + (long)StackCount * 8));
            break;
        }
        Memory.Free(stack);
        Memory.Store(Cell, default(MemPtr));
    }

    [SevmExport("gc_reset")]
    public static void Reset()
    {
        if (Native.Exists())
        {
            Native.Reset();
            return;
        }
        MemPtr stack = Memory.LoadMemPtr(Cell);
        if (!Memory.IsNull(stack))
            Memory.Store(stack, stack + 8);
    }

    [SevmExport("gc_add_roots")]
    public static void AddRoots(MemPtr address, MemPtr layout)
    {
        if (Native.Exists())
        {
            Native.AddRoots(address, layout);
            return;
        }
        if (StaticCount == staticCapacity)
            Statics = Grow(Statics, ref staticCapacity, 16);
        MemPtr at = Statics + (long)StaticCount * 16;
        Memory.Store(at, address);
        Memory.Store(at + 8, layout);
        StaticCount++;
    }

    /* A free handle holds the number of the next free one. The collector ignores it, because its memory id is 0. */

    [SevmExport("gc_handle_new")]
    public static ulong NewHandle(MemPtr p)
    {
        if (Native.Exists())
            return Native.NewHandle(p);
        ulong handle = freeHandle;
        if (handle != 0)
            freeHandle = Memory.LoadUInt64(Handles + (long)(handle - 1) * 8);
        else
        {
            if (HandleCount == handleCapacity)
                Handles = Grow(Handles, ref handleCapacity, 8);
            handle = ++HandleCount;
        }
        Memory.Store(Handles + (long)(handle - 1) * 8, p);
        return handle;
    }

    [SevmExport("gc_handle_get")]
    public static MemPtr GetHandle(ulong handle) =>
        Native.Exists() ? Native.GetHandle(handle) : Memory.LoadMemPtr(Handles + (long)(handle - 1) * 8);

    [SevmExport("gc_handle_free")]
    public static void FreeHandle(ulong handle)
    {
        if (Native.Exists())
        {
            Native.FreeHandle(handle);
            return;
        }
        Memory.Store(Handles + (long)(handle - 1) * 8, freeHandle);
        freeHandle = handle;
    }
}
