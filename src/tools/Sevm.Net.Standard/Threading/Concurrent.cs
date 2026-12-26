using System.Collections.Generic;
using System.Threading;

/* Every collection has one lock, which it holds for each operation. Enumerators work on a copy. */
namespace System.Collections.Concurrent
{
    public interface IProducerConsumerCollection<T> : IEnumerable<T>, ICollection
    {
        void CopyTo(T[] array, int index);
        T[] ToArray();
        bool TryAdd(T item);
        bool TryTake(out T item);
    }

    /// <summary>The part that the queue, the stack and the bag share.</summary>
    public abstract class LockedCollection<T> : IProducerConsumerCollection<T>, IReadOnlyCollection<T>
    {
        internal LockedCollection() { }
        internal abstract int CountNow { get; }
        internal abstract void AddNow(T item);
        internal abstract T TakeNow();
        internal abstract T PeekNow();
        internal abstract T[] CopyNow();
        internal abstract void ClearNow();

        public int Count
        {
            get
            {
                Monitor.Hold(this);
                int n = CountNow;
                Monitor.Release(this);
                return n;
            }
        }

        public bool IsEmpty => Count == 0;
        bool ICollection.IsSynchronized => false;
        object ICollection.SyncRoot => throw new NotSupportedException("The SyncRoot property may not be used for the synchronization of concurrent collections.");

        internal void Put(T item)
        {
            Monitor.Hold(this);
            try
            {
                AddNow(item);
            }
            finally
            {
                Monitor.Release(this);
            }
        }

        bool IProducerConsumerCollection<T>.TryAdd(T item)
        {
            Put(item);
            return true;
        }

        bool IProducerConsumerCollection<T>.TryTake(out T item) => Take(out item, true);

        internal bool Take(out T item, bool remove)
        {
            Monitor.Hold(this);
            bool any = CountNow != 0;
            item = !any ? default(T) : remove ? TakeNow() : PeekNow();
            Monitor.Release(this);
            return any;
        }

        public T[] ToArray()
        {
            Monitor.Hold(this);
            try
            {
                return CopyNow();
            }
            finally
            {
                Monitor.Release(this);
            }
        }

        public void Clear()
        {
            Monitor.Hold(this);
            ClearNow();
            Monitor.Release(this);
        }

        public void CopyTo(T[] array, int index)
        {
            if (array == null)
                UrtRuntime.ArgumentNull("array");
            T[] items = ToArray();
            Array.Copy(items, 0, array, index, items.Length);
        }

        void ICollection.CopyTo(Array array, int index) => CopyTo((T[])array, index);

        public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)ToArray()).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public class ConcurrentQueue<T> : LockedCollection<T>
    {
        private readonly Queue<T> items;

        public ConcurrentQueue() { items = new Queue<T>(); }
        public ConcurrentQueue(IEnumerable<T> collection) { items = new Queue<T>(collection); }

        internal override int CountNow => items.Count;
        internal override void AddNow(T item) => items.Enqueue(item);
        internal override T TakeNow() => items.Dequeue();
        internal override T PeekNow() => items.Peek();
        internal override T[] CopyNow() => items.ToArray();
        internal override void ClearNow() => items.Clear();

        public void Enqueue(T item) => Put(item);
        public bool TryDequeue(out T result) => Take(out result, true);
        public bool TryPeek(out T result) => Take(out result, false);
    }

    public class ConcurrentStack<T> : LockedCollection<T>
    {
        private readonly Stack<T> items;

        public ConcurrentStack() { items = new Stack<T>(); }
        public ConcurrentStack(IEnumerable<T> collection) { items = new Stack<T>(collection); }

        internal override int CountNow => items.Count;
        internal override void AddNow(T item) => items.Push(item);
        internal override T TakeNow() => items.Pop();
        internal override T PeekNow() => items.Peek();
        internal override T[] CopyNow() => items.ToArray();
        internal override void ClearNow() => items.Clear();

        public void Push(T item) => Put(item);
        public bool TryPop(out T result) => Take(out result, true);
        public bool TryPeek(out T result) => Take(out result, false);

        public void PushRange(T[] items)
        {
            if (items == null)
                UrtRuntime.ArgumentNull("items");
            Monitor.Hold(this);
            try
            {
                foreach (T item in items)
                    AddNow(item);
            }
            finally
            {
                Monitor.Release(this);
            }
        }

        public int TryPopRange(T[] items)
        {
            if (items == null)
                UrtRuntime.ArgumentNull("items");
            int n = 0;
            while (n < items.Length && TryPop(out T item))
                items[n++] = item;
            return n;
        }
    }

    /// <summary>The order is that of a stack, as in .NET for a thread that takes what it has added.</summary>
    public class ConcurrentBag<T> : LockedCollection<T>
    {
        private readonly Stack<T> items;

        public ConcurrentBag() { items = new Stack<T>(); }
        public ConcurrentBag(IEnumerable<T> collection) { items = new Stack<T>(collection); }

        internal override int CountNow => items.Count;
        internal override void AddNow(T item) => items.Push(item);
        internal override T TakeNow() => items.Pop();
        internal override T PeekNow() => items.Peek();
        internal override T[] CopyNow() => items.ToArray();
        internal override void ClearNow() => items.Clear();

        public void Add(T item) => Put(item);
        public bool TryTake(out T result) => Take(out result, true);
        public bool TryPeek(out T result) => Take(out result, false);
    }

    /// <summary>The functions that callers pass run without the lock, so a value can be made that nobody gets.</summary>
    public class ConcurrentDictionary<TKey, TValue> : IDictionary<TKey, TValue>, IReadOnlyDictionary<TKey, TValue>
    {
        private readonly Dictionary<TKey, TValue> items;

        public ConcurrentDictionary() { items = new Dictionary<TKey, TValue>(); }
        public ConcurrentDictionary(int concurrencyLevel, int capacity) { items = new Dictionary<TKey, TValue>(capacity); }
        public ConcurrentDictionary(IEqualityComparer<TKey> comparer) { items = new Dictionary<TKey, TValue>(comparer); }

        public ConcurrentDictionary(IEnumerable<KeyValuePair<TKey, TValue>> collection) : this()
        {
            if (collection == null)
                UrtRuntime.ArgumentNull("collection");
            foreach (KeyValuePair<TKey, TValue> p in collection)
                items.Add(p.Key, p.Value);
        }

        private static void Check(TKey key)
        {
            if (key == null)
                UrtRuntime.ArgumentNull("key");
        }

        private static void CheckFactory(object f, string name)
        {
            if (f == null)
                UrtRuntime.ArgumentNull(name);
        }

        public int Count
        {
            get
            {
                Monitor.Hold(this);
                int n = items.Count;
                Monitor.Release(this);
                return n;
            }
        }

        public bool IsEmpty => Count == 0;

        public bool TryGetValue(TKey key, out TValue value)
        {
            Check(key);
            Monitor.Hold(this);
            try
            {
                return items.TryGetValue(key, out value);
            }
            finally
            {
                Monitor.Release(this);
            }
        }

        public bool ContainsKey(TKey key) => TryGetValue(key, out TValue value);

        public bool TryAdd(TKey key, TValue value)
        {
            Check(key);
            Monitor.Hold(this);
            try
            {
                if (items.ContainsKey(key))
                    return false;
                items.Add(key, value);
                return true;
            }
            finally
            {
                Monitor.Release(this);
            }
        }

        public bool TryRemove(TKey key, out TValue value)
        {
            Check(key);
            Monitor.Hold(this);
            try
            {
                return items.TryGetValue(key, out value) && items.Remove(key);
            }
            finally
            {
                Monitor.Release(this);
            }
        }

        public bool TryUpdate(TKey key, TValue newValue, TValue comparisonValue)
        {
            Check(key);
            Monitor.Hold(this);
            try
            {
                if (!items.TryGetValue(key, out TValue now) || !EqualityComparer<TValue>.Default.Equals(now, comparisonValue))
                    return false;
                items[key] = newValue;
                return true;
            }
            finally
            {
                Monitor.Release(this);
            }
        }

        public TValue this[TKey key]
        {
            get => TryGetValue(key, out TValue value) ? value : throw new KeyNotFoundException("The given key '" + key.ToString() + "' was not present in the dictionary.");
            set
            {
                Check(key);
                Monitor.Hold(this);
                try
                {
                    items[key] = value;
                }
                finally
                {
                    Monitor.Release(this);
                }
            }
        }

        public TValue GetOrAdd(TKey key, TValue value)
        {
            while (true)
            {
                if (TryGetValue(key, out TValue now))
                    return now;
                if (TryAdd(key, value))
                    return value;
            }
        }

        public TValue GetOrAdd(TKey key, Func<TKey, TValue> valueFactory)
        {
            CheckFactory(valueFactory, "valueFactory");
            return TryGetValue(key, out TValue now) ? now : GetOrAdd(key, valueFactory(key));
        }

        public TValue AddOrUpdate(TKey key, TValue addValue, Func<TKey, TValue, TValue> updateValueFactory) => AddOrUpdate(key, k => addValue, updateValueFactory);

        public TValue AddOrUpdate(TKey key, Func<TKey, TValue> addValueFactory, Func<TKey, TValue, TValue> updateValueFactory)
        {
            CheckFactory(addValueFactory, "addValueFactory");
            CheckFactory(updateValueFactory, "updateValueFactory");
            while (true)
            {
                TValue result;
                if (TryGetValue(key, out TValue now))
                {
                    result = updateValueFactory(key, now);
                    if (TryUpdate(key, result, now))
                        return result;
                }
                else
                {
                    result = addValueFactory(key);
                    if (TryAdd(key, result))
                        return result;
                }
            }
        }

        public void Clear()
        {
            Monitor.Hold(this);
            items.Clear();
            Monitor.Release(this);
        }

        public KeyValuePair<TKey, TValue>[] ToArray()
        {
            Monitor.Hold(this);
            try
            {
                var result = new KeyValuePair<TKey, TValue>[items.Count];
                int n = 0;
                foreach (KeyValuePair<TKey, TValue> p in items)
                    result[n++] = p;
                return result;
            }
            finally
            {
                Monitor.Release(this);
            }
        }

        public ICollection<TKey> Keys
        {
            get
            {
                var keys = new List<TKey>();
                foreach (KeyValuePair<TKey, TValue> p in ToArray())
                    keys.Add(p.Key);
                return keys;
            }
        }

        public ICollection<TValue> Values
        {
            get
            {
                var values = new List<TValue>();
                foreach (KeyValuePair<TKey, TValue> p in ToArray())
                    values.Add(p.Value);
                return values;
            }
        }

        IEnumerable<TKey> IReadOnlyDictionary<TKey, TValue>.Keys => Keys;
        IEnumerable<TValue> IReadOnlyDictionary<TKey, TValue>.Values => Values;
        bool ICollection<KeyValuePair<TKey, TValue>>.IsReadOnly => false;

        void IDictionary<TKey, TValue>.Add(TKey key, TValue value)
        {
            if (!TryAdd(key, value))
                throw new ArgumentException("The key already existed in the dictionary.");
        }

        bool IDictionary<TKey, TValue>.Remove(TKey key) => TryRemove(key, out TValue value);
        void ICollection<KeyValuePair<TKey, TValue>>.Add(KeyValuePair<TKey, TValue> item) => ((IDictionary<TKey, TValue>)this).Add(item.Key, item.Value);
        bool ICollection<KeyValuePair<TKey, TValue>>.Contains(KeyValuePair<TKey, TValue> item) => TryGetValue(item.Key, out TValue v) && EqualityComparer<TValue>.Default.Equals(v, item.Value);

        bool ICollection<KeyValuePair<TKey, TValue>>.Remove(KeyValuePair<TKey, TValue> item)
        {
            Monitor.Hold(this);
            try
            {
                return items.TryGetValue(item.Key, out TValue now) && EqualityComparer<TValue>.Default.Equals(now, item.Value) && items.Remove(item.Key);
            }
            finally
            {
                Monitor.Release(this);
            }
        }

        void ICollection<KeyValuePair<TKey, TValue>>.CopyTo(KeyValuePair<TKey, TValue>[] array, int index)
        {
            KeyValuePair<TKey, TValue>[] all = ToArray();
            Array.Copy(all, 0, array, index, all.Length);
        }

        public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator() => ((IEnumerable<KeyValuePair<TKey, TValue>>)ToArray()).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>Waits for something to take, and for space.</summary>
    public class BlockingCollection<T> : IEnumerable<T>, IDisposable
    {
        private readonly IProducerConsumerCollection<T> items;
        private int count, ready; /* with those that a thread is adding or taking, and without them */
        private bool complete;

        public BlockingCollection() : this(new ConcurrentQueue<T>()) { }
        public BlockingCollection(int boundedCapacity) : this(new ConcurrentQueue<T>(), boundedCapacity) { }

        public BlockingCollection(IProducerConsumerCollection<T> collection)
        {
            if (collection == null)
                UrtRuntime.ArgumentNull("collection");
            items = collection;
            count = ready = collection.Count;
            BoundedCapacity = -1;
        }

        public BlockingCollection(IProducerConsumerCollection<T> collection, int boundedCapacity) : this(collection)
        {
            if (boundedCapacity < 1)
                UrtRuntime.ArgumentOutOfRange("boundedCapacity");
            BoundedCapacity = boundedCapacity;
        }

        public int BoundedCapacity { get; }
        public int Count => Volatile.Read(ref count);
        public bool IsAddingCompleted => Volatile.Read(ref complete);
        public bool IsCompleted => IsAddingCompleted && Count == 0;

        private static void Wake()
        {
            Sync.Enter();
            Sync.Changed();
            Sync.Exit();
        }

        public void Add(T item) => TryAdd(item, Timeout.Infinite, CancellationToken.None);
        public void Add(T item, CancellationToken cancellationToken) => TryAdd(item, Timeout.Infinite, cancellationToken);
        public bool TryAdd(T item) => TryAdd(item, 0, CancellationToken.None);
        public bool TryAdd(T item, int millisecondsTimeout) => TryAdd(item, millisecondsTimeout, CancellationToken.None);

        public bool TryAdd(T item, int millisecondsTimeout, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            long end = Clock.End(millisecondsTimeout);
            CancellationTokenRegistration wake = cancellationToken.CanBeCanceled ? cancellationToken.Register(Wake) : default(CancellationTokenRegistration);
            Sync.Enter();
            bool open;
            try
            {
                while (!complete && count == BoundedCapacity && !cancellationToken.IsCancellationRequested && Sync.Wait(end)) { }
                open = !complete && count != BoundedCapacity;
                if (open)
                    count++;
            }
            finally
            {
                Sync.Exit();
            }
            wake.Dispose();
            if (!open)
            {
                if (IsAddingCompleted)
                    throw new InvalidOperationException("The collection has been marked as complete with regards to additions.");
                cancellationToken.ThrowIfCancellationRequested();
                return false;
            }
            if (!items.TryAdd(item))
                throw new InvalidOperationException("The underlying collection didn't accept the item.");
            Sync.Enter();
            ready++;
            Sync.Changed();
            Sync.Exit();
            return true;
        }

        public void CompleteAdding()
        {
            Sync.Enter();
            complete = true;
            Sync.Changed();
            Sync.Exit();
        }

        public T Take() => Take(CancellationToken.None);

        public T Take(CancellationToken cancellationToken)
        {
            if (!TryTake(out T item, Timeout.Infinite, cancellationToken))
                throw new InvalidOperationException("The collection argument is empty and has been marked as complete with regards to additions.");
            return item;
        }

        public bool TryTake(out T item) => TryTake(out item, 0, CancellationToken.None);
        public bool TryTake(out T item, int millisecondsTimeout) => TryTake(out item, millisecondsTimeout, CancellationToken.None);

        public bool TryTake(out T item, int millisecondsTimeout, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            long end = Clock.End(millisecondsTimeout);
            CancellationTokenRegistration wake = cancellationToken.CanBeCanceled ? cancellationToken.Register(Wake) : default(CancellationTokenRegistration);
            Sync.Enter();
            bool found;
            try
            {
                while (ready == 0 && !(complete && count == 0) && !cancellationToken.IsCancellationRequested && Sync.Wait(end)) { }
                found = ready != 0;
                if (found)
                    ready--;
            }
            finally
            {
                Sync.Exit();
            }
            wake.Dispose();
            item = default(T);
            if (found)
            {
                if (!items.TryTake(out item))
                    throw new InvalidOperationException("The underlying collection was modified from outside of the BlockingCollection<T>.");
                Sync.Enter();
                count--;
                Sync.Changed();
                Sync.Exit();
                return true;
            }
            cancellationToken.ThrowIfCancellationRequested();
            return false;
        }

        public T[] ToArray() => items.ToArray();
        public IEnumerable<T> GetConsumingEnumerable() => GetConsumingEnumerable(CancellationToken.None);

        public IEnumerable<T> GetConsumingEnumerable(CancellationToken cancellationToken)
        {
            while (TryTake(out T item, Timeout.Infinite, cancellationToken))
                yield return item;
        }

        public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)ToArray()).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        public void Dispose() { }
    }
}
