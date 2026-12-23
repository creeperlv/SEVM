// Threads with the garbage collector of the VM: objects that only one thread knows, objects that
// move between threads, and collections while other threads wait in the runtime.
//; args: @URT@|@BIN@/collected_threads.sevm
//; out: ok
//; expect: exit 0
using System;
using sevmciltcore;
using Sevm.Net.Standard.Posix;

public class Node
{
    public Node Next, Child;
    public string Name;
    public int Value;
}

public static class Program
{
    private const int Int64 = 4; // number of the type, see docs/INSTRUCTIONS.md
    private const int Workers = 4;

    private static int failures;
    private static int mutex, signal, held, readers, first, second, waited;
    private static int input, output, fullInput, fullOutput, listener, connection, child;
    private static int turns; // of the workers
    private static Node shared; // guarded by mutex
    private static MemPtr counters; // failures, ready, done, released
    private static Node exchanged; // its first field, Next, is one that all threads exchange

    private static void Check(bool ok, string what)
    {
        if (ok)
            return;
        Atomic.FetchAdd(counters, Int64, 1);
        Console.WriteLine("failed: " + what);
    }

    private static int Start(MemPtr function, ulong argument)
    {
        long id = Threads.Create(function, argument, 0);
        if (id < 0)
            Environment.FailFast("cannot create a thread");
        return (int)id;
    }

    /* ---- Objects of several threads ---- */

    private static Node Tree(int depth, int value) =>
        depth == 0 ? null : new Node { Child = Tree(depth - 1, value * 2), Next = Tree(depth - 1, value * 2 + 1), Name = value.ToString(), Value = value };

    private static long Sum(Node n) => n == null ? 0 : n.Value + int.Parse(n.Name) + Sum(n.Child) + Sum(n.Next);

    private static bool Take(int turn)
    {
        Threads.MutexLock(mutex);
        Node n = shared;
        if (n != null)
            shared = n.Next;
        Threads.MutexUnlock(mutex);
        if (n == null)
            return true;
        n.Next = null;
        return Sum(n) == 2L * n.Value && n.Child == null && turn >= 0;
    }

    private static void Give(int value)
    {
        Node n = new Node { Name = value.ToString(), Value = value };
        Threads.MutexLock(mutex);
        n.Next = shared;
        shared = n;
        Threads.MutexUnlock(mutex);
    }

    [SevmExport("worker")]
    public static long Worker(ulong argument)
    {
        string mine = Memory.AsString((MemPtr)argument); // nobody else knows it
        for (int i = 0; i < turns; i++)
        {
            Node tree = Tree(4, i + 1);
            Give(i);
            Check(Take(i), "object of another thread");
            // This field has the only reference while no thread has the string.
            ulong old = Atomic.Exchange(Memory.AddressOf(exchanged) + 8, Int64, (ulong)Memory.AddressOf("text" + i.ToString()));
            string text = Memory.AsString((MemPtr)old);
            Check(text.StartsWith("text") && int.Parse(text.Substring(4)) < turns, "exchanged string");
            long sum = 0, v = i + 1;
            for (int depth = 0, row = 1; depth < 4; depth++, row *= 2)
                sum += v * row * row + row * (row - 1) / 2;
            Check(Sum(tree) == 2 * sum, "own tree");
        }
        return mine.StartsWith("worker") ? int.Parse(mine.Substring(6)) : -1000;
    }

    private static void Objects()
    {
        exchanged = new Node();
        Atomic.Store(Memory.AddressOf(exchanged) + 8, Int64, (ulong)Memory.AddressOf("text" + 0.ToString()));
        for (int round = 0; round < 3; round++)
        {
            var ids = new int[Workers];
            MemPtr result = Memory.Alloc(8);
            long sum = 0;
            for (int i = 0; i < Workers; i++)
                ids[i] = Start(Memory.FunctionAddress("worker"), (ulong)Memory.AddressOf("worker" + i.ToString()));
            for (int i = 0; i < 20; i++)
                GC.Collect();
            foreach (int id in ids)
            {
                Threads.Join(id, result);
                sum += Memory.LoadInt64(result);
            }
            Memory.Free(result);
            Check(sum == 6, "strings as arguments");
        }
        shared = null;
        exchanged = null;
    }

    /* ---- Collections while a thread waits ---- */

    private const int Kinds = 16;
    private static MemPtr Ready => counters + 8;
    private static MemPtr Done => counters + 16;
    private static MemPtr Released => counters + 24;

    private static bool Wait(int kind, byte[] buffer)
    {
        MemPtr data = Memory.DataOf(buffer);
        switch (kind)
        {
            case 0: return Threads.MutexLock(held) == 0 && Threads.MutexUnlock(held) == 0;
            case 1: return Threads.MutexTimedlock(held, 60000000000) == 0 && Threads.MutexUnlock(held) == 0;
            case 2:
            case 3:
                Threads.MutexLock(mutex);
                while (Atomic.Load(Released, Int64) == 0)
                    if ((kind == 2 ? Threads.CondWait(signal, mutex) : Threads.CondTimedwait(signal, mutex, 60000000000)) != 0)
                        return false;
                return Threads.MutexUnlock(mutex) == 0;
            case 4: return Threads.RwlockRdlock(readers) == 0 && Threads.RwlockUnlock(readers) == 0;
            case 5: return Threads.RwlockWrlock(readers) == 0 && Threads.RwlockUnlock(readers) == 0;
            case 6: return Threads.SemWait(first) == 0;
            case 7: return Threads.SemTimedwait(first, 60000000000) == 0;
            case 8: return Threads.Join(waited, data) == 0 && Memory.LoadInt64(data) == 1;
            case 9: return Time.Nanosleep(400000000) == 0;
            case 10: return Io.Read(input, data, 100) == 5 && buffer[4] == 'o';
            case 11:
                Memory.Store(data, input);
                Memory.Store(data + 4, (int)PollEvents.IN);
                return Io.Poll(data, 1, -1) == 1 && Io.Read(input, data, 100) == 5;
            case 12: return Io.Write(fullOutput, data, buffer.Length) == buffer.Length;
            case 13:
                connection = (int)Net.Accept(listener, (MemPtr)0UL);
                return connection >= 0;
            case 14: return Net.Recv(connection, data, 100, 0) == 5 && buffer[0] == 'h';
            default: return Process.Waitpid(child, data, 0) == child && Memory.LoadInt32(data) == 5;
        }
    }

    [SevmExport("blocked")]
    public static long Blocked(ulong argument)
    {
        int kind = (int)argument;
        byte[] buffer = new byte[kind == 12 ? 1000000 : 1000];
        buffer[999] = 77;
        string text = "text" + kind.ToString();
        if (kind == Kinds)
            return Threads.SemWait(second) == 0 ? 1 : 0;
        Atomic.Store(Ready, Int64, 1);
        bool ok = Wait(kind, buffer);
        Atomic.Store(Done, Int64, 1);
        Check(ok, "waiting: " + text);
        Check(buffer[999] == 77 && text.Length > 4, "objects of a thread that waits");
        return 0;
    }

    private static void Garbage()
    {
        for (int i = 0; i < 20; i++)
        {
            byte[] garbage = new byte[1000];
            garbage[999] = 1;
        }
        GC.Collect();
    }

    private static void Release(int kind, MemPtr address)
    {
        MemPtr hello = Memory.DataOf("hello");
        Threads.MutexLock(mutex);
        Atomic.Store(Released, Int64, 1);
        Threads.CondSignal(signal);
        Threads.MutexUnlock(mutex);
        switch (kind)
        {
            case 0:
            case 1: Threads.MutexUnlock(held); break;
            case 4:
            case 5: Threads.RwlockUnlock(readers); break;
            case 6:
            case 7: Threads.SemPost(first); break;
            case 8: Threads.SemPost(second); break;
            case 10:
            case 11: Io.Write(output, hello, 5); break;
            case 12:
                byte[] block = new byte[50000];
                for (long left = 1000000; left > 0;)
                    left -= Io.Read(fullInput, Memory.DataOf(block), block.Length);
                break;
            case 13:
                child = (int)Net.Socket(Sockets.AF_INET, Sockets.SOCK_STREAM, 0);
                Check(Net.Connect(child, address) == 0, "connect");
                break;
            case 14: Net.Send(child, hello, 5, 0); break;
            case 15: Io.Close(output); break;
        }
    }

    private static string path, arguments; // a reference in a block of Memory does not count

    /* This program again, which waits for the end of its input. */
    private static int StartChild(string[] args)
    {
        path = args[0];
        arguments = args[1] + "\0child\0";
        MemPtr s = Memory.AllocData(72);
        for (int i = 0; i < 72; i += 8)
            Memory.Store(s + i, 0L);
        Memory.Store(s, Memory.DataOf(path));
        Memory.Store(s + 8, path.Length);
        Memory.Store(s + 16, Memory.DataOf(arguments));
        Memory.Store(s + 24, arguments.Length);
        Memory.Store(s + 56, input);
        Memory.Store(s + 60, -1);
        Memory.Store(s + 64, -1);
        return (int)Process.Spawn(s);
    }

    private static void Waiting(string[] args)
    {
        MemPtr fds = Memory.Alloc(8), address = Memory.Alloc(32);
        for (int i = 0; i < 32; i += 8)
            Memory.Store(address + i, 0L);
        Memory.Store(address, (short)Sockets.AF_INET);
        Memory.Store(address + 8, 0x0100007F);
        Io.Pipe(fds);
        input = Memory.LoadInt32(fds);
        output = Memory.LoadInt32(fds + 4);
        Io.Pipe(fds);
        fullInput = Memory.LoadInt32(fds);
        fullOutput = Memory.LoadInt32(fds + 4);
        listener = (int)Net.Socket(Sockets.AF_INET, Sockets.SOCK_STREAM, 0);
        Check(Net.Bind(listener, address) == 0 && Net.Listen(listener, 1) == 0 && Net.Getsockname(listener, address) == 0, "listen");
        int kinds = args.Length == 3 ? 10 : Kinds; // emulated threads: none that wait for files
        for (int kind = 0; kind < kinds; kind++)
        {
            Atomic.Store(Ready, Int64, 0);
            Atomic.Store(Done, Int64, 0);
            Atomic.Store(Released, Int64, 0);
            if (kind <= 1)
                Threads.MutexLock(held);
            else if (kind == 4 || kind == 5)
                Threads.RwlockWrlock(readers);
            else if (kind == 8)
                waited = Start(Memory.FunctionAddress("blocked"), Kinds);
            else if (kind == 15)
                child = StartChild(args);
            int id = Start(Memory.FunctionAddress("blocked"), (ulong)kind);
            while (Atomic.Load(Ready, Int64) == 0)
                Garbage();
            for (int i = 0; i < 5; i++)
            {
                Time.Nanosleep(4000000);
                Garbage();
            }
            Check(Atomic.Load(Done, Int64) == 0, "still waiting: " + kind.ToString());
            Release(kind, address);
            Threads.Join(id, fds);
        }
    }

    public static int Main(string[] args)
    {
        if (args.Length >= 2 && args[1] != "child")
            turns = 60;
        else
            return Io.Read(0, Memory.DataOf(new byte[1]), 1) == 0 ? 5 : 6;
        counters = Memory.Alloc(32);
        Memory.Store(counters, 0L);
        mutex = (int)Threads.MutexCreate(0);
        held = (int)Threads.MutexCreate(0);
        signal = (int)Threads.CondCreate();
        readers = (int)Threads.RwlockCreate();
        first = (int)Threads.SemCreate(0);
        second = (int)Threads.SemCreate(0);
        Objects();
        Waiting(args);
        failures = (int)Memory.LoadInt64(counters);
        Console.WriteLine(failures == 0 ? "ok" : "not ok");
        return failures;
    }
}
