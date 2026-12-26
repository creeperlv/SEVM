using System.Collections.ObjectModel;

namespace System.Collections.Generic
{
    public class List<T> : IList<T>, IReadOnlyList<T>, IList
    {
        internal T[] items;
        internal int size;
        internal int version;

        public List() { items = Array.Empty<T>(); }

        public List(int capacity)
        {
            if (capacity < 0)
                SevmRuntime.NegativeCapacity("capacity");
            items = capacity == 0 ? Array.Empty<T>() : new T[capacity];
        }

        public List(IEnumerable<T> collection)
        {
            if (collection == null)
                SevmRuntime.ArgumentNull("collection");
            items = Array.Empty<T>();
            InsertRange(0, collection);
        }

        public int Count => size;

        public int Capacity
        {
            get => items.Length;
            set
            {
                if (value < size)
                    throw new ArgumentOutOfRangeException("value", "capacity was less than the current size.");
                if (value != items.Length)
                    Array.Resize(ref items, value);
            }
        }

        public T this[int index]
        {
            get
            {
                if ((uint)index >= (uint)size)
                    SevmRuntime.ArgumentOutOfRange("index");
                return items[index];
            }
            set
            {
                if ((uint)index >= (uint)size)
                    SevmRuntime.ArgumentOutOfRange("index");
                items[index] = value;
                version++;
            }
        }

        private void Grow(int wanted)
        {
            int capacity = items.Length == 0 ? 4 : items.Length > Int32.MaxValue / 2 ? Int32.MaxValue : items.Length * 2;
            Capacity = capacity < wanted ? wanted : capacity;
        }

        public void Add(T item)
        {
            version++;
            if (size == items.Length)
                Grow(size + 1);
            items[size++] = item;
        }

        public void AddRange(IEnumerable<T> collection) => InsertRange(size, collection);

        public void Insert(int index, T item)
        {
            if ((uint)index > (uint)size)
                SevmRuntime.ArgumentOutOfRange("index");
            MakeRoom(index, 1);
            items[index] = item;
        }

        private void MakeRoom(int index, int count)
        {
            if (count > items.Length - size)
                Grow(Sum(size, count));
            Array.Move(items, index, items, index + count, size - index);
            size += count;
            version++;
        }

        private static int Sum(int a, int b)
        {
            if (b > Int32.MaxValue - a)
                throw new OutOfMemoryException();
            return a + b;
        }

        public void InsertRange(int index, IEnumerable<T> collection)
        {
            if (collection == null)
                SevmRuntime.ArgumentNull("collection");
            if ((uint)index > (uint)size)
                SevmRuntime.ArgumentOutOfRange("index");
            if (collection is ICollection<T> known)
            {
                int count = known.Count;
                if (count == 0)
                    return;
                T[] source = null;
                if (known == this)
                    source = ToArray();
                MakeRoom(index, count);
                if (source == null)
                    known.CopyTo(items, index);
                else
                    Array.Move(source, 0, items, index, count);
                return;
            }
            foreach (T t in collection)
                Insert(index++, t);
        }

        public void RemoveAt(int index)
        {
            if ((uint)index >= (uint)size)
                SevmRuntime.ArgumentOutOfRange("index");
            RemoveRange(index, 1);
        }

        private void CheckRange(int index, int count)
        {
            if (index < 0)
                SevmRuntime.NegativeCapacity("index");
            if (count < 0)
                SevmRuntime.NegativeCapacity("count");
            if (count > size - index)
                throw new ArgumentException("Offset and length were out of bounds for the array or count is greater than the number of elements from index to the end of the source collection.");
        }

        public void RemoveRange(int index, int count)
        {
            CheckRange(index, count);
            if (count == 0)
                return;
            Array.Move(items, index + count, items, index, size - index - count);
            size -= count;
            /* The collector must not see them any more. */
            for (int i = 0; i < count; i++)
                items[size + i] = default(T);
            version++;
        }

        public bool Remove(T item)
        {
            int index = IndexOf(item);
            if (index < 0)
                return false;
            RemoveRange(index, 1);
            return true;
        }

        public int RemoveAll(Predicate<T> match)
        {
            if (match == null)
                SevmRuntime.ArgumentNull("match");
            int kept = 0;
            for (int i = 0; i < size; i++)
                if (!match(items[i]))
                    items[kept++] = items[i];
            int removed = size - kept;
            RemoveRange(kept, removed);
            return removed;
        }

        public void Clear()
        {
            version++;
            for (int i = 0; i < size; i++)
                items[i] = default(T);
            size = 0;
        }

        public int IndexOf(T item) => Array.IndexOf(items, item, 0, size);
        public int IndexOf(T item, int index) => IndexOf(item, index, size - index);

        public int IndexOf(T item, int index, int count)
        {
            CheckRange(index, count);
            return Array.IndexOf(items, item, index, count);
        }

        public int LastIndexOf(T item) => size == 0 ? -1 : Array.LastIndexOf(items, item, size - 1, size);
        public bool Contains(T item) => IndexOf(item) >= 0;

        public void CopyTo(T[] array) => CopyTo(array, 0);

        public void CopyTo(T[] array, int arrayIndex)
        {
            SevmRuntime.CheckTarget(array, arrayIndex, size);
            Array.Move(items, 0, array, arrayIndex, size);
        }

        public void CopyTo(int index, T[] array, int arrayIndex, int count)
        {
            CheckRange(index, count);
            SevmRuntime.CheckTarget(array, arrayIndex, count);
            Array.Move(items, index, array, arrayIndex, count);
        }

        public T[] ToArray()
        {
            if (size == 0)
                return Array.Empty<T>();
            var result = new T[size];
            Array.Move(items, 0, result, 0, size);
            return result;
        }

        public List<T> GetRange(int index, int count)
        {
            CheckRange(index, count);
            var result = new List<T>(count);
            Array.Move(items, index, result.items, 0, count);
            result.size = count;
            return result;
        }

        public void TrimExcess()
        {
            if (size < items.Length * 9L / 10)
                Capacity = size;
        }

        public ReadOnlyCollection<T> AsReadOnly() => new ReadOnlyCollection<T>(this);

        /* ---- With delegates ------------------------------------------------- */

        public int FindIndex(Predicate<T> match) => Array.FindIndex(items, 0, size, match);

        public int FindIndex(int startIndex, Predicate<T> match)
        {
            CheckRange(startIndex, size - startIndex);
            return Array.FindIndex(items, startIndex, size - startIndex, match);
        }

        public int FindLastIndex(Predicate<T> match)
        {
            if (match == null)
                SevmRuntime.ArgumentNull("match");
            for (int i = size - 1; i >= 0; i--)
                if (match(items[i]))
                    return i;
            return -1;
        }

        public bool Exists(Predicate<T> match) => FindIndex(match) >= 0;

        public T Find(Predicate<T> match)
        {
            int i = FindIndex(match);
            return i < 0 ? default(T) : items[i];
        }

        public T FindLast(Predicate<T> match)
        {
            int i = FindLastIndex(match);
            return i < 0 ? default(T) : items[i];
        }

        public List<T> FindAll(Predicate<T> match)
        {
            if (match == null)
                SevmRuntime.ArgumentNull("match");
            var result = new List<T>();
            for (int i = 0; i < size; i++)
                if (match(items[i]))
                    result.Add(items[i]);
            return result;
        }

        public bool TrueForAll(Predicate<T> match)
        {
            if (match == null)
                SevmRuntime.ArgumentNull("match");
            for (int i = 0; i < size; i++)
                if (!match(items[i]))
                    return false;
            return true;
        }

        public void ForEach(Action<T> action)
        {
            if (action == null)
                SevmRuntime.ArgumentNull("action");
            int start = version;
            for (int i = 0; i < size && start == version; i++)
                action(items[i]);
            if (start != version)
                SevmRuntime.Modified();
        }

        public List<TOutput> ConvertAll<TOutput>(Converter<T, TOutput> converter)
        {
            if (converter == null)
                SevmRuntime.ArgumentNull("converter");
            var result = new List<TOutput>(size);
            for (int i = 0; i < size; i++)
                result.Add(converter(items[i]));
            return result;
        }

        /* ---- Order -------------------------------------------------------------- */

        public void Reverse() => Reverse(0, size);

        public void Reverse(int index, int count)
        {
            CheckRange(index, count);
            Array.Reverse(items, index, count);
            version++;
        }

        public void Sort() => Sort(0, size, null);
        public void Sort(IComparer<T> comparer) => Sort(0, size, comparer);

        public void Sort(int index, int count, IComparer<T> comparer)
        {
            CheckRange(index, count);
            Array.Sort(items, index, count, comparer);
            version++;
        }

        public void Sort(Comparison<T> comparison)
        {
            if (comparison == null)
                SevmRuntime.ArgumentNull("comparison");
            Sorter.Sort(items, (byte[])null, 0, size, new Sorter.ByMethod<T>(comparison));
            version++;
        }

        public int BinarySearch(T item) => Array.BinarySearch(items, 0, size, item, null);
        public int BinarySearch(T item, IComparer<T> comparer) => Array.BinarySearch(items, 0, size, item, comparer);

        public int BinarySearch(int index, int count, T item, IComparer<T> comparer)
        {
            CheckRange(index, count);
            return Array.BinarySearch(items, index, count, item, comparer);
        }

        /* ---- Interfaces ------------------------------------------------------------ */

        public Enumerator GetEnumerator() => new Enumerator(this);
        IEnumerator<T> IEnumerable<T>.GetEnumerator() => new Enumerator(this);
        IEnumerator IEnumerable.GetEnumerator() => new Enumerator(this);

        bool ICollection<T>.IsReadOnly => false;
        bool IList.IsReadOnly => false;
        bool IList.IsFixedSize => false;
        object ICollection.SyncRoot => this;
        bool ICollection.IsSynchronized => false;
        void ICollection.CopyTo(Array array, int index) => SevmRuntime.CopyToUnknown();
        object IList.this[int index] { get => this[index]; set => this[index] = SevmRuntime.CheckedCast<T>(value, "value"); }
        bool IList.Contains(object value) => SevmRuntime.IsValueFor<T>(value) && Contains((T)value);
        int IList.IndexOf(object value) => SevmRuntime.IsValueFor<T>(value) ? IndexOf((T)value) : -1;
        void IList.Insert(int index, object value) => Insert(index, SevmRuntime.CheckedCast<T>(value, "value"));

        int IList.Add(object value)
        {
            Add(SevmRuntime.CheckedCast<T>(value, "value"));
            return size - 1;
        }

        void IList.Remove(object value)
        {
            if (SevmRuntime.IsValueFor<T>(value))
                Remove((T)value);
        }

        public struct Enumerator : IEnumerator<T>
        {
            private readonly List<T> list;
            private readonly int version;
            private int next;
            private T current;

            internal Enumerator(List<T> list)
            {
                this.list = list;
                version = list.version;
                next = 0;
                current = default(T);
            }

            public T Current => current;

            object IEnumerator.Current
            {
                get
                {
                    if (next == 0 || next == list.size + 1)
                        SevmRuntime.NoCurrent();
                    return current;
                }
            }

            public bool MoveNext()
            {
                if (version != list.version)
                    SevmRuntime.Modified();
                if (next < list.size)
                {
                    current = list.items[next++];
                    return true;
                }
                next = list.size + 1;
                current = default(T);
                return false;
            }

            void IEnumerator.Reset()
            {
                if (version != list.version)
                    SevmRuntime.Modified();
                next = 0;
                current = default(T);
            }

            public void Dispose() { }
        }
    }
}
