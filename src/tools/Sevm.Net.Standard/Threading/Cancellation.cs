using System.Collections.Generic;

namespace System
{
    public class OperationCanceledException : SystemException
    {
        public OperationCanceledException() : base("The operation was canceled.") { }
        public OperationCanceledException(string message) : base(message) { }
        public OperationCanceledException(string message, Exception innerException) : base(message, innerException) { }
        public OperationCanceledException(Threading.CancellationToken token) : this() { CancellationToken = token; }
        public OperationCanceledException(string message, Threading.CancellationToken token) : this(message) { CancellationToken = token; }
        public OperationCanceledException(string message, Exception innerException, Threading.CancellationToken token) : this(message, innerException) { CancellationToken = token; }
        public Threading.CancellationToken CancellationToken { get; }
    }

    public class AggregateException : Exception
    {
        private readonly Exception[] inner;

        public AggregateException() : this("One or more errors occurred.") { }
        public AggregateException(string message) : base(message) { inner = Array.Empty<Exception>(); }
        public AggregateException(string message, Exception innerException) : base(message, innerException) { inner = new[] { innerException }; }
        public AggregateException(params Exception[] innerExceptions) : this("One or more errors occurred.", innerExceptions) { }
        public AggregateException(IEnumerable<Exception> innerExceptions) : this("One or more errors occurred.", new List<Exception>(innerExceptions).ToArray()) { }
        public AggregateException(string message, IEnumerable<Exception> innerExceptions) : this(message, new List<Exception>(innerExceptions).ToArray()) { }

        public AggregateException(string message, params Exception[] innerExceptions) : base(message, innerExceptions.Length == 0 ? null : innerExceptions[0])
        {
            foreach (Exception e in innerExceptions)
                if (e == null)
                    throw new ArgumentException("An element of innerExceptions was null.");
            inner = innerExceptions;
        }

        public Collections.ObjectModel.ReadOnlyCollection<Exception> InnerExceptions => new Collections.ObjectModel.ReadOnlyCollection<Exception>(inner);

        public override string Message
        {
            get
            {
                string text = base.Message;
                foreach (Exception e in inner)
                    text = text + " (" + e.Message + ")";
                return text;
            }
        }

        public override Exception GetBaseException()
        {
            Exception e = this;
            while (e is AggregateException a && a.inner.Length == 1)
                e = a.inner[0];
            return e;
        }

        /// <summary>One exception without others of this type in it.</summary>
        public AggregateException Flatten()
        {
            var flat = new List<Exception>();
            var open = new List<AggregateException> { this };
            for (int i = 0; i < open.Count; i++)
                foreach (Exception e in open[i].inner)
                    if (e is AggregateException a)
                        open.Add(a);
                    else
                        flat.Add(e);
            return new AggregateException(base.Message, flat.ToArray());
        }

        public void Handle(Func<Exception, bool> predicate)
        {
            if (predicate == null)
                UrtRuntime.ArgumentNull("predicate");
            var left = new List<Exception>();
            foreach (Exception e in inner)
                if (!predicate(e))
                    left.Add(e);
            if (left.Count != 0)
                throw new AggregateException(base.Message, left.ToArray());
        }
    }
}

namespace System.Threading
{
    public struct CancellationToken : IEquatable<CancellationToken>
    {
        private readonly CancellationTokenSource source;

        internal CancellationToken(CancellationTokenSource source) { this.source = source; }
        public CancellationToken(bool canceled) { source = canceled ? CancellationTokenSource.Canceled : null; }

        public static CancellationToken None => default(CancellationToken);
        public bool IsCancellationRequested => source != null && source.IsCancellationRequested;
        public bool CanBeCanceled => source != null;
        public WaitHandle WaitHandle => (source ?? new CancellationTokenSource()).WaitHandle;

        public void ThrowIfCancellationRequested()
        {
            if (IsCancellationRequested)
                throw new OperationCanceledException(this);
        }

        public CancellationTokenRegistration Register(Action callback)
        {
            if (callback == null)
                UrtRuntime.ArgumentNull("callback");
            return Add(new CancellationTokenRegistration.Entry { Callback = callback });
        }

        public CancellationTokenRegistration Register(Action<object> callback, object state)
        {
            if (callback == null)
                UrtRuntime.ArgumentNull("callback");
            return Add(new CancellationTokenRegistration.Entry { CallbackWith = callback, State = state });
        }

        private CancellationTokenRegistration Add(CancellationTokenRegistration.Entry entry)
        {
            if (source == null)
                return default(CancellationTokenRegistration);
            source.Add(entry);
            return new CancellationTokenRegistration(source, entry);
        }

        public bool Equals(CancellationToken other) => source == other.source;
        public override bool Equals(object other) => other is CancellationToken t && Equals(t);
        public override int GetHashCode() => source == null ? 0 : source.GetHashCode();
        public static bool operator ==(CancellationToken left, CancellationToken right) => left.Equals(right);
        public static bool operator !=(CancellationToken left, CancellationToken right) => !left.Equals(right);
    }

    public struct CancellationTokenRegistration : IDisposable
    {
        internal sealed class Entry
        {
            internal Action Callback;
            internal Action<object> CallbackWith;
            internal object State;

            internal void Run()
            {
                if (Callback != null)
                    Callback();
                else
                    CallbackWith(State);
            }
        }

        private readonly CancellationTokenSource source;
        private readonly Entry entry;

        internal CancellationTokenRegistration(CancellationTokenSource source, Entry entry)
        {
            this.source = source;
            this.entry = entry;
        }

        public void Dispose()
        {
            if (source != null)
                source.Remove(entry);
        }
    }

    public class CancellationTokenSource : IDisposable
    {
        internal static readonly CancellationTokenSource Canceled = MakeCanceled();

        private Flag canceled, disposed;
        private List<CancellationTokenRegistration.Entry> entries;
        private List<CancellationTokenRegistration> links;
        private Timer timer;
        private ManualResetEvent handle;

        private static CancellationTokenSource MakeCanceled()
        {
            var s = new CancellationTokenSource();
            s.canceled.On = true;
            return s;
        }

        public CancellationTokenSource() { }
        public CancellationTokenSource(int millisecondsDelay) { CancelAfter(millisecondsDelay); }
        public CancellationTokenSource(TimeSpan delay) { CancelAfter(delay); }

        public bool IsCancellationRequested => canceled.On;

        public CancellationToken Token
        {
            get
            {
                Check();
                return new CancellationToken(this);
            }
        }

        private void Check()
        {
            if (disposed.On)
                throw new ObjectDisposedException(null, "The CancellationTokenSource has been disposed.");
        }

        internal void Add(CancellationTokenRegistration.Entry entry)
        {
            Sync.Enter();
            bool now = canceled.On;
            if (!now)
            {
                if (entries == null)
                    entries = new List<CancellationTokenRegistration.Entry>();
                entries.Add(entry);
            }
            Sync.Exit();
            if (now)
                entry.Run();
        }

        internal void Remove(CancellationTokenRegistration.Entry entry)
        {
            Sync.Enter();
            if (entries != null)
                entries.Remove(entry);
            Sync.Exit();
        }

        internal WaitHandle WaitHandle
        {
            get
            {
                Sync.Enter();
                if (handle == null)
                    handle = new ManualResetEvent(canceled.On);
                Sync.Exit();
                return handle;
            }
        }

        public void Cancel() => Cancel(false);

        /// <summary>Runs what is registered, the last one first.</summary>
        public void Cancel(bool throwOnFirstException)
        {
            Check();
            Notify(throwOnFirstException);
        }

        /* A timer or another source can come here while this one is disposed. That is no error. */
        private void Notify(bool throwOnFirstException)
        {
            Sync.Enter();
            bool before = canceled.On;
            canceled.On = true;
            List<CancellationTokenRegistration.Entry> run = entries;
            entries = null;
            ManualResetEvent set = handle;
            Sync.Exit();
            if (before)
                return;
            if (set != null)
                set.Set();
            if (run == null)
                return;
            List<Exception> errors = null;
            for (int i = run.Count - 1; i >= 0; i--)
            {
                try
                {
                    run[i].Run();
                }
                catch (Exception e) when (!throwOnFirstException)
                {
                    if (errors == null)
                        errors = new List<Exception>();
                    errors.Add(e);
                }
            }
            if (errors != null)
                throw new AggregateException(errors);
        }

        public void CancelAfter(TimeSpan delay) => CancelAfter((int)delay.TotalMilliseconds);

        public void CancelAfter(int millisecondsDelay)
        {
            Check();
            if (millisecondsDelay < -1)
                UrtRuntime.ArgumentOutOfRange("millisecondsDelay");
            if (canceled.On)
                return;
            if (timer == null)
                timer = new Timer(s =>
                {
                    var source = (CancellationTokenSource)s;
                    if (!source.disposed.On)
                        source.Notify(false);
                }, this, millisecondsDelay, -1);
            else
                timer.Change(millisecondsDelay, -1);
        }

        public static CancellationTokenSource CreateLinkedTokenSource(CancellationToken token1, CancellationToken token2) => CreateLinkedTokenSource(new[] { token1, token2 });

        public static CancellationTokenSource CreateLinkedTokenSource(params CancellationToken[] tokens)
        {
            if (tokens == null)
                UrtRuntime.ArgumentNull("tokens");
            var result = new CancellationTokenSource { links = new List<CancellationTokenRegistration>() };
            foreach (CancellationToken t in tokens)
                result.links.Add(t.Register(s => ((CancellationTokenSource)s).Notify(false), result));
            return result;
        }

        public void Dispose() => Dispose(true);

        protected virtual void Dispose(bool disposing)
        {
            if (disposed.On)
                return;
            disposed.On = true;
            if (timer != null)
                timer.Dispose();
            if (links != null)
                foreach (CancellationTokenRegistration r in links)
                    r.Dispose();
        }
    }
}
