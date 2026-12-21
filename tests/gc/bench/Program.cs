// Cost of objects in C#, with and without the collector. Not a test.
//   sevm-urt gc_bench.sevm
//   sevm-urt gc_bench_native.sevm
//   sevm-urt --lib-path <directory of sevmgc.sevm> gc_bench_gc.sevm
using System;
using Sevm.Net.Standard.Posix;

public class Node
{
    public Node Next;
    public long Value;
}

public static class Program
{
    private static Node kept;
    private static int calls;
    private static long start;

    private static void Start() => Time.ClockGettime(Clocks.MONOTONIC, out start);

    private static void Report(string what, long count)
    {
        Time.ClockGettime(Clocks.MONOTONIC, out long end);
        long tenths = (end - start) * 10 / count;
        Console.WriteLine(what + ": " + (tenths / 10).ToString() + "." + (tenths % 10).ToString() + " ns");
    }

    private static Node Plain(Node n) { calls++; return n; }

    /* May allocate, so n is protected. */
    private static Node Framed(Node n)
    {
        if (++calls < 0)
            kept = new Node();
        return n;
    }

    /* A method of its own, because the native collector sees the old values in the registers of Main. */
    private static void Keep(int count)
    {
        for (int i = 0; i < count; i++)
            kept = new Node { Next = kept, Value = i };
    }

    private static void Deep(int depth)
    {
        if (depth > 0)
        {
            Deep(depth - 1);
            return;
        }
        const int count = 100;
        Start();
        for (int i = 0; i < count; i++)
            GC.Collect();
        Report("collection, for each frame", count * 4000);
    }

    public static void Main()
    {
        const int count = 1000000;
        Node n = new Node();
        Start();
        for (int i = 0; i < count; i++)
            n = Plain(n);
        Report("call without a frame", count);

        Start();
        for (int i = 0; i < count; i++)
            n = Framed(n);
        Report("call with a frame", count);

        Start();
        for (int i = 0; i < count; i++)
            n = new Node();
        Report("small object that is dropped", count);

        Start();
        Keep(count);
        Report("small object that is kept", count);

        Start();
        GC.Collect();
        Report("collection, for each object in use", count);

        kept = null;
        Start();
        GC.Collect();
        Report("collection, for each object released", count);

        Deep(4000);

        string s = "";
        Start();
        for (int i = 0; i < count / 10; i++)
            s = "number " + i.ToString();
        Report("short string", count / 10);
    }
}
