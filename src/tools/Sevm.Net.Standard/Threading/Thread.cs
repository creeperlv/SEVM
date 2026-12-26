using System.Collections.Generic;
using sevmciltcore;
using Sevm.Net.Standard.Posix;

namespace System.Threading
{
    public delegate void ThreadStart();
    public delegate void ParameterizedThreadStart(object obj);
    public delegate void WaitCallback(object state);
    public delegate void TimerCallback(object state);

    public class ThreadStateException : SystemException
    {
        public ThreadStateException() : base("Thread was in an invalid state for the operation being executed.") { }
        public ThreadStateException(string message) : base(message) { }
        public ThreadStateException(string message, Exception innerException) : base(message, innerException) { }
    }

    /// <summary>A thread of the host, or an emulated one. There is no Abort, no Interrupt and no culture.</summary>
    public sealed class Thread
    {
        private static readonly long key = Sync.HasThreads ? Threads.TlsCreate() : 0;
        private static readonly List<Thread> known = new List<Thread>(); /* keeps those alive to which only the host refers */
        private static readonly Thread main = new Thread();
        private static int lastId, foreground;

        private readonly ThreadStart start;
        private readonly ParameterizedThreadStart startWith;
        private readonly int stackSize;
        private object argument;
        private string name;
        private bool started, finished, background;
        internal bool InPool;
        internal int Depth; /* continuations of tasks that run inside of each other */
        internal Dictionary<object, object> Locals; /* of ThreadLocal */

        [SevmReinterpret] private static extern Thread Of(ulong value);
        [SevmReinterpret] private static extern ulong Bits(Thread t);

        /* One that is running already */
        private Thread()
        {
            started = true;
            ManagedThreadId = ++lastId;
        }

        private Thread(int maxStackSize)
        {
            if (maxStackSize < 0)
                UrtRuntime.ArgumentOutOfRange("maxStackSize");
            stackSize = maxStackSize;
            ManagedThreadId = Interlocked.Increment(ref lastId);
        }

        public Thread(ThreadStart start) : this(start, 0) { }
        public Thread(ParameterizedThreadStart start) : this(start, 0) { }

        public Thread(ThreadStart start, int maxStackSize) : this(maxStackSize)
        {
            if (start == null)
                UrtRuntime.ArgumentNull("start");
            this.start = start;
        }

        public Thread(ParameterizedThreadStart start, int maxStackSize) : this(maxStackSize)
        {
            if (start == null)
                UrtRuntime.ArgumentNull("start");
            startWith = start;
        }

        public int ManagedThreadId { get; }
        public bool IsAlive => started && !finished;
        public bool IsThreadPoolThread => InPool;

        public string Name
        {
            get => name;
            set => name = value;
        }

        public bool IsBackground
        {
            get => background;
            set
            {
                Sync.Enter();
                if (this != main && IsAlive && value != background)
                    foreground += value ? -1 : 1;
                background = value;
                Sync.Changed();
                Sync.Exit();
            }
        }

        public static Thread CurrentThread
        {
            get
            {
                if (!Sync.HasThreads)
                    return main;
                Threads.TlsGet(key, out ulong value);
                if (value != 0)
                    return Of(value);
                /* The first thread, or one that Posix.Threads has started */
                Thread t = Threads.Self() == 1 ? main : new Thread(0) { started = true, background = true };
                t.Know();
                Threads.TlsSet(key, Bits(t));
                return t;
            }
        }

        /// <summary>Works with the lock held.</summary>
        internal static bool CurrentPoolThread
        {
            get
            {
                Threads.TlsGet(key, out ulong value);
                return value != 0 && Of(value).InPool;
            }
        }

        private void Know()
        {
            Sync.Enter();
            try
            {
                known.Add(this);
            }
            finally
            {
                Sync.Exit();
            }
        }

        public void Start(object parameter)
        {
            if (startWith == null)
                throw new InvalidOperationException("The thread was created with a ThreadStart delegate that does not accept a parameter.");
            argument = parameter;
            Start();
        }

        public void Start()
        {
            if (!Sync.HasThreads)
                throw new NotSupportedException("This host has no threads.");
            Sync.Enter();
            bool again = started;
            started = true;
            if (!again && !background)
                foreground++;
            Sync.Exit();
            if (again)
                throw new ThreadStateException("Thread is running or terminated; it cannot restart.");
            Know();
            long id = Threads.Create(Memory.FunctionAddress("$thread"), Bits(this), stackSize);
            if (id > 0)
            {
                Threads.Detach((int)id);
                return;
            }
            Finish();
            throw new OutOfMemoryException("The host cannot start another thread.");
        }

        [SevmExport("$thread")]
        private static long Run(Thread t)
        {
            Threads.TlsSet(key, Bits(t));
            if (t.start != null)
                t.start();
            else
                t.startWith(t.argument);
            t.Finish();
            return 0;
        }

        private void Finish()
        {
            Sync.Enter();
            known.Remove(this);
            finished = true;
            if (!background)
                foreground--;
            Sync.Changed();
            Sync.Exit();
        }

        public void Join() => Join(Timeout.Infinite);
        public bool Join(TimeSpan timeout) => Join((int)timeout.TotalMilliseconds);

        public bool Join(int millisecondsTimeout)
        {
            long end = Clock.End(millisecondsTimeout);
            if (!started)
                throw new ThreadStateException("Thread has not been started.");
            Sync.Enter();
            try
            {
                while (!finished && Sync.Wait(end)) { }
                return finished;
            }
            finally
            {
                Sync.Exit();
            }
        }

        /// <summary>Called at the end of Main, if the program uses threads.</summary>
        internal static void WaitForOthers()
        {
            if (foreground == 0)
                return;
            Sync.Enter();
            while (foreground != 0)
                Sync.Wait(-1);
            Sync.Exit();
        }

        public static void Sleep(TimeSpan timeout) => Sleep((int)timeout.TotalMilliseconds);

        public static void Sleep(int millisecondsTimeout)
        {
            if (millisecondsTimeout < -1)
                UrtRuntime.ArgumentOutOfRange("millisecondsTimeout");
            if (millisecondsTimeout == 0)
                Yield();
            else if (millisecondsTimeout > 0)
                Clock.Sleep(millisecondsTimeout * 1000000L);
            else
                while (true)
                    Clock.Sleep(1000000000L);
        }

        public static bool Yield()
        {
            if (Sync.HasThreads)
                Threads.Yield();
            return Sync.HasThreads;
        }

        public static void SpinWait(int iterations)
        {
            for (int i = 0; i < iterations; i++) { }
        }

        public static void MemoryBarrier() => Interlocked.MemoryBarrier();
    }

    /// <summary>What the pool can run.</summary>
    internal abstract class Work
    {
        internal abstract void Run();
    }

    /// <summary>
    /// Threads that wait for work. There are as many busy ones as processors, and more while some of them wait for others.
    /// In a host without threads, the work waits until something waits for it, such as Task.Wait.
    /// </summary>
    public static class ThreadPool
    {
        private const int Most = 128;
        private static readonly Queue<Work> queue = new Queue<Work>();
        private static readonly int arrived = Sync.NewCondition();
        private static readonly int processors = Processors();
        private static int threads, idle, blocked;
        internal static int Usual => processors;

        [SevmSyscallExists(0x0009, 0x03)] private static extern bool KnowsProcessors();

        private static int Processors()
        {
            int count = KnowsProcessors() ? (int)Info.CpuCount() : 0;
            return count < 4 ? 4 : count;
        }

        private sealed class Callback : Work
        {
            private readonly WaitCallback callback;
            private readonly object state;

            internal Callback(WaitCallback callback, object state)
            {
                this.callback = callback;
                this.state = state;
            }

            internal override void Run() => callback(state);
        }

        public static bool QueueUserWorkItem(WaitCallback callBack) => QueueUserWorkItem(callBack, null);

        public static bool QueueUserWorkItem(WaitCallback callBack, object state)
        {
            if (callBack == null)
                UrtRuntime.ArgumentNull("callBack");
            Add(new Callback(callBack, state));
            return true;
        }

        internal static void Add(Work work)
        {
            Sync.Enter();
            queue.Enqueue(work);
            Help();
            Sync.Exit();
        }

        /* The lock is held. */
        private static void Help()
        {
            if (!Sync.HasThreads || queue.Count == 0)
                return;
            if (queue.Count <= idle)
            {
                Threads.CondSignal(arrived);
                return;
            }
            if (idle != 0)
                Threads.CondBroadcast(arrived);
            if (threads - blocked >= processors || threads >= Most)
                return;
            threads++;
            Sync.Exit();
            bool failed = false;
            try
            {
                new Thread(Serve, 0) { IsBackground = true, InPool = true }.Start();
            }
            catch (OutOfMemoryException)
            {
                failed = true;
            }
            Sync.Enter();
            if (!failed)
                return;
            if (--threads == 0)
                throw new OutOfMemoryException("The host cannot start another thread.");
        }

        private static void Serve()
        {
            while (true)
            {
                Sync.Enter();
                idle++;
                while (queue.Count == 0)
                    Sync.Wait(arrived, -1);
                idle--;
                Work work = queue.Dequeue();
                Sync.Exit();
                work.Run();
            }
        }

        /// <summary>A thread of the pool begins or ends to wait, so another one can work. The lock is held.</summary>
        internal static void Blocks(int change)
        {
            if (threads == 0 || !Thread.CurrentPoolThread)
                return;
            blocked += change;
            if (change > 0)
                Help();
        }

        /// <summary>The same for a thread that waits in a syscall.</summary>
        internal static void Waits(int change)
        {
            Sync.Enter();
            Blocks(change);
            Sync.Exit();
        }

        internal static bool IsEmpty => queue.Count == 0;

        /// <summary>In a host without threads. false: there is no work.</summary>
        internal static bool TryRunOne()
        {
            Timer.RunDue();
            if (queue.Count == 0)
                return false;
            queue.Dequeue().Run();
            return true;
        }

        /// <summary>Waits in a host without threads: runs work from the queue, or sleeps until the next timer. false: too late.</summary>
        internal static bool RunInstead(long end)
        {
            long next = Timer.RunDue();
            if (queue.Count != 0)
            {
                queue.Dequeue().Run();
                return true;
            }
            if (end == 0)
                return false;
            if (next == -1 && end == -1)
                throw new InvalidOperationException("This wait would never end, because the host has no threads and there is no work left.");
            long until = next == -1 || (end != -1 && end < next) ? end : next, left = until - Clock.Now();
            if (left > 0)
                Clock.Sleep(left);
            return until != end;
        }
    }

    /// <summary>One thread waits for the next timer, and the pool runs the callbacks.</summary>
    public sealed class Timer : IDisposable
    {
        private static readonly SortedSet<Timer> waiting = new SortedSet<Timer>(new ByTime());
        private static readonly int changed = Sync.NewCondition();
        private static bool served;
        private static long last;

        private readonly TimerCallback callback;
        private readonly object state;
        private readonly long id = Interlocked.Increment(ref last);
        private long due = -1, period;

        private sealed class ByTime : IComparer<Timer>
        {
            public int Compare(Timer a, Timer b) => a.due != b.due ? a.due.CompareTo(b.due) : a.id.CompareTo(b.id);
        }

        private sealed class Tick : Work
        {
            internal Timer Timer;
            internal override void Run() => Timer.callback(Timer.state);
        }

        public Timer(TimerCallback callback) : this(callback, null, -1, -1) { }
        public Timer(TimerCallback callback, object state, int dueTime, int period) : this(callback, state, (long)dueTime, period) { }
        public Timer(TimerCallback callback, object state, TimeSpan dueTime, TimeSpan period)
            : this(callback, state, (long)dueTime.TotalMilliseconds, (long)period.TotalMilliseconds) { }

        public Timer(TimerCallback callback, object state, long dueTime, long period)
        {
            if (callback == null)
                UrtRuntime.ArgumentNull("callback");
            this.callback = callback;
            this.state = state;
            Change(dueTime, period);
        }

        public bool Change(TimeSpan dueTime, TimeSpan period) => Change((long)dueTime.TotalMilliseconds, (long)period.TotalMilliseconds);
        public bool Change(int dueTime, int period) => Change((long)dueTime, period);

        public bool Change(long dueTime, long period)
        {
            long end = Clock.End(dueTime, "dueTime");
            if (period < -1)
                UrtRuntime.ArgumentOutOfRange("period");
            if (dueTime == 0)
                end = Clock.Now();
            bool start = false;
            Sync.Enter();
            if (due != -1)
                waiting.Remove(this);
            due = end;
            this.period = period > 0 ? period * 1000000 : 0;
            if (end != -1)
            {
                waiting.Add(this);
                if (Sync.HasThreads)
                {
                    start = !served;
                    served = true;
                    Threads.CondSignal(changed);
                }
            }
            Sync.Exit();
            if (start)
                new Thread(Serve, 0) { IsBackground = true }.Start();
            return true;
        }

        public void Dispose() => Change(-1, -1);

        private static void Serve()
        {
            Sync.Enter();
            while (true)
            {
                Sync.Exit();
                RunDue();
                Sync.Enter();
                Sync.Wait(changed, waiting.Count == 0 ? -1 : waiting.Min.due);
            }
        }

        /// <summary>Gives the pool what is due. Returns when the next one is, or -1.</summary>
        internal static long RunDue()
        {
            while (true)
            {
                Sync.Enter();
                Timer t = waiting.Count == 0 ? null : waiting.Min;
                long next = t == null ? -1 : t.due;
                bool run = t != null && next <= Clock.Now();
                if (run)
                {
                    waiting.Remove(t);
                    t.due = t.period == 0 ? -1 : next + t.period;
                    if (t.due != -1)
                        waiting.Add(t);
                }
                Sync.Exit();
                if (!run)
                    return next;
                ThreadPool.Add(new Tick { Timer = t });
            }
        }
    }

    /// <summary>A value for each thread.</summary>
    public class ThreadLocal<T> : IDisposable
    {
        private sealed class Cell { internal T Value; }

        private readonly Func<T> factory;

        public ThreadLocal() { }

        public ThreadLocal(Func<T> valueFactory)
        {
            if (valueFactory == null)
                UrtRuntime.ArgumentNull("valueFactory");
            factory = valueFactory;
        }

        private Cell Find()
        {
            Dictionary<object, object> locals = Thread.CurrentThread.Locals;
            return locals != null && locals.TryGetValue(this, out object cell) ? (Cell)cell : null;
        }

        public bool IsValueCreated => Find() != null;

        public T Value
        {
            get
            {
                Cell cell = Find();
                if (cell != null)
                    return cell.Value;
                T value = factory == null ? default(T) : factory();
                Value = value;
                return value;
            }
            set
            {
                Cell cell = Find();
                if (cell == null)
                {
                    Thread t = Thread.CurrentThread;
                    if (t.Locals == null)
                        t.Locals = new Dictionary<object, object>();
                    t.Locals[this] = cell = new Cell();
                }
                cell.Value = value;
            }
        }

        public void Dispose()
        {
            Dictionary<object, object> locals = Thread.CurrentThread.Locals;
            if (locals != null)
                locals.Remove(this);
        }

        public override string ToString() => Value.ToString();
    }
}
