// Counts prime numbers with one thread per processor.
//; args: 100000
//; out: 9592 primes below 100000
//; expect: exit 0
using System;
using sevmciltcore;
using Sevm.Net.Standard.Posix;

public static class Program
{
    private const int UInt64 = 8; // number of the type, see docs/INSTRUCTIONS.md
    private const int Block = 1000;

    private static int limit;
    private static MemPtr next; // the first number that no thread has taken

    private static bool IsPrime(int n)
    {
        if (n < 4)
            return n > 1;
        if (n % 2 == 0)
            return false;
        for (int d = 3; d <= n / d; d += 2)
            if (n % d == 0)
                return false;
        return true;
    }

    [SevmExport("worker")]
    public static long Worker(ulong argument)
    {
        long count = 0;
        while (true)
        {
            ulong start = Atomic.FetchAdd(next, UInt64, Block);
            if (start >= (ulong)limit)
                return count;
            int end = Math.Min((int)start + Block, limit);
            for (int n = (int)start; n < end; n++)
                if (IsPrime(n))
                    count++;
        }
    }

    public static int Main(string[] args)
    {
        if (args.Length != 1 || !int.TryParse(args[0], out limit))
        {
            Console.Error.WriteLine("usage: primes <limit>");
            return 2;
        }
        next = Memory.Alloc(8);
        var threads = new int[Environment.ProcessorCount];
        for (int i = 0; i < threads.Length; i++)
        {
            threads[i] = (int)Threads.Create(Memory.FunctionAddress("worker"), 0, 0);
            if (threads[i] < 0)
                Environment.FailFast("cannot create a thread");
        }
        long total = 0;
        MemPtr result = Memory.Alloc(8);
        foreach (int thread in threads)
        {
            Threads.Join(thread, result);
            total += Memory.LoadInt64(result);
        }
        Console.WriteLine(total.ToString() + " primes below " + limit.ToString());
        return 0;
    }
}
