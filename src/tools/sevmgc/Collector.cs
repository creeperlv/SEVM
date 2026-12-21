using sevmciltcore;

/// <summary>
/// Mark and sweep for blocks of the VM. Objects never move. See docs/Tools/SEVMGC.md.
/// This code uses only raw memory and is translated without a collector of its own. Static fields have no
/// initial values, because the module would then need a static constructor.
/// </summary>
public static class Collector
{
    /* Side table: a directory of pages, indexed by memory id. */
    private const int PageBits = 10, PageSize = 1 << PageBits, EntrySize = 16;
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
    private static ulong pages, directorySize;
    private static MemPtr marks; /* memory ids of objects that are marked, but not looked at */
    private static ulong markCapacity, markCount;

    private static ulong bytes, objects, collections; /* bytes: with Overhead */
    private static ulong threshold, minimum, growth, stackSize;
    private static bool stress;

    /* Entries of a new directory are 0, and so are those of a new page. */
    private static MemPtr Entry(ulong id) =>
        Memory.LoadMemPtr(directory + (long)(id >> PageBits) * 8) + (long)(id & (PageSize - 1)) * EntrySize;

    private static ulong IdOf(MemPtr p) => (ulong)p >> 32;
    private static MemPtr BlockOf(ulong id) => (MemPtr)(id << 32);

    /// <summary>The entry of an object, or null if the block does not belong to the collector.</summary>
    private static MemPtr Find(MemPtr p)
    {
        ulong id = IdOf(p);
        if (id >= pages * PageSize)
            return default(MemPtr);
        MemPtr e = Entry(id);
        return Memory.IsNull(Memory.LoadMemPtr(e)) ? default(MemPtr) : e;
    }

    /* ---- Allocation -------------------------------------------------------- */

    [SevmExport("gc_alloc")]
    public static MemPtr Alloc(MemPtr layout, ulong size)
    {
        if (size > 0xFFFFFFFF)
            return default(MemPtr);
        if (bytes + size + Overhead > threshold || stress)
            Collect();
        MemPtr p = TryAlloc(layout, size);
        if (!Memory.IsNull(p))
            return p;
        Collect();
        return TryAlloc(layout, size);
    }

    private static MemPtr TryAlloc(MemPtr layout, ulong size)
    {
        MemPtr p = Memory.Alloc(size);
        if (Memory.IsNull(p))
            return p;
        ulong id = IdOf(p);
        if ((id >= pages * PageSize && !AddPages(id)) || (objects >= markCapacity && !AddMarks()))
        {
            Memory.Free(p);
            return default(MemPtr);
        }
        MemPtr e = Entry(id);
        Memory.Store(e, layout);
        Memory.Store(e + SizeAt, (uint)size);
        Memory.Store(e + FlagsAt, 0u);
        bytes += size + Overhead;
        objects++;
        return p;
    }

    private static bool AddPages(ulong id)
    {
        while (id >= pages * PageSize)
        {
            if (pages == directorySize)
            {
                ulong size = directorySize == 0 ? 16 : directorySize * 2;
                MemPtr d = Memory.Realloc(directory, size * 8);
                if (Memory.IsNull(d))
                    return false;
                directory = d;
                directorySize = size;
            }
            MemPtr page = Memory.Alloc(PageSize * EntrySize);
            if (Memory.IsNull(page))
                return false;
            Memory.Store(directory + (long)pages * 8, page);
            pages++;
        }
        return true;
    }

    /* Before the object exists, so that a collection needs no memory. */
    private static bool AddMarks()
    {
        ulong capacity = markCapacity == 0 ? 1024 : markCapacity * 2;
        MemPtr m = Memory.Realloc(marks, capacity * 4);
        if (Memory.IsNull(m))
            return false;
        marks = m;
        markCapacity = capacity;
        return true;
    }

    [SevmExport("gc_realloc")]
    public static MemPtr Realloc(MemPtr p, ulong size)
    {
        MemPtr e = Find(p);
        MemPtr result = Memory.Realloc(p, size);
        if (Memory.IsNull(result) && size <= 0xFFFFFFFF)
        {
            /* The caller protects p, as for any call that may collect. */
            Collect();
            result = Memory.Realloc(p, size);
        }
        if (Memory.IsNull(result) || Memory.IsNull(e))
            return result;
        bytes = bytes - Memory.LoadUInt32(e + SizeAt) + size;
        Memory.Store(e + SizeAt, (uint)size);
        return result;
    }

    [SevmExport("gc_free")]
    public static void Free(MemPtr p)
    {
        MemPtr e = Find(p);
        Memory.Free(p); /* first, because it traps for an address inside of a block */
        if (!Memory.IsNull(e))
            Forget(e);
    }

    private static void Forget(MemPtr e)
    {
        bytes -= Memory.LoadUInt32(e + SizeAt) + Overhead;
        objects--;
        Memory.Store(e, default(MemPtr));
    }

    /* ---- Collection -------------------------------------------------------- */

    [SevmExport("gc_collect")]
    public static void Collect()
    {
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
        while (markCount > 0)
        {
            markCount--;
            ulong id = Memory.LoadUInt32(marks + (long)markCount * 4);
            MemPtr e = Entry(id), layout = Memory.LoadMemPtr(e);
            ScanFixed(BlockOf(id), layout);
            ScanElements(BlockOf(id), layout, Memory.LoadUInt32(e + SizeAt));
        }
        Sweep();

        if (minimum == 0)
            minimum = 1024 * 1024;
        threshold = bytes + bytes / 100 * (growth == 0 ? 100 : growth);
        if (threshold < minimum)
            threshold = minimum;
    }

    private static void Mark(ulong pointer)
    {
        ulong id = pointer >> 32;
        if (id >= pages * PageSize)
            return;
        MemPtr e = Entry(id), layout = Memory.LoadMemPtr(e);
        if (Memory.IsNull(layout) || Memory.LoadUInt32(e + FlagsAt) != 0)
            return;
        Memory.Store(e + FlagsAt, Marked);
        if (Memory.LoadUInt64(layout) == 0)
            return; /* no references inside */
        Memory.Store(marks + (long)markCount * 4, (uint)id);
        markCount++;
    }

    private static void ScanWords(MemPtr at, MemPtr entries, uint count)
    {
        for (uint i = 0; i < count; i++)
        {
            uint entry = Memory.LoadUInt32(entries + (long)i * 4);
            ulong word = Memory.LoadUInt64(at + (long)(entry & ~Tagged));
            if ((entry & Tagged) == 0)
                Mark(word);
            else if (word >= FirstReference)
                Mark(word << 32);
        }
    }

    private static void ScanFixed(MemPtr at, MemPtr layout) => ScanWords(at, layout + EntriesAt, Memory.LoadUInt32(layout));

    private static void ScanElements(MemPtr block, MemPtr layout, ulong size)
    {
        uint count = Memory.LoadUInt32(layout + RepeatCountAt);
        ulong stride = Memory.LoadUInt32(layout + StrideAt);
        if (count == 0 || stride == 0)
            return;
        MemPtr entries = layout + EntriesAt + (long)Memory.LoadUInt32(layout) * 4;
        for (ulong at = Memory.LoadUInt32(layout + FixedSizeAt); at + stride <= size; at += stride)
            ScanWords(block + (long)at, entries, count);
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

    private static void Sweep()
    {
        for (ulong page = 0; page < pages; page++)
        {
            MemPtr e = Memory.LoadMemPtr(directory + (long)page * 8);
            for (ulong id = page * PageSize; id < (page + 1) * PageSize; id++, e = e + EntrySize)
            {
                if (Memory.LoadUInt64(e) == 0)
                    continue;
                if (Memory.LoadUInt32(e + FlagsAt) != 0)
                    Memory.Store(e + FlagsAt, 0u);
                else
                {
                    Memory.Free(BlockOf(id));
                    Forget(e);
                }
            }
        }
    }

    /* ---- Settings ---------------------------------------------------------- */

    internal static ulong StackSize => stackSize == 0 ? 256 * 1024 : stackSize;

    /// <summary>Returns 1, or 0 for an unknown option. 0 as a value sets the default.</summary>
    [SevmExport("gc_configure")]
    public static long Configure(long option, ulong value)
    {
        switch (option)
        {
            case 1: stackSize = value != 0 && value < 64 ? 64 : value; return 1;
            case 2:
                minimum = value;
                threshold = 0; /* decided again by the next collection */
                return 1;
            case 3: growth = value; return 1;
            case 4: stress = value != 0; return 1;
        }
        return 0;
    }

    [SevmExport("gc_info")]
    public static ulong Info(long what)
    {
        switch (what)
        {
            case 1: return bytes - objects * Overhead;
            case 2: return objects;
            case 3: return collections;
        }
        return 0;
    }
}
