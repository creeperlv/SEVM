// Threads from C#. With the garbage collector only in native code.
//; out: ok
//; expect: exit 0
using System;
using sevmciltcore;
using Sevm.Net.Standard.Posix;

public static class Program
{
    private static MemPtr total;
    private static int failures;

    private static void Check(bool ok, string what)
    {
        if (ok)
            return;
        failures++;
        Console.WriteLine("failed: " + what);
    }

    [SevmExport("worker")]
    public static long Worker(ulong argument)
    {
        for (int i = 0; i < 1000; i++)
            Atomic.FetchAdd(total, 4 /* int64 */, argument);
        return (long)argument * 10;
    }

    private static void RunThreads()
    {
        total = Memory.Alloc(8);
        MemPtr result = Memory.Alloc(8);
        long[] ids = new long[4];
        for (int i = 0; i < ids.Length; i++)
            ids[i] = Threads.Create(Memory.FunctionAddress("worker"), (ulong)(i + 1), 0);
        long sum = 0;
        foreach (long id in ids)
        {
            Check(id > 0 && Threads.Join((int)id, result) == 0, "join");
            sum += Memory.LoadInt64(result);
        }
        Check(sum == 100, "thread results");
        Check(Memory.LoadInt64(total) == 10000, "atomic");
    }

    public static int Main()
    {
        RunThreads();
        Console.WriteLine(failures == 0 ? "ok" : "not ok");
        return failures;
    }
}
