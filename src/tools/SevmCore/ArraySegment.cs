using System.Collections;
using System.Collections.Generic;

namespace System
{
    /// <summary>A part of an array.</summary>
    public struct ArraySegment<T> : IReadOnlyList<T>, IEquatable<ArraySegment<T>>
    {
        private readonly T[] array;
        private readonly int offset, count;

        public ArraySegment(T[] array)
        {
            if (array == null)
                SevmRuntime.ArgumentNull("array");
            this.array = array;
            offset = 0;
            count = array.Length;
        }

        public ArraySegment(T[] array, int offset, int count)
        {
            if (array == null)
                SevmRuntime.ArgumentNull("array");
            if (offset < 0)
                SevmRuntime.ArgumentOutOfRange("offset");
            if (count < 0)
                SevmRuntime.ArgumentOutOfRange("count");
            if (count > array.Length - offset)
                throw new ArgumentException("Offset and length were out of bounds for the array or count is greater than the number of elements from index to the end of the source collection.");
            this.array = array;
            this.offset = offset;
            this.count = count;
        }

        public static ArraySegment<T> Empty => new ArraySegment<T>(new T[0]);
        public T[] Array => array;
        public int Offset => offset;
        public int Count => count;

        public T this[int index]
        {
            get
            {
                if ((uint)index >= (uint)count)
                    SevmRuntime.ArgumentOutOfRange("index");
                return array[offset + index];
            }
            set
            {
                if ((uint)index >= (uint)count)
                    SevmRuntime.ArgumentOutOfRange("index");
                array[offset + index] = value;
            }
        }

        public ArraySegment<T> Slice(int index) => Slice(index, count - index);

        public ArraySegment<T> Slice(int index, int count)
        {
            if ((uint)index > (uint)this.count || (uint)count > (uint)(this.count - index))
                SevmRuntime.ArgumentOutOfRange("index");
            return new ArraySegment<T>(array, offset + index, count);
        }

        public T[] ToArray()
        {
            var result = new T[count];
            for (int i = 0; i < count; i++)
                result[i] = array[offset + i];
            return result;
        }

        public IEnumerator<T> GetEnumerator()
        {
            for (int i = 0; i < count; i++)
                yield return array[offset + i];
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        public bool Equals(ArraySegment<T> obj) => obj.array == array && obj.offset == offset && obj.count == count;
        public override bool Equals(object obj) => obj is ArraySegment<T> other && Equals(other);
        public override int GetHashCode() => array == null ? 0 : (offset * 31 + count) ^ array.GetHashCode();
        public static bool operator ==(ArraySegment<T> a, ArraySegment<T> b) => a.Equals(b);
        public static bool operator !=(ArraySegment<T> a, ArraySegment<T> b) => !a.Equals(b);
        public static implicit operator ArraySegment<T>(T[] array) => array == null ? default(ArraySegment<T>) : new ArraySegment<T>(array);
    }
}
