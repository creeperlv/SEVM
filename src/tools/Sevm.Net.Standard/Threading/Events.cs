using System.Collections.Generic;
using System.Threading.Tasks;

namespace System.Threading
{
    public enum EventResetMode { AutoReset, ManualReset }

    public class AbandonedMutexException : SystemException
    {
        public AbandonedMutexException() : base("The wait completed due to an abandoned mutex.") { }
    }

    public class SemaphoreFullException : SystemException
    {
        public SemaphoreFullException() : base("Adding the specified count to the semaphore would cause it to exceed its maximum count.") { }
        public SemaphoreFullException(string message) : base(message) { }
    }

    public class LockRecursionException : Exception
    {
        public LockRecursionException(string message) : base(message) { }
    }

    /// <summary>Something that a thread can wait for. All of them belong to this process.</summary>
    public abstract class WaitHandle : IDisposable
    {
        public const int WaitTimeout = 258;

        /* Both with the lock held. Take is only called if IsOpen was true. */
        internal abstract bool IsOpen { get; }
        internal abstract void Take();

        private static int Wait(WaitHandle[] handles, bool all, int millisecondsTimeout)
        {
            if (handles == null)
                UrtRuntime.ArgumentNull("waitHandles");
            foreach (WaitHandle h in handles)
                if (h == null)
                    UrtRuntime.ArgumentNull("waitHandles");
            long end = Clock.End(millisecondsTimeout);
            Thread t = Thread.CurrentThread; /* a Mutex asks for it with the lock held */
            Sync.Enter();
            try
            {
                while (true)
                {
                    int open = 0;
                    for (int i = 0; i < handles.Length; i++)
                    {
                        if (!handles[i].IsOpen)
                            continue;
                        open++;
                        if (all)
                            continue;
                        handles[i].Take();
                        return i;
                    }
                    if (all && open == handles.Length)
                    {
                        foreach (WaitHandle h in handles)
                            h.Take();
                        return 0;
                    }
                    if (!Sync.Wait(end))
                        return WaitTimeout;
                }
            }
            finally
            {
                Sync.Exit();
            }
        }

        public virtual bool WaitOne() => WaitOne(Timeout.Infinite);
        public virtual bool WaitOne(int millisecondsTimeout) => Wait(new[] { this }, false, millisecondsTimeout) == 0;
        public virtual bool WaitOne(TimeSpan timeout) => WaitOne((int)timeout.TotalMilliseconds);
        public static bool WaitAll(WaitHandle[] waitHandles) => WaitAll(waitHandles, Timeout.Infinite);
        public static bool WaitAll(WaitHandle[] waitHandles, int millisecondsTimeout) => Wait(waitHandles, true, millisecondsTimeout) == 0;
        public static int WaitAny(WaitHandle[] waitHandles) => WaitAny(waitHandles, Timeout.Infinite);
        public static int WaitAny(WaitHandle[] waitHandles, int millisecondsTimeout) => Wait(waitHandles, false, millisecondsTimeout);

        public virtual void Close() => Dispose();
        public void Dispose() => Dispose(true);
        protected virtual void Dispose(bool explicitDisposing) { }
    }

    public class EventWaitHandle : WaitHandle
    {
        private readonly bool manual;
        private bool open;

        public EventWaitHandle(bool initialState, EventResetMode mode)
        {
            open = initialState;
            manual = mode == EventResetMode.ManualReset;
        }

        internal override bool IsOpen => open;
        internal override void Take() => open = manual;

        public bool Set()
        {
            Sync.Enter();
            open = true;
            Sync.Changed();
            Sync.Exit();
            return true;
        }

        public bool Reset()
        {
            Sync.Enter();
            open = false;
            Sync.Exit();
            return true;
        }
    }

    public sealed class ManualResetEvent : EventWaitHandle
    {
        public ManualResetEvent(bool initialState) : base(initialState, EventResetMode.ManualReset) { }
    }

    public sealed class AutoResetEvent : EventWaitHandle
    {
        public AutoResetEvent(bool initialState) : base(initialState, EventResetMode.AutoReset) { }
    }

    public class ManualResetEventSlim : IDisposable
    {
        private readonly ManualResetEvent handle;
        private bool open;

        public ManualResetEventSlim() : this(false) { }
        public ManualResetEventSlim(bool initialState)
        {
            open = initialState;
            handle = new ManualResetEvent(initialState);
        }
        public ManualResetEventSlim(bool initialState, int spinCount) : this(initialState) { }

        public bool IsSet => Volatile.Read(ref open);
        public WaitHandle WaitHandle => handle;

        public void Set()
        {
            Volatile.Write(ref open, true);
            handle.Set();
        }

        public void Reset()
        {
            Volatile.Write(ref open, false);
            handle.Reset();
        }

        public void Wait() => handle.WaitOne();
        public bool Wait(int millisecondsTimeout) => handle.WaitOne(millisecondsTimeout);
        public bool Wait(TimeSpan timeout) => handle.WaitOne(timeout);
        public void Wait(CancellationToken cancellationToken) => Wait(Timeout.Infinite, cancellationToken);

        public bool Wait(int millisecondsTimeout, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!cancellationToken.CanBeCanceled)
                return Wait(millisecondsTimeout);
            int first = WaitHandle.WaitAny(new[] { handle, cancellationToken.WaitHandle }, millisecondsTimeout);
            if (first == 1)
                cancellationToken.ThrowIfCancellationRequested();
            return first == 0;
        }

        public void Dispose() { }
    }

    /// <summary>A lock that a thread can take several times. It has no name for other processes.</summary>
    public sealed class Mutex : WaitHandle
    {
        private Thread owner;
        private int depth;

        public Mutex() : this(false) { }
        public Mutex(bool initiallyOwned)
        {
            if (initiallyOwned)
                WaitOne();
        }

        internal override bool IsOpen => depth == 0 || owner == Thread.CurrentThread;

        internal override void Take()
        {
            owner = Thread.CurrentThread;
            depth++;
        }

        public void ReleaseMutex()
        {
            Thread t = Thread.CurrentThread;
            Sync.Enter();
            bool mine = depth != 0 && owner == t;
            if (mine && --depth == 0)
            {
                owner = null;
                Sync.Changed();
            }
            Sync.Exit();
            if (!mine)
                throw new ApplicationException("Object synchronization method was called from an unsynchronized block of code.");
        }
    }

    public sealed class Semaphore : WaitHandle
    {
        private readonly int maximum;
        private int count;

        public Semaphore(int initialCount, int maximumCount)
        {
            if (initialCount < 0)
                UrtRuntime.ArgumentOutOfRange("initialCount");
            if (maximumCount < 1)
                UrtRuntime.ArgumentOutOfRange("maximumCount");
            if (initialCount > maximumCount)
                throw new ArgumentException("The initial count for the semaphore must be greater than or equal to zero and less than the maximum count.");
            count = initialCount;
            maximum = maximumCount;
        }

        internal override bool IsOpen => count > 0;
        internal override void Take() => count--;
        public int Release() => Release(1);

        public int Release(int releaseCount)
        {
            if (releaseCount < 1)
                UrtRuntime.ArgumentOutOfRange("releaseCount");
            Sync.Enter();
            int before = count;
            bool full = releaseCount > maximum - before;
            if (!full)
            {
                count += releaseCount;
                Sync.Changed();
            }
            Sync.Exit();
            if (full)
                throw new SemaphoreFullException();
            return before;
        }
    }

    public class SemaphoreSlim : IDisposable
    {
        private readonly int maximum;
        private int count;
        private readonly LinkedList<TaskCompletionSource<bool>> tasks = new LinkedList<TaskCompletionSource<bool>>();

        public SemaphoreSlim(int initialCount) : this(initialCount, Int32.MaxValue) { }

        public SemaphoreSlim(int initialCount, int maxCount)
        {
            if (initialCount < 0 || initialCount > maxCount)
                UrtRuntime.ArgumentOutOfRange("initialCount");
            if (maxCount <= 0)
                UrtRuntime.ArgumentOutOfRange("maxCount");
            count = initialCount;
            maximum = maxCount;
        }

        public int CurrentCount => Volatile.Read(ref count);

        public void Wait() => Wait(Timeout.Infinite, CancellationToken.None);
        public void Wait(CancellationToken cancellationToken) => Wait(Timeout.Infinite, cancellationToken);
        public bool Wait(int millisecondsTimeout) => Wait(millisecondsTimeout, CancellationToken.None);
        public bool Wait(TimeSpan timeout) => Wait((int)timeout.TotalMilliseconds, CancellationToken.None);

        public bool Wait(int millisecondsTimeout, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            long end = Clock.End(millisecondsTimeout);
            CancellationTokenRegistration wake = cancellationToken.Register(Wake);
            Sync.Enter();
            bool open;
            try
            {
                while (count == 0 && !cancellationToken.IsCancellationRequested && Sync.Wait(end)) { }
                open = count != 0;
                if (open)
                    count--;
            }
            finally
            {
                Sync.Exit();
            }
            wake.Dispose();
            if (!open)
                cancellationToken.ThrowIfCancellationRequested();
            return open;
        }

        private static void Wake()
        {
            Sync.Enter();
            Sync.Changed();
            Sync.Exit();
        }

        public Task WaitAsync() => WaitAsync(Timeout.Infinite, CancellationToken.None);
        public Task WaitAsync(CancellationToken cancellationToken) => WaitAsync(Timeout.Infinite, cancellationToken);
        public Task<bool> WaitAsync(int millisecondsTimeout) => WaitAsync(millisecondsTimeout, CancellationToken.None);
        public Task<bool> WaitAsync(TimeSpan timeout) => WaitAsync((int)timeout.TotalMilliseconds, CancellationToken.None);

        public Task<bool> WaitAsync(int millisecondsTimeout, CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
                return Task.FromCanceled<bool>(cancellationToken);
            Clock.End(millisecondsTimeout);
            var source = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Sync.Enter();
            bool open = count != 0;
            LinkedListNode<TaskCompletionSource<bool>> node = null;
            if (open)
                count--;
            else if (millisecondsTimeout != 0)
                node = tasks.AddLast(source);
            Sync.Exit();
            if (node == null)
                return Task.FromResult(open);
            if (millisecondsTimeout > 0 || cancellationToken.CanBeCanceled)
                Limit(node, millisecondsTimeout, cancellationToken);
            return source.Task;
        }

        private void Limit(LinkedListNode<TaskCompletionSource<bool>> node, int milliseconds, CancellationToken token)
        {
            Timer timer = milliseconds > 0 ? new Timer(_ => { if (GiveUp(node)) node.Value.TrySetResult(false); }, null, milliseconds, -1) : null;
            CancellationTokenRegistration registration = token.Register(() => { if (GiveUp(node)) node.Value.TrySetCanceled(token); });
            node.Value.Task.ContinueWith(_ =>
            {
                if (timer != null)
                    timer.Dispose();
                registration.Dispose();
            }, TaskContinuationOptions.ExecuteSynchronously);
        }

        private bool GiveUp(LinkedListNode<TaskCompletionSource<bool>> node)
        {
            Sync.Enter();
            bool waits = node.List != null;
            if (waits)
                tasks.Remove(node);
            Sync.Exit();
            return waits;
        }

        public int Release() => Release(1);

        public int Release(int releaseCount)
        {
            if (releaseCount < 1)
                UrtRuntime.ArgumentOutOfRange("releaseCount");
            Sync.Enter();
            int before = count;
            bool full = releaseCount > maximum - before;
            List<TaskCompletionSource<bool>> open = null;
            if (!full)
            {
                count += releaseCount;
                while (count != 0 && tasks.Count != 0)
                {
                    if (open == null)
                        open = new List<TaskCompletionSource<bool>>();
                    open.Add(tasks.First.Value);
                    tasks.RemoveFirst();
                    count--;
                }
                Sync.Changed();
            }
            Sync.Exit();
            if (full)
                throw new SemaphoreFullException();
            if (open != null)
                foreach (TaskCompletionSource<bool> t in open)
                    t.TrySetResult(true);
            return before;
        }

        public void Dispose() { }
    }

    public class CountdownEvent : IDisposable
    {
        private readonly ManualResetEvent zero;
        private int count;

        public CountdownEvent(int initialCount)
        {
            if (initialCount < 0)
                UrtRuntime.ArgumentOutOfRange("initialCount");
            InitialCount = count = initialCount;
            zero = new ManualResetEvent(initialCount == 0);
        }

        public int InitialCount { get; private set; }
        public int CurrentCount => Volatile.Read(ref count);
        public bool IsSet => CurrentCount == 0;
        public WaitHandle WaitHandle => zero;

        public bool Signal() => Signal(1);

        public bool Signal(int signalCount)
        {
            if (signalCount <= 0)
                UrtRuntime.ArgumentOutOfRange("signalCount");
            Sync.Enter();
            bool ok = signalCount <= count;
            if (ok)
                count -= signalCount;
            bool done = ok && count == 0;
            Sync.Exit();
            if (!ok)
                throw new InvalidOperationException("Invalid attempt made to decrement the event's count below zero.");
            if (done)
                zero.Set();
            return done;
        }

        public void AddCount() => AddCount(1);

        public void AddCount(int signalCount)
        {
            if (!TryAddCount(signalCount))
                throw new InvalidOperationException("The event is already signaled and cannot be incremented.");
        }

        public bool TryAddCount() => TryAddCount(1);

        public bool TryAddCount(int signalCount)
        {
            if (signalCount <= 0)
                UrtRuntime.ArgumentOutOfRange("signalCount");
            Sync.Enter();
            bool ok = count != 0;
            if (ok)
                count += signalCount;
            Sync.Exit();
            return ok;
        }

        public void Reset() => Reset(InitialCount);

        public void Reset(int count)
        {
            if (count < 0)
                UrtRuntime.ArgumentOutOfRange("count");
            Volatile.Write(ref this.count, count);
            InitialCount = count;
            if (count == 0)
                zero.Set();
            else
                zero.Reset();
        }

        public void Wait() => zero.WaitOne();
        public bool Wait(int millisecondsTimeout) => zero.WaitOne(millisecondsTimeout);
        public bool Wait(TimeSpan timeout) => zero.WaitOne(timeout);
        public void Dispose() { }
    }

    public class BarrierPostPhaseException : Exception
    {
        public BarrierPostPhaseException(Exception innerException) : base("The postPhaseAction failed with an exception.", innerException) { }
    }

    /// <summary>Threads that wait for each other at the end of every phase.</summary>
    public class Barrier : IDisposable
    {
        private readonly Action<Barrier> after;
        private int participants, arrived;
        private bool busy; /* `after` runs */
        private Exception error;

        public Barrier(int participantCount) : this(participantCount, null) { }

        public Barrier(int participantCount, Action<Barrier> postPhaseAction)
        {
            if (participantCount < 0 || participantCount > 32767)
                UrtRuntime.ArgumentOutOfRange("participantCount");
            participants = participantCount;
            after = postPhaseAction;
        }

        public int ParticipantCount => participants;
        public int ParticipantsRemaining => participants - arrived;
        public long CurrentPhaseNumber { get; private set; }

        public long AddParticipant()
        {
            Sync.Enter();
            participants++;
            long phase = CurrentPhaseNumber;
            Sync.Exit();
            return phase;
        }

        public void RemoveParticipant()
        {
            Sync.Enter();
            participants--;
            Finish();
            Sync.Exit();
        }

        /* The last one runs the action without the lock. */
        private void Finish()
        {
            if (arrived == 0 || arrived < participants || busy)
                return;
            error = null;
            if (after != null)
            {
                busy = true;
                Sync.Exit();
                Exception e = null;
                try
                {
                    after(this);
                }
                catch (Exception x)
                {
                    e = x;
                }
                Sync.Enter();
                error = e;
                busy = false;
            }
            arrived = 0;
            CurrentPhaseNumber++;
            Sync.Changed();
        }

        public void SignalAndWait() => SignalAndWait(Timeout.Infinite);

        public bool SignalAndWait(int millisecondsTimeout)
        {
            long end = Clock.End(millisecondsTimeout);
            Sync.Enter();
            Exception failed = null;
            bool done;
            try
            {
                if (participants == 0)
                    throw new InvalidOperationException("The barrier has no registered participants.");
                long phase = CurrentPhaseNumber;
                arrived++;
                Finish();
                while (phase == CurrentPhaseNumber && Sync.Wait(busy ? -1 : end)) { }
                done = phase != CurrentPhaseNumber;
                if (done)
                    failed = error;
                else
                    arrived--;
            }
            finally
            {
                Sync.Exit();
            }
            if (failed != null)
                throw new BarrierPostPhaseException(failed);
            return done;
        }

        public void Dispose() { }
    }

    public enum LockRecursionPolicy { NoRecursion, SupportsRecursion }

    /// <summary>Many readers or one writer. A writer that waits comes before new readers.</summary>
    public class ReaderWriterLockSlim : IDisposable
    {
        private readonly Dictionary<Thread, int> readers = new Dictionary<Thread, int>();
        private Thread writer, upgradeable;
        private int depth, upgradeableDepth, waitingWriters;

        public ReaderWriterLockSlim() : this(LockRecursionPolicy.NoRecursion) { }
        public ReaderWriterLockSlim(LockRecursionPolicy recursionPolicy) { RecursionPolicy = recursionPolicy; }

        public LockRecursionPolicy RecursionPolicy { get; }
        public int CurrentReadCount => readers.Count;
        public bool IsWriteLockHeld => writer == Thread.CurrentThread;
        public bool IsUpgradeableReadLockHeld => upgradeable == Thread.CurrentThread;

        public bool IsReadLockHeld
        {
            get
            {
                Thread t = Thread.CurrentThread;
                Sync.Enter();
                bool result = readers.ContainsKey(t);
                Sync.Exit();
                return result;
            }
        }

        private void NoRecursion(bool held)
        {
            if (held && RecursionPolicy == LockRecursionPolicy.NoRecursion)
                throw new LockRecursionException("Recursive lock acquisitions are not allowed in this mode.");
        }

        public void EnterReadLock() => TryEnterReadLock(Timeout.Infinite);
        public void EnterWriteLock() => TryEnterWriteLock(Timeout.Infinite);
        public void EnterUpgradeableReadLock() => TryEnterUpgradeableReadLock(Timeout.Infinite);
        public bool TryEnterReadLock(TimeSpan timeout) => TryEnterReadLock((int)timeout.TotalMilliseconds);
        public bool TryEnterWriteLock(TimeSpan timeout) => TryEnterWriteLock((int)timeout.TotalMilliseconds);

        public bool TryEnterReadLock(int millisecondsTimeout)
        {
            long end = Clock.End(millisecondsTimeout);
            Thread t = Thread.CurrentThread;
            Sync.Enter();
            try
            {
                bool again = readers.TryGetValue(t, out int count);
                NoRecursion(again || writer == t);
                while (!again && writer != t && upgradeable != t && (writer != null || waitingWriters != 0))
                    if (!Sync.Wait(end))
                        return false;
                readers[t] = count + 1;
                return true;
            }
            finally
            {
                Sync.Exit();
            }
        }

        public bool TryEnterUpgradeableReadLock(int millisecondsTimeout)
        {
            long end = Clock.End(millisecondsTimeout);
            Thread t = Thread.CurrentThread;
            Sync.Enter();
            try
            {
                NoRecursion(upgradeable == t || writer == t || readers.ContainsKey(t));
                while (upgradeable != t && writer != t && (upgradeable != null || writer != null || waitingWriters != 0))
                    if (!Sync.Wait(end))
                        return false;
                upgradeable = t;
                upgradeableDepth++;
                return true;
            }
            finally
            {
                Sync.Exit();
            }
        }

        public bool TryEnterWriteLock(int millisecondsTimeout)
        {
            long end = Clock.End(millisecondsTimeout);
            Thread t = Thread.CurrentThread;
            Sync.Enter();
            try
            {
                NoRecursion(writer == t);
                if (readers.ContainsKey(t) && writer != t)
                    throw new LockRecursionException("Write lock may not be acquired with read lock held. This pattern is prone to deadlocks. Please ensure that read locks are released before taking a write lock. If an upgrade is necessary, use an upgrade lock in place of the read lock.");
                waitingWriters++;
                try
                {
                    while (writer != t && (writer != null || readers.Count != 0 || (upgradeable != null && upgradeable != t)))
                        if (!Sync.Wait(end))
                            return false;
                }
                finally
                {
                    waitingWriters--;
                    Sync.Changed();
                }
                writer = t;
                depth++;
                return true;
            }
            finally
            {
                Sync.Exit();
            }
        }

        private static void NotHeld() => throw new SynchronizationLockException("The lock is being released without being held.");

        public void ExitReadLock()
        {
            Thread t = Thread.CurrentThread;
            Sync.Enter();
            try
            {
                if (!readers.TryGetValue(t, out int count))
                    NotHeld();
                if (count == 1)
                    readers.Remove(t);
                else
                    readers[t] = count - 1;
                Sync.Changed();
            }
            finally
            {
                Sync.Exit();
            }
        }

        public void ExitUpgradeableReadLock()
        {
            Thread t = Thread.CurrentThread;
            Sync.Enter();
            try
            {
                if (upgradeable != t)
                    NotHeld();
                if (--upgradeableDepth == 0)
                    upgradeable = null;
                Sync.Changed();
            }
            finally
            {
                Sync.Exit();
            }
        }

        public void ExitWriteLock()
        {
            Thread t = Thread.CurrentThread;
            Sync.Enter();
            try
            {
                if (writer != t)
                    NotHeld();
                if (--depth == 0)
                    writer = null;
                Sync.Changed();
            }
            finally
            {
                Sync.Exit();
            }
        }

        public void Dispose() { }
    }
}
