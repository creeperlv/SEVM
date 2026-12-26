// Tasks in all kinds of hosts: with threads of the system, with emulated threads ("emulated"), and without threads
// ("alone"). The differential test compares the results with .NET. test_locks.c calls the exported function.
//; args: a
//; out: ok
//; out: a thread in the foreground ends the program
//; expect: exit 4
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using sevmciltcore;

public static class Program
{
    private static int failures;

    private static void Check(bool ok, string what)
    {
        if (ok)
            return;
        failures++;
        Console.WriteLine("failed: " + what);
    }

    private static async Task<int> Sum(int n)
    {
        int sum = 0;
        for (int i = 1; i <= n; i++)
        {
            await Task.Yield();
            sum += await Task.Run(() => i);
        }
        return sum;
    }

    private static async Task<int> Throws()
    {
        await Task.Yield();
        throw new InvalidOperationException("thrown");
    }

    private static async Task Work(bool clock)
    {
        Check(await Sum(10) == 55, "sum");
        Check(Regex.IsMatch("ab", "a."), "the cache of Regex");
        int[] all = await Task.WhenAll(Sum(3), Sum(4), Task.FromResult(1));
        Check(all[0] == 6 && all[1] == 10 && all[2] == 1, "all");
        try
        {
            await Throws();
            Check(false, "throws");
        }
        catch (InvalidOperationException e)
        {
            Check(e.Message == "thrown", "message");
        }
        var gate = new SemaphoreSlim(1);
        int inside = 0;
        var users = new List<Task>();
        for (int i = 0; i < 5; i++)
            users.Add(Task.Run(async () =>
            {
                await gate.WaitAsync();
                Check(++inside == 1, "inside");
                await Task.Yield();
                inside--;
                gate.Release();
            }));
        await Task.WhenAll(users);
        if (!clock)
            return;
        await Task.Delay(2);
        await Task.WhenAll(Task.Delay(3), Task.Delay(1));
        var cancel = new CancellationTokenSource(2);
        try
        {
            await Task.Delay(-1, cancel.Token);
            Check(false, "not canceled");
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static void Shared()
    {
        var map = new ConcurrentDictionary<int, int>();
        long total = 0;
        Parallel.For(0, 100, i =>
        {
            Interlocked.Add(ref total, i);
            map.AddOrUpdate(i % 3, 1, (k, v) => v + 1);
        });
        Check(total == 4950 && map[0] == 34 && map[1] == 33, "parallel");
        var lazy = new Lazy<int>(() => 5);
        Check(lazy.Value == 5 && lazy.IsValueCreated, "lazy");
        var manual = new ManualResetEvent(false);
        ThreadPool.QueueUserWorkItem(_ => manual.Set());
        Check(manual.WaitOne(), "event");
    }

    private static void Alone()
    {
        try
        {
            new TaskCompletionSource<int>().Task.Wait();
            Check(false, "a wait without an end");
        }
        catch (InvalidOperationException)
        {
        }
        try
        {
            new Thread(() => { }).Start();
            Check(false, "a thread");
        }
        catch (NotSupportedException)
        {
        }
    }

    /// <summary>The number of failures.</summary>
    [SevmExport("tasks")]
    public static int All(int clock)
    {
        failures = 0;
        Work(clock != 0).Wait();
        Shared();
        return failures;
    }

    public static async Task<int> Main(string[] args)
    {
        All(1);
        await Task.Yield();
        if (args[args.Length - 1] == "alone")
            Alone();
        if (failures == 0)
            Console.WriteLine("ok");
        var last = new Thread(() =>
        {
            Thread.Sleep(20);
            Console.WriteLine("a thread in the foreground ends the program");
        });
        if (args[args.Length - 1] == "alone")
        {
            Console.WriteLine("a thread in the foreground ends the program");
            return failures + 4;
        }
        last.Start();
        new Thread(() =>
        {
            while (true)
                Thread.Sleep(1000);
        }) { IsBackground = true }.Start();
        return failures + 4;
    }
}
