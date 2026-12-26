using System.Collections.Generic;
using System.Runtime.InteropServices;
using sevmciltcore;
using Sevm.Net.Standard.Posix;

namespace System.Threading
{
    /// <summary>Points in time, as nanoseconds of a clock that never goes back. -1 is never, and 0 is now.</summary>
    internal static class Clock
    {
        [SevmSyscallExists(0x0005, 0x01)] internal static extern bool Exists();
        [SevmSyscallExists(0x0005, 0x03)] private static extern bool CanSleep();

        private static long waited; /* The time in a host with emulated threads and no such syscall: it goes on when a wait for it ends. */

        internal static long Now()
        {
            if (!Exists())
                return waited + 1;
            Time.ClockGettime(1, out long now);
            return now;
        }

        internal static long End(long milliseconds, string name = "millisecondsTimeout")
        {
            if (milliseconds < -1 || milliseconds > Int32.MaxValue)
                UrtRuntime.ArgumentOutOfRange(name);
            return milliseconds == Timeout.Infinite ? -1 : milliseconds == 0 ? 0 : Now() + milliseconds * 1000000L;
        }

        internal static void Sleep(long nanoseconds)
        {
            if (!CanSleep())
                throw new NotSupportedException("This host cannot wait for a time.");
            long end = Now() + nanoseconds;
            while (nanoseconds > 0)
            {
                Time.Nanosleep(nanoseconds);
                if (!Exists())
                    waited = Math.Max(waited, end);
                nanoseconds = end - Now(); /* a signal can end it early */
            }
        }

        /// <summary>Waits with the mutex released. false: too late. It can also return before anything has changed.</summary>
        internal static bool Wait(int condition, int mutex, long end)
        {
            if (end == -1)
                return Threads.CondWait(condition, mutex) == 0;
            if (end == 0)
                return false;
            long left = end - Now();
            if (left <= 0)
                return false;
            long result = Threads.CondTimedwait(condition, mutex, left);
            if (result != 0 && result != -Errno.ETIMEDOUT)
                throw new NotSupportedException("This host cannot wait for a time.");
            if (result != 0 && !Exists())
                waited = Math.Max(waited, end);
            return true;
        }
    }

    /// <summary>A `bool` that threads read and write without a lock. The atomic operations need at least 4 bytes.</summary>
    internal struct Flag
    {
        private int value;

        internal bool On
        {
            get => Volatile.Read(ref value) != 0;
            set => Volatile.Write(ref this.value, value ? 1 : 0);
        }
    }

    /// <summary>`using (new Gate(x))` is `lock (x)` that hosts without threads can run too. Nothing may wait inside.</summary>
    internal readonly struct Gate : IDisposable
    {
        private readonly object target;

        internal Gate(object target)
        {
            this.target = target;
            Monitor.Hold(target);
        }

        public void Dispose() => Monitor.Release(target);
    }

    internal enum ThreadKind { None, System, Emulated }

    /// <summary>
    /// The one lock around the state of tasks, events, semaphores and the others. It is held for a few instructions only,
    /// and never while code of the program runs. In a host without threads there is nothing to lock. A wait then runs the
    /// work of the thread pool.
    /// </summary>
    internal static class Sync
    {
        internal static readonly bool HasThreads = Exists();
        private static readonly int mutex = HasThreads ? (int)Threads.MutexCreate(0) : 0;
        private static readonly int changed = HasThreads ? (int)Threads.CondCreate() : 0;
        private static int waiting;
        private static long version; /* the number of changes */

        [SevmSyscallExists(0x0006, 0x10)] private static extern bool Exists();

        [SevmSyscallExists(0x0009, 0x0A)] private static extern bool KnowsThreads();

        /// <summary>A thread that waits in a syscall holds up all others if they are emulated.</summary>
        internal static readonly ThreadKind Kind = !HasThreads ? ThreadKind.None : KnowsThreads() ? (ThreadKind)Info.Threads() : ThreadKind.Emulated;

        internal static void Enter()
        {
            if (HasThreads)
                Threads.MutexLock(mutex);
        }

        /// <summary>A number that others change with the lock</summary>
        internal static int Read(ref int location)
        {
            Enter();
            int value = location;
            Exit();
            return value;
        }

        internal static void Exit()
        {
            if (HasThreads)
                Threads.MutexUnlock(mutex);
        }

        /// <summary>Something has changed that a thread may wait for. The lock is held.</summary>
        internal static void Changed()
        {
            version++;
            if (waiting != 0)
                Threads.CondBroadcast(changed);
        }

        internal static int NewCondition() => HasThreads ? (int)Threads.CondCreate() : 0;
        internal static bool Wait(int condition, long end) => Clock.Wait(condition, mutex, end);

        /// <summary>Waits for a change. The lock is held, but not during the wait. false: too late.</summary>
        internal static bool Wait(long end)
        {
            if (!HasThreads)
                return ThreadPool.RunInstead(end);
            if (end == 0)
                return false;
            long before = version;
            ThreadPool.Blocks(1); /* releases the lock if it starts a thread */
            waiting++;
            bool result = version != before || Clock.Wait(changed, mutex, end);
            waiting--;
            ThreadPool.Blocks(-1);
            return result;
        }
    }

    /// <summary>
    /// The atomic syscalls need an address that is a multiple of the size, which fields have and the elements of arrays of
    /// 8 bytes do not have. For those the lock is used. Without threads, or without the syscalls, plain operations are enough.
    /// </summary>
    internal static class Cell
    {
        [SevmSyscallExists(0x0007, 0x04)] private static extern bool Exists();

        private static bool Direct(MemPtr p, int type)
        {
            if (Exists() && ((ulong)p & (type == Int32Type ? 3u : 7u)) == 0)
                return true;
            Sync.Enter();
            return false;
        }

        internal const int Int32Type = 3, Int64Type = 4, PointerType = 11; /* dtypes */

        private static ulong Get(MemPtr p, int type) => type == Int32Type ? (ulong)(long)Memory.LoadInt32(p) : Memory.LoadUInt64(p);

        private static void Set(MemPtr p, int type, ulong value)
        {
            if (type == Int32Type)
                Memory.Store(p, (int)value);
            else
                Memory.Store(p, value);
        }

        internal static ulong Load(MemPtr p, int type)
        {
            if (Direct(p, type))
                return Atomic.Load(p, type);
            ulong value = Get(p, type);
            Sync.Exit();
            return value;
        }

        internal static void Store(MemPtr p, int type, ulong value)
        {
            if (Direct(p, type))
            {
                Atomic.Store(p, type, value);
                return;
            }
            Set(p, type, value);
            Sync.Exit();
        }

        internal static ulong Add(MemPtr p, int type, ulong value)
        {
            if (Direct(p, type))
                return Atomic.FetchAdd(p, type, value) + value;
            value += Get(p, type);
            Set(p, type, value);
            Sync.Exit();
            return value;
        }

        internal static ulong Exchange(MemPtr p, int type, ulong value)
        {
            if (Direct(p, type))
                return Atomic.Exchange(p, type, value);
            ulong old = Get(p, type);
            Set(p, type, value);
            Sync.Exit();
            return old;
        }

        internal static ulong CompareExchange(MemPtr p, int type, ulong value, ulong comparand)
        {
            if (Direct(p, type))
                return Atomic.CompareExchange(p, type, comparand, value);
            ulong old = Get(p, type);
            if (old == comparand)
                Set(p, type, value);
            Sync.Exit();
            return old;
        }

        internal static void Fence()
        {
            if (Exists())
                Atomic.Fence();
        }
    }

    public static class Interlocked
    {
        [SevmReinterpret] private static extern MemPtr At(ref int location);
        [SevmReinterpret] private static extern MemPtr At(ref long location);
        [SevmReinterpret] private static extern MemPtr At(ref double location);
        [SevmReinterpret] private static extern MemPtr At<T>(ref T location) where T : class;
        [SevmReinterpret] private static extern ulong Bits<T>(T value) where T : class;
        [SevmReinterpret] private static extern T Object<T>(ulong bits) where T : class;

        public static int Add(ref int location1, int value) => (int)Cell.Add(At(ref location1), Cell.Int32Type, (ulong)(long)value);
        public static long Add(ref long location1, long value) => (long)Cell.Add(At(ref location1), Cell.Int64Type, (ulong)value);
        public static int Increment(ref int location) => Add(ref location, 1);
        public static long Increment(ref long location) => Add(ref location, 1);
        public static int Decrement(ref int location) => Add(ref location, -1);
        public static long Decrement(ref long location) => Add(ref location, -1);

        public static int Exchange(ref int location1, int value) => (int)Cell.Exchange(At(ref location1), Cell.Int32Type, (ulong)(long)value);
        public static long Exchange(ref long location1, long value) => (long)Cell.Exchange(At(ref location1), Cell.Int64Type, (ulong)value);
        public static double Exchange(ref double location1, double value) => MathOps.DoubleOf(Cell.Exchange(At(ref location1), Cell.Int64Type, MathOps.BitsOf(value)));
        public static T Exchange<T>(ref T location1, T value) where T : class => Object<T>(Cell.Exchange(At(ref location1), Cell.PointerType, Bits(value)));

        public static int CompareExchange(ref int location1, int value, int comparand) =>
            (int)Cell.CompareExchange(At(ref location1), Cell.Int32Type, (ulong)(long)value, (ulong)(long)comparand);
        public static long CompareExchange(ref long location1, long value, long comparand) =>
            (long)Cell.CompareExchange(At(ref location1), Cell.Int64Type, (ulong)value, (ulong)comparand);
        public static double CompareExchange(ref double location1, double value, double comparand) =>
            MathOps.DoubleOf(Cell.CompareExchange(At(ref location1), Cell.Int64Type, MathOps.BitsOf(value), MathOps.BitsOf(comparand)));
        public static T CompareExchange<T>(ref T location1, T value, T comparand) where T : class =>
            Object<T>(Cell.CompareExchange(At(ref location1), Cell.PointerType, Bits(value), Bits(comparand)));

        public static long Read(ref long location) => (long)Cell.Load(At(ref location), Cell.Int64Type);
        public static void MemoryBarrier() => Cell.Fence();
    }

    /// <summary>For what the keyword `volatile`, which is not supported, is used for.</summary>
    public static class Volatile
    {
        [SevmReinterpret] private static extern MemPtr At(ref int location);
        [SevmReinterpret] private static extern MemPtr At(ref long location);
        [SevmReinterpret] private static extern MemPtr At<T>(ref T location) where T : class;
        [SevmReinterpret] private static extern ulong Bits<T>(T value) where T : class;
        [SevmReinterpret] private static extern T Object<T>(ulong bits) where T : class;

        public static int Read(ref int location) => (int)Cell.Load(At(ref location), Cell.Int32Type);
        public static long Read(ref long location) => (long)Cell.Load(At(ref location), Cell.Int64Type);
        public static T Read<T>(ref T location) where T : class => Object<T>(Cell.Load(At(ref location), Cell.PointerType));

        /* The atomic operations need at least 4 bytes. */
        public static bool Read(ref bool location)
        {
            bool value = location;
            Cell.Fence();
            return value;
        }

        public static void Write(ref bool location, bool value)
        {
            Cell.Fence();
            location = value;
            Cell.Fence();
        }

        public static void Write(ref int location, int value) => Cell.Store(At(ref location), Cell.Int32Type, (ulong)(long)value);
        public static void Write(ref long location, long value) => Cell.Store(At(ref location), Cell.Int64Type, (ulong)value);
        public static void Write<T>(ref T location, T value) where T : class => Cell.Store(At(ref location), Cell.PointerType, Bits(value));
    }
}
