using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using sevmciltcore;

namespace System
{
    /// <summary>
    /// The methods for all arrays. They have a type parameter where .NET has an `Array`, because an array does not know its type
    /// here. The interfaces are in ArrayOf, and nothing calls the methods for them in this class.
    /// </summary>
    public abstract class Array : ICloneable, IList
    {
        public extern int Length { [SevmIntrinsic] get; }
        public long LongLength => Length;
        public int Rank => 1;

        public int GetLength(int dimension)
        {
            if (dimension != 0)
                throw new IndexOutOfRangeException();
            return Length;
        }

        public int GetLowerBound(int dimension) => GetLength(dimension) * 0;
        public int GetUpperBound(int dimension) => GetLength(dimension) - 1;

        private static Exception NoType() => new NotSupportedException("The element type of the array is not known.");

        object ICloneable.Clone() => throw NoType();
        IEnumerator IEnumerable.GetEnumerator() => throw NoType();
        void ICollection.CopyTo(Array array, int index) => throw NoType();
        int ICollection.Count => throw NoType();
        object ICollection.SyncRoot => throw NoType();
        bool ICollection.IsSynchronized => throw NoType();
        object IList.this[int index] { get => throw NoType(); set => throw NoType(); }
        bool IList.IsReadOnly => throw NoType();
        bool IList.IsFixedSize => throw NoType();
        int IList.Add(object value) => throw NoType();
        void IList.Clear() => throw NoType();
        bool IList.Contains(object value) => throw NoType();
        int IList.IndexOf(object value) => throw NoType();
        void IList.Insert(int index, object value) => throw NoType();
        void IList.Remove(object value) => throw NoType();
        void IList.RemoveAt(int index) => throw NoType();

        private static class EmptyOf<T>
        {
            internal static readonly T[] Value = new T[0];
        }

        public static T[] Empty<T>() => EmptyOf<T>.Value;

        /* ---- Copies --------------------------------------------------------- */

        internal static void CheckRange<T>(T[] array, int index, int length)
        {
            if (array == null)
                SevmRuntime.ArgumentNull("array");
            if (index < 0)
                SevmRuntime.ArgumentOutOfRange("index");
            if (length < 0)
                SevmRuntime.ArgumentOutOfRange("length");
            if (length > array.Length - index)
                throw new ArgumentException("Offset and length were out of bounds for the array or count is greater than the number of elements from index to the end of the source collection.");
        }

        public static void Copy<T>(T[] sourceArray, T[] destinationArray, int length) => Copy(sourceArray, 0, destinationArray, 0, length);
        public static void Copy<T>(T[] sourceArray, T[] destinationArray, long length) => Copy(sourceArray, 0, destinationArray, 0, (int)length);

        public static void Copy<T>(T[] sourceArray, int sourceIndex, T[] destinationArray, int destinationIndex, int length)
        {
            if (sourceArray == null)
                SevmRuntime.ArgumentNull("sourceArray");
            if (destinationArray == null)
                SevmRuntime.ArgumentNull("destinationArray");
            if (length < 0)
                SevmRuntime.ArgumentOutOfRange("length");
            if (sourceIndex < 0)
                SevmRuntime.ArgumentOutOfRange("sourceIndex");
            if (destinationIndex < 0)
                SevmRuntime.ArgumentOutOfRange("destinationIndex");
            if (length > sourceArray.Length - sourceIndex)
                throw new ArgumentException("Source array was not long enough. Check the source index, length, and the array's lower bounds.", "sourceArray");
            if (length > destinationArray.Length - destinationIndex)
                throw new ArgumentException("Destination array was not long enough. Check the destination index, length, and the array's lower bounds.", "destinationArray");
            Move(sourceArray, sourceIndex, destinationArray, destinationIndex, length);
        }

        /* Without checks. The ranges may overlap. */
        internal static void Move<T>(T[] from, int at, T[] to, int target, int count)
        {
            long size = SizeOf<T>();
            if (count > 0)
                Memory.Copy(Memory.DataOf(from) + at * size, Memory.DataOf(to) + target * size, (ulong)(count * size));
        }

        /// <summary>Bytes of an element.</summary>
        [SevmIntrinsic] internal static extern int SizeOf<T>();

        public static void Clear<T>(T[] array) => Clear(array, 0, array.Length);

        public static void Clear<T>(T[] array, int index, int length)
        {
            CheckRange(array, index, length);
            for (int i = 0; i < length; i++)
                array[index + i] = default(T);
        }

        public static void Resize<T>(ref T[] array, int newSize)
        {
            if (newSize < 0)
                SevmRuntime.ArgumentOutOfRange("newSize");
            T[] old = array;
            if (old != null && old.Length == newSize)
                return;
            var result = new T[newSize];
            if (old != null)
                Move(old, 0, result, 0, old.Length < newSize ? old.Length : newSize);
            array = result;
        }

        public static void Fill<T>(T[] array, T value) => Fill(array, value, 0, array.Length);

        public static void Fill<T>(T[] array, T value, int startIndex, int count)
        {
            CheckRange(array, startIndex, count);
            for (int i = 0; i < count; i++)
                array[startIndex + i] = value;
        }

        public static void Reverse<T>(T[] array) => Reverse(array, 0, array.Length);

        public static void Reverse<T>(T[] array, int index, int length)
        {
            CheckRange(array, index, length);
            for (int a = index, b = index + length - 1; a < b; a++, b--)
            {
                T t = array[a];
                array[a] = array[b];
                array[b] = t;
            }
        }

        /* ---- Search ----------------------------------------------------------- */

        public static int IndexOf<T>(T[] array, T value) => IndexOf(array, value, 0, array.Length);
        public static int IndexOf<T>(T[] array, T value, int startIndex) => IndexOf(array, value, startIndex, array.Length - startIndex);

        public static int IndexOf<T>(T[] array, T value, int startIndex, int count)
        {
            CheckRange(array, startIndex, count);
            for (int i = startIndex; i < startIndex + count; i++)
                if (SevmRuntime.AreEqual(array[i], value))
                    return i;
            return -1;
        }

        public static int LastIndexOf<T>(T[] array, T value) => LastIndexOf(array, value, array.Length - 1, array.Length);
        public static int LastIndexOf<T>(T[] array, T value, int startIndex) => LastIndexOf(array, value, startIndex, array.Length == 0 ? 0 : startIndex + 1);

        public static int LastIndexOf<T>(T[] array, T value, int startIndex, int count)
        {
            if (array == null)
                SevmRuntime.ArgumentNull("array");
            if (array.Length == 0)
                return -1;
            if (startIndex < 0 || startIndex >= array.Length)
                SevmRuntime.ArgumentOutOfRange("startIndex");
            if (count < 0 || count > startIndex + 1)
                SevmRuntime.ArgumentOutOfRange("count");
            for (int i = startIndex; i > startIndex - count; i--)
                if (SevmRuntime.AreEqual(array[i], value))
                    return i;
            return -1;
        }

        public static int BinarySearch<T>(T[] array, T value) => BinarySearch(array, 0, array.Length, value, null);
        public static int BinarySearch<T>(T[] array, T value, IComparer<T> comparer) => BinarySearch(array, 0, array.Length, value, comparer);
        public static int BinarySearch<T>(T[] array, int index, int length, T value) => BinarySearch(array, index, length, value, null);

        public static int BinarySearch<T>(T[] array, int index, int length, T value, IComparer<T> comparer)
        {
            CheckRange(array, index, length);
            int low = index, high = index + length - 1;
            while (low <= high)
            {
                int middle = low + ((high - low) >> 1);
                int order = comparer == null ? SevmRuntime.Compare(array[middle], value) : comparer.Compare(array[middle], value);
                if (order == 0)
                    return middle;
                if (order < 0)
                    low = middle + 1;
                else
                    high = middle - 1;
            }
            return ~low;
        }

        public static int FindIndex<T>(T[] array, Predicate<T> match) => FindIndex(array, 0, array.Length, match);
        public static int FindIndex<T>(T[] array, int startIndex, Predicate<T> match) => FindIndex(array, startIndex, array.Length - startIndex, match);

        public static int FindIndex<T>(T[] array, int startIndex, int count, Predicate<T> match)
        {
            CheckRange(array, startIndex, count);
            if (match == null)
                SevmRuntime.ArgumentNull("match");
            for (int i = startIndex; i < startIndex + count; i++)
                if (match(array[i]))
                    return i;
            return -1;
        }

        public static int FindLastIndex<T>(T[] array, Predicate<T> match)
        {
            CheckMatch(array, match);
            for (int i = array.Length - 1; i >= 0; i--)
                if (match(array[i]))
                    return i;
            return -1;
        }

        private static void CheckMatch<T>(T[] array, Predicate<T> match)
        {
            if (array == null)
                SevmRuntime.ArgumentNull("array");
            if (match == null)
                SevmRuntime.ArgumentNull("match");
        }

        public static bool Exists<T>(T[] array, Predicate<T> match) => FindIndex(array, match) >= 0;

        public static T Find<T>(T[] array, Predicate<T> match)
        {
            int i = FindIndex(array, match);
            return i < 0 ? default(T) : array[i];
        }

        public static T FindLast<T>(T[] array, Predicate<T> match)
        {
            int i = FindLastIndex(array, match);
            return i < 0 ? default(T) : array[i];
        }

        public static T[] FindAll<T>(T[] array, Predicate<T> match)
        {
            CheckMatch(array, match);
            var found = new List<T>();
            foreach (T t in array)
                if (match(t))
                    found.Add(t);
            return found.ToArray();
        }

        public static bool TrueForAll<T>(T[] array, Predicate<T> match)
        {
            CheckMatch(array, match);
            foreach (T t in array)
                if (!match(t))
                    return false;
            return true;
        }

        public static void ForEach<T>(T[] array, Action<T> action)
        {
            if (array == null)
                SevmRuntime.ArgumentNull("array");
            if (action == null)
                SevmRuntime.ArgumentNull("action");
            foreach (T t in array)
                action(t);
        }

        public static TOutput[] ConvertAll<TInput, TOutput>(TInput[] array, Converter<TInput, TOutput> converter)
        {
            if (array == null)
                SevmRuntime.ArgumentNull("array");
            if (converter == null)
                SevmRuntime.ArgumentNull("converter");
            var result = new TOutput[array.Length];
            for (int i = 0; i < result.Length; i++)
                result[i] = converter(array[i]);
            return result;
        }

        public static ReadOnlyCollection<T> AsReadOnly<T>(T[] array) => new ReadOnlyCollection<T>(array);

        /* ---- Order ------------------------------------------------------------- */

        public static void Sort<T>(T[] array) => Sort(array, 0, array.Length, null);
        public static void Sort<T>(T[] array, IComparer<T> comparer) => Sort(array, 0, array.Length, comparer);
        public static void Sort<T>(T[] array, int index, int length) => Sort(array, index, length, null);

        public static void Sort<T>(T[] array, int index, int length, IComparer<T> comparer)
        {
            CheckRange(array, index, length);
            if (comparer == null)
                Sorter.Sort(array, (byte[])null, index, length, default(Sorter.Natural<T>));
            else
                Sorter.Sort(array, (byte[])null, index, length, new Sorter.Given<T>(comparer));
        }

        public static void Sort<T>(T[] array, Comparison<T> comparison)
        {
            if (array == null)
                SevmRuntime.ArgumentNull("array");
            if (comparison == null)
                SevmRuntime.ArgumentNull("comparison");
            Sorter.Sort(array, (byte[])null, 0, array.Length, new Sorter.ByMethod<T>(comparison));
        }

        public static void Sort<TKey, TValue>(TKey[] keys, TValue[] items) => Sort(keys, items, null);

        public static void Sort<TKey, TValue>(TKey[] keys, TValue[] items, IComparer<TKey> comparer)
        {
            CheckRange(keys, 0, keys.Length);
            if (items != null && items.Length < keys.Length)
                throw new ArgumentException("The array of the items is shorter than that of the keys.");
            if (comparer == null)
                Sorter.Sort(keys, items, 0, keys.Length, default(Sorter.Natural<TKey>));
            else
                Sorter.Sort(keys, items, 0, keys.Length, new Sorter.Given<TKey>(comparer));
        }
    }

    /// <summary>Methods of arrays that depend on the type of the elements.</summary>
    public static class ArrayExtensions
    {
        public static T[] Clone<T>(this T[] array)
        {
            var result = new T[array.Length];
            Array.Move(array, 0, result, 0, result.Length);
            return result;
        }

        public static void CopyTo<T>(this T[] array, T[] target, int index) => Array.Copy(array, 0, target, index, array.Length);
        public static object GetValue<T>(this T[] array, int index) => array[index];
        public static void SetValue<T>(this T[] array, object value, int index) { array[index] = (T)value; }
    }

    /// <summary>
    /// The interfaces of `T[]`. The transpiler uses it as the class of an array that becomes an object, so `this` is the array.
    /// </summary>
    internal sealed class ArrayOf<T> : Array, ICloneable, IList<T>, IReadOnlyList<T>, IList
    {
        [SevmReinterpret] private static extern T[] Items(ArrayOf<T> array);

        private static void FixedSize() => throw new NotSupportedException("Collection was of a fixed size.");

        object ICloneable.Clone() => Items(this).Clone();
        IEnumerator<T> IEnumerable<T>.GetEnumerator() => new Enumerator(Items(this));
        IEnumerator IEnumerable.GetEnumerator() => new Enumerator(Items(this));

        int ICollection<T>.Count => Items(this).Length;
        int IReadOnlyCollection<T>.Count => Items(this).Length;
        int ICollection.Count => Items(this).Length;
        object ICollection.SyncRoot => Items(this);
        bool ICollection.IsSynchronized => false;
        bool ICollection<T>.IsReadOnly => true;
        bool IList.IsReadOnly => false;
        bool IList.IsFixedSize => true;

        private static ref T At(T[] items, int index)
        {
            if ((uint)index >= (uint)items.Length)
                SevmRuntime.ArgumentOutOfRange("index");
            return ref items[index];
        }

        T IList<T>.this[int index] { get => At(Items(this), index); set => At(Items(this), index) = value; }
        T IReadOnlyList<T>.this[int index] => At(Items(this), index);
        object IList.this[int index] { get => Items(this)[index]; set => Items(this)[index] = (T)value; }

        int IList<T>.IndexOf(T item) => IndexOf(Items(this), item);
        int IList.IndexOf(object value) => SevmRuntime.IsValueFor<T>(value) ? IndexOf(Items(this), (T)value) : -1;
        bool ICollection<T>.Contains(T item) => IndexOf(Items(this), item) >= 0;
        bool IList.Contains(object value) => SevmRuntime.IsValueFor<T>(value) && IndexOf(Items(this), (T)value) >= 0;
        void ICollection<T>.CopyTo(T[] array, int index) => Items(this).CopyTo(array, index);
        void ICollection.CopyTo(Array array, int index) => SevmRuntime.CopyToUnknown();

        void ICollection<T>.Add(T item) => FixedSize();
        bool ICollection<T>.Remove(T item) { FixedSize(); return false; }
        void ICollection<T>.Clear() => FixedSize();
        void IList<T>.Insert(int index, T item) => FixedSize();
        void IList<T>.RemoveAt(int index) => FixedSize();
        int IList.Add(object value) { FixedSize(); return -1; }
        void IList.Clear() => Clear(Items(this));
        void IList.Insert(int index, object value) => FixedSize();
        void IList.Remove(object value) => FixedSize();
        void IList.RemoveAt(int index) => FixedSize();

        private sealed class Enumerator : IEnumerator<T>
        {
            private readonly T[] items;
            private int at = -1;

            internal Enumerator(T[] items) { this.items = items; }

            public T Current
            {
                get
                {
                    if ((uint)at >= (uint)items.Length)
                        throw new InvalidOperationException(at < 0 ? "Enumeration has not started. Call MoveNext." : "Enumeration already finished.");
                    return items[at];
                }
            }

            object IEnumerator.Current => Current;
            public bool MoveNext() => at < items.Length && ++at < items.Length;
            public void Reset() { at = -1; }
            public void Dispose() { }
        }
    }

    /// <summary>
    /// The introspective sort of .NET, step by step, so that equal elements end up in the same order. The comparers are structs, so
    /// that every kind gets its own code with direct calls.
    /// </summary>
    internal static class Sorter
    {
        internal struct Natural<T> : IComparer<T> { public int Compare(T a, T b) => SevmRuntime.Compare(a, b); }

        internal struct Given<T> : IComparer<T>
        {
            private readonly IComparer<T> comparer;
            internal Given(IComparer<T> comparer) { this.comparer = comparer; }
            public int Compare(T a, T b) => comparer.Compare(a, b);
        }

        internal struct ByMethod<T> : IComparer<T>
        {
            private readonly Comparison<T> comparison;
            internal ByMethod(Comparison<T> comparison) { this.comparison = comparison; }
            public int Compare(T a, T b) => comparison(a, b);
        }

        private struct State<T, V, C> where C : struct, IComparer<T>
        {
            internal T[] Keys;
            internal V[] Items; /* move with their keys, or null */
            internal C Order;

            internal void Swap(int i, int j)
            {
                T t = Keys[i];
                Keys[i] = Keys[j];
                Keys[j] = t;
                if (Items == null)
                    return;
                V v = Items[i];
                Items[i] = Items[j];
                Items[j] = v;
            }

            internal void SwapIfGreater(int i, int j)
            {
                if (Order.Compare(Keys[i], Keys[j]) > 0)
                    Swap(i, j);
            }

            private void Set(int to, int from)
            {
                Keys[to] = Keys[from];
                if (Items != null)
                    Items[to] = Items[from];
            }

            internal void Run(int low, int length, int depth)
            {
                while (length > 1)
                {
                    if (length <= 16)
                    {
                        if (length == 2)
                            SwapIfGreater(low, low + 1);
                        else if (length == 3)
                        {
                            SwapIfGreater(low, low + 1);
                            SwapIfGreater(low, low + 2);
                            SwapIfGreater(low + 1, low + 2);
                        }
                        else
                            Insertion(low, length);
                        return;
                    }
                    if (depth-- == 0)
                    {
                        Heap(low, length);
                        return;
                    }
                    int pivot = Partition(low, low + length - 1);
                    Run(pivot + 1, low + length - pivot - 1, depth);
                    length = pivot - low;
                }
            }

            private int Partition(int low, int high)
            {
                int middle = low + ((high - low) >> 1), left = low, right = high - 1;
                SwapIfGreater(low, middle);
                SwapIfGreater(low, high);
                SwapIfGreater(middle, high);
                T pivot = Keys[middle];
                Swap(middle, high - 1);
                while (left < right)
                {
                    while (Order.Compare(Keys[++left], pivot) < 0) { }
                    while (Order.Compare(pivot, Keys[--right]) < 0) { }
                    if (left >= right)
                        break;
                    Swap(left, right);
                }
                if (left != high - 1)
                    Swap(left, high - 1);
                return left;
            }

            private void Insertion(int low, int length)
            {
                for (int i = low; i < low + length - 1; i++)
                {
                    T t = Keys[i + 1];
                    V v = Items == null ? default(V) : Items[i + 1];
                    int j = i;
                    for (; j >= low && Order.Compare(t, Keys[j]) < 0; j--)
                        Set(j + 1, j);
                    Keys[j + 1] = t;
                    if (Items != null)
                        Items[j + 1] = v;
                }
            }

            private void Heap(int low, int n)
            {
                for (int i = n >> 1; i >= 1; i--)
                    Down(low, i, n);
                for (int i = n; i > 1; i--)
                {
                    Swap(low, low + i - 1);
                    Down(low, 1, i - 1);
                }
            }

            private void Down(int low, int i, int n)
            {
                T t = Keys[low + i - 1];
                V v = Items == null ? default(V) : Items[low + i - 1];
                while (i <= n >> 1)
                {
                    int child = 2 * i;
                    if (child < n && Order.Compare(Keys[low + child - 1], Keys[low + child]) < 0)
                        child++;
                    if (Order.Compare(t, Keys[low + child - 1]) >= 0)
                        break;
                    Set(low + i - 1, low + child - 1);
                    i = child;
                }
                Keys[low + i - 1] = t;
                if (Items != null)
                    Items[low + i - 1] = v;
            }
        }

        internal static void Sort<T, V, C>(T[] keys, V[] items, int index, int length, C order) where C : struct, IComparer<T>
        {
            if (length < 2)
                return;
            int depth = 2;
            for (int n = length; n > 1; n >>= 1)
                depth += 2;
            var state = new State<T, V, C> { Keys = keys, Items = items, Order = order };
            try
            {
                state.Run(index, length, depth);
            }
            catch (Exception e)
            {
                throw new InvalidOperationException("Failed to compare two elements in the array.", e);
            }
        }
    }

    public interface ICloneable
    {
        object Clone();
    }

    internal static partial class SevmRuntime
    {
        /// <summary>Whether the cast to T works. Null is a value of classes only.</summary>
        internal static bool IsValueFor<T>(object value) => value is T || (value == null && default(T) == null);

        /* ICollection.CopyTo */
        internal static void CopyToUnknown() => throw new NotSupportedException("The element type of the array is not known. Use CopyTo of ICollection<T>.");
    }
}
