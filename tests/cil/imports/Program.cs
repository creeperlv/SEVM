// C# calls assembly, which calls C# in a third module.
//; options: --lib-path|@BIN@/libs
//; out: from C#: 12
//; out: 63
//; out: 1038
//; out: 144
//; out: from C#: 5
//; expect: exit 0
using System;
using sevmciltcore;

public static class Program
{
    [SevmImport("triple")] private static extern long triple(long v);
    [SevmImport("library", "describe")] private static extern string Describe(int v);
    [SevmImport("library", "join")] private static extern string Join(string a, string b);
    [SevmImport("library", "square")] private static extern int Square(int v);
    [SevmImport("bridge", "twice_plus")] private static extern int TwicePlus(int v);
    [SevmImport("bridge", "base_value")] private static int baseValue;

    public static void Main()
    {
        /* The first call also runs the static constructor of the library. */
        Console.WriteLine(Join(1.ToString(), 2.ToString()));
        Console.WriteLine(triple(21));
        baseValue += 1000;
        Console.WriteLine(TwicePlus(16));
        Console.WriteLine(Square(12));
        Console.WriteLine(Describe(5));
    }
}
