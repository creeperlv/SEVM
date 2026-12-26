using System.Collections.Generic;

namespace System.Threading.Tasks
{
    public class ParallelOptions
    {
        private int most = -1;

        public CancellationToken CancellationToken { get; set; }
        public TaskScheduler TaskScheduler { get; set; }

        public int MaxDegreeOfParallelism
        {
            get => most;
            set
            {
                if (value == 0 || value < -1)
                    UrtRuntime.ArgumentOutOfRange("MaxDegreeOfParallelism");
                most = value;
            }
        }
    }

    public struct ParallelLoopResult
    {
        public bool IsCompleted { get; internal set; }
        public long? LowestBreakIteration { get; internal set; }
    }

    public class ParallelLoopState
    {
        private long broken = Int64.MaxValue;
        internal Flag Stopped;
        private List<Exception> errors;

        /* Changed with the lock, read without it */
        internal long Broken /* the lowest index with Break */
        {
            get => Volatile.Read(ref broken);
            private set => Volatile.Write(ref broken, value);
        }
        internal List<Exception> Errors
        {
            get => Volatile.Read(ref errors);
            set => Volatile.Write(ref errors, value);
        }

        internal ParallelLoopState() { }
        public bool IsStopped => Stopped.On;
        public bool IsExceptional => Errors != null;
        public long? LowestBreakIteration => Broken == Int64.MaxValue ? (long?)null : Broken;
        public bool ShouldExitCurrentIteration => IsStopped || IsExceptional || Broken != Int64.MaxValue;
        public void Stop() => Stopped.On = true;

        /* Which index this is, is only known to the thread that runs it. */
        internal Dictionary<Thread, long> Current = new Dictionary<Thread, long>();

        public void Break()
        {
            Thread t = Thread.CurrentThread;
            Sync.Enter();
            long i = Current[t];
            if (i < Broken)
                Broken = i;
            Sync.Exit();
        }
    }

    /// <summary>Loops on the threads of the pool and on the one that calls. Without threads, on this one alone.</summary>
    public static class Parallel
    {
        private static ParallelLoopResult Loop(long from, long to, ParallelOptions options, Action<long, ParallelLoopState> body)
        {
            CancellationToken token = options == null ? default(CancellationToken) : options.CancellationToken;
            token.ThrowIfCancellationRequested();
            var state = new ParallelLoopState();
            long next = from;
            Action work = () =>
            {
                Thread t = Thread.CurrentThread;
                Sync.Enter();
                bool nested = state.Current.TryGetValue(t, out long outer);
                Sync.Exit();
                while (!token.IsCancellationRequested && !state.IsStopped && !state.IsExceptional)
                {
                    long i = Interlocked.Increment(ref next) - 1;
                    if (i >= to || i > state.Broken)
                        break;
                    Sync.Enter();
                    state.Current[t] = i;
                    Sync.Exit();
                    try
                    {
                        body(i, state);
                    }
                    catch (Exception e)
                    {
                        Sync.Enter();
                        if (state.Errors == null)
                            state.Errors = new List<Exception>();
                        state.Errors.Add(e);
                        Sync.Exit();
                    }
                }
                Sync.Enter();
                if (nested)
                    state.Current[t] = outer;
                else
                    state.Current.Remove(t);
                Sync.Exit();
            };
            long others = Math.Min(ThreadPool.Usual, to - from) - 1;
            if (options != null && options.MaxDegreeOfParallelism != -1)
                others = Math.Min(others, options.MaxDegreeOfParallelism - 1);
            var tasks = new Task[Sync.HasThreads && others > 0 ? (int)others : 0];
            for (int i = 0; i < tasks.Length; i++)
                tasks[i] = Task.Run(work);
            work();
            Task.WaitAll(tasks);
            if (state.Errors != null)
                throw new AggregateException(state.Errors.ToArray());
            token.ThrowIfCancellationRequested();
            return new ParallelLoopResult { IsCompleted = !state.Stopped.On && state.Broken == Int64.MaxValue, LowestBreakIteration = state.LowestBreakIteration };
        }

        private static void Check(object body, string name = "body")
        {
            if (body == null)
                UrtRuntime.ArgumentNull(name);
        }

        public static ParallelLoopResult For(int fromInclusive, int toExclusive, Action<int> body) => For(fromInclusive, toExclusive, null, body);

        public static ParallelLoopResult For(int fromInclusive, int toExclusive, ParallelOptions parallelOptions, Action<int> body)
        {
            Check(body);
            return Loop(fromInclusive, toExclusive, parallelOptions, (i, s) => body((int)i));
        }

        public static ParallelLoopResult For(int fromInclusive, int toExclusive, Action<int, ParallelLoopState> body)
        {
            Check(body);
            return Loop(fromInclusive, toExclusive, null, (i, s) => body((int)i, s));
        }

        public static ParallelLoopResult For(long fromInclusive, long toExclusive, Action<long> body)
        {
            Check(body);
            return Loop(fromInclusive, toExclusive, null, (i, s) => body(i));
        }

        public static ParallelLoopResult ForEach<TSource>(IEnumerable<TSource> source, Action<TSource> body) => ForEach(source, null, body);

        public static ParallelLoopResult ForEach<TSource>(IEnumerable<TSource> source, ParallelOptions parallelOptions, Action<TSource> body)
        {
            Check(source, "source");
            Check(body);
            var items = new List<TSource>(source);
            return Loop(0, items.Count, parallelOptions, (i, s) => body(items[(int)i]));
        }

        public static ParallelLoopResult ForEach<TSource>(IEnumerable<TSource> source, Action<TSource, ParallelLoopState> body)
        {
            Check(source, "source");
            Check(body);
            var items = new List<TSource>(source);
            return Loop(0, items.Count, null, (i, s) => body(items[(int)i], s));
        }

        public static void Invoke(params Action[] actions) => Invoke(null, actions);

        public static void Invoke(ParallelOptions parallelOptions, params Action[] actions)
        {
            Check(actions, "actions");
            foreach (Action a in actions)
                if (a == null)
                    throw new ArgumentException("One of the actions was null.");
            var errors = new List<Exception>();
            Loop(0, actions.Length, parallelOptions, (i, s) =>
            {
                try
                {
                    actions[(int)i]();
                }
                catch (Exception e)
                {
                    Sync.Enter();
                    errors.Add(e);
                    Sync.Exit();
                }
            });
            if (errors.Count != 0)
                throw new AggregateException(errors.ToArray());
        }
    }
}
