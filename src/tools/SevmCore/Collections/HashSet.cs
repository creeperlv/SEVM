namespace System.Collections.Generic
{
    public class HashSet<T> : ISet<T>, IReadOnlyCollection<T>
    {
        private HashTable<T, Nothing> table;

        private struct Nothing { }

        public HashSet() { }
        public HashSet(IEqualityComparer<T> comparer) { table.Comparer = comparer; }

        public HashSet(int capacity)
        {
            if (capacity < 0)
                SevmRuntime.NegativeCapacity("capacity");
            table.Reserve(capacity);
        }

        public HashSet(IEnumerable<T> collection) : this(collection, null) { }

        public HashSet(IEnumerable<T> collection, IEqualityComparer<T> comparer)
        {
            if (collection == null)
                SevmRuntime.ArgumentNull("collection");
            table.Comparer = comparer;
            if (collection is ICollection<T> known)
                table.Reserve(known.Count);
            UnionWith(collection);
        }

        public int Count => table.Count;
        public IEqualityComparer<T> Comparer => table.Comparer ?? EqualityComparer<T>.Default;

        public bool Add(T item)
        {
            table.FindOrAdd(item, out bool added);
            return added;
        }

        public bool Contains(T item) => table.Find(item) >= 0;
        public bool Remove(T item) => table.Remove(item);
        public void Clear() => table.Clear();

        public bool TryGetValue(T equalValue, out T actualValue)
        {
            int i = table.Find(equalValue);
            actualValue = i < 0 ? default(T) : table.Slots[i].Key;
            return i >= 0;
        }

        public int RemoveWhere(Predicate<T> match)
        {
            if (match == null)
                SevmRuntime.ArgumentNull("match");
            int removed = 0;
            for (int i = table.Next(0); i >= 0; i = table.Next(i + 1))
                if (match(table.Slots[i].Key))
                {
                    table.RemoveAt(i);
                    removed++;
                }
            return removed;
        }

        public void CopyTo(T[] array) => CopyTo(array, 0, Count);
        public void CopyTo(T[] array, int arrayIndex) => CopyTo(array, arrayIndex, Count);

        public void CopyTo(T[] array, int arrayIndex, int count)
        {
            SevmRuntime.CheckTarget(array, arrayIndex, count);
            for (int i = table.Next(0); i >= 0 && count > 0; i = table.Next(i + 1), count--)
                array[arrayIndex++] = table.Slots[i].Key;
        }

        /* ---- Sets ----------------------------------------------------------------- */

        private static void CheckOther(IEnumerable<T> other)
        {
            if (other == null)
                SevmRuntime.ArgumentNull("other");
        }

        public void UnionWith(IEnumerable<T> other)
        {
            CheckOther(other);
            foreach (T t in other)
                Add(t);
        }

        /// <summary>The other elements, with the equality of this set.</summary>
        private HashSet<T> SetOf(IEnumerable<T> other)
        {
            CheckOther(other);
            return other is HashSet<T> set && set.table.Comparer == table.Comparer ? set : new HashSet<T>(other, table.Comparer);
        }

        public void IntersectWith(IEnumerable<T> other)
        {
            HashSet<T> set = SetOf(other);
            for (int i = table.Next(0); i >= 0; i = table.Next(i + 1))
                if (!set.Contains(table.Slots[i].Key))
                    table.RemoveAt(i);
        }

        public void ExceptWith(IEnumerable<T> other)
        {
            CheckOther(other);
            if (other == this)
                Clear();
            else
                foreach (T t in other)
                    Remove(t);
        }

        public void SymmetricExceptWith(IEnumerable<T> other)
        {
            HashSet<T> set = SetOf(other);
            if (set == this)
            {
                Clear();
                return;
            }
            /* Like .NET, which removes at once only for another set */
            var removed = new List<T>();
            foreach (T t in set)
                if (!Contains(t))
                    Add(t);
                else if (set == other)
                    Remove(t);
                else
                    removed.Add(t);
            foreach (T t in removed)
                Remove(t);
        }

        private bool ContainsAll(IEnumerable<T> other)
        {
            foreach (T t in other)
                if (!Contains(t))
                    return false;
            return true;
        }

        public bool IsSubsetOf(IEnumerable<T> other)
        {
            HashSet<T> set = SetOf(other);
            return Count <= set.Count && set.ContainsAll(this);
        }

        public bool IsProperSubsetOf(IEnumerable<T> other)
        {
            HashSet<T> set = SetOf(other);
            return Count < set.Count && set.ContainsAll(this);
        }

        public bool IsSupersetOf(IEnumerable<T> other)
        {
            CheckOther(other);
            return ContainsAll(other);
        }

        public bool IsProperSupersetOf(IEnumerable<T> other)
        {
            HashSet<T> set = SetOf(other);
            return Count > set.Count && ContainsAll(set);
        }

        public bool Overlaps(IEnumerable<T> other)
        {
            CheckOther(other);
            foreach (T t in other)
                if (Contains(t))
                    return true;
            return false;
        }

        public bool SetEquals(IEnumerable<T> other)
        {
            HashSet<T> set = SetOf(other);
            return Count == set.Count && ContainsAll(set);
        }

        /* ---- Interfaces -------------------------------------------------------------- */

        public Enumerator GetEnumerator() => new Enumerator(this);
        IEnumerator<T> IEnumerable<T>.GetEnumerator() => new Enumerator(this);
        IEnumerator IEnumerable.GetEnumerator() => new Enumerator(this);
        bool ICollection<T>.IsReadOnly => false;
        void ICollection<T>.Add(T item) => Add(item);

        public struct Enumerator : IEnumerator<T>
        {
            private readonly HashSet<T> set;
            private readonly int version;
            private int next;
            private T current;

            internal Enumerator(HashSet<T> set)
            {
                this.set = set;
                version = set.table.Version;
                next = 0;
                current = default(T);
            }

            public T Current => current;

            object IEnumerator.Current
            {
                get
                {
                    if (next <= 0)
                        SevmRuntime.NoCurrent();
                    return current;
                }
            }

            public bool MoveNext()
            {
                if (version != set.table.Version)
                    SevmRuntime.Modified();
                int i = next < 0 ? -1 : set.table.Next(next);
                next = i < 0 ? -1 : i + 1;
                current = i < 0 ? default(T) : set.table.Slots[i].Key;
                return i >= 0;
            }

            void IEnumerator.Reset()
            {
                if (version != set.table.Version)
                    SevmRuntime.Modified();
                next = 0;
            }

            public void Dispose() { }
        }
    }
}
