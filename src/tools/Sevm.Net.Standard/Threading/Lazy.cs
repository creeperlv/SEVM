using System.Threading;

namespace System.Threading
{
    public enum LazyThreadSafetyMode { None, PublicationOnly, ExecutionAndPublication }
}

namespace System
{
    /// <summary>A value that is made when it is first used. If this fails, it fails in the same way every time.</summary>
    public class Lazy<T>
    {
        private readonly Func<T> factory;
        private readonly LazyThreadSafetyMode mode;
        private readonly object guard = new object();
        private T value;
        private Exception error;
        private bool made, busy;

        public Lazy(Func<T> valueFactory) : this(valueFactory, LazyThreadSafetyMode.ExecutionAndPublication) { }
        public Lazy(Func<T> valueFactory, bool isThreadSafe) : this(valueFactory, isThreadSafe ? LazyThreadSafetyMode.ExecutionAndPublication : LazyThreadSafetyMode.None) { }

        public Lazy(Func<T> valueFactory, LazyThreadSafetyMode mode)
        {
            if (valueFactory == null)
                UrtRuntime.ArgumentNull("valueFactory");
            factory = valueFactory;
            this.mode = mode;
        }

        public bool IsValueCreated => Volatile.Read(ref made);

        public T Value
        {
            get
            {
                if (IsValueCreated)
                    return value;
                if (mode == LazyThreadSafetyMode.PublicationOnly)
                {
                    T mine = factory();
                    Monitor.Hold(guard);
                    if (!made)
                    {
                        value = mine;
                        Volatile.Write(ref made, true);
                    }
                    Monitor.Release(guard);
                    return value;
                }
                bool locked = mode == LazyThreadSafetyMode.ExecutionAndPublication;
                if (locked)
                    Monitor.Hold(guard);
                try
                {
                    if (made)
                        return value;
                    if (error != null)
                        Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error);
                    if (busy)
                        throw new InvalidOperationException("ValueFactory attempted to access the Value property of this instance.");
                    busy = true;
                    try
                    {
                        value = factory();
                    }
                    catch (Exception e)
                    {
                        error = e;
                        throw;
                    }
                    finally
                    {
                        busy = false;
                    }
                    Volatile.Write(ref made, true);
                    return value;
                }
                finally
                {
                    if (locked)
                        Monitor.Release(guard);
                }
            }
        }

        public override string ToString() => IsValueCreated ? Value.ToString() : "Value is not created.";
    }
}
