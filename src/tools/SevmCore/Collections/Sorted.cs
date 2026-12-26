namespace System.Collections.Generic
{
    /// <summary>An AA tree: the level of a left child is one lower, that of a right child may be the same, but not twice.</summary>
    internal struct SortedTree<TKey, TValue>
    {
        internal sealed class Node
        {
            internal TKey Key;
            internal TValue Value;
            internal Node Left, Right;
            internal int Level = 1;
        }

        internal Node Root;
        internal IComparer<TKey> Order;
        internal int Count, Version;

        internal int Compare(TKey a, TKey b) => Order == null ? SevmRuntime.Compare(a, b) : Order.Compare(a, b);

        internal Node Find(TKey key)
        {
            Node n = Root;
            while (n != null)
            {
                int order = Compare(key, n.Key);
                if (order == 0)
                    break;
                n = order < 0 ? n.Left : n.Right;
            }
            return n;
        }

        internal Node First()
        {
            Node n = Root;
            while (n != null && n.Left != null)
                n = n.Left;
            return n;
        }

        internal Node Last()
        {
            Node n = Root;
            while (n != null && n.Right != null)
                n = n.Right;
            return n;
        }

        private static Node Skew(Node n)
        {
            Node left = n.Left;
            if (left == null || left.Level != n.Level)
                return n;
            n.Left = left.Right;
            left.Right = n;
            return left;
        }

        private static Node Split(Node n)
        {
            Node right = n.Right;
            if (right == null || right.Right == null || right.Right.Level != n.Level)
                return n;
            n.Right = right.Left;
            right.Left = n;
            right.Level++;
            return right;
        }

        /// <summary>The entry for a key, which may be new.</summary>
        internal Node FindOrAdd(TKey key, out bool added)
        {
            Node found = null;
            int before = Count;
            Root = Insert(Root, key, ref found);
            added = before != Count;
            return found;
        }

        private Node Insert(Node n, TKey key, ref Node found)
        {
            if (n == null)
            {
                Compare(key, key); /* finds keys without an order, also in an empty tree */
                found = new Node { Key = key };
                Count++;
                Version++;
                return found;
            }
            int order = Compare(key, n.Key);
            if (order == 0)
            {
                found = n;
                return n;
            }
            if (order < 0)
                n.Left = Insert(n.Left, key, ref found);
            else
                n.Right = Insert(n.Right, key, ref found);
            return Split(Skew(n));
        }

        internal bool Remove(TKey key)
        {
            int before = Count;
            Root = Delete(Root, key);
            return before != Count;
        }

        private Node Delete(Node n, TKey key)
        {
            if (n == null)
                return null;
            int order = Compare(key, n.Key);
            if (order < 0)
                n.Left = Delete(n.Left, key);
            else if (order > 0)
                n.Right = Delete(n.Right, key);
            else if (n.Left == null || n.Right == null)
            {
                Count--;
                Version++;
                return n.Left ?? n.Right;
            }
            else
            {
                /* The next larger one takes its place. */
                Node next = n.Right;
                while (next.Left != null)
                    next = next.Left;
                n.Key = next.Key;
                n.Value = next.Value;
                n.Right = Delete(n.Right, next.Key);
            }
            int left = n.Left == null ? 0 : n.Left.Level, right = n.Right == null ? 0 : n.Right.Level;
            int wanted = (left < right ? left : right) + 1;
            if (wanted >= n.Level)
                return n;
            n.Level = wanted;
            if (n.Right != null && n.Right.Level > wanted)
                n.Right.Level = wanted;
            n = Skew(n);
            if (n.Right != null)
            {
                n.Right = Skew(n.Right);
                if (n.Right.Right != null)
                    n.Right.Right = Skew(n.Right.Right);
            }
            n = Split(n);
            if (n.Right != null)
                n.Right = Split(n.Right);
            return n;
        }

        internal void Clear()
        {
            Root = null;
            Count = 0;
            Version++;
        }

        /// <summary>Goes through the tree in order.</summary>
        internal struct Walk
        {
            private readonly Node[] path;
            private int depth;
            private readonly bool backwards;
            internal Node Current;

            internal Walk(Node root, bool backwards)
            {
                path = new Node[root == null ? 0 : 2 * root.Level];
                depth = 0;
                this.backwards = backwards;
                Current = null;
                Down(root);
            }

            private void Down(Node n)
            {
                for (; n != null; n = backwards ? n.Right : n.Left)
                    path[depth++] = n;
            }

            internal bool Next()
            {
                Current = depth == 0 ? null : path[--depth];
                if (Current == null)
                    return false;
                Down(backwards ? Current.Left : Current.Right);
                return true;
            }
        }
    }

    public class SortedSet<T> : ISet<T>, IReadOnlyCollection<T>, ICollection
    {
        private SortedTree<T, byte> tree;

        public SortedSet() { }
        public SortedSet(IComparer<T> comparer) { tree.Order = comparer; }
        public SortedSet(IEnumerable<T> collection) : this(collection, null) { }

        public SortedSet(IEnumerable<T> collection, IComparer<T> comparer)
        {
            tree.Order = comparer;
            if (collection == null)
                SevmRuntime.ArgumentNull("collection");
            UnionWith(collection);
        }

        public int Count => tree.Count;
        public IComparer<T> Comparer => tree.Order ?? Comparer<T>.Default;
        public T Min => tree.Root == null ? default(T) : tree.First().Key;
        public T Max => tree.Root == null ? default(T) : tree.Last().Key;

        public bool Add(T item)
        {
            tree.FindOrAdd(item, out bool added);
            return added;
        }

        public bool Contains(T item) => tree.Find(item) != null;
        public bool Remove(T item) => tree.Remove(item);
        public void Clear() => tree.Clear();

        public bool TryGetValue(T equalValue, out T actualValue)
        {
            var n = tree.Find(equalValue);
            actualValue = n == null ? default(T) : n.Key;
            return n != null;
        }

        public int RemoveWhere(Predicate<T> match)
        {
            if (match == null)
                SevmRuntime.ArgumentNull("match");
            int before = Count;
            foreach (T t in ToArray())
                if (match(t))
                    Remove(t);
            return before - Count;
        }

        private T[] ToArray()
        {
            var result = new T[Count];
            CopyTo(result);
            return result;
        }

        public void CopyTo(T[] array) => CopyTo(array, 0, Count);
        public void CopyTo(T[] array, int index) => CopyTo(array, index, Count);

        public void CopyTo(T[] array, int index, int count)
        {
            SevmRuntime.CheckTarget(array, index, count);
            var walk = new SortedTree<T, byte>.Walk(tree.Root, false);
            for (; count > 0 && walk.Next(); count--)
                array[index++] = walk.Current.Key;
        }

        public IEnumerable<T> Reverse()
        {
            int version = tree.Version;
            var walk = new SortedTree<T, byte>.Walk(tree.Root, true);
            while (walk.Next())
            {
                yield return walk.Current.Key;
                if (version != tree.Version)
                    SevmRuntime.Modified();
            }
        }

        /* ---- Sets ----------------------------------------------------------------- */

        private SortedSet<T> SetOf(IEnumerable<T> other)
        {
            if (other == null)
                SevmRuntime.ArgumentNull("other");
            return other is SortedSet<T> set && set.tree.Order == tree.Order ? set : new SortedSet<T>(other, tree.Order);
        }

        public void UnionWith(IEnumerable<T> other)
        {
            if (other == null)
                SevmRuntime.ArgumentNull("other");
            if (other != this)
                foreach (T t in other)
                    Add(t);
        }

        public void IntersectWith(IEnumerable<T> other)
        {
            SortedSet<T> set = SetOf(other);
            foreach (T t in ToArray())
                if (!set.Contains(t))
                    Remove(t);
        }

        public void ExceptWith(IEnumerable<T> other)
        {
            if (other == null)
                SevmRuntime.ArgumentNull("other");
            if (other == this)
                Clear();
            else
                foreach (T t in other)
                    Remove(t);
        }

        public void SymmetricExceptWith(IEnumerable<T> other)
        {
            SortedSet<T> set = SetOf(other);
            if (set == this)
                Clear();
            else
                foreach (T t in set)
                    if (!Remove(t))
                        Add(t);
        }

        private bool ContainsAll(IEnumerable<T> other)
        {
            foreach (T t in other)
                if (!Contains(t))
                    return false;
            return true;
        }

        public bool IsSubsetOf(IEnumerable<T> other) => SetOf(other).ContainsAll(this);

        public bool IsProperSubsetOf(IEnumerable<T> other)
        {
            SortedSet<T> set = SetOf(other);
            return Count < set.Count && set.ContainsAll(this);
        }

        public bool IsSupersetOf(IEnumerable<T> other) => ContainsAll(SetOf(other));

        public bool IsProperSupersetOf(IEnumerable<T> other)
        {
            SortedSet<T> set = SetOf(other);
            return Count > set.Count && ContainsAll(set);
        }

        public bool Overlaps(IEnumerable<T> other)
        {
            foreach (T t in SetOf(other))
                if (Contains(t))
                    return true;
            return false;
        }

        public bool SetEquals(IEnumerable<T> other)
        {
            SortedSet<T> set = SetOf(other);
            return Count == set.Count && ContainsAll(set);
        }

        public Enumerator GetEnumerator() => new Enumerator(this);
        IEnumerator<T> IEnumerable<T>.GetEnumerator() => new Enumerator(this);
        IEnumerator IEnumerable.GetEnumerator() => new Enumerator(this);
        bool ICollection<T>.IsReadOnly => false;
        void ICollection<T>.Add(T item) => Add(item);
        object ICollection.SyncRoot => this;
        bool ICollection.IsSynchronized => false;
        void ICollection.CopyTo(Array array, int index) => SevmRuntime.CopyToUnknown();

        public struct Enumerator : IEnumerator<T>
        {
            private readonly SortedSet<T> set;
            private readonly int version;
            private SortedTree<T, byte>.Walk walk;

            internal Enumerator(SortedSet<T> set)
            {
                this.set = set;
                version = set.tree.Version;
                walk = new SortedTree<T, byte>.Walk(set.tree.Root, false);
            }

            public T Current => walk.Current == null ? default(T) : walk.Current.Key;

            object IEnumerator.Current
            {
                get
                {
                    if (walk.Current == null)
                        SevmRuntime.NoCurrent();
                    return walk.Current.Key;
                }
            }

            public bool MoveNext()
            {
                if (version != set.tree.Version)
                    SevmRuntime.Modified();
                return walk.Next();
            }

            void IEnumerator.Reset()
            {
                if (version != set.tree.Version)
                    SevmRuntime.Modified();
                walk = new SortedTree<T, byte>.Walk(set.tree.Root, false);
            }

            public void Dispose() { }
        }
    }

    /// <summary>What SortedDictionary and SortedList have in common.</summary>
    internal static class Sorted
    {
        internal static void CheckKey<TKey>(TKey key)
        {
            if (key == null)
                SevmRuntime.ArgumentNull("key");
        }

        internal static void Missing<TKey>(TKey key) => throw new KeyNotFoundException("The given key '" + key.ToString() + "' was not present in the dictionary.");
        internal static void Duplicate<TKey>(TKey key) => throw new ArgumentException("An item with the same key has already been added. Key: " + key.ToString());
    }

    public class SortedDictionary<TKey, TValue> : IDictionary<TKey, TValue>, IReadOnlyDictionary<TKey, TValue>
    {
        private SortedTree<TKey, TValue> tree;

        public SortedDictionary() { }
        public SortedDictionary(IComparer<TKey> comparer) { tree.Order = comparer; }
        public SortedDictionary(IDictionary<TKey, TValue> dictionary) : this(dictionary, null) { }

        public SortedDictionary(IDictionary<TKey, TValue> dictionary, IComparer<TKey> comparer)
        {
            if (dictionary == null)
                SevmRuntime.ArgumentNull("dictionary");
            tree.Order = comparer;
            foreach (KeyValuePair<TKey, TValue> p in dictionary)
                Add(p.Key, p.Value);
        }

        public int Count => tree.Count;
        public IComparer<TKey> Comparer => tree.Order ?? Comparer<TKey>.Default;

        public TValue this[TKey key]
        {
            get
            {
                Sorted.CheckKey(key);
                var n = tree.Find(key);
                if (n == null)
                    Sorted.Missing(key);
                return n.Value;
            }
            set
            {
                Sorted.CheckKey(key);
                tree.FindOrAdd(key, out bool added).Value = value;
                if (!added)
                    tree.Version++;
            }
        }

        public void Add(TKey key, TValue value)
        {
            Sorted.CheckKey(key);
            var n = tree.FindOrAdd(key, out bool added);
            if (!added)
                Sorted.Duplicate(key);
            n.Value = value;
        }

        public bool ContainsKey(TKey key)
        {
            Sorted.CheckKey(key);
            return tree.Find(key) != null;
        }

        public bool ContainsValue(TValue value)
        {
            foreach (KeyValuePair<TKey, TValue> p in this)
                if (SevmRuntime.AreEqual(p.Value, value))
                    return true;
            return false;
        }

        public bool TryGetValue(TKey key, out TValue value)
        {
            Sorted.CheckKey(key);
            var n = tree.Find(key);
            value = n == null ? default(TValue) : n.Value;
            return n != null;
        }

        public bool Remove(TKey key)
        {
            Sorted.CheckKey(key);
            return tree.Remove(key);
        }

        public void Clear() => tree.Clear();

        public KeyCollection Keys => new KeyCollection(this);
        public ValueCollection Values => new ValueCollection(this);
        ICollection<TKey> IDictionary<TKey, TValue>.Keys => Keys;
        ICollection<TValue> IDictionary<TKey, TValue>.Values => Values;
        IEnumerable<TKey> IReadOnlyDictionary<TKey, TValue>.Keys => Keys;
        IEnumerable<TValue> IReadOnlyDictionary<TKey, TValue>.Values => Values;

        public void CopyTo(KeyValuePair<TKey, TValue>[] array, int index)
        {
            SevmRuntime.CheckTarget(array, index, Count);
            foreach (KeyValuePair<TKey, TValue> p in this)
                array[index++] = p;
        }

        private bool Has(KeyValuePair<TKey, TValue> item) => TryGetValue(item.Key, out TValue v) && SevmRuntime.AreEqual(v, item.Value);
        bool ICollection<KeyValuePair<TKey, TValue>>.IsReadOnly => false;
        void ICollection<KeyValuePair<TKey, TValue>>.Add(KeyValuePair<TKey, TValue> item) => Add(item.Key, item.Value);
        bool ICollection<KeyValuePair<TKey, TValue>>.Contains(KeyValuePair<TKey, TValue> item) => Has(item);
        bool ICollection<KeyValuePair<TKey, TValue>>.Remove(KeyValuePair<TKey, TValue> item) => Has(item) && Remove(item.Key);

        public Enumerator GetEnumerator() => new Enumerator(this);
        IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() => new Enumerator(this);
        IEnumerator IEnumerable.GetEnumerator() => new Enumerator(this);

        public struct Enumerator : IEnumerator<KeyValuePair<TKey, TValue>>
        {
            private readonly SortedDictionary<TKey, TValue> dictionary;
            private readonly int version;
            private SortedTree<TKey, TValue>.Walk walk;

            internal Enumerator(SortedDictionary<TKey, TValue> dictionary)
            {
                this.dictionary = dictionary;
                version = dictionary.tree.Version;
                walk = new SortedTree<TKey, TValue>.Walk(dictionary.tree.Root, false);
            }

            public KeyValuePair<TKey, TValue> Current => walk.Current == null ? default(KeyValuePair<TKey, TValue>)
                : new KeyValuePair<TKey, TValue>(walk.Current.Key, walk.Current.Value);

            object IEnumerator.Current
            {
                get
                {
                    if (walk.Current == null)
                        SevmRuntime.NoCurrent();
                    return Current;
                }
            }

            public bool MoveNext()
            {
                if (version != dictionary.tree.Version)
                    SevmRuntime.Modified();
                return walk.Next();
            }

            void IEnumerator.Reset()
            {
                if (version != dictionary.tree.Version)
                    SevmRuntime.Modified();
                walk = new SortedTree<TKey, TValue>.Walk(dictionary.tree.Root, false);
            }

            public void Dispose() { }
        }

        public sealed class KeyCollection : ICollection<TKey>, IReadOnlyCollection<TKey>
        {
            private readonly SortedDictionary<TKey, TValue> dictionary;
            public KeyCollection(SortedDictionary<TKey, TValue> dictionary) { this.dictionary = dictionary; }
            public int Count => dictionary.Count;

            public IEnumerator<TKey> GetEnumerator()
            {
                foreach (KeyValuePair<TKey, TValue> p in dictionary)
                    yield return p.Key;
            }

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

            public void CopyTo(TKey[] array, int index)
            {
                SevmRuntime.CheckTarget(array, index, Count);
                foreach (KeyValuePair<TKey, TValue> p in dictionary)
                    array[index++] = p.Key;
            }

            bool ICollection<TKey>.IsReadOnly => true;
            bool ICollection<TKey>.Contains(TKey item) => dictionary.ContainsKey(item);
            void ICollection<TKey>.Add(TKey item) => SevmRuntime.ReadOnly();
            bool ICollection<TKey>.Remove(TKey item) { SevmRuntime.ReadOnly(); return false; }
            void ICollection<TKey>.Clear() => SevmRuntime.ReadOnly();
        }

        public sealed class ValueCollection : ICollection<TValue>, IReadOnlyCollection<TValue>
        {
            private readonly SortedDictionary<TKey, TValue> dictionary;
            public ValueCollection(SortedDictionary<TKey, TValue> dictionary) { this.dictionary = dictionary; }
            public int Count => dictionary.Count;

            public IEnumerator<TValue> GetEnumerator()
            {
                foreach (KeyValuePair<TKey, TValue> p in dictionary)
                    yield return p.Value;
            }

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

            public void CopyTo(TValue[] array, int index)
            {
                SevmRuntime.CheckTarget(array, index, Count);
                foreach (KeyValuePair<TKey, TValue> p in dictionary)
                    array[index++] = p.Value;
            }

            bool ICollection<TValue>.IsReadOnly => true;
            bool ICollection<TValue>.Contains(TValue item) => dictionary.ContainsValue(item);
            void ICollection<TValue>.Add(TValue item) => SevmRuntime.ReadOnly();
            bool ICollection<TValue>.Remove(TValue item) { SevmRuntime.ReadOnly(); return false; }
            void ICollection<TValue>.Clear() => SevmRuntime.ReadOnly();
        }
    }

    public class SortedList<TKey, TValue> : IDictionary<TKey, TValue>, IReadOnlyDictionary<TKey, TValue>
    {
        private readonly List<TKey> keys;
        private readonly List<TValue> values;
        private readonly IComparer<TKey> order;

        public SortedList() : this(0, null) { }
        public SortedList(int capacity) : this(capacity, null) { }
        public SortedList(IComparer<TKey> comparer) : this(0, comparer) { }

        public SortedList(int capacity, IComparer<TKey> comparer)
        {
            keys = new List<TKey>(capacity);
            values = new List<TValue>(capacity);
            order = comparer;
        }

        public SortedList(IDictionary<TKey, TValue> dictionary) : this(dictionary, null) { }

        public SortedList(IDictionary<TKey, TValue> dictionary, IComparer<TKey> comparer) : this(dictionary == null ? 0 : dictionary.Count, comparer)
        {
            if (dictionary == null)
                SevmRuntime.ArgumentNull("dictionary");
            foreach (KeyValuePair<TKey, TValue> p in dictionary)
                Add(p.Key, p.Value);
        }

        public int Count => keys.Count;
        public IComparer<TKey> Comparer => order ?? Comparer<TKey>.Default;

        public int Capacity
        {
            get => keys.Capacity;
            set
            {
                keys.Capacity = value;
                values.Capacity = value;
            }
        }

        public IList<TKey> Keys => keys.AsReadOnly();
        public IList<TValue> Values => values.AsReadOnly();
        ICollection<TKey> IDictionary<TKey, TValue>.Keys => Keys;
        ICollection<TValue> IDictionary<TKey, TValue>.Values => Values;
        IEnumerable<TKey> IReadOnlyDictionary<TKey, TValue>.Keys => Keys;
        IEnumerable<TValue> IReadOnlyDictionary<TKey, TValue>.Values => Values;

        private int Find(TKey key)
        {
            Sorted.CheckKey(key);
            return keys.BinarySearch(key, order);
        }

        public int IndexOfKey(TKey key)
        {
            int i = Find(key);
            return i < 0 ? -1 : i;
        }

        public int IndexOfValue(TValue value) => values.IndexOf(value);
        public bool ContainsKey(TKey key) => Find(key) >= 0;
        public bool ContainsValue(TValue value) => IndexOfValue(value) >= 0;

        public TValue this[TKey key]
        {
            get
            {
                int i = Find(key);
                if (i < 0)
                    Sorted.Missing(key);
                return values[i];
            }
            set
            {
                int i = Find(key);
                if (i >= 0)
                {
                    values[i] = value;
                    keys.version++;
                }
                else
                    Insert(~i, key, value);
            }
        }

        private void Insert(int i, TKey key, TValue value)
        {
            keys.Insert(i, key);
            values.Insert(i, value);
        }

        public void Add(TKey key, TValue value)
        {
            int i = Find(key);
            if (i >= 0)
                Sorted.Duplicate(key);
            Insert(~i, key, value);
        }

        public bool TryGetValue(TKey key, out TValue value)
        {
            int i = Find(key);
            value = i < 0 ? default(TValue) : values[i];
            return i >= 0;
        }

        public bool Remove(TKey key)
        {
            int i = Find(key);
            if (i >= 0)
                RemoveAt(i);
            return i >= 0;
        }

        public void RemoveAt(int index)
        {
            keys.RemoveAt(index);
            values.RemoveAt(index);
        }

        public void Clear()
        {
            keys.Clear();
            values.Clear();
        }

        public void TrimExcess()
        {
            keys.TrimExcess();
            values.TrimExcess();
        }

        private bool Has(KeyValuePair<TKey, TValue> item) => TryGetValue(item.Key, out TValue v) && SevmRuntime.AreEqual(v, item.Value);
        bool ICollection<KeyValuePair<TKey, TValue>>.IsReadOnly => false;
        void ICollection<KeyValuePair<TKey, TValue>>.Add(KeyValuePair<TKey, TValue> item) => Add(item.Key, item.Value);
        bool ICollection<KeyValuePair<TKey, TValue>>.Contains(KeyValuePair<TKey, TValue> item) => Has(item);
        bool ICollection<KeyValuePair<TKey, TValue>>.Remove(KeyValuePair<TKey, TValue> item) => Has(item) && Remove(item.Key);

        void ICollection<KeyValuePair<TKey, TValue>>.CopyTo(KeyValuePair<TKey, TValue>[] array, int index)
        {
            SevmRuntime.CheckTarget(array, index, Count);
            for (int i = 0; i < Count; i++)
                array[index + i] = new KeyValuePair<TKey, TValue>(keys[i], values[i]);
        }

        public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator()
        {
            int i = 0;
            foreach (TKey k in keys)
                yield return new KeyValuePair<TKey, TValue>(k, values[i++]);
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
