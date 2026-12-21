// Cost of objects in several threads with the native collector. Not a test.
//   sevm-urt gc_bench_threads.sevm
using System;
using sevmciltcore;
using Sevm.Net.Standard.Posix;

public class Node
{
    public Node Next;
    public long Value;
}

public static class Program
{
    private const int Count = 1000000; // of all threads together
    private const int Work = 50;       // instructions between two objects, in the second loop
    private static int threads;
    private static bool working;

    [SevmExport("allocate")]
    public static long Allocate(ulong argument)
    {
        long sum = 0;
        for (int i = 0; i < Count / threads; i++)
        {
            Node n = new Node { Value = i };
            for (int j = 0; working && j < Work; j++)
                sum += j ^ n.Value;
            sum += n.Value;
        }
        return sum;
    }

    private static void Run()
    {
        var ids = new int[threads];
        Time.ClockGettime(Clocks.MONOTONIC, out long start);
        for (int i = 0; i < threads; i++)
            ids[i] = (int)Threads.Create(Memory.FunctionAddress("allocate"), 0, 0);
        foreach (int id in ids)
            Threads.Join(id, (MemPtr)0UL);
        Time.ClockGettime(Clocks.MONOTONIC, out long end);
        Console.Write(threads.ToString() + " threads: " + ((end - start) / Count).ToString() + " ns  ");
    }

    public static void Main()
    {
        for (int pass = 0; pass < 2; pass++)
        {
            working = pass == 1;
            Console.WriteLine(working ? "objects with work in between, for each object" : "only objects, for each object");
            for (threads = 1; threads <= 8; threads *= 2)
                Run();
            Console.WriteLine("");
        }
        int before = GC.CollectionCount(0);
        Time.ClockGettime(Clocks.MONOTONIC, out long start);
        for (int i = 0; i < 1000; i++)
            GC.Collect();
        Time.ClockGettime(Clocks.MONOTONIC, out long end);
        Console.WriteLine("collections before: " + before.ToString() + ", one without objects: " + ((end - start) / 1000).ToString() + " ns");
    }
}
