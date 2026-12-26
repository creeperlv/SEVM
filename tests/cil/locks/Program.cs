// `lock` and Monitor. sevm-urt runs Main with threads of the system. test_locks.c calls the
// exported functions with emulated threads, and in a host without threads.
//; out: ok
//; expect: exit 0
using System;
using System.Threading;
using sevmciltcore;
using Sevm.Net.Standard.Posix;

public static class Program
{
    private const int Workers = 4, Turns = 500, Items = 200;
    private static readonly object gate = new object();
    private static readonly string text = "gate";
    private static readonly int[] numbers = new int[1];
    private static int count, failures, sum, waiting, running;
    private static int[] queue;
    private static int first, last;
    private static bool useLock, go;

    private static void Check(bool ok, string what)
    {
        if (ok)
            return;
        failures++;
        Console.WriteLine("failed: " + what);
    }

    private static int Start(MemPtr function, int argument) => (int)Threads.Create(function, (ulong)argument, 0);
    private static void Join(int id) => Check(Threads.Join(id, default(MemPtr)) == 0, "join");

    /* ---- Mutual exclusion ---- */

    private static void Add()
    {
        int before = count;
        Threads.Yield();
        count = before + 1;
    }

    [SevmExport("worker")]
    public static long Worker(ulong id)
    {
        for (int i = 0; i < Turns; i++)
        {
            if (!useLock)
                Add();
            else if (id == 0)
                lock (gate)
                    Add();
            else
                try
                {
                    lock (gate)
                    {
                        lock (gate)
                            Add();
                        if (i % 10 == 0)
                            throw new Exception();
                    }
                }
                catch (Exception)
                {
                }
        }
        return 0;
    }

    /// <summary>How many of the 2000 additions are left.</summary>
    [SevmExport("count")]
    public static int Count(int locked)
    {
        count = 0;
        useLock = locked != 0;
        int[] ids = new int[Workers];
        for (int i = 0; i < Workers; i++)
            ids[i] = Start(Memory.FunctionAddress("worker"), i);
        foreach (int id in ids)
            Join(id);
        return count;
    }

    /* ---- One object, two states ---- */

    [SevmExport("other")]
    public static long Other(ulong argument)
    {
        bool taken = false;
        Monitor.TryEnter(gate, ref taken);
        Check(!taken && !Monitor.IsEntered(gate) && !Monitor.TryEnter(gate, 1), "held by another thread");
        Check(Monitor.TryEnter(text) && Monitor.TryEnter(numbers, 5), "free objects");
        Monitor.Exit(text);
        Monitor.Exit(numbers);
        try
        {
            Monitor.Exit(gate);
            Check(false, "Exit by another thread");
        }
        catch (SynchronizationLockException)
        {
        }
        return 0;
    }

    private static string Failure(int what)
    {
        try
        {
            switch (what)
            {
                case 0: Monitor.Exit(gate); break;
                case 1: Monitor.Enter(null); break;
                case 2: Monitor.TryEnter(gate, -2); break;
                case 3: Monitor.Wait(gate); break;
                case 4: Monitor.Pulse(gate); break;
            }
        }
        catch (Exception e)
        {
            return e is SynchronizationLockException ? "lock" : e is ArgumentNullException ? "null" : e is ArgumentOutOfRangeException ? "range" : e.Message;
        }
        return "nothing";
    }

    private static void States()
    {
        Check(Failure(0) == "lock" && Failure(1) == "null" && Failure(2) == "range" && Failure(3) == "lock" && Failure(4) == "lock", "wrong calls");
        lock (gate)
        {
            Check(Monitor.IsEntered(gate) && Monitor.TryEnter(gate), "the same thread");
            Join(Start(Memory.FunctionAddress("other"), 0));
            Monitor.Exit(gate);
            Check(Monitor.IsEntered(gate), "the outer lock");
        }
        Check(!Monitor.IsEntered(gate) && Failure(0) == "lock", "free again");
        /* The same string and array in another box */
        object a = text, b = text, c = numbers;
        lock (a)
            Check(Monitor.IsEntered(b) && !Monitor.IsEntered(c), "a string");
        lock (c)
            Check(Monitor.IsEntered((object)numbers), "an array");
        /* More locks than the table has rows, and all are free again. */
        object[] many = new object[200];
        for (int i = 0; i < many.Length; i++)
            Monitor.Enter(many[i] = new object());
        bool all = true;
        foreach (object o in many)
        {
            all &= Monitor.IsEntered(o);
            Monitor.Exit(o);
            all &= !Monitor.IsEntered(o);
        }
        Check(all, "many objects");
    }

    /* ---- Wait and Pulse ---- */

    [SevmExport("consumer")]
    public static long Consumer(ulong argument)
    {
        while (true)
            lock (queue)
            {
                while (first == last)
                    Monitor.Wait(queue);
                int item = queue[first++ % queue.Length];
                Monitor.PulseAll(queue);
                if (item == 0)
                    return 0;
                sum += item;
            }
    }

    private static void Put(int item)
    {
        lock (queue)
        {
            while (last - first == queue.Length)
                Monitor.Wait(queue);
            queue[last++ % queue.Length] = item;
            Monitor.PulseAll(queue);
        }
    }

    [SevmExport("sleeper")]
    public static long Sleeper(ulong argument)
    {
        lock (gate)
            lock (gate)
            {
                waiting++;
                while (!go)
                    Monitor.Wait(gate); /* gives both levels away */
                running++;
                Monitor.Exit(gate);
                Monitor.Enter(gate);
            }
        return 0;
    }

    private static void Waiting()
    {
        queue = new int[4];
        first = last = sum = 0;
        int[] ids = new int[Workers];
        for (int i = 0; i < Workers; i++)
            ids[i] = Start(Memory.FunctionAddress("consumer"), 0);
        for (int i = 1; i <= Items; i++)
            Put(i);
        foreach (int id in ids)
            Put(0);
        foreach (int id in ids)
            Join(id);
        Check(sum == Items * (Items + 1) / 2, "queue");

        go = false;
        waiting = running = 0;
        for (int i = 0; i < Workers; i++)
            ids[i] = Start(Memory.FunctionAddress("sleeper"), 0);
        while (true)
        {
            lock (gate)
                if (waiting == Workers)
                    break;
            Threads.Yield();
        }
        lock (gate)
        {
            go = true;
            Check(!Monitor.Wait(gate, 1) && running == 0, "Wait without Pulse");
            Monitor.Pulse(gate);
        }
        while (true)
        {
            lock (gate)
                if (running == 1)
                    break;
            Threads.Yield();
        }
        lock (gate)
            Monitor.PulseAll(gate);
        foreach (int id in ids)
            Join(id);
        Check(running == Workers, "PulseAll");
    }

    [SevmExport("all")]
    public static int All()
    {
        failures = 0;
        States();
        Waiting();
        return failures;
    }

    /// <summary>For a host without threads: 1 if `lock` does nothing.</summary>
    [SevmExport("alone")]
    public static int Alone()
    {
        lock (gate)
            count = 1;
        return Monitor.TryEnter(gate) && Monitor.TryEnter(gate, 5) && Monitor.IsEntered(gate) ? count : 0;
    }

    public static int Main()
    {
        if (Count(1) != Workers * Turns || All() != 0)
            return 1;
        Console.WriteLine("ok");
        return 0;
    }
}
