using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

namespace System.Threading.Tasks
{
    public enum TaskStatus { Created, WaitingForActivation, WaitingToRun, Running, WaitingForChildrenToComplete, RanToCompletion, Canceled, Faulted }

    [Flags]
    public enum TaskCreationOptions { None = 0, PreferFairness = 1, LongRunning = 2, AttachedToParent = 4, DenyChildAttach = 8, HideScheduler = 16, RunContinuationsAsynchronously = 64 }

    [Flags]
    public enum TaskContinuationOptions
    {
        None = 0, PreferFairness = 1, LongRunning = 2, AttachedToParent = 4, DenyChildAttach = 8, HideScheduler = 16, LazyCancellation = 32,
        RunContinuationsAsynchronously = 64, NotOnRanToCompletion = 0x10000, NotOnFaulted = 0x20000, NotOnCanceled = 0x40000,
        OnlyOnRanToCompletion = NotOnFaulted | NotOnCanceled, OnlyOnFaulted = NotOnRanToCompletion | NotOnCanceled,
        OnlyOnCanceled = NotOnRanToCompletion | NotOnFaulted, ExecuteSynchronously = 0x80000
    }

    public class TaskCanceledException : OperationCanceledException
    {
        public TaskCanceledException() : base("A task was canceled.") { }
        public TaskCanceledException(string message) : base(message) { }
        public TaskCanceledException(string message, Exception innerException) : base(message, innerException) { }
        public TaskCanceledException(string message, Exception innerException, CancellationToken token) : base(message, innerException, token) { }
        public TaskCanceledException(Task task) : base("A task was canceled.", task == null ? default(CancellationToken) : task.Token) { Task = task; }
        public Task Task { get; }
    }

    /// <summary>There is only the one of the thread pool.</summary>
    public sealed class TaskScheduler
    {
        private TaskScheduler() { }
        public static TaskScheduler Default { get; } = new TaskScheduler();
        public static TaskScheduler Current => Default;
    }

    /// <summary>What happens when a task ends. They form a list.</summary>
    internal abstract class Continuation : Work
    {
        internal Continuation Next;
        internal bool Inline;
    }

    internal sealed class ActionContinuation : Continuation
    {
        private readonly Action action;

        internal ActionContinuation(Action action, bool inline)
        {
            this.action = action;
            Inline = inline;
        }

        internal override void Run() => action();
    }

    public class Task : IDisposable
    {
        private const int MostNested = 32; /* continuations that run inside of each other */

        private int status;
        private Continuation first, last;
        private Exception[] errors; /* those of a failed task, or the one that canceled it */
        private readonly Action action;
        private readonly Action<object> actionWith;
        private CancellationToken token;
        internal Action Next; /* of an `async` method */

        /// <summary>One that something else completes.</summary>
        internal Task() { status = (int)TaskStatus.WaitingForActivation; }

        /// <summary>One with code in a derived class.</summary>
        internal Task(object state, CancellationToken token, TaskCreationOptions options)
        {
            if ((options & TaskCreationOptions.AttachedToParent) != 0)
                throw new NotSupportedException("Tasks that are attached to a parent are not supported.");
            AsyncState = state;
            CreationOptions = options;
            this.token = token;
        }

        public Task(Action action) : this(action, CancellationToken.None, TaskCreationOptions.None) { }
        public Task(Action action, CancellationToken cancellationToken) : this(action, cancellationToken, TaskCreationOptions.None) { }
        public Task(Action action, TaskCreationOptions creationOptions) : this(action, CancellationToken.None, creationOptions) { }

        public Task(Action action, CancellationToken cancellationToken, TaskCreationOptions creationOptions) : this((object)null, cancellationToken, creationOptions)
        {
            if (action == null)
                UrtRuntime.ArgumentNull("action");
            this.action = action;
        }

        public Task(Action<object> action, object state) : this(action, state, CancellationToken.None, TaskCreationOptions.None) { }

        public Task(Action<object> action, object state, CancellationToken cancellationToken, TaskCreationOptions creationOptions) : this(state, cancellationToken, creationOptions)
        {
            if (action == null)
                UrtRuntime.ArgumentNull("action");
            actionWith = action;
        }

        /* A finished one */
        internal Task(TaskStatus status, Exception error, CancellationToken token)
        {
            this.status = (int)status;
            this.token = token;
            if (error != null)
                errors = new[] { error };
        }

        private static int lastId;
        private int id;

        public int Id
        {
            get
            {
                if (id == 0)
                    Interlocked.CompareExchange(ref id, Interlocked.Increment(ref lastId), 0);
                return id;
            }
        }

        public TaskStatus Status => (TaskStatus)Volatile.Read(ref status);
        public bool IsCompleted => Status >= TaskStatus.RanToCompletion;
        public bool IsCompletedSuccessfully => Status == TaskStatus.RanToCompletion;
        public bool IsCanceled => Status == TaskStatus.Canceled;
        public bool IsFaulted => Status == TaskStatus.Faulted;
        public AggregateException Exception => IsFaulted ? new AggregateException(errors) : null;
        public object AsyncState { get; internal set; }
        public TaskCreationOptions CreationOptions { get; internal set; }
        internal CancellationToken Token => token;
        internal Exception[] Errors => errors;

        /* ---- Its end ---- */

        /// <summary>The caller ends the task if this is true. It then holds the lock.</summary>
        internal bool Begin()
        {
            Sync.Enter();
            if (status < (int)TaskStatus.RanToCompletion)
                return true;
            Sync.Exit();
            return false;
        }

        /// <summary>After Begin. Releases the lock and runs what waits.</summary>
        internal void End(TaskStatus end, Exception[] errors)
        {
            this.errors = errors;
            Volatile.Write(ref status, (int)end);
            Continuation c = first;
            first = last = null;
            Sync.Changed();
            Sync.Exit();
            while (c != null)
            {
                Continuation next = c.Next;
                Run(c, (CreationOptions & TaskCreationOptions.RunContinuationsAsynchronously) == 0);
                c = next;
            }
        }

        private static void Run(Continuation c, bool inline)
        {
            if (inline && c.Inline)
            {
                Thread t = Thread.CurrentThread;
                if (t.Depth < MostNested)
                {
                    t.Depth++;
                    try
                    {
                        c.Run();
                    }
                    finally
                    {
                        t.Depth--;
                    }
                    return;
                }
            }
            ThreadPool.Add(c);
        }

        internal bool TryEnd(TaskStatus end, params Exception[] errors)
        {
            if (!Begin())
                return false;
            End(end, errors);
            return true;
        }

        internal bool TryCancel(CancellationToken token, Exception error)
        {
            if (!Begin())
                return false;
            this.token = token;
            End(TaskStatus.Canceled, error == null ? null : new[] { error });
            return true;
        }

        /// <summary>How an `async` method ends with an exception.</summary>
        internal void Fail(Exception e)
        {
            if (e is OperationCanceledException c)
                TryCancel(c.CancellationToken, c);
            else
                TryEnd(TaskStatus.Faulted, e);
        }

        /// <summary>The same end as that of another task, which is over.</summary>
        internal virtual void EndLike(Task other)
        {
            if (!Begin())
                return;
            token = other.token;
            TakeResult(other);
            End(other.Status, other.errors);
        }

        internal virtual void TakeResult(Task other) { }

        /// <summary>Adds what runs at the end, or runs it now.</summary>
        internal void Then(Continuation c)
        {
            if (Begin())
            {
                if (last == null)
                    first = c;
                else
                    last.Next = c;
                last = c;
                Sync.Exit();
            }
            else
            {
                Run(c, true);
            }
        }

        internal void Then(Action action, bool inline = true)
        {
            if (action == null)
                UrtRuntime.ArgumentNull("continuation");
            Then(new ActionContinuation(action, inline));
        }

        /* ---- Its run ---- */

        private sealed class Execution : Work
        {
            private readonly Task task;
            internal Execution(Task task) { this.task = task; }
            internal override void Run() => task.Execute();
        }

        internal virtual void Invoke()
        {
            if (action != null)
                action();
            else
                actionWith(AsyncState);
        }

        internal void Execute()
        {
            if (token.IsCancellationRequested)
            {
                TryEnd(TaskStatus.Canceled);
                return;
            }
            Sync.Enter();
            bool ended = status >= (int)TaskStatus.RanToCompletion; /* canceled at this moment */
            if (!ended)
                Volatile.Write(ref status, (int)TaskStatus.Running);
            Sync.Exit();
            if (ended)
                return;
            Exception error = null;
            try
            {
                Invoke();
            }
            catch (Exception e)
            {
                error = e;
            }
            if (error == null)
                TryEnd(TaskStatus.RanToCompletion);
            else if (error is OperationCanceledException c && token.IsCancellationRequested && c.CancellationToken == token)
                TryEnd(TaskStatus.Canceled, error);
            else
                TryEnd(TaskStatus.Faulted, error);
        }

        private void Begin(string method)
        {
            Sync.Enter();
            int before = status;
            if (before == (int)TaskStatus.Created)
                Volatile.Write(ref status, (int)TaskStatus.WaitingToRun);
            Sync.Exit();
            if (before != (int)TaskStatus.Created)
                throw new InvalidOperationException(method + (before >= (int)TaskStatus.RanToCompletion ? " may not be called on a task that has completed." : " may not be called on a task that was already started."));
        }

        internal Task Queue()
        {
            Begin("Start");
            if ((CreationOptions & TaskCreationOptions.LongRunning) != 0 && Sync.HasThreads)
                new Thread(Execute) { IsBackground = true }.Start();
            else
                ThreadPool.Add(new Execution(this));
            return this;
        }

        public void Start() => Queue();
        public void Start(TaskScheduler scheduler) => Queue();

        public void RunSynchronously()
        {
            Begin("RunSynchronously");
            Execute();
        }

        public void Dispose() { }

        /* ---- Waiting ---- */

        /// <summary>The first error, as it was thrown.</summary>
        internal void ThrowIfFailed()
        {
            if (IsCompletedSuccessfully)
                return;
            if (errors != null && errors.Length != 0)
                ExceptionDispatchInfo.Throw(errors[0]);
            throw new TaskCanceledException(this);
        }

        /// <summary>For `await` and GetAwaiter().GetResult().</summary>
        internal void Finish()
        {
            if (!IsCompleted)
                WaitFor(-1);
            ThrowIfFailed();
        }

        internal bool WaitFor(long end)
        {
            Sync.Enter();
            try
            {
                while (!IsCompleted && Sync.Wait(end)) { }
                return IsCompleted;
            }
            finally
            {
                Sync.Exit();
            }
        }

        /* All exceptions of the tasks, or null */
        private static AggregateException ErrorsOf(Task[] tasks)
        {
            List<Exception> all = null;
            foreach (Task t in tasks)
            {
                if (t.IsCompletedSuccessfully || !t.IsCompleted)
                    continue;
                if (all == null)
                    all = new List<Exception>();
                if (t.IsFaulted)
                    all.AddRange(t.errors);
                else
                    all.Add(new TaskCanceledException(t));
            }
            return all == null ? null : new AggregateException(all.ToArray());
        }

        public void Wait() => Wait(Timeout.Infinite, CancellationToken.None);
        public bool Wait(int millisecondsTimeout) => Wait(millisecondsTimeout, CancellationToken.None);
        public bool Wait(TimeSpan timeout) => Wait((int)timeout.TotalMilliseconds, CancellationToken.None);
        public void Wait(CancellationToken cancellationToken) => Wait(Timeout.Infinite, cancellationToken);
        public bool Wait(int millisecondsTimeout, CancellationToken cancellationToken) => WaitAll(new[] { this }, millisecondsTimeout, cancellationToken);

        private static void Check(Task[] tasks)
        {
            if (tasks == null)
                UrtRuntime.ArgumentNull("tasks");
            foreach (Task t in tasks)
                if (t == null)
                    throw new ArgumentException("The tasks argument included a null value.", "tasks");
        }

        private static void Wake()
        {
            Sync.Enter();
            Sync.Changed();
            Sync.Exit();
        }

        public static void WaitAll(params Task[] tasks) => WaitAll(tasks, Timeout.Infinite, CancellationToken.None);
        public static bool WaitAll(Task[] tasks, int millisecondsTimeout) => WaitAll(tasks, millisecondsTimeout, CancellationToken.None);
        public static bool WaitAll(Task[] tasks, TimeSpan timeout) => WaitAll(tasks, (int)timeout.TotalMilliseconds, CancellationToken.None);
        public static void WaitAll(Task[] tasks, CancellationToken cancellationToken) => WaitAll(tasks, Timeout.Infinite, cancellationToken);

        public static bool WaitAll(Task[] tasks, int millisecondsTimeout, CancellationToken cancellationToken)
        {
            Check(tasks);
            long end = Clock.End(millisecondsTimeout);
            cancellationToken.ThrowIfCancellationRequested();
            CancellationTokenRegistration wake = cancellationToken.CanBeCanceled ? cancellationToken.Register(Wake) : default(CancellationTokenRegistration);
            bool all = true;
            Sync.Enter();
            try
            {
                foreach (Task t in tasks)
                {
                    while (!t.IsCompleted && !cancellationToken.IsCancellationRequested && Sync.Wait(end)) { }
                    all &= t.IsCompleted;
                }
            }
            finally
            {
                Sync.Exit();
            }
            wake.Dispose();
            if (!all)
                cancellationToken.ThrowIfCancellationRequested();
            AggregateException errors = all ? ErrorsOf(tasks) : null;
            if (errors != null)
                throw errors;
            return all;
        }

        public static int WaitAny(params Task[] tasks) => WaitAny(tasks, Timeout.Infinite);

        public static int WaitAny(Task[] tasks, int millisecondsTimeout)
        {
            Check(tasks);
            long end = Clock.End(millisecondsTimeout);
            Sync.Enter();
            try
            {
                while (true)
                {
                    for (int i = 0; i < tasks.Length; i++)
                        if (tasks[i].IsCompleted)
                            return i;
                    if (tasks.Length == 0 || !Sync.Wait(end))
                        return -1;
                }
            }
            finally
            {
                Sync.Exit();
            }
        }

        public TaskAwaiter GetAwaiter() => new TaskAwaiter(this);
        public ConfiguredTaskAwaitable ConfigureAwait(bool continueOnCapturedContext) => new ConfiguredTaskAwaitable(this);

        /* ---- Finished tasks, and tasks of others ---- */

        public static Task CompletedTask { get; } = new Task(TaskStatus.RanToCompletion, null, default(CancellationToken));
        public static Task<TResult> FromResult<TResult>(TResult result) => new Task<TResult>(result);

        public static Task FromException(Exception exception)
        {
            if (exception == null)
                UrtRuntime.ArgumentNull("exception");
            return new Task(TaskStatus.Faulted, exception, default(CancellationToken));
        }

        public static Task<TResult> FromException<TResult>(Exception exception)
        {
            if (exception == null)
                UrtRuntime.ArgumentNull("exception");
            return new Task<TResult>(TaskStatus.Faulted, exception, default(CancellationToken));
        }

        private static void MustBeCanceled(CancellationToken token)
        {
            if (!token.IsCancellationRequested)
                UrtRuntime.ArgumentOutOfRange("cancellationToken");
        }

        public static Task FromCanceled(CancellationToken cancellationToken)
        {
            MustBeCanceled(cancellationToken);
            return new Task(TaskStatus.Canceled, null, cancellationToken);
        }

        public static Task<TResult> FromCanceled<TResult>(CancellationToken cancellationToken)
        {
            MustBeCanceled(cancellationToken);
            return new Task<TResult>(TaskStatus.Canceled, null, cancellationToken);
        }

        public static TaskFactory Factory { get; } = new TaskFactory();

        public static Task Run(Action action) => new Task(action).Queue();
        public static Task Run(Action action, CancellationToken cancellationToken) => new Task(action, cancellationToken).Queue();
        public static Task<TResult> Run<TResult>(Func<TResult> function) => Run(function, CancellationToken.None);

        public static Task<TResult> Run<TResult>(Func<TResult> function, CancellationToken cancellationToken)
        {
            var t = new Task<TResult>(function, cancellationToken);
            t.Queue();
            return t;
        }

        public static Task Run(Func<Task> function) => Run<Task>(function).Unwrap();
        public static Task Run(Func<Task> function, CancellationToken cancellationToken) => Run<Task>(function, cancellationToken).Unwrap();
        public static Task<TResult> Run<TResult>(Func<Task<TResult>> function) => Run<Task<TResult>>(function).Unwrap();
        public static Task<TResult> Run<TResult>(Func<Task<TResult>> function, CancellationToken cancellationToken) => Run<Task<TResult>>(function, cancellationToken).Unwrap();

        public static YieldAwaitable Yield() => default(YieldAwaitable);

        public static Task Delay(int millisecondsDelay) => Delay(millisecondsDelay, CancellationToken.None);
        public static Task Delay(TimeSpan delay) => Delay((int)delay.TotalMilliseconds, CancellationToken.None);
        public static Task Delay(TimeSpan delay, CancellationToken cancellationToken) => Delay((int)delay.TotalMilliseconds, cancellationToken);

        public static Task Delay(int millisecondsDelay, CancellationToken cancellationToken)
        {
            if (millisecondsDelay < -1)
                UrtRuntime.ArgumentOutOfRange("millisecondsDelay");
            if (cancellationToken.IsCancellationRequested)
                return FromCanceled(cancellationToken);
            if (millisecondsDelay == 0)
                return CompletedTask;
            var t = new Task();
            Timer timer = millisecondsDelay == -1 ? null : new Timer(s => ((Task)s).TryEnd(TaskStatus.RanToCompletion), t, millisecondsDelay, -1);
            if (cancellationToken.CanBeCanceled)
            {
                CancellationTokenRegistration registration = cancellationToken.Register(() =>
                {
                    if (timer != null)
                        timer.Dispose();
                    t.TryCancel(cancellationToken, null);
                });
                t.Then(() => registration.Dispose());
            }
            return t;
        }

        /* ---- Several tasks ---- */

        /// <summary>Ends `result` when all tasks have ended. `take` sets its result.</summary>
        private static void WhenAll(Task result, Task[] tasks, Action take)
        {
            int left = tasks.Length;
            var failed = new List<Task>(); /* in the order in which they end */
            Action<Task> one = ended =>
            {
                Sync.Enter();
                if (!ended.IsCompletedSuccessfully)
                    failed.Add(ended);
                bool last = --left == 0;
                Sync.Exit();
                if (!last)
                    return;
                List<Exception> errors = null;
                Task canceled = null;
                foreach (Task t in failed)
                {
                    if (t.IsCanceled)
                    {
                        canceled = canceled ?? t;
                        continue;
                    }
                    errors = errors ?? new List<Exception>();
                    errors.AddRange(t.errors);
                }
                if (errors != null)
                {
                    result.TryEnd(TaskStatus.Faulted, errors.ToArray());
                }
                else if (canceled != null)
                {
                    result.EndLike(canceled);
                }
                else
                {
                    if (take != null)
                        take();
                    result.TryEnd(TaskStatus.RanToCompletion);
                }
            };
            foreach (Task t in tasks)
                t.Then(() => one(t));
        }

        public static Task WhenAll(IEnumerable<Task> tasks) => WhenAll(ToArray(tasks));

        public static Task WhenAll(params Task[] tasks)
        {
            Check(tasks);
            if (tasks.Length == 0)
                return CompletedTask;
            var result = new Task();
            WhenAll(result, (Task[])tasks.Clone(), null);
            return result;
        }

        private static T[] ToArray<T>(IEnumerable<T> items)
        {
            if (items == null)
                UrtRuntime.ArgumentNull("tasks");
            return new List<T>(items).ToArray();
        }

        public static Task<TResult[]> WhenAll<TResult>(IEnumerable<Task<TResult>> tasks) => WhenAll(ToArray(tasks));

        public static Task<TResult[]> WhenAll<TResult>(params Task<TResult>[] tasks)
        {
            if (tasks == null)
                UrtRuntime.ArgumentNull("tasks");
            var all = new Task<TResult>[tasks.Length];
            var plain = new Task[tasks.Length];
            for (int i = 0; i < tasks.Length; i++)
                plain[i] = all[i] = tasks[i];
            Check(plain);
            if (all.Length == 0)
                return FromResult(new TResult[0]);
            var result = new Task<TResult[]>();
            WhenAll(result, plain, () =>
            {
                var values = new TResult[all.Length];
                for (int i = 0; i < values.Length; i++)
                    values[i] = all[i].Value;
                result.Value = values;
            });
            return result;
        }

        public static Task<Task> WhenAny(IEnumerable<Task> tasks) => WhenAny(ToArray(tasks));

        public static Task<Task> WhenAny(params Task[] tasks)
        {
            Check(tasks);
            if (tasks.Length == 0)
                throw new ArgumentException("The tasks argument contains no tasks.", "tasks");
            var result = new Task<Task>();
            foreach (Task t in tasks)
            {
                if (result.IsCompleted)
                    break;
                t.Then(() => result.TrySet(t));
            }
            return result;
        }

        public static Task<Task<TResult>> WhenAny<TResult>(IEnumerable<Task<TResult>> tasks) => WhenAny(ToArray(tasks));

        public static Task<Task<TResult>> WhenAny<TResult>(params Task<TResult>[] tasks)
        {
            if (tasks == null)
                UrtRuntime.ArgumentNull("tasks");
            if (tasks.Length == 0)
                throw new ArgumentException("The tasks argument contains no tasks.", "tasks");
            var result = new Task<Task<TResult>>();
            foreach (Task<TResult> t in tasks)
            {
                if (t == null)
                    throw new ArgumentException("The tasks argument included a null value.", "tasks");
                t.Then(() => result.TrySet(t));
            }
            return result;
        }

        /* ---- ContinueWith ---- */

        /// <summary>Runs `next`, which is new, at the end of this task.</summary>
        internal void Follow(Task next, TaskContinuationOptions options)
        {
            next.status = (int)TaskStatus.WaitingForActivation;
            Then(() =>
            {
                TaskContinuationOptions not = IsFaulted ? TaskContinuationOptions.NotOnFaulted : IsCanceled ? TaskContinuationOptions.NotOnCanceled : TaskContinuationOptions.NotOnRanToCompletion;
                if ((options & not) != 0)
                    next.TryEnd(TaskStatus.Canceled);
                else if ((options & TaskContinuationOptions.ExecuteSynchronously) != 0)
                    next.Execute();
                else
                    ThreadPool.Add(new Execution(next));
            });
        }

        internal static TaskCreationOptions Creation(TaskContinuationOptions options) => (TaskCreationOptions)((int)options & 0x5F);

        public Task ContinueWith(Action<Task> continuationAction) => ContinueWith(continuationAction, CancellationToken.None, TaskContinuationOptions.None, null);
        public Task ContinueWith(Action<Task> continuationAction, CancellationToken cancellationToken) => ContinueWith(continuationAction, cancellationToken, TaskContinuationOptions.None, null);
        public Task ContinueWith(Action<Task> continuationAction, TaskContinuationOptions continuationOptions) => ContinueWith(continuationAction, CancellationToken.None, continuationOptions, null);
        public Task ContinueWith(Action<Task> continuationAction, TaskScheduler scheduler) => ContinueWith(continuationAction, CancellationToken.None, TaskContinuationOptions.None, scheduler);

        public Task ContinueWith(Action<Task> continuationAction, CancellationToken cancellationToken, TaskContinuationOptions continuationOptions, TaskScheduler scheduler)
        {
            if (continuationAction == null)
                UrtRuntime.ArgumentNull("continuationAction");
            var next = new Task(() => continuationAction(this), cancellationToken, Creation(continuationOptions));
            Follow(next, continuationOptions);
            return next;
        }

        public Task ContinueWith(Action<Task, object> continuationAction, object state)
        {
            if (continuationAction == null)
                UrtRuntime.ArgumentNull("continuationAction");
            var next = new Task(s => continuationAction(this, s), state);
            Follow(next, TaskContinuationOptions.None);
            return next;
        }

        public Task<TResult> ContinueWith<TResult>(Func<Task, TResult> continuationFunction) => ContinueWith(continuationFunction, CancellationToken.None, TaskContinuationOptions.None, null);
        public Task<TResult> ContinueWith<TResult>(Func<Task, TResult> continuationFunction, CancellationToken cancellationToken) => ContinueWith(continuationFunction, cancellationToken, TaskContinuationOptions.None, null);
        public Task<TResult> ContinueWith<TResult>(Func<Task, TResult> continuationFunction, TaskContinuationOptions continuationOptions) => ContinueWith(continuationFunction, CancellationToken.None, continuationOptions, null);

        public Task<TResult> ContinueWith<TResult>(Func<Task, TResult> continuationFunction, CancellationToken cancellationToken, TaskContinuationOptions continuationOptions, TaskScheduler scheduler)
        {
            if (continuationFunction == null)
                UrtRuntime.ArgumentNull("continuationFunction");
            var next = new Task<TResult>(() => continuationFunction(this), cancellationToken, Creation(continuationOptions));
            Follow(next, continuationOptions);
            return next;
        }
    }

    public class Task<TResult> : Task
    {
        internal TResult Value;
        private readonly Func<TResult> function;
        private readonly Func<object, TResult> functionWith;

        internal Task() { }
        internal Task(TResult result) : base(TaskStatus.RanToCompletion, null, default(CancellationToken)) { Value = result; }
        internal Task(TaskStatus status, Exception error, CancellationToken token) : base(status, error, token) { }

        public Task(Func<TResult> function) : this(function, CancellationToken.None, TaskCreationOptions.None) { }
        public Task(Func<TResult> function, CancellationToken cancellationToken) : this(function, cancellationToken, TaskCreationOptions.None) { }
        public Task(Func<TResult> function, TaskCreationOptions creationOptions) : this(function, CancellationToken.None, creationOptions) { }

        public Task(Func<TResult> function, CancellationToken cancellationToken, TaskCreationOptions creationOptions) : base((object)null, cancellationToken, creationOptions)
        {
            if (function == null)
                UrtRuntime.ArgumentNull("function");
            this.function = function;
        }

        public Task(Func<object, TResult> function, object state) : this(function, state, CancellationToken.None, TaskCreationOptions.None) { }

        public Task(Func<object, TResult> function, object state, CancellationToken cancellationToken, TaskCreationOptions creationOptions) : base(state, cancellationToken, creationOptions)
        {
            if (function == null)
                UrtRuntime.ArgumentNull("function");
            functionWith = function;
        }

        internal override void Invoke() => Value = function != null ? function() : functionWith(AsyncState);

        internal override void TakeResult(Task other)
        {
            if (other is Task<TResult> t)
                Value = t.Value;
        }

        internal bool TrySet(TResult value)
        {
            if (!Begin())
                return false;
            Value = value;
            End(TaskStatus.RanToCompletion, null);
            return true;
        }

        public TResult Result
        {
            get
            {
                if (!IsCompletedSuccessfully)
                    Wait();
                return Value;
            }
        }

        public static new TaskFactory<TResult> Factory { get; } = new TaskFactory<TResult>();

        public new TaskAwaiter<TResult> GetAwaiter() => new TaskAwaiter<TResult>(this);
        public new ConfiguredTaskAwaitable<TResult> ConfigureAwait(bool continueOnCapturedContext) => new ConfiguredTaskAwaitable<TResult>(this);

        public Task ContinueWith(Action<Task<TResult>> continuationAction) => ContinueWith(continuationAction, CancellationToken.None, TaskContinuationOptions.None, null);
        public Task ContinueWith(Action<Task<TResult>> continuationAction, CancellationToken cancellationToken) => ContinueWith(continuationAction, cancellationToken, TaskContinuationOptions.None, null);
        public Task ContinueWith(Action<Task<TResult>> continuationAction, TaskContinuationOptions continuationOptions) => ContinueWith(continuationAction, CancellationToken.None, continuationOptions, null);

        public Task ContinueWith(Action<Task<TResult>> continuationAction, CancellationToken cancellationToken, TaskContinuationOptions continuationOptions, TaskScheduler scheduler)
        {
            if (continuationAction == null)
                UrtRuntime.ArgumentNull("continuationAction");
            var next = new Task(() => continuationAction(this), cancellationToken, Creation(continuationOptions));
            Follow(next, continuationOptions);
            return next;
        }

        public Task<TNewResult> ContinueWith<TNewResult>(Func<Task<TResult>, TNewResult> continuationFunction) => ContinueWith(continuationFunction, CancellationToken.None, TaskContinuationOptions.None, null);
        public Task<TNewResult> ContinueWith<TNewResult>(Func<Task<TResult>, TNewResult> continuationFunction, CancellationToken cancellationToken) => ContinueWith(continuationFunction, cancellationToken, TaskContinuationOptions.None, null);
        public Task<TNewResult> ContinueWith<TNewResult>(Func<Task<TResult>, TNewResult> continuationFunction, TaskContinuationOptions continuationOptions) => ContinueWith(continuationFunction, CancellationToken.None, continuationOptions, null);

        public Task<TNewResult> ContinueWith<TNewResult>(Func<Task<TResult>, TNewResult> continuationFunction, CancellationToken cancellationToken, TaskContinuationOptions continuationOptions, TaskScheduler scheduler)
        {
            if (continuationFunction == null)
                UrtRuntime.ArgumentNull("continuationFunction");
            var next = new Task<TNewResult>(() => continuationFunction(this), cancellationToken, Creation(continuationOptions));
            Follow(next, continuationOptions);
            return next;
        }
    }

    public class TaskFactory
    {
        public Task StartNew(Action action) => new Task(action).Queue();
        public Task StartNew(Action action, CancellationToken cancellationToken) => new Task(action, cancellationToken).Queue();
        public Task StartNew(Action action, TaskCreationOptions creationOptions) => new Task(action, creationOptions).Queue();
        public Task StartNew(Action action, CancellationToken cancellationToken, TaskCreationOptions creationOptions, TaskScheduler scheduler) => new Task(action, cancellationToken, creationOptions).Queue();
        public Task StartNew(Action<object> action, object state) => new Task(action, state).Queue();
        public Task StartNew(Action<object> action, object state, CancellationToken cancellationToken, TaskCreationOptions creationOptions, TaskScheduler scheduler) => new Task(action, state, cancellationToken, creationOptions).Queue();

        public Task<TResult> StartNew<TResult>(Func<TResult> function) => StartNew(function, CancellationToken.None, TaskCreationOptions.None, null);
        public Task<TResult> StartNew<TResult>(Func<TResult> function, CancellationToken cancellationToken) => StartNew(function, cancellationToken, TaskCreationOptions.None, null);
        public Task<TResult> StartNew<TResult>(Func<TResult> function, TaskCreationOptions creationOptions) => StartNew(function, CancellationToken.None, creationOptions, null);

        public Task<TResult> StartNew<TResult>(Func<TResult> function, CancellationToken cancellationToken, TaskCreationOptions creationOptions, TaskScheduler scheduler)
        {
            var t = new Task<TResult>(function, cancellationToken, creationOptions);
            t.Queue();
            return t;
        }

        public Task<TResult> StartNew<TResult>(Func<object, TResult> function, object state)
        {
            var t = new Task<TResult>(function, state);
            t.Queue();
            return t;
        }

        public Task ContinueWhenAll(Task[] tasks, Action<Task[]> continuationAction)
        {
            if (continuationAction == null)
                UrtRuntime.ArgumentNull("continuationAction");
            var next = new Task(() => continuationAction(tasks));
            Ended(tasks).Follow(next, TaskContinuationOptions.None);
            return next;
        }

        public Task<TResult> ContinueWhenAll<TResult>(Task[] tasks, Func<Task[], TResult> continuationFunction)
        {
            if (continuationFunction == null)
                UrtRuntime.ArgumentNull("continuationFunction");
            var next = new Task<TResult>(() => continuationFunction(tasks));
            Ended(tasks).Follow(next, TaskContinuationOptions.None);
            return next;
        }

        private static Task Ended(Task[] tasks) => Task.WhenAll(tasks);
    }

    public class TaskFactory<TResult>
    {
        public Task<TResult> StartNew(Func<TResult> function) => Task.Run(function);
        public Task<TResult> StartNew(Func<TResult> function, CancellationToken cancellationToken) => Task.Run(function, cancellationToken);
        public Task<TResult> StartNew(Func<TResult> function, TaskCreationOptions creationOptions) => Task.Factory.StartNew(function, creationOptions);
    }

    public class TaskCompletionSource<TResult>
    {
        public TaskCompletionSource() : this(null, TaskCreationOptions.None) { }
        public TaskCompletionSource(object state) : this(state, TaskCreationOptions.None) { }
        public TaskCompletionSource(TaskCreationOptions creationOptions) : this(null, creationOptions) { }
        public TaskCompletionSource(object state, TaskCreationOptions creationOptions) { Task = new Task<TResult> { AsyncState = state, CreationOptions = creationOptions }; }

        public Task<TResult> Task { get; }

        private static void Must(bool set)
        {
            if (!set)
                throw new InvalidOperationException("An attempt was made to transition a task to a final state when it had already completed.");
        }

        public void SetResult(TResult result) => Must(TrySetResult(result));
        public void SetException(Exception exception) => Must(TrySetException(exception));
        public void SetException(IEnumerable<Exception> exceptions) => Must(TrySetException(exceptions));
        public void SetCanceled() => Must(TrySetCanceled());
        public bool TrySetResult(TResult result) => Task.TrySet(result);

        public bool TrySetException(Exception exception)
        {
            if (exception == null)
                UrtRuntime.ArgumentNull("exception");
            return Task.TryEnd(TaskStatus.Faulted, exception);
        }

        public bool TrySetException(IEnumerable<Exception> exceptions)
        {
            if (exceptions == null)
                UrtRuntime.ArgumentNull("exceptions");
            Exception[] all = new List<Exception>(exceptions).ToArray();
            if (all.Length == 0)
                throw new ArgumentException("The exceptions collection was empty.", "exceptions");
            return Task.TryEnd(TaskStatus.Faulted, all);
        }

        public bool TrySetCanceled() => TrySetCanceled(default(CancellationToken));
        public bool TrySetCanceled(CancellationToken cancellationToken) => Task.TryCancel(cancellationToken, null);
    }

    public static class TaskExtensions
    {
        public static Task Unwrap(this Task<Task> task)
        {
            if (task == null)
                throw new NullReferenceException();
            var result = new Task();
            task.Then(() =>
            {
                if (!task.IsCompletedSuccessfully)
                    result.EndLike(task);
                else if (task.Value == null)
                    result.TryEnd(TaskStatus.Canceled);
                else
                    task.Value.Then(() => result.EndLike(task.Value));
            });
            return result;
        }

        public static Task<TResult> Unwrap<TResult>(this Task<Task<TResult>> task)
        {
            if (task == null)
                throw new NullReferenceException();
            var result = new Task<TResult>();
            task.Then(() =>
            {
                if (!task.IsCompletedSuccessfully)
                    result.EndLike(task);
                else if (task.Value == null)
                    result.TryEnd(TaskStatus.Canceled);
                else
                    task.Value.Then(() => result.EndLike(task.Value));
            });
            return result;
        }
    }
}
