using System;
using System.Runtime.CompilerServices;
using sevmciltcore;

/* Exports and syscalls for test_hosted.c. There is no entry point. */
public class Base
{
    public byte A;
    public int B;
    public virtual int First() => 1;
    public virtual int Second() => 2;
}

public class Derived : Base
{
    public short C;
    public long D;
    public override int Second() => 20;
    public virtual int Third() => 30;
}

public struct Inner { public byte X; public double Y; }
public struct Outer { public byte P; public Inner Q; public short R; }
public class WithStruct { public byte First; public Outer S; public byte Last; }

public static class Hosted
{
    private static readonly int[] started = { 7, 8, 9 };
    [SevmExport("counter")] public static int Counter = 5;
    [SevmExport, SevmReadOnly] public static readonly long Limit = 1L << 40;
    [SevmReadOnly] private static readonly string name = "read-only";
    [SevmReadOnly] private static readonly double half = 0.5;
    [SevmReadOnly] private static readonly sbyte minus = -3;

    [SevmExport("add")] public static int Add(int a, int b) => a + b;
    [SevmExport] public static float Mangled(float x, string s) => x * s.Length;
    [SevmExport("constants")] public static int Constants() => name.Length * 100 + (int)(half * 10) + minus;
    [SevmExport("increment")] public static int Increment() => Counter += started[0];
    [SevmExport("text")] public static string Text() => "host " + Counter.ToString();
    [SevmExport("small")] public static sbyte Small(sbyte a, byte b) => (sbyte)(a + b);
    [SevmExport("outer")] public static Outer MakeOuter(Outer o, int add) { o.R += (short)add; o.Q.Y *= 2; return o; }

    [SevmExport("seventeen")]
    public static long Seventeen(int a, int b, int c, int d, int e, int f, int g, int h, int i, int j, int k, int l, int m, int n, int o, sbyte p, double q) =>
        a + b + c + d + e + f + g + h + i + j + k + l + m + n + o * 100 + p * 1000 + (long)(q * 10000);

    /* ---- SevmCore, which needs nothing from the host ---- */

    [SevmExport("core")]
    public static int Core()
    {
        if (int.Parse("-42") != -42 || long.TryParse("x", out _) || (3000000000).ToString() != "3000000000")
            return 1;
        if ("a,b".IndexOf(',') != 1 || "Hello".Substring(1, 3) + 'x' != "ellx" || string.IsNullOrEmpty("a"))
            return 2;
        if (Math.Abs(-5) != 5 || Math.Max(2.5, 1.5) != 2.5 || Math.Sqrt(81) != 9)
            return 3;
        return BitConverter.DoubleToInt64Bits(1.0) == 0x3FF0000000000000 ? 0 : 4;
    }

    /// <summary>The library throws, and nothing here catches it, or this does.</summary>
    [SevmExport("parse")]
    public static int Parse(string s, bool safe)
    {
        if (!safe)
            return int.Parse(s);
        try { return int.Parse(s); }
        catch (FormatException) { return -1; }
    }

    [SevmExport("element")] public static int Element(int i) => started[i];

    /* ---- Layout ---- */

    [SevmExport("layout")]
    public static int Layout()
    {
        var d = new Derived { A = 0x11, B = 0x22222222, C = 0x3333, D = 0x4444444444444444 };
        MemPtr p = Memory.AddressOf(d);
        if (Memory.LoadByte(p + 8) != 0x11 || Memory.LoadInt32(p + 12) != 0x22222222 || Memory.LoadInt16(p + 16) != 0x3333
            || Memory.LoadInt64(p + 24) != 0x4444444444444444)
            return 1;
        if ((ulong)Memory.LoadMemPtr(p) == 0 || Memory.LoadUInt64(p) == Memory.LoadUInt64(Memory.AddressOf(new Base())))
            return 2;

        var w = new WithStruct { First = 1, Last = 2 };
        w.S.P = 3;
        w.S.Q.X = 4;
        w.S.Q.Y = 1.0;
        w.S.R = 5;
        p = Memory.AddressOf(w); /* Outer: P 0, Q.X 8, Q.Y 16, R 24, size 32 */
        if (Memory.LoadByte(p + 8) != 1 || Memory.LoadByte(p + 16) != 3 || Memory.LoadByte(p + 24) != 4
            || Memory.LoadUInt64(p + 32) != 0x3FF0000000000000 || Memory.LoadInt16(p + 40) != 5 || Memory.LoadByte(p + 48) != 2)
            return 3;

        ushort[] a = { 0x1234, 0x5678 };
        p = Memory.AddressOf(a);
        if (Memory.LoadUInt32(p) != 2 || Memory.LoadUInt16(p + 4) != 0x1234 || Memory.LoadUInt16(Memory.DataOf(a) + 2) != 0x5678)
            return 4;

        string s = "h\u00E9";
        p = Memory.AddressOf(s);
        if (Memory.LoadUInt32(p) != 3 || Memory.LoadByte(p + 4) != 'h' || Memory.LoadByte(p + 5) != 0xC3 || Memory.LoadByte(p + 7) != 0)
            return 5;
        if ((ulong)Memory.AddressOf("same") != (ulong)Memory.AddressOf("sa" + "me"))
            return 6;
        Outer[] outers = new Outer[2];
        outers[1].R = 77;
        if (Memory.LoadInt16(Memory.DataOf(outers) + 32 + 24) != 77)
            return 7;
        Base b = d;
        return b.First() * 100 + b.Second() * 10 + d.Third() == 330 ? 0 : 8;
    }

    /* ---- The frame is released on every way out ---- */

    private static void Touch(ref int v) => v++;
    private static Outer Copy(Outer o) => o;

    [SevmExport("leak_address")]
    public static int LeakAddress(int way)
    {
        int v = way;
        Touch(ref v);
        if (way == 0)
            return v;
        for (int i = 0; i < 10; i++)
        {
            Touch(ref v);
            if (way == 1 && i == 5)
                return v;
        }
        return v + 100;
    }

    [SevmExport("leak_struct")]
    public static int LeakStruct(int way)
    {
        Outer o = default;
        o.R = (short)way;
        Outer[] none = null;
        o = Copy(Copy(Copy(o)));
        if (none != null)
            return none.Length;
        return o.R + new Outer { R = 1 }.R;
    }

    [SevmExport("leak_arguments")]
    public static int LeakArguments(int way) =>
        (int)Seventeen(way, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0)
        + (int)Sum17(way, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);

    [SevmExport("leak_free")]
    public static int LeakFree(int way)
    {
        var o = new WithStruct();
        int[] a = new int[way + 1];
        string s = way.ToString() + "x";
        MemPtr p = Memory.Realloc(Memory.Alloc(10), 1000);
        int result = s.Length + a.Length;
        Memory.Free(p);
        Memory.Free(o);
        Memory.Free(a);
        Memory.Free(s);
        Memory.Free(null);
        Memory.Free(Memory.AddressOf(null));
        return result - 2; /* way.ToString() is still there: one block */
    }

    /* ---- Syscalls of this host ---- */

    [SevmSyscall(0x100, 1)]
    public static extern long Sum17(int a0, int a1, int a2, int a3, int a4, int a5, int a6, int a7, int a8, int a9, int a10, int a11,
        int a12, int a13, int a14, int a15, int a16);

    [SevmSyscall(0x100, 2)]
    private static extern double Sum30(sbyte a0, byte a1, short a2, ushort a3, int a4, uint a5, long a6, ulong a7, float a8, double a9,
        sbyte b0, byte b1, short b2, ushort b3, int b4, uint b5, long b6, ulong b7, float b8, double b9,
        sbyte c0, byte c1, short c2, ushort c3, int c4, uint c5, long c6, ulong c7, float c8, double c9);

    [SevmSyscall(0x100, 3)] private static extern int Fill(int[] array, ref long value, out string text);
    [SevmSyscall(0x100, 4)] private static extern sbyte Nothing();
    [SevmSyscall(0x100, 5)] private static extern void Void(bool flag, char c, object o);

    /* ---- For several CPUs ---- */

    [SevmSyscall(0x100, 6)] private static extern void Yield();

    [SevmExport("yielding")]
    public static string Yielding(int x)
    {
        string s = "y" + x.ToString();
        int[] a = { x };
        Yield();
        string t = s + a[0].ToString();
        Yield();
        return t + s;
    }

    [SevmExport("broken")]
    public static int Broken(int x)
    {
        string s = x.ToString() + "!";
        return Element(100 + s.Length) + s.Length;
    }

    [SevmSyscallExists(0x100, 5)] private static extern bool HasVoid();
    [SevmSyscallExists(0x100, 99)] private static extern bool HasOther();

    [SevmSyscallExists] private static extern bool Has(ulong ns, ulong fn);
    [SevmSyscall] private static extern sbyte Nothing(int ns, ushort fn);
    [SevmSyscall] private static extern int Fill(int ns, int fn, int[] array, ref long value, out string text);

    private class Link { public Link Next; public long[] Data; }

    /// <summary>Uses all memory, in arrays of `size` numbers.</summary>
    [SevmExport("exhaust")]
    public static int Exhaust(int size)
    {
        Link all = null;
        try
        {
            while (true)
                all = new Link { Next = all, Data = size == 0 ? null : new long[size] };
        }
        catch (System.OutOfMemoryException)
        {
            return all.Data.Length;
        }
    }

    /* ---- Exceptions of the host, and what the host learns ---- */

    [SevmSyscall(0x100, 7)] private static extern void GiveItem(int id);

    /// <summary>1 if the exception is as it should be; `way` selects who catches it.</summary>
    [SevmExport("give")]
    public static int Give(int id, int way)
    {
        try
        {
            GiveItem(id);
            return 0;
        }
        catch (HostException e) when (way == 1)
        {
            string trace = e.StackTrace;
            return e.TypeName == "Game.BadItem" && e.Message == "no item 3" && e.GetType().Name == "HostException"
                && e.ToString() == "Game.BadItem: no item 3\n" + trace && trace.IndexOf("   at ") == 0 ? 1 : -1;
        }
        catch (ArgumentException)
        {
            return -2; /* the name does not make it one */
        }
        catch (Exception e) when (way == 2)
        {
            return e is HostException ? 2 : -3;
        }
    }

    private class LostException : Exception { public override string Message => "own text"; }

    [SevmExport("lost")] public static void Lost() => throw new LostException();

    /* ---- [MethodImpl] ---- */

    [MethodImpl(MethodImplOptions.NoInlining)] private static int Kept(int x) => x + 1;
    private static int Merged(int x) => x + 2;
    [SevmExport("not_inlined")] public static int NotInlined(int x) => Kept(x) * Merged(x);

    [SevmExport("exists")]
    public static int Exists()
    {
        int[] array = new int[3];
        long value = 1;
        int number = 3;
        /* Numbers above 16 bits are not cut off. */
        bool ok = Has(0x100, 5) && !Has(0x100, 99) && !Has(0x10100, 5) && Nothing(0x100, 4) == Nothing()
            && Fill(0x100, number, array, ref value, out string text) == -22 && array[2] == 102 && value == 2 && text == null;
        return ok ? (HasVoid() ? 1 : 0) + (HasOther() ? 2 : 0) : -1;
    }

    [SevmExport("syscalls")]
    public static int Syscalls(int v)
    {
        if (Sum17(v, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, (int)Sum17(1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1), 17) != v + 119 + 17 + 17)
            return 1;
        sbyte minus2 = (sbyte)-v;
        if (Sum30(-1, 200, -3, 60000, -5, 4000000000, -7, 8, 0.5f, 0.25, -1, 2, -3, 4, -5, 6, -7, 8, 1.5f, -0.25,
                minus2, 2, -3, 4, -5, 6, -7, 8, 2.5f, 0.5) != 4000060000.0 + 200 + 8 + 20 + 20 - 48 + 1 - v + 5)
            return 2;
        int[] array = new int[3];
        long value = 1L << 35;
        int result = Fill(array, ref value, out string text);
        if (result != -22 || array[2] != 102 || value != (1L << 35) + 1 || text != null)
            return 3;
        Void(true, '\u1234', null);
        return Nothing() == -1 ? 0 : 4;
    }
}
