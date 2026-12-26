using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Threading.Tasks.Sources;

/* What the C# compiler needs for `async`, `await` and `await foreach`. */

namespace System.Threading.Tasks.Sources
{
    public enum ValueTaskSourceStatus { Pending, Succeeded, Faulted, Canceled }

    [Flags]
    public enum ValueTaskSourceOnCompletedFlags { None, UseSchedulingContext, FlowExecutionContext }

    public interface IValueTaskSource
    {
        ValueTaskSourceStatus GetStatus(short token);
        void OnCompleted(Action<object> continuation, object state, short token, ValueTaskSourceOnCompletedFlags flags);
        void GetResult(short token);
    }

    public interface IValueTaskSource<out TResult>
    {
        ValueTaskSourceStatus GetStatus(short token);
        void OnCompleted(Action<object> continuation, object state, short token, ValueTaskSourceOnCompletedFlags flags);
        TResult GetResult(short token);
    }

    /// <summary>The state of an object that is an IValueTaskSource, again and again.</summary>
    public struct ManualResetValueTaskSourceCore<TResult>
    {
        private Action<object> continuation;
        private object state;
        private TResult result;
        private Exception error;
        private bool done;

        public bool RunContinuationsAsynchronously { get; set; }
        public short Version { get; private set; }

        public void Reset()
        {
            Version++;
            continuation = null;
            state = null;
            result = default(TResult);
            error = null;
            done = false;
        }

        public void SetResult(TResult result)
        {
            this.result = result;
            End();
        }

        public void SetException(Exception error)
        {
            this.error = error;
            End();
        }

        private void End()
        {
            Sync.Enter();
            bool again = done;
            done = true;
            Action<object> run = continuation;
            object with = state;
            Sync.Exit();
            if (again)
                throw new InvalidOperationException();
            if (run == null)
                return;
            if (RunContinuationsAsynchronously)
                ThreadPool.Add(new ActionContinuation(() => run(with), false));
            else
                run(with);
        }

        private void Check(short token)
        {
            if (token != Version)
                throw new InvalidOperationException("Operation is not valid due to the current state of the object.");
        }

        public ValueTaskSourceStatus GetStatus(short token)
        {
            Check(token);
            if (!Volatile.Read(ref done))
                return ValueTaskSourceStatus.Pending;
            return error == null ? ValueTaskSourceStatus.Succeeded : error is OperationCanceledException ? ValueTaskSourceStatus.Canceled : ValueTaskSourceStatus.Faulted;
        }

        public TResult GetResult(short token)
        {
            Check(token);
            if (!Volatile.Read(ref done))
                throw new InvalidOperationException("Operation is not valid due to the current state of the object.");
            if (error != null)
                Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error);
            return result;
        }

        public void OnCompleted(Action<object> continuation, object state, short token, ValueTaskSourceOnCompletedFlags flags)
        {
            if (continuation == null)
                UrtRuntime.ArgumentNull("continuation");
            Check(token);
            Sync.Enter();
            bool now = done, again = this.continuation != null;
            if (!now && !again)
            {
                this.continuation = continuation;
                this.state = state;
            }
            Sync.Exit();
            if (again)
                throw new InvalidOperationException("Operation is not valid due to the current state of the object.");
            if (now)
                ThreadPool.Add(new ActionContinuation(() => continuation(state), false));
        }
    }
}

namespace System.Threading.Tasks
{
    /// <summary>A result, a task, or a source that is used again. Only one `await` for each.</summary>
    [AsyncMethodBuilder(typeof(AsyncValueTaskMethodBuilder))]
    public struct ValueTask : IEquatable<ValueTask>
    {
        internal readonly object Source;
        internal readonly short Version;

        public ValueTask(Task task)
        {
            if (task == null)
                UrtRuntime.ArgumentNull("task");
            Source = task;
            Version = 0;
        }

        public ValueTask(IValueTaskSource source, short token)
        {
            if (source == null)
                UrtRuntime.ArgumentNull("source");
            Source = source;
            Version = token;
        }

        private ValueTaskSourceStatus Status
        {
            get
            {
                if (Source == null)
                    return ValueTaskSourceStatus.Succeeded;
                if (Source is Task t)
                    return !t.IsCompleted ? ValueTaskSourceStatus.Pending : t.IsFaulted ? ValueTaskSourceStatus.Faulted : t.IsCanceled ? ValueTaskSourceStatus.Canceled : ValueTaskSourceStatus.Succeeded;
                return ((IValueTaskSource)Source).GetStatus(Version);
            }
        }

        public bool IsCompleted => Status != ValueTaskSourceStatus.Pending;
        public bool IsCompletedSuccessfully => Status == ValueTaskSourceStatus.Succeeded;
        public bool IsFaulted => Status == ValueTaskSourceStatus.Faulted;
        public bool IsCanceled => Status == ValueTaskSourceStatus.Canceled;

        public Task AsTask()
        {
            if (Source == null)
                return Task.CompletedTask;
            if (Source is Task t)
                return t;
            var result = new Task();
            var source = (IValueTaskSource)Source;
            short version = Version;
            Action<object> end = _ =>
            {
                try
                {
                    source.GetResult(version);
                }
                catch (Exception e)
                {
                    result.Fail(e);
                }
                result.TryEnd(TaskStatus.RanToCompletion);
            };
            if (source.GetStatus(version) != ValueTaskSourceStatus.Pending)
                end(null);
            else
                source.OnCompleted(end, null, version, ValueTaskSourceOnCompletedFlags.None);
            return result;
        }

        public ValueTask Preserve() => Source == null ? this : new ValueTask(AsTask());
        public ValueTaskAwaiter GetAwaiter() => new ValueTaskAwaiter(this);
        public ConfiguredValueTaskAwaitable ConfigureAwait(bool continueOnCapturedContext) => new ConfiguredValueTaskAwaitable(this);

        internal void Finish()
        {
            if (Source is Task t)
                t.Finish();
            else if (Source != null)
                ((IValueTaskSource)Source).GetResult(Version);
        }

        internal void Then(Action action)
        {
            if (Source is Task t)
                t.Then(action);
            else if (Source != null)
                ((IValueTaskSource)Source).OnCompleted(a => ((Action)a)(), action, Version, ValueTaskSourceOnCompletedFlags.None);
            else
                ThreadPool.Add(new ActionContinuation(action, false));
        }

        public bool Equals(ValueTask other) => Source == other.Source && Version == other.Version;
        public override bool Equals(object obj) => obj is ValueTask t && Equals(t);
        public override int GetHashCode() => Source == null ? 0 : Source.GetHashCode();
        public static bool operator ==(ValueTask left, ValueTask right) => left.Equals(right);
        public static bool operator !=(ValueTask left, ValueTask right) => !left.Equals(right);
    }

    [AsyncMethodBuilder(typeof(AsyncValueTaskMethodBuilder<>))]
    public struct ValueTask<TResult> : IEquatable<ValueTask<TResult>>
    {
        private readonly object source;
        private readonly TResult result;
        private readonly short version;

        public ValueTask(TResult result)
        {
            source = null;
            this.result = result;
            version = 0;
        }

        public ValueTask(Task<TResult> task)
        {
            if (task == null)
                UrtRuntime.ArgumentNull("task");
            source = task;
            result = default(TResult);
            version = 0;
        }

        public ValueTask(IValueTaskSource<TResult> source, short token)
        {
            if (source == null)
                UrtRuntime.ArgumentNull("source");
            this.source = source;
            result = default(TResult);
            version = token;
        }

        private ValueTaskSourceStatus Status
        {
            get
            {
                if (source == null)
                    return ValueTaskSourceStatus.Succeeded;
                if (source is Task t)
                    return !t.IsCompleted ? ValueTaskSourceStatus.Pending : t.IsFaulted ? ValueTaskSourceStatus.Faulted : t.IsCanceled ? ValueTaskSourceStatus.Canceled : ValueTaskSourceStatus.Succeeded;
                return ((IValueTaskSource<TResult>)source).GetStatus(version);
            }
        }

        public bool IsCompleted => Status != ValueTaskSourceStatus.Pending;
        public bool IsCompletedSuccessfully => Status == ValueTaskSourceStatus.Succeeded;
        public bool IsFaulted => Status == ValueTaskSourceStatus.Faulted;
        public bool IsCanceled => Status == ValueTaskSourceStatus.Canceled;
        public TResult Result => Finish();

        public Task<TResult> AsTask()
        {
            if (source == null)
                return Task.FromResult(result);
            if (source is Task<TResult> t)
                return t;
            var task = new Task<TResult>();
            var from = (IValueTaskSource<TResult>)source;
            short version = this.version;
            Action<object> end = _ =>
            {
                try
                {
                    task.TrySet(from.GetResult(version));
                }
                catch (Exception e)
                {
                    task.Fail(e);
                }
            };
            if (from.GetStatus(version) != ValueTaskSourceStatus.Pending)
                end(null);
            else
                from.OnCompleted(end, null, version, ValueTaskSourceOnCompletedFlags.None);
            return task;
        }

        public ValueTask<TResult> Preserve() => source == null ? this : new ValueTask<TResult>(AsTask());
        public ValueTaskAwaiter<TResult> GetAwaiter() => new ValueTaskAwaiter<TResult>(this);
        public ConfiguredValueTaskAwaitable<TResult> ConfigureAwait(bool continueOnCapturedContext) => new ConfiguredValueTaskAwaitable<TResult>(this);

        internal TResult Finish()
        {
            if (source == null)
                return result;
            if (source is Task<TResult> t)
            {
                t.Finish();
                return t.Value;
            }
            return ((IValueTaskSource<TResult>)source).GetResult(version);
        }

        internal void Then(Action action)
        {
            if (source is Task t)
                t.Then(action);
            else if (source != null)
                ((IValueTaskSource<TResult>)source).OnCompleted(a => ((Action)a)(), action, version, ValueTaskSourceOnCompletedFlags.None);
            else
                ThreadPool.Add(new ActionContinuation(action, false));
        }

        public bool Equals(ValueTask<TResult> other) => source == other.source && version == other.version && (source != null || EqualityComparer<TResult>.Default.Equals(result, other.result));
        public override bool Equals(object obj) => obj is ValueTask<TResult> t && Equals(t);
        public override int GetHashCode() => source != null ? source.GetHashCode() : EqualityComparer<TResult>.Default.GetHashCode(result);
        public static bool operator ==(ValueTask<TResult> left, ValueTask<TResult> right) => left.Equals(right);
        public static bool operator !=(ValueTask<TResult> left, ValueTask<TResult> right) => !left.Equals(right);
        public override string ToString() => IsCompletedSuccessfully && Finish() is object value ? value.ToString() : "";
    }

    public static class TaskAsyncEnumerableExtensions
    {
        public static ConfiguredAsyncDisposable ConfigureAwait(this IAsyncDisposable source, bool continueOnCapturedContext) => new ConfiguredAsyncDisposable(source);
        public static ConfiguredCancelableAsyncEnumerable<T> ConfigureAwait<T>(this IAsyncEnumerable<T> source, bool continueOnCapturedContext) => new ConfiguredCancelableAsyncEnumerable<T>(source, default(CancellationToken));
        public static ConfiguredCancelableAsyncEnumerable<T> WithCancellation<T>(this IAsyncEnumerable<T> source, CancellationToken cancellationToken) => new ConfiguredCancelableAsyncEnumerable<T>(source, cancellationToken);
    }
}

namespace System
{
    public interface IAsyncDisposable
    {
        ValueTask DisposeAsync();
    }
}

namespace System.Collections.Generic
{
    public interface IAsyncEnumerator<out T> : IAsyncDisposable
    {
        T Current { get; }
        ValueTask<bool> MoveNextAsync();
    }

    public interface IAsyncEnumerable<out T>
    {
        IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default(CancellationToken));
    }
}

namespace System.Runtime.CompilerServices
{
    public interface INotifyCompletion
    {
        void OnCompleted(Action continuation);
    }

    public interface ICriticalNotifyCompletion : INotifyCompletion
    {
        void UnsafeOnCompleted(Action continuation);
    }

    public interface IAsyncStateMachine
    {
        void MoveNext();
        void SetStateMachine(IAsyncStateMachine stateMachine);
    }

    [AttributeUsage(AttributeTargets.Parameter)]
    public sealed class EnumeratorCancellationAttribute : Attribute { }

    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Interface | AttributeTargets.Delegate | AttributeTargets.Enum | AttributeTargets.Method)]
    public sealed class AsyncMethodBuilderAttribute : Attribute
    {
        public AsyncMethodBuilderAttribute(Type builderType) { }
    }

    /* ---- What `await` uses ---- */

    public struct TaskAwaiter : ICriticalNotifyCompletion
    {
        private readonly Task task;
        internal TaskAwaiter(Task task) { this.task = task; }
        public bool IsCompleted => task.IsCompleted;
        public void GetResult() => task.Finish();
        public void OnCompleted(Action continuation) => task.Then(continuation);
        public void UnsafeOnCompleted(Action continuation) => task.Then(continuation);
    }

    public struct TaskAwaiter<TResult> : ICriticalNotifyCompletion
    {
        private readonly Task<TResult> task;
        internal TaskAwaiter(Task<TResult> task) { this.task = task; }
        public bool IsCompleted => task.IsCompleted;
        public void OnCompleted(Action continuation) => task.Then(continuation);
        public void UnsafeOnCompleted(Action continuation) => task.Then(continuation);

        public TResult GetResult()
        {
            task.Finish();
            return task.Value;
        }
    }

    public struct ConfiguredTaskAwaitable
    {
        private readonly Task task;
        internal ConfiguredTaskAwaitable(Task task) { this.task = task; }
        public ConfiguredTaskAwaiter GetAwaiter() => new ConfiguredTaskAwaiter(task);

        public struct ConfiguredTaskAwaiter : ICriticalNotifyCompletion
        {
            private readonly Task task;
            internal ConfiguredTaskAwaiter(Task task) { this.task = task; }
            public bool IsCompleted => task.IsCompleted;
            public void GetResult() => task.Finish();
            public void OnCompleted(Action continuation) => task.Then(continuation);
            public void UnsafeOnCompleted(Action continuation) => task.Then(continuation);
        }
    }

    public struct ConfiguredTaskAwaitable<TResult>
    {
        private readonly Task<TResult> task;
        internal ConfiguredTaskAwaitable(Task<TResult> task) { this.task = task; }
        public ConfiguredTaskAwaiter GetAwaiter() => new ConfiguredTaskAwaiter(task);

        public struct ConfiguredTaskAwaiter : ICriticalNotifyCompletion
        {
            private readonly Task<TResult> task;
            internal ConfiguredTaskAwaiter(Task<TResult> task) { this.task = task; }
            public bool IsCompleted => task.IsCompleted;
            public void OnCompleted(Action continuation) => task.Then(continuation);
            public void UnsafeOnCompleted(Action continuation) => task.Then(continuation);

            public TResult GetResult()
            {
                task.Finish();
                return task.Value;
            }
        }
    }

    public struct ValueTaskAwaiter : ICriticalNotifyCompletion
    {
        private readonly ValueTask task;
        internal ValueTaskAwaiter(ValueTask task) { this.task = task; }
        public bool IsCompleted => task.IsCompleted;
        public void GetResult() => task.Finish();
        public void OnCompleted(Action continuation) => task.Then(continuation);
        public void UnsafeOnCompleted(Action continuation) => task.Then(continuation);
    }

    public struct ValueTaskAwaiter<TResult> : ICriticalNotifyCompletion
    {
        private readonly ValueTask<TResult> task;
        internal ValueTaskAwaiter(ValueTask<TResult> task) { this.task = task; }
        public bool IsCompleted => task.IsCompleted;
        public TResult GetResult() => task.Finish();
        public void OnCompleted(Action continuation) => task.Then(continuation);
        public void UnsafeOnCompleted(Action continuation) => task.Then(continuation);
    }

    public struct ConfiguredValueTaskAwaitable
    {
        private readonly ValueTask task;
        internal ConfiguredValueTaskAwaitable(ValueTask task) { this.task = task; }
        public ConfiguredValueTaskAwaiter GetAwaiter() => new ConfiguredValueTaskAwaiter(task);

        public struct ConfiguredValueTaskAwaiter : ICriticalNotifyCompletion
        {
            private readonly ValueTask task;
            internal ConfiguredValueTaskAwaiter(ValueTask task) { this.task = task; }
            public bool IsCompleted => task.IsCompleted;
            public void GetResult() => task.Finish();
            public void OnCompleted(Action continuation) => task.Then(continuation);
            public void UnsafeOnCompleted(Action continuation) => task.Then(continuation);
        }
    }

    public struct ConfiguredValueTaskAwaitable<TResult>
    {
        private readonly ValueTask<TResult> task;
        internal ConfiguredValueTaskAwaitable(ValueTask<TResult> task) { this.task = task; }
        public ConfiguredValueTaskAwaiter GetAwaiter() => new ConfiguredValueTaskAwaiter(task);

        public struct ConfiguredValueTaskAwaiter : ICriticalNotifyCompletion
        {
            private readonly ValueTask<TResult> task;
            internal ConfiguredValueTaskAwaiter(ValueTask<TResult> task) { this.task = task; }
            public bool IsCompleted => task.IsCompleted;
            public TResult GetResult() => task.Finish();
            public void OnCompleted(Action continuation) => task.Then(continuation);
            public void UnsafeOnCompleted(Action continuation) => task.Then(continuation);
        }
    }

    public struct YieldAwaitable
    {
        public YieldAwaiter GetAwaiter() => default(YieldAwaiter);

        public struct YieldAwaiter : ICriticalNotifyCompletion
        {
            public bool IsCompleted => false;
            public void GetResult() { }
            public void OnCompleted(Action continuation) => UnsafeOnCompleted(continuation);

            public void UnsafeOnCompleted(Action continuation)
            {
                if (continuation == null)
                    UrtRuntime.ArgumentNull("continuation");
                ThreadPool.Add(new ActionContinuation(continuation, false));
            }
        }
    }

    public struct ConfiguredAsyncDisposable
    {
        private readonly IAsyncDisposable source;
        internal ConfiguredAsyncDisposable(IAsyncDisposable source) { this.source = source; }
        public ConfiguredValueTaskAwaitable DisposeAsync() => source.DisposeAsync().ConfigureAwait(false);
    }

    public struct ConfiguredCancelableAsyncEnumerable<T>
    {
        private readonly IAsyncEnumerable<T> source;
        private readonly CancellationToken token;

        internal ConfiguredCancelableAsyncEnumerable(IAsyncEnumerable<T> source, CancellationToken token)
        {
            this.source = source;
            this.token = token;
        }

        public ConfiguredCancelableAsyncEnumerable<T> ConfigureAwait(bool continueOnCapturedContext) => this;
        public ConfiguredCancelableAsyncEnumerable<T> WithCancellation(CancellationToken cancellationToken) => new ConfiguredCancelableAsyncEnumerable<T>(source, cancellationToken);
        public Enumerator GetAsyncEnumerator() => new Enumerator(source.GetAsyncEnumerator(token));

        public struct Enumerator
        {
            private readonly IAsyncEnumerator<T> source;
            internal Enumerator(IAsyncEnumerator<T> source) { this.source = source; }
            public T Current => source.Current;
            public ConfiguredValueTaskAwaitable<bool> MoveNextAsync() => source.MoveNextAsync().ConfigureAwait(false);
            public ConfiguredValueTaskAwaitable DisposeAsync() => source.DisposeAsync().ConfigureAwait(false);
        }
    }

    /* ---- What an `async` method uses ----
     *
     * A method begins with its state in a struct on the stack. At the first wait, the task is created and written into this
     * struct, which contains the builder, and then the struct moves into a box. The task keeps the delegate to the box. */

    internal static class Builder
    {
        internal static Action Next<TStateMachine>(Task task, ref TStateMachine stateMachine) where TStateMachine : IAsyncStateMachine
        {
            if (task.Next == null)
            {
                IAsyncStateMachine box = stateMachine;
                task.Next = box.MoveNext;
            }
            return task.Next;
        }

        internal static void Wait<TAwaiter>(ref TAwaiter awaiter, Action next) where TAwaiter : INotifyCompletion => awaiter.OnCompleted(next);
    }

    public struct AsyncTaskMethodBuilder
    {
        private Task task;

        public static AsyncTaskMethodBuilder Create() => default(AsyncTaskMethodBuilder);
        public void Start<TStateMachine>(ref TStateMachine stateMachine) where TStateMachine : IAsyncStateMachine => stateMachine.MoveNext();
        public void SetStateMachine(IAsyncStateMachine stateMachine) { }
        public Task Task => task ?? (task = new Task());

        public void AwaitOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine) where TAwaiter : INotifyCompletion where TStateMachine : IAsyncStateMachine
        {
            Task t = Task;
            Builder.Wait(ref awaiter, Builder.Next(t, ref stateMachine));
        }

        public void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine) where TAwaiter : ICriticalNotifyCompletion where TStateMachine : IAsyncStateMachine =>
            AwaitOnCompleted(ref awaiter, ref stateMachine);

        public void SetResult()
        {
            if (task == null)
                task = Task.CompletedTask;
            else
                task.TryEnd(TaskStatus.RanToCompletion);
        }

        public void SetException(Exception exception) => Task.Fail(exception);
    }

    public struct AsyncTaskMethodBuilder<TResult>
    {
        private Task<TResult> task;

        public static AsyncTaskMethodBuilder<TResult> Create() => default(AsyncTaskMethodBuilder<TResult>);
        public void Start<TStateMachine>(ref TStateMachine stateMachine) where TStateMachine : IAsyncStateMachine => stateMachine.MoveNext();
        public void SetStateMachine(IAsyncStateMachine stateMachine) { }
        public Task<TResult> Task => task ?? (task = new Task<TResult>());

        public void AwaitOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine) where TAwaiter : INotifyCompletion where TStateMachine : IAsyncStateMachine
        {
            Task t = Task;
            Builder.Wait(ref awaiter, Builder.Next(t, ref stateMachine));
        }

        public void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine) where TAwaiter : ICriticalNotifyCompletion where TStateMachine : IAsyncStateMachine =>
            AwaitOnCompleted(ref awaiter, ref stateMachine);

        public void SetResult(TResult result)
        {
            if (task == null)
                task = new Task<TResult>(result);
            else
                task.TrySet(result);
        }

        public void SetException(Exception exception) => Task.Fail(exception);
    }

    /// <summary>`async void`: an exception ends the program, from a thread of the pool.</summary>
    public struct AsyncVoidMethodBuilder
    {
        private Task task;

        public static AsyncVoidMethodBuilder Create() => default(AsyncVoidMethodBuilder);
        public void Start<TStateMachine>(ref TStateMachine stateMachine) where TStateMachine : IAsyncStateMachine => stateMachine.MoveNext();
        public void SetStateMachine(IAsyncStateMachine stateMachine) { }

        public void AwaitOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine) where TAwaiter : INotifyCompletion where TStateMachine : IAsyncStateMachine
        {
            if (task == null)
                task = new Task();
            Task t = task;
            Builder.Wait(ref awaiter, Builder.Next(t, ref stateMachine));
        }

        public void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine) where TAwaiter : ICriticalNotifyCompletion where TStateMachine : IAsyncStateMachine =>
            AwaitOnCompleted(ref awaiter, ref stateMachine);

        public void SetResult() { }
        public void SetException(Exception exception) => ThreadPool.Add(new ActionContinuation(() => Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(exception), false));
    }

    public struct AsyncValueTaskMethodBuilder
    {
        private AsyncTaskMethodBuilder builder;
        private bool done;

        public static AsyncValueTaskMethodBuilder Create() => default(AsyncValueTaskMethodBuilder);
        public void Start<TStateMachine>(ref TStateMachine stateMachine) where TStateMachine : IAsyncStateMachine => stateMachine.MoveNext();
        public void SetStateMachine(IAsyncStateMachine stateMachine) { }
        public ValueTask Task => done ? default(ValueTask) : new ValueTask(builder.Task);

        public void AwaitOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine) where TAwaiter : INotifyCompletion where TStateMachine : IAsyncStateMachine =>
            builder.AwaitOnCompleted(ref awaiter, ref stateMachine);

        public void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine) where TAwaiter : ICriticalNotifyCompletion where TStateMachine : IAsyncStateMachine =>
            builder.AwaitOnCompleted(ref awaiter, ref stateMachine);

        public void SetResult()
        {
            builder.SetResult();
            done = true;
        }

        public void SetException(Exception exception) => builder.SetException(exception);
    }

    public struct AsyncValueTaskMethodBuilder<TResult>
    {
        private Task<TResult> task;
        private TResult result;
        private bool done;

        public static AsyncValueTaskMethodBuilder<TResult> Create() => default(AsyncValueTaskMethodBuilder<TResult>);
        public void Start<TStateMachine>(ref TStateMachine stateMachine) where TStateMachine : IAsyncStateMachine => stateMachine.MoveNext();
        public void SetStateMachine(IAsyncStateMachine stateMachine) { }
        public ValueTask<TResult> Task => done ? new ValueTask<TResult>(result) : new ValueTask<TResult>(task ?? (task = new Task<TResult>()));

        public void AwaitOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine) where TAwaiter : INotifyCompletion where TStateMachine : IAsyncStateMachine
        {
            if (task == null)
                task = new Task<TResult>();
            Task t = task;
            Builder.Wait(ref awaiter, Builder.Next(t, ref stateMachine));
        }

        public void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine) where TAwaiter : ICriticalNotifyCompletion where TStateMachine : IAsyncStateMachine =>
            AwaitOnCompleted(ref awaiter, ref stateMachine);

        public void SetResult(TResult result)
        {
            if (task == null)
            {
                this.result = result;
                done = true;
            }
            else
            {
                task.TrySet(result);
            }
        }

        public void SetException(Exception exception)
        {
            if (task == null)
                task = new Task<TResult>();
            task.Fail(exception);
        }
    }

    /// <summary>For `async` methods with `yield`. Their state is an object from the beginning.</summary>
    public struct AsyncIteratorMethodBuilder
    {
        private Task task;

        public static AsyncIteratorMethodBuilder Create() => default(AsyncIteratorMethodBuilder);
        public void MoveNext<TStateMachine>(ref TStateMachine stateMachine) where TStateMachine : IAsyncStateMachine => stateMachine.MoveNext();

        public void AwaitOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine) where TAwaiter : INotifyCompletion where TStateMachine : IAsyncStateMachine
        {
            if (task == null)
                task = new Task();
            Task t = task;
            Builder.Wait(ref awaiter, Builder.Next(t, ref stateMachine));
        }

        public void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine) where TAwaiter : ICriticalNotifyCompletion where TStateMachine : IAsyncStateMachine =>
            AwaitOnCompleted(ref awaiter, ref stateMachine);

        public void Complete() { }
    }
}
