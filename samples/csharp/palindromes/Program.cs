// Threads with the garbage collector: searches numbers whose square reads the same in both directions.
//; args: 2500
//; out: 0 1 2 3 11 22 26 101 111 121 202 212 264 307 836 1001 1111 2002 2285
//; out: 19 numbers below 2500
//; expect: exit 0
using System;
using sevmciltcore;
using Sevm.Net.Standard.Posix;

public class Result
{
    public Result Next;
    public int Number;
}

public static class Program
{
    private const int Block = 100;

    private static int limit, mutex;
    private static int next; // number that no thread has taken, guarded by mutex
    private static Result results; // guarded by mutex

    // Each call leaves some strings behind, which nobody has to free.
    private static bool IsPalindrome(long n)
    {
        string text = n.ToString(), reversed = "";
        foreach (char c in text)
            reversed = c.ToString() + reversed;
        return text == reversed;
    }

    [SevmExport("search")]
    public static long Search(ulong argument)
    {
        long count = 0;
        while (true)
        {
            Threads.MutexLock(mutex);
            int start = next;
            next += Block;
            Threads.MutexUnlock(mutex);
            if (start >= limit)
                return count;
            for (int n = start; n < Math.Min(start + Block, limit); n++)
            {
                if (!IsPalindrome((long)n * n))
                    continue;
                count++;
                var result = new Result { Number = n };
                Threads.MutexLock(mutex);
                result.Next = results;
                results = result;
                Threads.MutexUnlock(mutex);
            }
        }
    }

    public static int Main(string[] args)
    {
        if (args.Length != 1 || !int.TryParse(args[0], out limit) || limit > 1000000000)
        {
            Console.Error.WriteLine("usage: palindromes <limit>");
            return 2;
        }
        mutex = (int)Threads.MutexCreate(0);
        var threads = new int[Environment.ProcessorCount];
        for (int i = 0; i < threads.Length; i++)
        {
            threads[i] = (int)Threads.Create(Memory.FunctionAddress("search"), 0, 0);
            if (threads[i] < 0)
                Environment.FailFast("cannot create a thread");
        }
        long total = 0;
        MemPtr count = Memory.Alloc(8);
        foreach (int thread in threads)
        {
            Threads.Join(thread, count);
            total += Memory.LoadInt64(count);
        }

        // The threads found the numbers in any order.
        var numbers = new int[(int)total];
        int length = 0;
        for (Result r = results; r != null; r = r.Next)
        {
            int at = length++;
            for (; at > 0 && numbers[at - 1] > r.Number; at--)
                numbers[at] = numbers[at - 1];
            numbers[at] = r.Number;
        }
        string line = "";
        foreach (int n in numbers)
            line += (line == "" ? "" : " ") + n.ToString();
        Console.WriteLine(line);
        Console.WriteLine(total.ToString() + " numbers below " + limit.ToString());
        return 0;
    }
}
