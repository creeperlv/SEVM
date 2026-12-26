using System.Collections.Generic;

/* The collections from before generics. They keep values in boxes. */
namespace System.Collections
{
    public class ArrayList : IList, ICloneable
    {
        private readonly List<object> list;

        public ArrayList() { list = new List<object>(); }
        public ArrayList(int capacity) { list = new List<object>(capacity); }

        public ArrayList(ICollection c) : this()
        {
            if (c == null)
                SevmRuntime.ArgumentNull("c");
            AddRange(c);
        }

        public virtual int Count => list.Count;
        public virtual int Capacity { get => list.Capacity; set => list.Capacity = value; }
        public virtual object this[int index] { get => list[index]; set => list[index] = value; }
        public virtual bool IsReadOnly => false;
        public virtual bool IsFixedSize => false;
        public virtual bool IsSynchronized => false;
        public virtual object SyncRoot => this;

        public virtual int Add(object value)
        {
            list.Add(value);
            return list.Count - 1;
        }

        public virtual void AddRange(ICollection c) => InsertRange(list.Count, c);

        public virtual void InsertRange(int index, ICollection c)
        {
            if (c == null)
                SevmRuntime.ArgumentNull("c");
            var added = new List<object>(c.Count);
            foreach (object o in c)
                added.Add(o);
            list.InsertRange(index, added);
        }

        public virtual void Insert(int index, object value) => list.Insert(index, value);
        public virtual void Remove(object obj) => list.Remove(obj);
        public virtual void RemoveAt(int index) => list.RemoveAt(index);
        public virtual void RemoveRange(int index, int count) => list.RemoveRange(index, count);
        public virtual void Clear() => list.Clear();
        public virtual bool Contains(object item) => list.Contains(item);
        public virtual int IndexOf(object value) => list.IndexOf(value);
        public virtual int LastIndexOf(object value) => list.LastIndexOf(value);
        public virtual void Reverse() => list.Reverse();
        public virtual void Sort() => list.Sort();
        public virtual void Sort(IComparer comparer) => list.Sort(Untyped.Order(comparer));
        public virtual int BinarySearch(object value) => list.BinarySearch(value);
        public virtual object[] ToArray() => list.ToArray();
        public virtual void TrimToSize() => list.Capacity = list.Count;
        public virtual object Clone() => new ArrayList(this);
        public virtual IEnumerator GetEnumerator() => ((IEnumerable)list).GetEnumerator();
        public virtual void CopyTo(Array array, int index) => SevmRuntime.CopyToUnknown();
        public virtual void CopyTo(object[] array, int index) => list.CopyTo(array, index);
    }

    internal static class Untyped
    {
        internal static IComparer<object> Order(IComparer comparer) => comparer == null ? null : Generic.Comparer<object>.Create(comparer.Compare);

        internal sealed class Equality : IEqualityComparer<object>
        {
            private readonly IEqualityComparer comparer;
            internal Equality(IEqualityComparer comparer) { this.comparer = comparer; }
            bool IEqualityComparer<object>.Equals(object x, object y) => comparer.Equals(x, y);
            int IEqualityComparer<object>.GetHashCode(object obj) => comparer.GetHashCode(obj);
        }
    }

    public sealed class Comparer : IComparer
    {
        public static readonly Comparer Default = new Comparer();
        public static readonly Comparer DefaultInvariant = Default;
        public int Compare(object a, object b) => SevmRuntime.Compare(a, b);
    }

    /// <summary>The order of the enumeration is that of the insertion, and not that of .NET.</summary>
    public class Hashtable : IDictionary, ICloneable
    {
        private readonly Dictionary<object, object> table;

        public Hashtable() { table = new Dictionary<object, object>(); }
        public Hashtable(int capacity) { table = new Dictionary<object, object>(capacity); }
        public Hashtable(IEqualityComparer equalityComparer) { table = new Dictionary<object, object>(equalityComparer == null ? null : new Untyped.Equality(equalityComparer)); }

        public Hashtable(IDictionary d) : this()
        {
            if (d == null)
                SevmRuntime.ArgumentNull("d");
            foreach (DictionaryEntry e in d)
                Add(e.Key, e.Value);
        }

        public virtual int Count => table.Count;

        public virtual object this[object key]
        {
            get => table.TryGetValue(key, out object value) ? value : null;
            set => table[key] = value;
        }

        public virtual ICollection Keys => table.Keys;
        public virtual ICollection Values => table.Values;
        public virtual bool IsReadOnly => false;
        public virtual bool IsFixedSize => false;
        public virtual bool IsSynchronized => false;
        public virtual object SyncRoot => this;
        public virtual void Add(object key, object value) => table.Add(key, value);
        public virtual void Clear() => table.Clear();
        public virtual bool Contains(object key) => table.ContainsKey(key);
        public virtual bool ContainsKey(object key) => table.ContainsKey(key);
        public virtual bool ContainsValue(object value) => table.ContainsValue(value);
        public virtual void Remove(object key) => table.Remove(key);
        public virtual object Clone() => new Hashtable(this);
        public virtual IDictionaryEnumerator GetEnumerator() => ((IDictionary)table).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        public virtual void CopyTo(Array array, int arrayIndex) => SevmRuntime.CopyToUnknown();
    }

    public class Stack : ICollection
    {
        private readonly Stack<object> stack;

        public Stack() { stack = new Stack<object>(); }
        public Stack(int initialCapacity) { stack = new Stack<object>(initialCapacity); }

        public virtual int Count => stack.Count;
        public virtual bool IsSynchronized => false;
        public virtual object SyncRoot => this;
        public virtual void Push(object obj) => stack.Push(obj);
        public virtual object Pop() => stack.Pop();
        public virtual object Peek() => stack.Peek();
        public virtual void Clear() => stack.Clear();
        public virtual bool Contains(object obj) => stack.Contains(obj);
        public virtual object[] ToArray() => stack.ToArray();
        public virtual IEnumerator GetEnumerator() => ((IEnumerable)stack).GetEnumerator();
        public virtual void CopyTo(Array array, int index) => SevmRuntime.CopyToUnknown();
    }

    public class Queue : ICollection
    {
        private readonly Queue<object> queue;

        public Queue() { queue = new Queue<object>(); }
        public Queue(int capacity) { queue = new Queue<object>(capacity); }

        public virtual int Count => queue.Count;
        public virtual bool IsSynchronized => false;
        public virtual object SyncRoot => this;
        public virtual void Enqueue(object obj) => queue.Enqueue(obj);
        public virtual object Dequeue() => queue.Dequeue();
        public virtual object Peek() => queue.Peek();
        public virtual void Clear() => queue.Clear();
        public virtual bool Contains(object obj) => queue.Contains(obj);
        public virtual object[] ToArray() => queue.ToArray();
        public virtual IEnumerator GetEnumerator() => ((IEnumerable)queue).GetEnumerator();
        public virtual void CopyTo(Array array, int index) => SevmRuntime.CopyToUnknown();
    }

    public sealed class BitArray : ICollection, ICloneable
    {
        private int[] words;
        private int length;

        public BitArray(int length) : this(length, false) { }

        public BitArray(int length, bool defaultValue)
        {
            if (length < 0)
                SevmRuntime.NegativeCapacity("length");
            this.length = length;
            words = new int[(int)(((long)length + 31) / 32)];
            if (defaultValue)
                SetAll(true);
        }

        public BitArray(bool[] values) : this(values.Length)
        {
            for (int i = 0; i < length; i++)
                Set(i, values[i]);
        }

        public BitArray(byte[] bytes) : this(bytes.Length * 8)
        {
            for (int i = 0; i < bytes.Length; i++)
                words[i / 4] |= bytes[i] << i % 4 * 8;
        }

        public BitArray(int[] values)
        {
            words = values.Clone();
            length = values.Length * 32;
        }

        public BitArray(BitArray bits)
        {
            words = bits.words.Clone();
            length = bits.length;
        }

        public int Count => length;

        public int Length
        {
            get => length;
            set
            {
                if (value < 0)
                    SevmRuntime.NegativeCapacity("value");
                Array.Resize(ref words, (int)(((long)value + 31) / 32));
                for (int i = length; i < value && i % 32 != 0; i++)
                    words[i / 32] &= ~(1 << i % 32);
                length = value;
            }
        }

        public bool this[int index] { get => Get(index); set => Set(index, value); }

        public bool Get(int index)
        {
            if ((uint)index >= (uint)length)
                SevmRuntime.ArgumentOutOfRange("index");
            return (words[index / 32] >> index % 32 & 1) != 0;
        }

        public void Set(int index, bool value)
        {
            if ((uint)index >= (uint)length)
                SevmRuntime.ArgumentOutOfRange("index");
            if (value)
                words[index / 32] |= 1 << index % 32;
            else
                words[index / 32] &= ~(1 << index % 32);
        }

        public void SetAll(bool value) => Array.Fill(words, value ? -1 : 0);

        private void Check(BitArray value)
        {
            if (value == null)
                SevmRuntime.ArgumentNull("value");
            if (value.length != length)
                throw new ArgumentException("Array lengths must be the same.");
        }

        public BitArray And(BitArray value)
        {
            Check(value);
            for (int i = 0; i < words.Length; i++)
                words[i] &= value.words[i];
            return this;
        }

        public BitArray Or(BitArray value)
        {
            Check(value);
            for (int i = 0; i < words.Length; i++)
                words[i] |= value.words[i];
            return this;
        }

        public BitArray Xor(BitArray value)
        {
            Check(value);
            for (int i = 0; i < words.Length; i++)
                words[i] ^= value.words[i];
            return this;
        }

        public BitArray Not()
        {
            for (int i = 0; i < words.Length; i++)
                words[i] = ~words[i];
            return this;
        }

        public object Clone() => new BitArray(this);
        public bool IsReadOnly => false;
        public bool IsSynchronized => false;
        public object SyncRoot => this;
        void ICollection.CopyTo(Array array, int index) => SevmRuntime.CopyToUnknown();

        public void CopyTo(bool[] array, int index)
        {
            SevmRuntime.CheckTarget(array, index, length);
            for (int i = 0; i < length; i++)
                array[index + i] = Get(i);
        }

        public IEnumerator GetEnumerator()
        {
            for (int i = 0; i < length; i++)
                yield return Get(i);
        }
    }
}
