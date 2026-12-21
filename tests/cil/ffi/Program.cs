// Native functions, with both attributes.
//; options: --allow-ffi
//; out: ok
//; expect: exit 0
using System;
using System.Runtime.InteropServices;
using sevmciltcore;

public static class Program
{
    private const string Library = "urt_testlib";

    [SevmDllImport(Library)] private static extern void count();
    [DllImport(Library)] private static extern int get_count();
    [SevmDllImport(Library, EntryPoint = "text_length")] private static extern int Length(string s);
    [DllImport(Library, EntryPoint = "reverse")] private static extern void Reverse(byte[] text, int n);
    [SevmDllImport(Library)] private static extern long sum14(long a, int b, sbyte c, ushort d, long e, long f, long g,
        long h, long i, long j, long k, long l, long m, sbyte n);
    [SevmDllImport(Library)] private static extern double sum15(double a, float b, double c, double d, double e, double f, double g, double h,
        double i, double j, double k, double l, double m, double n, float o);
    [SevmDllImport(Library)] private static extern double sum30(int a0, double b0, int a1, double b1, int a2, double b2, int a3, double b3,
        int a4, double b4, int a5, double b5, int a6, double b6, int a7, double b7, int a8, double b8, int a9, double b9,
        int a10, double b10, int a11, double b11, int a12, double b12, int a13, double b13, int a14, double b14);
    [SevmDllImport(Library)] private static extern void split(double value, ref long whole, out double rest);
    [SevmDllImport(Library)] private static extern ulong new_numbers(int n);
    [SevmDllImport(Library)] private static extern void delete_numbers(ulong p);

    [SevmDllImport(Library, EntryPoint = "sort_numbers")] private static extern void Sort(int[] numbers, int n, ulong compare);

    private static int failures, comparisons;
    private static long during;

    /* Native code calls this, while it uses an array that nothing in C# refers to any more. */
    [SevmExport("compare")]
    public static int Compare(ulong a, ulong b)
    {
        string garbage = comparisons.ToString() + "x";
        comparisons += garbage.Length > 0 ? 1 : 0;
        during = GC.GetTotalMemory(true);
        MemPtr x = Ffi.Map(a, 4), y = Ffi.Map(b, 4);
        int result = Memory.LoadInt32(x) - Memory.LoadInt32(y);
        Ffi.Unmap(x);
        Ffi.Unmap(y);
        return result;
    }

    private static void Callbacks()
    {
        ulong compare = Ffi.CreateClosure(Memory.FunctionAddress("compare"), 3 /* int32 */, Memory.DataOf("\u0008\u0008"));
        int[] numbers = { 5, 3, 9, 1 };
        Sort(numbers, numbers.Length, compare);
        Check(numbers[0] == 1 && numbers[1] == 3 && numbers[2] == 5 && numbers[3] == 9 && comparisons > 2, "callback");
        long before = GC.GetTotalMemory(true);
        Sort(new int[1000], 4, compare);
        Check(GC.CollectionCount(0) == 0 || during >= before + 4004, "argument during a callback");
    }

    private static void Check(bool ok, string what)
    {
        if (ok)
            return;
        failures++;
        Console.WriteLine("failed: " + what);
    }

    public static void Main()
    {
        count();
        count();
        Check(get_count() == 2, "count");
        Check(Length("twelve bytes") == 12, "string");
        Check(Length(null) == -1, "null");
        byte[] text = { 1, 2, 3, 4, 5 };
        Reverse(text, text.Length);
        Check(text[0] == 5 && text[4] == 1 && text.Length == 5, "array");
        Check(sum14(1, -2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, -14) == 1 - 4 + 9 + 16 + 25 + 36 + 49 + 64 + 81 + 100 + 121 + 144 + 169 - 196, "14");
        Check(sum15(1, 1.5f, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 0.5f) == 105 + 1 + 7.5, "15");
        Check(sum30(1, 1, -1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 0.5) == 465 - 6 - 15, "30");
        long whole = 100;
        split(7.25, ref whole, out double rest);
        Check(whole == 107 && rest == 0.25, "ref and out");
        ulong numbers = new_numbers(5);
        MemPtr mapped = Ffi.Map(numbers, 20);
        Check(Memory.LoadInt32(mapped + 16) == 16, "map");
        Ffi.Unmap(mapped);
        delete_numbers(numbers);
        Callbacks();
        Check(get_count() == 2, "again");

        /* Handles are numbers in sequence. If a call bound its function again, it would use one. */
        ulong library = Ffi.LoadLib(Memory.DataOf(Library));
        MemPtr name = Memory.DataOf("get_count");
        ulong before = Ffi.BindFn(library, name, 3 /* int32 */, Memory.DataOf(""));
        for (int i = 0; i < 3; i++)
            Check(get_count() == 2, "repeated");
        Check(before != 0 && Ffi.BindFn(library, name, 3, Memory.DataOf("")) == before + 1, "bound once");
        Console.WriteLine(failures == 0 ? "ok" : "not ok");
    }
}

internal static class Ffi
{
    [SevmSyscall(0x10, 1)] public static extern ulong LoadLib(MemPtr path);
    [SevmSyscall(0x10, 2)] public static extern ulong BindFn(ulong library, MemPtr name, int result, MemPtr parameters);
    [SevmSyscall(0x10, 4)] public static extern ulong CreateClosure(MemPtr function, int result, MemPtr parameters);
    [SevmSyscall(0x10, 6)] public static extern MemPtr Map(ulong address, uint length);
    [SevmSyscall(0x10, 7)] public static extern void Unmap(MemPtr p);
}
