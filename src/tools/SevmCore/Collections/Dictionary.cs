namespace System.Collections.Generic
{
    /// <summary>
    /// Entries in the order of their insertion, with chains through them, as in .NET. So the enumeration has the same order,
    /// whatever the hash codes are.
    /// </summary>
    internal struct HashTable<TKey, TEntry>
    {
        internal struct Slot
        {
            internal int Hash;
            /// <summary>The next entry of the chain, or -1. Below -1: free, and -3 - the next free one.</summary>
            internal int Next;
            internal TKey Key;
            internal TEntry Value;
        }

        internal Slot[] Slots;
        private int[] buckets; /* index + 1 */
        internal IEqualityComparer<TKey> Comparer;
        internal int Used, Version;
        private int free, freeCount;

        internal int Count => Used - freeCount;

        private static readonly int[] primes =
        {
            3, 7, 11, 17, 23, 29, 37, 47, 59, 71, 89, 107, 131, 163, 197, 239, 293, 353, 431, 521, 631, 761, 919, 1103, 1327, 1597, 1931, 2333, 2801,
            3371, 4049, 4861, 5839, 7013, 8419, 10103, 12143, 14591, 17519, 21023, 25229, 30293, 36353, 43627, 52361, 62851, 75431, 90523, 108631,
            130363, 156437, 187751, 225307, 270371, 324449, 389357, 467237, 560689, 672827, 807403, 968897, 1162687, 1395263, 1674319, 2009191,
            2411033, 2893249, 3471899, 4166287, 4999559, 5999471, 7199369, 14398739, 28797479, 57594959, 115189919, 230379839, 460759679, 921519361, 1843038721
        };

        private static int Prime(int minimum)
        {
            foreach (int p in primes)
                if (p >= minimum)
                    return p;
            throw new OutOfMemoryException();
        }

        internal void Reserve(int capacity)
        {
            if (capacity > (Slots == null ? 0 : Slots.Length))
                Resize(Prime(capacity));
        }

        private void Resize(int size)
        {
            Array.Resize(ref Slots, size);
            buckets = new int[size];
            for (int i = 0; i < Used; i++)
                if (Slots[i].Next >= -1)
                    Link(i);
        }

        private void Link(int i)
        {
            ref int bucket = ref buckets[(int)((uint)Slots[i].Hash % (uint)buckets.Length)];
            Slots[i].Next = bucket - 1;
            bucket = i + 1;
        }

        private int HashOf(TKey key) => Comparer == null ? SevmRuntime.HashOf(key) : Comparer.GetHashCode(key);
        private bool AreEqual(TKey a, TKey b) => Comparer == null ? SevmRuntime.AreEqual(a, b) : Comparer.Equals(a, b);

        /// <summary>The index of the entry, or -1.</summary>
        internal int Find(TKey key) => buckets == null ? -1 : Find(key, HashOf(key));

        private int Find(TKey key, int hash)
        {
            for (int i = buckets[(int)((uint)hash % (uint)buckets.Length)] - 1; i >= 0; i = Slots[i].Next)
                if (Slots[i].Hash == hash && AreEqual(Slots[i].Key, key))
                    return i;
            return -1;
        }

        /// <summary>The index of the entry, which may be new.</summary>
        internal int FindOrAdd(TKey key, out bool added)
        {
            if (buckets == null)
                Resize(3);
            int hash = HashOf(key), i = Find(key, hash);
            added = i < 0;
            if (!added)
                return i;
            if (freeCount > 0)
            {
                i = free;
                free = -3 - Slots[i].Next;
                freeCount--;
            }
            else
            {
                if (Used == Slots.Length)
                    Resize(Prime(Used > Int32.MaxValue / 2 ? Int32.MaxValue : Used * 2));
                i = Used++;
            }
            Slots[i].Hash = hash;
            Slots[i].Key = key;
            Link(i);
            Version++;
            return i;
        }

        internal bool Remove(TKey key)
        {
            int i = Find(key);
            if (i < 0)
                return false;
            RemoveAt(i);
            return true;
        }

        internal void RemoveAt(int i)
        {
            ref int bucket = ref buckets[(int)((uint)Slots[i].Hash % (uint)buckets.Length)];
            if (bucket == i + 1)
                bucket = Slots[i].Next + 1;
            else
            {
                int before = bucket - 1;
                while (Slots[before].Next != i)
                    before = Slots[before].Next;
                Slots[before].Next = Slots[i].Next;
            }
            Slots[i] = default(Slot);
            Slots[i].Next = -3 - (freeCount == 0 ? -1 : free);
            free = i;
            freeCount++;
        }

        internal void Clear()
        {
            if (Used == 0)
                return;
            Slots = new Slot[Slots.Length];
            buckets = new int[buckets.Length];
            Used = freeCount = 0;
        }

        /// <summary>The next entry from `i` on, or -1.</summary>
        internal int Next(int i)
        {
            for (; i < Used; i++)
                if (Slots[i].Next >= -1)
                    return i;
            return -1;
        }
    }

    public class Dictionary<TKey, TValue> : IDictionary<TKey, TValue>, IReadOnlyDictionary<TKey, TValue>, IDictionary
    {
        private HashTable<TKey, TValue> table;
        private KeyCollection keys;
        private ValueCollection values;

        public Dictionary() { }
        public Dictionary(int capacity) : this(capacity, null) { }
        public Dictionary(IEqualityComparer<TKey> comparer) : this(0, comparer) { }

        public Dictionary(int capacity, IEqualityComparer<TKey> comparer)
        {
            if (capacity < 0)
                SevmRuntime.NegativeCapacity("capacity");
            table.Reserve(capacity);
            table.Comparer = comparer;
        }

        public Dictionary(IDictionary<TKey, TValue> dictionary) : this(dictionary, null) { }

        public Dictionary(IDictionary<TKey, TValue> dictionary, IEqualityComparer<TKey> comparer) : this(dictionary == null ? 0 : dictionary.Count, comparer)
        {
            if (dictionary == null)
                SevmRuntime.ArgumentNull("dictionary");
            foreach (KeyValuePair<TKey, TValue> p in dictionary)
                Add(p.Key, p.Value);
        }

        public Dictionary(IEnumerable<KeyValuePair<TKey, TValue>> collection) : this(collection, null) { }

        public Dictionary(IEnumerable<KeyValuePair<TKey, TValue>> collection, IEqualityComparer<TKey> comparer) : this(0, comparer)
        {
            if (collection == null)
                SevmRuntime.ArgumentNull("collection");
            foreach (KeyValuePair<TKey, TValue> p in collection)
                Add(p.Key, p.Value);
        }

        public IEqualityComparer<TKey> Comparer => table.Comparer ?? EqualityComparer<TKey>.Default;
        public int Count => table.Count;
        public KeyCollection Keys => keys ?? (keys = new KeyCollection(this));
        public ValueCollection Values => values ?? (values = new ValueCollection(this));

        private static void CheckKey(TKey key)
        {
            if (key == null)
                SevmRuntime.ArgumentNull("key");
        }

        private static void Missing(TKey key) => throw new KeyNotFoundException("The given key '" + key.ToString() + "' was not present in the dictionary.");
        private static void Duplicate(TKey key) => throw new ArgumentException("An item with the same key has already been added. Key: " + key.ToString());

        public TValue this[TKey key]
        {
            get
            {
                CheckKey(key);
                int i = table.Find(key);
                if (i < 0)
                    Missing(key);
                return table.Slots[i].Value;
            }
            set
            {
                CheckKey(key);
                int i = table.FindOrAdd(key, out bool added);
                table.Slots[i].Value = value;
            }
        }

        public void Add(TKey key, TValue value)
        {
            if (!TryAdd(key, value))
                Duplicate(key);
        }

        public bool TryAdd(TKey key, TValue value)
        {
            CheckKey(key);
            int i = table.FindOrAdd(key, out bool added);
            if (added)
                table.Slots[i].Value = value;
            return added;
        }

        public bool TryGetValue(TKey key, out TValue value)
        {
            CheckKey(key);
            int i = table.Find(key);
            value = i < 0 ? default(TValue) : table.Slots[i].Value;
            return i >= 0;
        }

        public bool ContainsKey(TKey key)
        {
            CheckKey(key);
            return table.Find(key) >= 0;
        }

        public bool ContainsValue(TValue value)
        {
            for (int i = table.Next(0); i >= 0; i = table.Next(i + 1))
                if (SevmRuntime.AreEqual(table.Slots[i].Value, value))
                    return true;
            return false;
        }

        public bool Remove(TKey key)
        {
            CheckKey(key);
            return table.Remove(key);
        }

        public bool Remove(TKey key, out TValue value) => TryGetValue(key, out value) && table.Remove(key);

        public void Clear() => table.Clear();

        public int EnsureCapacity(int capacity)
        {
            if (capacity < 0)
                SevmRuntime.NegativeCapacity("capacity");
            table.Reserve(capacity);
            return table.Slots == null ? 0 : table.Slots.Length;
        }

        /* ---- Interfaces -------------------------------------------------------- */

        public Enumerator GetEnumerator() => new Enumerator(this);
        IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() => new Enumerator(this);
        IEnumerator IEnumerable.GetEnumerator() => new Enumerator(this);
        IDictionaryEnumerator IDictionary.GetEnumerator() => new EntryEnumerator(new Enumerator(this));

        private int Find(KeyValuePair<TKey, TValue> item)
        {
            CheckKey(item.Key);
            int i = table.Find(item.Key);
            return i >= 0 && SevmRuntime.AreEqual(table.Slots[i].Value, item.Value) ? i : -1;
        }

        ICollection<TKey> IDictionary<TKey, TValue>.Keys => Keys;
        ICollection<TValue> IDictionary<TKey, TValue>.Values => Values;
        IEnumerable<TKey> IReadOnlyDictionary<TKey, TValue>.Keys => Keys;
        IEnumerable<TValue> IReadOnlyDictionary<TKey, TValue>.Values => Values;
        ICollection IDictionary.Keys => Keys;
        ICollection IDictionary.Values => Values;

        bool ICollection<KeyValuePair<TKey, TValue>>.IsReadOnly => false;
        void ICollection<KeyValuePair<TKey, TValue>>.Add(KeyValuePair<TKey, TValue> item) => Add(item.Key, item.Value);
        bool ICollection<KeyValuePair<TKey, TValue>>.Contains(KeyValuePair<TKey, TValue> item) => Find(item) >= 0;

        bool ICollection<KeyValuePair<TKey, TValue>>.Remove(KeyValuePair<TKey, TValue> item)
        {
            int i = Find(item);
            if (i >= 0)
                table.RemoveAt(i);
            return i >= 0;
        }

        void ICollection<KeyValuePair<TKey, TValue>>.CopyTo(KeyValuePair<TKey, TValue>[] array, int index)
        {
            SevmRuntime.CheckTarget(array, index, Count);
            foreach (KeyValuePair<TKey, TValue> p in this)
                array[index++] = p;
        }

        bool IDictionary.IsReadOnly => false;
        bool IDictionary.IsFixedSize => false;
        object ICollection.SyncRoot => this;
        bool ICollection.IsSynchronized => false;
        void ICollection.CopyTo(Array array, int index) => SevmRuntime.CopyToUnknown();

        object IDictionary.this[object key]
        {
            get => key is TKey k && TryGetValue(k, out TValue v) ? (object)v : null;
            set => this[SevmRuntime.CheckedCast<TKey>(key, "key")] = SevmRuntime.CheckedCast<TValue>(value, "value");
        }

        void IDictionary.Add(object key, object value) => Add(SevmRuntime.CheckedCast<TKey>(key, "key"), SevmRuntime.CheckedCast<TValue>(value, "value"));
        bool IDictionary.Contains(object key) => key is TKey k && ContainsKey(k);

        void IDictionary.Remove(object key)
        {
            if (key is TKey k)
                Remove(k);
        }

        public struct Enumerator : IEnumerator<KeyValuePair<TKey, TValue>>
        {
            private readonly Dictionary<TKey, TValue> dictionary;
            private readonly int version;
            private int next;
            private KeyValuePair<TKey, TValue> current;

            internal Enumerator(Dictionary<TKey, TValue> dictionary)
            {
                this.dictionary = dictionary;
                version = dictionary.table.Version;
                next = 0;
                current = default(KeyValuePair<TKey, TValue>);
            }

            public KeyValuePair<TKey, TValue> Current => current;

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
                if (version != dictionary.table.Version)
                    SevmRuntime.Modified();
                int i = next < 0 ? -1 : dictionary.table.Next(next);
                next = i < 0 ? -1 : i + 1;
                current = i < 0 ? default(KeyValuePair<TKey, TValue>)
                    : new KeyValuePair<TKey, TValue>(dictionary.table.Slots[i].Key, dictionary.table.Slots[i].Value);
                return i >= 0;
            }

            void IEnumerator.Reset()
            {
                if (version != dictionary.table.Version)
                    SevmRuntime.Modified();
                next = 0;
            }

            public void Dispose() { }
        }

        private sealed class EntryEnumerator : IDictionaryEnumerator
        {
            private Enumerator source;
            private bool valid;
            internal EntryEnumerator(Enumerator source) { this.source = source; }

            public DictionaryEntry Entry
            {
                get
                {
                    if (!valid)
                        SevmRuntime.NoCurrent();
                    return new DictionaryEntry(source.Current.Key, source.Current.Value);
                }
            }

            public object Key => Entry.Key;
            public object Value => Entry.Value;
            public object Current => Entry;
            public bool MoveNext() => valid = source.MoveNext();

            public void Reset()
            {
                ((IEnumerator)source).Reset();
                valid = false;
            }
        }

        public sealed class KeyCollection : ICollection<TKey>, IReadOnlyCollection<TKey>, ICollection
        {
            private readonly Dictionary<TKey, TValue> dictionary;

            public KeyCollection(Dictionary<TKey, TValue> dictionary)
            {
                if (dictionary == null)
                    SevmRuntime.ArgumentNull("dictionary");
                this.dictionary = dictionary;
            }

            public int Count => dictionary.Count;
            public Enumerator GetEnumerator() => new Enumerator(dictionary);
            IEnumerator<TKey> IEnumerable<TKey>.GetEnumerator() => new Enumerator(dictionary);
            IEnumerator IEnumerable.GetEnumerator() => new Enumerator(dictionary);

            public void CopyTo(TKey[] array, int index)
            {
                SevmRuntime.CheckTarget(array, index, Count);
                foreach (TKey k in this)
                    array[index++] = k;
            }

            bool ICollection<TKey>.IsReadOnly => true;
            bool ICollection<TKey>.Contains(TKey item) => dictionary.ContainsKey(item);
            void ICollection<TKey>.Add(TKey item) => SevmRuntime.ReadOnly();
            bool ICollection<TKey>.Remove(TKey item) { SevmRuntime.ReadOnly(); return false; }
            void ICollection<TKey>.Clear() => SevmRuntime.ReadOnly();
            object ICollection.SyncRoot => dictionary;
            bool ICollection.IsSynchronized => false;
            void ICollection.CopyTo(Array array, int index) => SevmRuntime.CopyToUnknown();

            public struct Enumerator : IEnumerator<TKey>
            {
                private Dictionary<TKey, TValue>.Enumerator source;
                internal Enumerator(Dictionary<TKey, TValue> dictionary) { source = new Dictionary<TKey, TValue>.Enumerator(dictionary); }
                public TKey Current => source.Current.Key;
                object IEnumerator.Current => Current;
                public bool MoveNext() => source.MoveNext();
                void IEnumerator.Reset() => SevmRuntime.NoReset();
                public void Dispose() { }
            }
        }

        public sealed class ValueCollection : ICollection<TValue>, IReadOnlyCollection<TValue>, ICollection
        {
            private readonly Dictionary<TKey, TValue> dictionary;

            public ValueCollection(Dictionary<TKey, TValue> dictionary)
            {
                if (dictionary == null)
                    SevmRuntime.ArgumentNull("dictionary");
                this.dictionary = dictionary;
            }

            public int Count => dictionary.Count;
            public Enumerator GetEnumerator() => new Enumerator(dictionary);
            IEnumerator<TValue> IEnumerable<TValue>.GetEnumerator() => new Enumerator(dictionary);
            IEnumerator IEnumerable.GetEnumerator() => new Enumerator(dictionary);

            public void CopyTo(TValue[] array, int index)
            {
                SevmRuntime.CheckTarget(array, index, Count);
                foreach (TValue v in this)
                    array[index++] = v;
            }

            bool ICollection<TValue>.IsReadOnly => true;
            bool ICollection<TValue>.Contains(TValue item) => dictionary.ContainsValue(item);
            void ICollection<TValue>.Add(TValue item) => SevmRuntime.ReadOnly();
            bool ICollection<TValue>.Remove(TValue item) { SevmRuntime.ReadOnly(); return false; }
            void ICollection<TValue>.Clear() => SevmRuntime.ReadOnly();
            object ICollection.SyncRoot => dictionary;
            bool ICollection.IsSynchronized => false;
            void ICollection.CopyTo(Array array, int index) => SevmRuntime.CopyToUnknown();

            public struct Enumerator : IEnumerator<TValue>
            {
                private Dictionary<TKey, TValue>.Enumerator source;
                internal Enumerator(Dictionary<TKey, TValue> dictionary) { source = new Dictionary<TKey, TValue>.Enumerator(dictionary); }
                public TValue Current => source.Current.Value;
                object IEnumerator.Current => Current;
                public bool MoveNext() => source.MoveNext();
                void IEnumerator.Reset() => SevmRuntime.NoReset();
                public void Dispose() { }
            }
        }
    }
}
