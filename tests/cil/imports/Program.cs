// C# calls assembly, which calls C# in a third module.
//; options: --lib-path|@BIN@/libs
//; out: from C#: 12
//; out: 63
//; out: 1038
//; out: 144
//; out: from C#: 5
//; out: 0
//; out: An exception of another module
//; out: returned 0
//; out: caught library 2
//; out: foreign: An exception of another module
//; out: 2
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

    [SevmImport("library", "fail")] private static extern int Fail(int v);
    [SevmImport("library", "attempt")] private static extern string Attempt(ulong function, int v);

    /* The types of the library are not the ones of this module, but the exception goes through it. */
    private static int passed;
    private static int Pass(int v)
    {
        if (v == 3)
            throw new InvalidOperationException();
        try { return Fail(v); }
        catch (InvalidOperationException) { return -1; }
        catch (Exception) { throw; }
        finally { passed++; }
    }

    private static unsafe void Exceptions()
    {
        try
        {
            Console.WriteLine(Fail(0));
            Console.WriteLine(Fail(1));
        }
        catch (Exception e)
        {
            Console.WriteLine(e.Message);
        }
        ulong pass = (ulong)(delegate*<int, int>)&Pass;
        Console.WriteLine(Attempt(pass, 0));
        Console.WriteLine(Attempt(pass, 2));
        Console.WriteLine(Attempt(pass, 3));
        Console.WriteLine(passed);
    }

    public static void Main()
    {
        /* The first call also runs the static constructor of the library. */
        Console.WriteLine(Join(1.ToString(), 2.ToString()));
        Console.WriteLine(triple(21));
        baseValue += 1000;
        Console.WriteLine(TwicePlus(16));
        Console.WriteLine(Square(12));
        Console.WriteLine(Describe(5));
        Exceptions();
    }
}
