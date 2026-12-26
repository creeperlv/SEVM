using System.Collections.Generic;

namespace System.Collections.ObjectModel
{
    public class Collection<T> : IList<T>, IReadOnlyList<T>, IList
    {
        private readonly IList<T> items;

        public Collection() { items = new List<T>(); }

        public Collection(IList<T> list)
        {
            if (list == null)
                SevmRuntime.ArgumentNull("list");
            items = list;
        }

        protected IList<T> Items => items;
        public int Count => items.Count;

        public T this[int index]
        {
            get => items[index];
            set
            {
                CheckWrite();
                if ((uint)index >= (uint)items.Count)
                    SevmRuntime.ArgumentOutOfRange("index");
                SetItem(index, value);
            }
        }

        private void CheckWrite()
        {
            if (items.IsReadOnly)
                SevmRuntime.ReadOnly();
        }

        public void Add(T item)
        {
            CheckWrite();
            InsertItem(items.Count, item);
        }

        public void Insert(int index, T item)
        {
            CheckWrite();
            if ((uint)index > (uint)items.Count)
                SevmRuntime.ArgumentOutOfRange("index");
            InsertItem(index, item);
        }

        public void Clear()
        {
            CheckWrite();
            ClearItems();
        }

        public bool Remove(T item)
        {
            CheckWrite();
            int index = items.IndexOf(item);
            if (index >= 0)
                RemoveItem(index);
            return index >= 0;
        }

        public void RemoveAt(int index)
        {
            CheckWrite();
            if ((uint)index >= (uint)items.Count)
                SevmRuntime.ArgumentOutOfRange("index");
            RemoveItem(index);
        }

        protected virtual void InsertItem(int index, T item) => items.Insert(index, item);
        protected virtual void SetItem(int index, T item) { items[index] = item; }
        protected virtual void RemoveItem(int index) => items.RemoveAt(index);
        protected virtual void ClearItems() => items.Clear();

        public bool Contains(T item) => items.Contains(item);
        public int IndexOf(T item) => items.IndexOf(item);
        public void CopyTo(T[] array, int index) => items.CopyTo(array, index);
        public IEnumerator<T> GetEnumerator() => items.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => items.GetEnumerator();

        bool ICollection<T>.IsReadOnly => items.IsReadOnly;
        bool IList.IsReadOnly => items.IsReadOnly;
        bool IList.IsFixedSize => items.IsReadOnly;
        object ICollection.SyncRoot => this;
        bool ICollection.IsSynchronized => false;
        void ICollection.CopyTo(Array array, int index) => SevmRuntime.CopyToUnknown();
        object IList.this[int index] { get => items[index]; set => this[index] = SevmRuntime.CheckedCast<T>(value, "value"); }

        int IList.Add(object value)
        {
            Add(SevmRuntime.CheckedCast<T>(value, "value"));
            return Count - 1;
        }

        bool IList.Contains(object value) => SevmRuntime.IsValueFor<T>(value) && Contains((T)value);
        int IList.IndexOf(object value) => SevmRuntime.IsValueFor<T>(value) ? IndexOf((T)value) : -1;
        void IList.Insert(int index, object value) => Insert(index, SevmRuntime.CheckedCast<T>(value, "value"));

        void IList.Remove(object value)
        {
            if (SevmRuntime.IsValueFor<T>(value))
                Remove((T)value);
        }
    }

    public class ReadOnlyCollection<T> : IList<T>, IReadOnlyList<T>, IList
    {
        private readonly IList<T> list;

        public ReadOnlyCollection(IList<T> list)
        {
            if (list == null)
                SevmRuntime.ArgumentNull("list");
            this.list = list;
        }

        protected IList<T> Items => list;
        public int Count => list.Count;
        public T this[int index] => list[index];
        public bool Contains(T value) => list.Contains(value);
        public int IndexOf(T value) => list.IndexOf(value);
        public void CopyTo(T[] array, int index) => list.CopyTo(array, index);
        public IEnumerator<T> GetEnumerator() => list.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => list.GetEnumerator();

        T IList<T>.this[int index] { get => list[index]; set => SevmRuntime.ReadOnly(); }
        bool ICollection<T>.IsReadOnly => true;
        void ICollection<T>.Add(T value) => SevmRuntime.ReadOnly();
        void ICollection<T>.Clear() => SevmRuntime.ReadOnly();
        bool ICollection<T>.Remove(T value) { SevmRuntime.ReadOnly(); return false; }
        void IList<T>.Insert(int index, T value) => SevmRuntime.ReadOnly();
        void IList<T>.RemoveAt(int index) => SevmRuntime.ReadOnly();

        object IList.this[int index] { get => list[index]; set => SevmRuntime.ReadOnly(); }
        bool IList.IsReadOnly => true;
        bool IList.IsFixedSize => true;
        object ICollection.SyncRoot => this;
        bool ICollection.IsSynchronized => false;
        void ICollection.CopyTo(Array array, int index) => SevmRuntime.CopyToUnknown();
        int IList.Add(object value) { SevmRuntime.ReadOnly(); return -1; }
        void IList.Clear() => SevmRuntime.ReadOnly();
        bool IList.Contains(object value) => SevmRuntime.IsValueFor<T>(value) && Contains((T)value);
        int IList.IndexOf(object value) => SevmRuntime.IsValueFor<T>(value) ? IndexOf((T)value) : -1;
        void IList.Insert(int index, object value) => SevmRuntime.ReadOnly();
        void IList.Remove(object value) => SevmRuntime.ReadOnly();
        void IList.RemoveAt(int index) => SevmRuntime.ReadOnly();
    }

    public class ReadOnlyDictionary<TKey, TValue> : IDictionary<TKey, TValue>, IReadOnlyDictionary<TKey, TValue>
    {
        private readonly IDictionary<TKey, TValue> dictionary;

        public ReadOnlyDictionary(IDictionary<TKey, TValue> dictionary)
        {
            if (dictionary == null)
                SevmRuntime.ArgumentNull("dictionary");
            this.dictionary = dictionary;
        }

        protected IDictionary<TKey, TValue> Dictionary => dictionary;
        public int Count => dictionary.Count;
        public TValue this[TKey key] => dictionary[key];
        public ICollection<TKey> Keys => dictionary.Keys;
        public ICollection<TValue> Values => dictionary.Values;
        public bool ContainsKey(TKey key) => dictionary.ContainsKey(key);
        public bool TryGetValue(TKey key, out TValue value) => dictionary.TryGetValue(key, out value);
        public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator() => dictionary.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => dictionary.GetEnumerator();

        IEnumerable<TKey> IReadOnlyDictionary<TKey, TValue>.Keys => dictionary.Keys;
        IEnumerable<TValue> IReadOnlyDictionary<TKey, TValue>.Values => dictionary.Values;
        TValue IDictionary<TKey, TValue>.this[TKey key] { get => dictionary[key]; set => SevmRuntime.ReadOnly(); }
        void IDictionary<TKey, TValue>.Add(TKey key, TValue value) => SevmRuntime.ReadOnly();
        bool IDictionary<TKey, TValue>.Remove(TKey key) { SevmRuntime.ReadOnly(); return false; }
        bool ICollection<KeyValuePair<TKey, TValue>>.IsReadOnly => true;
        void ICollection<KeyValuePair<TKey, TValue>>.Add(KeyValuePair<TKey, TValue> item) => SevmRuntime.ReadOnly();
        void ICollection<KeyValuePair<TKey, TValue>>.Clear() => SevmRuntime.ReadOnly();
        bool ICollection<KeyValuePair<TKey, TValue>>.Contains(KeyValuePair<TKey, TValue> item) => dictionary.Contains(item);
        void ICollection<KeyValuePair<TKey, TValue>>.CopyTo(KeyValuePair<TKey, TValue>[] array, int index) => dictionary.CopyTo(array, index);
        bool ICollection<KeyValuePair<TKey, TValue>>.Remove(KeyValuePair<TKey, TValue> item) { SevmRuntime.ReadOnly(); return false; }
    }

    public abstract class KeyedCollection<TKey, TItem> : Collection<TItem>
    {
        private readonly Dictionary<TKey, TItem> dictionary;

        protected KeyedCollection() : this(null) { }
        protected KeyedCollection(IEqualityComparer<TKey> comparer) { dictionary = new Dictionary<TKey, TItem>(comparer); }

        protected abstract TKey GetKeyForItem(TItem item);

        public TItem this[TKey key] => dictionary[key];
        public bool Contains(TKey key) => dictionary.ContainsKey(key);
        public bool TryGetValue(TKey key, out TItem item) => dictionary.TryGetValue(key, out item);
        public bool Remove(TKey key) => dictionary.TryGetValue(key, out TItem item) && Remove(item);

        protected override void InsertItem(int index, TItem item)
        {
            dictionary.Add(GetKeyForItem(item), item);
            base.InsertItem(index, item);
        }

        protected override void SetItem(int index, TItem item)
        {
            TKey old = GetKeyForItem(Items[index]), key = GetKeyForItem(item);
            if (dictionary.Comparer.Equals(old, key))
                dictionary[key] = item;
            else
            {
                dictionary.Add(key, item);
                dictionary.Remove(old);
            }
            base.SetItem(index, item);
        }

        protected override void RemoveItem(int index)
        {
            dictionary.Remove(GetKeyForItem(Items[index]));
            base.RemoveItem(index);
        }

        protected override void ClearItems()
        {
            dictionary.Clear();
            base.ClearItems();
        }
    }
}
