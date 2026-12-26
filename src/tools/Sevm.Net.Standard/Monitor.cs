using sevmciltcore;
using Sevm.Net.Standard.Posix;

namespace System.Threading
{
    public static class Timeout
    {
        public const int Infinite = -1;
    }

    public class SynchronizationLockException : SystemException
    {
        public SynchronizationLockException() : base("Object synchronization method was called from an unsynchronized block of code.") { }
        public SynchronizationLockException(string message) : base(message) { }
        public SynchronizationLockException(string message, Exception innerException) : base(message, innerException) { }
    }

    /// <summary>`lock`. Objects have no space for a lock, so those that are held are in a table. In a host without threads,
    /// the option --lock-without-threads of the transpiler decides what happens.</summary>
    public static class Monitor
    {
        private sealed class Waiter
        {
            public bool Pulsed;
            public Waiter Next;
        }

        private sealed class Entry
        {
            public ulong Key;
            public long Owner;
            public int Depth;   /* 0: nobody has it */
            public int Users;   /* threads that wait for it, or for a Pulse */
            public Waiter First; /* threads in Wait, the oldest first */
            public int Changed; /* a condition variable */
            public Entry Next;
        }

        private const int Buckets = 64;
        private static readonly bool threads = HasThreads();
        private static readonly int guard = threads ? (int)Threads.MutexCreate(0) : 0; /* for everything below */
        private static readonly Entry[] table = new Entry[Buckets];
        private static Entry unused;

        [SevmSyscallExists(0x0006, 0x10)] private static extern bool HasThreads();
        [SevmSyscallExists(0x0005, 0x01)] private static extern bool HasClock();
        [SevmIntrinsic] private static extern bool IgnoredWithoutThreads();

        /// <summary>Whether there is something to do.</summary>
        private static bool Check(object obj)
        {
            if (obj == null)
                UrtRuntime.ArgumentNull("obj");
            if (!threads && !IgnoredWithoutThreads())
                throw new NotSupportedException("This host has no threads, so lock is not supported. Translate with --lock-without-threads ignore to leave it out.");
            return threads;
        }

        private static int Bucket(ulong key) => (int)((key >> 32) * 31 + (key >> 3)) & (Buckets - 1);

        private static Entry Find(ulong key)
        {
            Entry e = table[Bucket(key)];
            while (e != null && e.Key != key)
                e = e.Next;
            return e;
        }

        private static Entry FindOrAdd(ulong key)
        {
            Entry e = Find(key);
            if (e != null)
                return e;
            e = unused;
            if (e != null)
                unused = e.Next;
            else
                e = new Entry { Changed = (int)Threads.CondCreate() };
            e.Key = key;
            e.Next = table[Bucket(key)];
            table[Bucket(key)] = e;
            return e;
        }

        private static void Release(Entry e)
        {
            if (e.Users != 0)
            {
                Threads.CondBroadcast(e.Changed);
                return;
            }
            int i = Bucket(e.Key);
            if (table[i] == e)
            {
                table[i] = e.Next;
            }
            else
            {
                Entry before = table[i];
                while (before.Next != e)
                    before = before.Next;
                before.Next = e.Next;
            }
            e.Next = unused;
            unused = e;
        }

        /* 0 in a host with emulated threads and no such syscall. Every change then starts the time again. */
        private static long Now()
        {
            long now = 0;
            if (HasClock())
                Time.ClockGettime(1, out now);
            return now;
        }

        /* Until something changes, or until the end. -1 is never, and 0 now. false: too late */
        private static bool Sleep(Entry e, long end)
        {
            if (end == -1)
                return Threads.CondWait(e.Changed, guard) == 0;
            if (end == 0)
                return false;
            long left = end - Now();
            if (left <= 0)
                return false;
            long result = Threads.CondTimedwait(e.Changed, guard, left);
            if (result != 0 && result != -Errno.ETIMEDOUT)
                throw new NotSupportedException("This host cannot wait for a time.");
            return result == 0 || HasClock();
        }

        private static long End(int millisecondsTimeout)
        {
            if (millisecondsTimeout < -1)
                UrtRuntime.ArgumentOutOfRange("millisecondsTimeout");
            return millisecondsTimeout == Timeout.Infinite ? -1 : millisecondsTimeout == 0 ? 0 : Now() + millisecondsTimeout * 1000000L;
        }

        /* The guard is held. */
        private static bool Take(Entry e, long self, int depth, long end)
        {
            e.Users++;
            try
            {
                while (e.Depth != 0 && Sleep(e, end)) { }
            }
            finally
            {
                e.Users--;
            }
            bool open = e.Depth == 0;
            if (open)
            {
                e.Owner = self;
                e.Depth = depth;
            }
            return open;
        }

        private static bool Enter(object obj, long end)
        {
            ulong key = UrtRuntime.Identity(Memory.AddressOf(obj));
            long self = Threads.Self();
            Threads.MutexLock(guard);
            try
            {
                Entry e = FindOrAdd(key);
                if (e.Depth == 0 || e.Owner != self)
                    return Take(e, self, 1, end);
                e.Depth++;
                return true;
            }
            finally
            {
                Threads.MutexUnlock(guard);
            }
        }

        public static void Enter(object obj)
        {
            if (Check(obj))
                Enter(obj, -1);
        }

        public static void Enter(object obj, ref bool lockTaken)
        {
            if (lockTaken)
                throw new ArgumentException("Argument must be initialized to false", "lockTaken");
            Enter(obj);
            lockTaken = true;
        }

        public static bool TryEnter(object obj) => !Check(obj) || Enter(obj, 0);
        public static bool TryEnter(object obj, int millisecondsTimeout)
        {
            long end = End(millisecondsTimeout);
            return !Check(obj) || Enter(obj, end);
        }
        public static bool TryEnter(object obj, TimeSpan timeout) => TryEnter(obj, (int)timeout.TotalMilliseconds);
        public static void TryEnter(object obj, ref bool lockTaken) => lockTaken = TryEnter(obj);
        public static void TryEnter(object obj, int millisecondsTimeout, ref bool lockTaken) => lockTaken = TryEnter(obj, millisecondsTimeout);

        /* The guard is held. */
        private static Entry Owned(object obj)
        {
            Entry e = Find(UrtRuntime.Identity(Memory.AddressOf(obj)));
            if (e == null || e.Depth == 0 || e.Owner != Threads.Self())
                throw new SynchronizationLockException();
            return e;
        }

        public static void Exit(object obj)
        {
            if (!Check(obj))
                return;
            Threads.MutexLock(guard);
            try
            {
                Entry e = Owned(obj);
                if (--e.Depth == 0)
                    Release(e);
            }
            finally
            {
                Threads.MutexUnlock(guard);
            }
        }

        public static bool IsEntered(object obj)
        {
            if (!Check(obj))
                return true;
            Threads.MutexLock(guard);
            Entry e = Find(UrtRuntime.Identity(Memory.AddressOf(obj)));
            bool result = e != null && e.Depth != 0 && e.Owner == Threads.Self();
            Threads.MutexUnlock(guard);
            return result;
        }

        public static bool Wait(object obj) => Wait(obj, Timeout.Infinite);
        public static bool Wait(object obj, TimeSpan timeout) => Wait(obj, (int)timeout.TotalMilliseconds);

        /// <summary>Gives the lock away until another thread calls Pulse. false after the time.</summary>
        public static bool Wait(object obj, int millisecondsTimeout)
        {
            long end = End(millisecondsTimeout);
            if (!Check(obj))
                throw new NotSupportedException("This host has no threads, so nothing can end a Monitor.Wait.");
            var me = new Waiter();
            Threads.MutexLock(guard);
            try
            {
                Entry e = Owned(obj);
                long self = e.Owner;
                int depth = e.Depth;
                if (e.First == null)
                {
                    e.First = me;
                }
                else
                {
                    Waiter last = e.First;
                    while (last.Next != null)
                        last = last.Next;
                    last.Next = me;
                }
                e.Users++;
                e.Depth = 0;
                Release(e);
                try
                {
                    while (!me.Pulsed && Sleep(e, end)) { }
                }
                finally
                {
                    if (!me.Pulsed)
                        Remove(e, me);
                    Take(e, self, depth, -1);
                    e.Users--;
                }
                return me.Pulsed;
            }
            finally
            {
                Threads.MutexUnlock(guard);
            }
        }

        private static void Remove(Entry e, Waiter w)
        {
            if (e.First == w)
            {
                e.First = w.Next;
                return;
            }
            Waiter before = e.First;
            while (before.Next != w)
                before = before.Next;
            before.Next = w.Next;
        }

        public static void Pulse(object obj) => Pulse(obj, false);
        public static void PulseAll(object obj) => Pulse(obj, true);

        /* They continue when this thread gives the lock away, which wakes up all of them. */
        private static void Pulse(object obj, bool all)
        {
            if (!Check(obj))
                return;
            Threads.MutexLock(guard);
            try
            {
                Entry e = Owned(obj);
                while (e.First != null)
                {
                    e.First.Pulsed = true;
                    e.First = e.First.Next;
                    if (!all)
                        break;
                }
            }
            finally
            {
                Threads.MutexUnlock(guard);
            }
        }
    }
}
