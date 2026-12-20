// The runtime's syscalls, threads and memory from C#.
//; args: first|second
//; in: piped
//; out: piped
//; out: ok
//; expect: exit 3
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

    private static void Files()
    {
        long fd = Fs.Open("data.bin", OpenFlags.RDWR | OpenFlags.CREAT | OpenFlags.TRUNC, 0x1B6);
        Check(fd >= 0, "open");
        byte[] data = { 1, 2, 3, 4, 5 };
        Check(Io.Write((int)fd, Memory.DataOf(data), data.Length) == 5, "write");
        Check(Io.Lseek((int)fd, 1, Seek.SET) == 1, "seek");
        byte[] back = new byte[10];
        Check(Io.Read((int)fd, Memory.DataOf(back), back.Length) == 4 && back[3] == 5, "read");
        Check(Io.Close((int)fd) == 0, "close");
        Check(Io.Close((int)fd) == -Errno.EBADF, "close twice");
        MemPtr stat = Memory.Alloc(64);
        Check(Fs.Stat("data.bin", stat) == 0 && (Memory.LoadInt32(stat + 16) & FileMode.TYPE_MASK) == FileMode.REG, "stat");
        Check(Fs.Open("missing", OpenFlags.RDONLY, 0) == -Errno.ENOENT, "missing");
        Check(Fs.Unlink("data.bin") == 0, "unlink");
    }

    private static void Pipes()
    {
        int[] fds = new int[2];
        Check(Io.Pipe(Memory.DataOf(fds)) == 0, "pipe");
        Check(Io.Write(fds[1], Memory.DataOf("abc"), 3) == 3, "pipe write");
        MemPtr buffer = Memory.Alloc(4);
        Check(Io.Read(fds[0], buffer, 4) == 3, "pipe read");
        Check(SevmString.FromCStr(buffer) == "abc", "FromCStr");
        Io.Close(fds[0]);
        Io.Close(fds[1]);
    }

    private static void Times()
    {
        Check(Time.ClockGettime(Clocks.MONOTONIC, out long before) == 0, "clock");
        Time.Nanosleep(2000000);
        Time.ClockGettime(Clocks.MONOTONIC, out long after);
        Check(after - before >= 2000000, "sleep");
    }

    private static void Raw()
    {
        MemPtr p = Memory.Alloc(32);
        Memory.Store(p, (sbyte)-1);
        Memory.Store(p + 2, (ushort)65535);
        Memory.Store(p + 4, 1.5f);
        Memory.Store(p + 8, -2.5);
        Memory.Store(p + 16, p + 3);
        Check(Memory.LoadSByte(p) == -1 && Memory.LoadByte(p) == 255 && Memory.LoadInt16(p + 2) == -1, "small");
        Check(Memory.LoadSingle(p + 4) == 1.5f && Memory.LoadDouble(p + 8) == -2.5, "real");
        Check((ulong)(Memory.LoadMemPtr(p + 16) - 3) == (ulong)p, "pointer");
        Memory.Copy(p, p + 1, 8);
        Check(Memory.LoadByte(p + 1) == 255 && Memory.LoadUInt16(p + 3) == 65535, "overlap");
        Check(!Memory.IsNull(p) && Memory.IsNull(default(MemPtr)), "null");
        p = Memory.Realloc(p, 64);
        Check(Memory.LoadUInt64(p + 56) == 0 && Memory.LoadByte(p) == 255, "realloc");
        Check(Memory.AsString(Memory.AddressOf("text")) == "text", "AsString");
        Check(SevmString.FromBytes(SevmString.AsCStr("hello") + 1, 3) == "ell", "FromBytes");
        Check(BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(0.1)) == 0.1, "bits");
        Check(BitConverter.Int32BitsToSingle(-1082130432) == -1f, "bits32");
    }

    public static int Main(string[] args)
    {
        Check(args.Length == 2 && args[1] == "second", "args");
        Check(Environment.GetCommandLineArgs().Length == 3, "command line");
        Check(Environment.ProcessorCount > 0 && Environment.ProcessId > 0, "environment");
        Check(Process.Setenv("SEVM_X", "y") == 0 && Environment.GetEnvironmentVariable("SEVM_X") == "y", "setenv");
        Console.WriteLine(Console.ReadLine());
        RunThreads();
        Files();
        Pipes();
        Times();
        Raw();
        Console.WriteLine(failures == 0 ? "ok" : "not ok");
        return 3;
    }
}
