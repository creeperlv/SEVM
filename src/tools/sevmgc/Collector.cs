using sevmciltcore;

/// <summary>
/// Mark and sweep for blocks of the VM. Objects never move. See docs/Tools/SEVMGC.md.
/// This code uses only raw memory and is translated without a collector of its own. Static fields have no
/// initial values, because the module would then need a static constructor.
/// </summary>
public static class Collector
{
    /* Side table: a directory of pages, indexed by memory id. The directory has the address of the first
     * entry of each page. In front of that is the number of objects in the page. */
    private const int PageBits = 10, PageSize = 1 << PageBits, EntrySize = 16, PageHeader = 16;
    private const int SizeAt = 8, FlagsAt = 12;
    private const uint Marked = 1;

    /* Layout: counts, sizes, then the entries. */
    private const int RepeatCountAt = 4, FixedSizeAt = 8, StrideAt = 12, EntriesAt = 16;
    private const uint Tagged = 0x80000000;
    private const ulong FirstReference = 0xFFFC000000000000;

    /* What the VM itself needs for a block, roughly. Without it, many tiny objects would look free. */
    private const ulong Overhead = 64;

    [SevmExport("gc_abi_1")] public static int Abi;

    private static MemPtr directory;
    private static ulong directorySize; /* in pages */
    private static ulong limit; /* the first memory id without an entry */
    private static MemPtr marks; /* memory ids of objects that are marked, but not looked at. Has space for all ids */
    private static ulong markCount;

    private static ulong bytes, collections; /* bytes: with Overhead */
    private static ulong threshold, minimum, growth, stackSize;
    private static bool stress;

    private static MemPtr PageOf(ulong id) => Memory.LoadMemPtr(directory + (long)(id >> PageBits) * 8);
    private static MemPtr EntryOf(ulong id) => PageOf(id) + (long)(id & (PageSize - 1)) * EntrySize;
    private static ulong IdOf(MemPtr p) => (ulong)p >> 32;

    /// <summary>The entry of an object, or null if the block does not belong to the collector.</summary>
    private static MemPtr Find(MemPtr p)
    {
        ulong id = IdOf(p);
        if (id >= limit)
            return default(MemPtr);
        MemPtr e = EntryOf(id);
        return Memory.LoadUInt64(e) == 0 ? default(MemPtr) : e;
    }

    /* ---- Allocation -------------------------------------------------------- */

    /* The usual way has no calls, because it is what most programs wait for. */
    [SevmExport("gc_alloc")]
    public static MemPtr Alloc(MemPtr layout, ulong size)
    {
        if (Native.Exists())
            return Native.Alloc(layout, size);
        if (size > 0xFFFFFFFF)
            return default(MemPtr);
        ulong used = bytes + size + Overhead;
        if (used > threshold)
        {
            Collect();
            used = bytes + size + Overhead;
        }
        MemPtr p = Memory.Alloc(size);
        ulong id = (ulong)p >> 32;
        if (id == 0 || id >= limit)
        {
            if (id != 0 && !AddPages(id))
            {
                Memory.Free(p);
                id = 0;
            }
            if (id == 0)
            {
                Collect();
                p = Memory.Alloc(size);
                if (Memory.IsNull(p))
                    return p;
                id = (ulong)p >> 32;
                if (id >= limit && !AddPages(id))
                {
                    Memory.Free(p);
                    return default(MemPtr);
                }
                used = bytes + size + Overhead;
            }
        }
        MemPtr page = Memory.LoadMemPtr(directory + (long)(id >> PageBits) * 8), count = page - PageHeader;
        MemPtr e = page + (long)(id & (PageSize - 1)) * EntrySize;
        Memory.Store(e, layout);
        Memory.Store(e + SizeAt, size); /* and no flags */
        Memory.Store(count, Memory.LoadUInt64(count) + 1);
        bytes = used;
        return p;
    }

    /// <summary>Makes the table large enough, and the mark stack, so that a collection needs no memory.</summary>
    private static bool AddPages(ulong id)
    {
        while (id >= limit)
        {
            ulong pages = limit >> PageBits;
            if (pages == directorySize)
            {
                ulong size = directorySize == 0 ? 4 : directorySize * 2;
                MemPtr m = Memory.Realloc(marks, size * PageSize * 4);
                if (Memory.IsNull(m))
                    return false;
                marks = m;
                MemPtr d = Memory.Realloc(directory, size * 8);
                if (Memory.IsNull(d))
                    return false;
                directory = d;
                directorySize = size;
            }
            MemPtr page = Memory.Alloc(PageHeader + PageSize * EntrySize);
            if (Memory.IsNull(page))
                return false;
            Memory.Store(directory + (long)pages * 8, page + PageHeader);
            limit += PageSize;
        }
        return true;
    }

    [SevmExport("gc_realloc")]
    public static MemPtr Realloc(MemPtr p, ulong size)
    {
        if (Native.Exists())
            return Native.Realloc(p, size);
        MemPtr result = Memory.Realloc(p, size);
        if (Memory.IsNull(result) && size <= 0xFFFFFFFF)
        {
            /* The caller protects p, as for any call that may collect. */
            Collect();
            result = Memory.Realloc(p, size);
        }
        MemPtr e = Find(p);
        if (Memory.IsNull(result) || Memory.IsNull(e))
            return result;
        bytes = bytes - Memory.LoadUInt32(e + SizeAt) + size;
        Memory.Store(e + SizeAt, (uint)size);
        return result;
    }

    [SevmExport("gc_free")]
    public static void Free(MemPtr p)
    {
        if (Native.Exists())
        {
            Native.Free(p);
            return;
        }
        MemPtr e = Find(p);
        Memory.Free(p); /* first, because it traps for an address inside of a block */
        if (Memory.IsNull(e))
            return;
        bytes -= Memory.LoadUInt32(e + SizeAt) + Overhead;
        Memory.Store(e, 0UL);
        MemPtr count = PageOf(IdOf(p)) - PageHeader;
        Memory.Store(count, Memory.LoadUInt64(count) - 1);
    }

    /* ---- Collection -------------------------------------------------------- */

    [SevmExport("gc_collect")]
    public static void Collect()
    {
        if (Native.Exists())
        {
            Native.Collect();
            return;
        }
        collections++;
        for (ulong i = 0; i < Roots.StackCount; i++)
            ScanStack(Memory.LoadMemPtr(Roots.Stacks + (long)i * 8));
        for (ulong i = 0; i < Roots.StaticCount; i++)
        {
            MemPtr root = Roots.Statics + (long)i * 16;
            ScanFixed(Memory.LoadMemPtr(root), Memory.LoadMemPtr(root + 8));
        }
        for (ulong i = 0; i < Roots.HandleCount; i++)
            Mark(Memory.LoadUInt64(Roots.Handles + (long)i * 8));
        Trace();
        Sweep();

        if (minimum == 0)
            minimum = 1024 * 1024;
        threshold = bytes + bytes / 100 * (growth == 0 ? 100 : growth);
        if (threshold < minimum)
            threshold = minimum;
        if (stress)
            threshold = 0;
    }

    /* Marks an object that a root refers to. */
    private static void Mark(ulong pointer)
    {
        ulong id = pointer >> 32;
        if (id >= limit)
            return;
        MemPtr e = EntryOf(id);
        if (Memory.LoadUInt64(e) == 0 || Memory.LoadUInt32(e + FlagsAt) != 0)
            return;
        Memory.Store(e + FlagsAt, Marked);
        Memory.Store(marks + (long)markCount * 4, (uint)id);
        markCount++;
    }

    private static void ScanFixed(MemPtr at, MemPtr layout)
    {
        uint count = Memory.LoadUInt32(layout);
        for (uint i = 0; i < count; i++)
        {
            uint entry = Memory.LoadUInt32(layout + EntriesAt + (long)i * 4);
            ulong word = Memory.LoadUInt64(at + (long)(entry & ~Tagged));
            if ((entry & Tagged) == 0)
                Mark(word);
            else if (word >= FirstReference)
                Mark(word << 32);
        }
    }

    private static void ScanStack(MemPtr stack)
    {
        ulong top = Memory.LoadUInt64(stack);
        for (MemPtr frame = stack + 8; (ulong)frame < top;)
        {
            MemPtr layout = Memory.LoadMemPtr(frame);
            ScanFixed(frame, layout);
            frame = frame + (long)Memory.LoadUInt32(layout + FixedSizeAt);
        }
    }

    /// <summary>
    /// Marks everything that marked objects refer to. One loop without calls, with a pointer to the next
    /// free place of the mark stack, because this runs once for every reference in the heap.
    /// </summary>
    private static void Trace()
    {
        MemPtr pages = directory, next = marks + (long)markCount * 4;
        ulong ids = limit, empty = (ulong)marks;
        while ((ulong)next != empty)
        {
            next = next - 4;
            ulong id = Memory.LoadUInt32(next);
            MemPtr e = Memory.LoadMemPtr(pages + (long)(id >> PageBits) * 8) + (long)(id & (PageSize - 1)) * EntrySize;
            MemPtr layout = Memory.LoadMemPtr(e), entry = layout + EntriesAt;
            ulong at = id << 32, counts = Memory.LoadUInt64(layout), end = 0, stride = 0;
            uint left = (uint)counts, repeat = (uint)(counts >> 32);
            MemPtr elements = entry;
            if (repeat != 0)
            {
                elements = entry + (long)left * 4;
                stride = Memory.LoadUInt32(layout + StrideAt);
                end = at + Memory.LoadUInt32(e + SizeAt);
                if (stride == 0)
                    repeat = 0;
            }
            bool first = true;
            for (;;)
            {
                for (; left != 0; left--)
                {
                    uint offset = Memory.LoadUInt32(entry);
                    entry = entry + 4;
                    ulong word;
                    if (offset < Tagged)
                        word = Memory.LoadUInt64((MemPtr)(at + offset)) >> 32;
                    else
                    {
                        word = Memory.LoadUInt64((MemPtr)(at + (offset & ~Tagged)));
                        if (word < FirstReference)
                            continue;
                        word = (uint)word;
                    }
                    if (word - 1 >= ids - 1) /* also for 0 */
                        continue;
                    MemPtr found = Memory.LoadMemPtr(pages + (long)(word >> PageBits) * 8) + (long)(word & (PageSize - 1)) * EntrySize;
                    ulong its = Memory.LoadUInt64(found);
                    if (its == 0)
                        continue;
                    MemPtr flags = found + FlagsAt;
                    if (Memory.LoadUInt32(flags) != 0)
                        continue;
                    Memory.Store(flags, Marked);
                    if (Memory.LoadUInt64((MemPtr)its) == 0)
                        continue; /* no references inside */
                    Memory.Store(next, (uint)word);
                    next = next + 4;
                }
                if (repeat == 0)
                    break;
                at += first ? Memory.LoadUInt32(layout + FixedSizeAt) : stride;
                first = false;
                if (at + stride > end)
                    break;
                left = repeat;
                entry = elements;
            }
        }
        markCount = 0;
    }

    private static void Sweep()
    {
        for (ulong start = 0; start < limit; start += PageSize)
        {
            MemPtr page = PageOf(start), count = page - PageHeader;
            ulong left = Memory.LoadUInt64(count), kept = left;
            /* Until all objects of the page were seen. */
            for (MemPtr e = page; left != 0; e = e + EntrySize)
            {
                if (Memory.LoadUInt64(e) == 0)
                    continue;
                left--;
                ulong size = Memory.LoadUInt64(e + SizeAt);
                if (size > 0xFFFFFFFF)
                    Memory.Store(e + FlagsAt, 0u);
                else
                {
                    Memory.Free((MemPtr)(start + ((ulong)e - (ulong)page) / EntrySize << 32));
                    Memory.Store(e, 0UL);
                    bytes -= size + Overhead;
                    kept--;
                }
            }
            Memory.Store(count, kept);
        }
    }

    /* ---- Settings ---------------------------------------------------------- */

    internal static ulong StackSize => stackSize == 0 ? 256 * 1024 : stackSize;

    /// <summary>Returns 1, or 0 for an unknown option. 0 as a value sets the default.</summary>
    [SevmExport("gc_configure")]
    public static long Configure(long option, ulong value)
    {
        if (Native.Exists())
            return Native.Configure(option, value);
        switch (option)
        {
            case 1: stackSize = value != 0 && value < 64 ? 64 : value; return 1;
            case 2:
                minimum = value;
                threshold = 0; /* the next allocation collects and decides again */
                return 1;
            case 3: growth = value; return 1;
            case 4: stress = value != 0; threshold = 0; return 1;
        }
        return 0;
    }

    private static ulong Objects()
    {
        ulong sum = 0;
        for (ulong id = 0; id < limit; id += PageSize)
            sum += Memory.LoadUInt64(PageOf(id) - PageHeader);
        return sum;
    }

    [SevmExport("gc_info")]
    public static ulong Info(long what)
    {
        if (Native.Exists())
            return Native.Info(what);
        switch (what)
        {
            case 1: return bytes - Objects() * Overhead;
            case 2: return Objects();
            case 3: return collections;
        }
        return 0;
    }
}
