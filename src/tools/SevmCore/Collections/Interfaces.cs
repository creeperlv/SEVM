using System.Runtime.CompilerServices;

/* foreach over an array or a string becomes a loop, but the C# compiler wants the first two to exist. */
namespace System.Collections
{
    public interface IEnumerator
    {
        object Current { get; }
        bool MoveNext();
        void Reset();
    }

    public interface IEnumerable
    {
        IEnumerator GetEnumerator();
    }

    public interface ICollection : IEnumerable
    {
        int Count { get; }
        object SyncRoot { get; }
        bool IsSynchronized { get; }
        /// <summary>Not supported by the collections of this library, because an array does not know its type.</summary>
        void CopyTo(Array array, int index);
    }

    public interface IList : ICollection
    {
        object this[int index] { get; set; }
        bool IsReadOnly { get; }
        bool IsFixedSize { get; }
        int Add(object value);
        void Clear();
        bool Contains(object value);
        int IndexOf(object value);
        void Insert(int index, object value);
        void Remove(object value);
        void RemoveAt(int index);
    }

    public interface IDictionaryEnumerator : IEnumerator
    {
        object Key { get; }
        object Value { get; }
        DictionaryEntry Entry { get; }
    }

    public interface IDictionary : ICollection
    {
        object this[object key] { get; set; }
        ICollection Keys { get; }
        ICollection Values { get; }
        bool IsReadOnly { get; }
        bool IsFixedSize { get; }
        void Add(object key, object value);
        void Clear();
        bool Contains(object key);
        void Remove(object key);
        new IDictionaryEnumerator GetEnumerator();
    }

    public interface IComparer
    {
        int Compare(object x, object y);
    }

    public interface IEqualityComparer
    {
        bool Equals(object x, object y);
        int GetHashCode(object obj);
    }

    public struct DictionaryEntry
    {
        public object Key { get; set; }
        public object Value { get; set; }

        public DictionaryEntry(object key, object value)
        {
            Key = key;
            Value = value;
        }
    }
}

namespace System.Collections.Generic
{
    public interface IEnumerator<out T> : IDisposable, IEnumerator
    {
        new T Current { get; }
    }

    public interface IEnumerable<out T> : IEnumerable
    {
        new IEnumerator<T> GetEnumerator();
    }

    public interface IReadOnlyCollection<out T> : IEnumerable<T>
    {
        int Count { get; }
    }

    public interface IReadOnlyList<out T> : IReadOnlyCollection<T>
    {
        T this[int index] { get; }
    }

    public interface IReadOnlyDictionary<TKey, TValue> : IReadOnlyCollection<KeyValuePair<TKey, TValue>>
    {
        TValue this[TKey key] { get; }
        IEnumerable<TKey> Keys { get; }
        IEnumerable<TValue> Values { get; }
        bool ContainsKey(TKey key);
        bool TryGetValue(TKey key, out TValue value);
    }

    public interface ICollection<T> : IEnumerable<T>
    {
        int Count { get; }
        bool IsReadOnly { get; }
        void Add(T item);
        void Clear();
        bool Contains(T item);
        void CopyTo(T[] array, int arrayIndex);
        bool Remove(T item);
    }

    public interface IList<T> : ICollection<T>
    {
        T this[int index] { get; set; }
        int IndexOf(T item);
        void Insert(int index, T item);
        void RemoveAt(int index);
    }

    public interface IDictionary<TKey, TValue> : ICollection<KeyValuePair<TKey, TValue>>
    {
        TValue this[TKey key] { get; set; }
        ICollection<TKey> Keys { get; }
        ICollection<TValue> Values { get; }
        bool ContainsKey(TKey key);
        void Add(TKey key, TValue value);
        bool Remove(TKey key);
        bool TryGetValue(TKey key, out TValue value);
    }

    public interface ISet<T> : ICollection<T>
    {
        new bool Add(T item);
        void UnionWith(IEnumerable<T> other);
        void IntersectWith(IEnumerable<T> other);
        void ExceptWith(IEnumerable<T> other);
        void SymmetricExceptWith(IEnumerable<T> other);
        bool IsSubsetOf(IEnumerable<T> other);
        bool IsSupersetOf(IEnumerable<T> other);
        bool IsProperSupersetOf(IEnumerable<T> other);
        bool IsProperSubsetOf(IEnumerable<T> other);
        bool Overlaps(IEnumerable<T> other);
        bool SetEquals(IEnumerable<T> other);
    }

    public interface IComparer<in T>
    {
        int Compare(T x, T y);
    }

    public interface IEqualityComparer<in T>
    {
        bool Equals(T x, T y);
        int GetHashCode(T obj);
    }

    public struct KeyValuePair<TKey, TValue>
    {
        private readonly TKey key;
        private readonly TValue value;

        public KeyValuePair(TKey key, TValue value)
        {
            this.key = key;
            this.value = value;
        }

        public TKey Key => key;
        public TValue Value => value;

        public void Deconstruct(out TKey key, out TValue value)
        {
            key = this.key;
            value = this.value;
        }

        public override string ToString() => "[" + SevmRuntime.TextOf(key) + ", " + SevmRuntime.TextOf(value) + "]";
    }

    public static class KeyValuePair
    {
        public static KeyValuePair<TKey, TValue> Create<TKey, TValue>(TKey key, TValue value) => new KeyValuePair<TKey, TValue>(key, value);
    }

    public class KeyNotFoundException : SystemException
    {
        public KeyNotFoundException() : base("The given key was not present in the dictionary.") { }
        public KeyNotFoundException(string message) : base(message) { }
        public KeyNotFoundException(string message, Exception innerException) : base(message, innerException) { }
    }

    public abstract class Comparer<T> : IComparer<T>, IComparer
    {
        private static readonly Comparer<T> natural = new Natural();

        public static Comparer<T> Default => natural;
        public static Comparer<T> Create(Comparison<T> comparison)
        {
            if (comparison == null)
                SevmRuntime.ArgumentNull("comparison");
            return new ByMethod(comparison);
        }

        public abstract int Compare(T x, T y);

        int IComparer.Compare(object x, object y)
        {
            if (x == null)
                return y == null ? 0 : -1;
            if (y == null)
                return 1;
            if (!(x is T) || !(y is T))
                throw new ArgumentException("Type of argument is not compatible with the generic comparer.");
            return Compare((T)x, (T)y);
        }

        private sealed class Natural : Comparer<T>
        {
            public override int Compare(T x, T y) => SevmRuntime.Compare(x, y);
        }

        private sealed class ByMethod : Comparer<T>
        {
            private readonly Comparison<T> comparison;
            internal ByMethod(Comparison<T> comparison) { this.comparison = comparison; }
            public override int Compare(T x, T y) => comparison(x, y);
        }
    }

    public abstract class EqualityComparer<T> : IEqualityComparer<T>, IEqualityComparer
    {
        private static readonly EqualityComparer<T> natural = new Natural();

        public static EqualityComparer<T> Default => natural;

        public abstract bool Equals(T x, T y);
        public abstract int GetHashCode(T obj);

        bool IEqualityComparer.Equals(object x, object y)
        {
            if (x == y)
                return true;
            if (x == null || y == null)
                return false;
            if (!(x is T) || !(y is T))
                throw new ArgumentException("Type of argument is not compatible with the generic comparer.");
            return Equals((T)x, (T)y);
        }

        int IEqualityComparer.GetHashCode(object obj)
        {
            if (obj == null)
                return 0;
            if (!(obj is T))
                throw new ArgumentException("Type of argument is not compatible with the generic comparer.");
            return GetHashCode((T)obj);
        }

        private sealed class Natural : EqualityComparer<T>
        {
            public override bool Equals(T x, T y) => SevmRuntime.AreEqual(x, y);
            public override int GetHashCode(T obj) => SevmRuntime.HashOf(obj);
        }
    }
}

namespace System
{
    /// <summary>`IgnoreCase` treats only the letters A to Z as equal to a to z.</summary>
    public abstract class StringComparer : Collections.IComparer, Collections.IEqualityComparer, Collections.Generic.IComparer<string>, Collections.Generic.IEqualityComparer<string>
    {
        private static readonly StringComparer exact = new Exact(), ignoring = new Ignoring();

        public static StringComparer Ordinal => exact;
        public static StringComparer OrdinalIgnoreCase => ignoring;

        public abstract int Compare(string x, string y);
        public abstract bool Equals(string x, string y);
        public abstract int GetHashCode(string obj);

        public int Compare(object x, object y) => Compare((string)x, (string)y);
        public new bool Equals(object x, object y) => Equals((string)x, (string)y);
        public int GetHashCode(object obj) => GetHashCode((string)obj);

        private sealed class Exact : StringComparer
        {
            public override int Compare(string x, string y) => String.CompareOrdinal(x, y);
            public override bool Equals(string x, string y) => String.Equals(x, y);

            public override int GetHashCode(string obj)
            {
                if (obj == null)
                    SevmRuntime.ArgumentNull("obj");
                return obj.GetHashCode();
            }
        }

        private sealed class Ignoring : StringComparer
        {
            private static int Upper(char c) => c >= 'a' && c <= 'z' ? c - 32 : c;

            public override int Compare(string x, string y)
            {
                if ((object)x == (object)y)
                    return 0;
                if (x == null)
                    return -1;
                if (y == null)
                    return 1;
                for (int i = 0; i < x.Length && i < y.Length; i++)
                    if (Upper(x[i]) != Upper(y[i]))
                        return Upper(x[i]) - Upper(y[i]);
                return x.Length - y.Length;
            }

            public override bool Equals(string x, string y) => Compare(x, y) == 0;

            public override int GetHashCode(string obj)
            {
                if (obj == null)
                    SevmRuntime.ArgumentNull("obj");
                uint hash = 2166136261;
                for (int i = 0; i < obj.Length; i++)
                    hash = (hash ^ (uint)Upper(obj[i])) * 16777619;
                return (int)hash;
            }
        }
    }

    internal static partial class SevmRuntime
    {
        internal static void Modified() => throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");
        internal static void NoCurrent() => throw new InvalidOperationException("Enumeration has either not started or has already finished.");
        internal static void NoReset() => throw new NotSupportedException();
        internal static void ReadOnly() => throw new NotSupportedException("Collection is read-only.");
        internal static void IsEmpty(string what) => throw new InvalidOperationException(what + " empty.");
        internal static void NegativeCapacity(string name) => throw new ArgumentOutOfRangeException(name, "Non-negative number required.");

        internal static T CheckedCast<T>(object value, string name)
        {
            if (value == null && default(T) != null)
                ArgumentNull(name);
            if (!IsValueFor<T>(value))
                throw new ArgumentException("The value is not of the type of the generic collection.", name);
            return (T)value;
        }

        internal static void CheckTarget<T>(T[] array, int index, int count)
        {
            if (array == null)
                ArgumentNull("array");
            if (index < 0)
                ArgumentOutOfRange("arrayIndex");
            if (count > array.Length - index)
                throw new ArgumentException("Destination array is not long enough to copy all the items in the collection. Check array index and length.");
        }
    }
}
