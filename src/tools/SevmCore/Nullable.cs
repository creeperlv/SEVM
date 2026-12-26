namespace System
{
    /// <summary>`int?`. A box contains the value itself or is null, which Box and Unbox see to.</summary>
    public struct Nullable<T> where T : struct
    {
        private readonly bool hasValue;
        internal T value;

        public Nullable(T value)
        {
            this.value = value;
            hasValue = true;
        }

        public bool HasValue => hasValue;

        public T Value
        {
            get
            {
                if (!hasValue)
                    Missing();
                return value;
            }
        }

        private static void Missing() => throw new InvalidOperationException("Nullable object must have a value.");

        public T GetValueOrDefault() => value;
        public T GetValueOrDefault(T defaultValue) => hasValue ? value : defaultValue;

        public override bool Equals(object other) => hasValue ? other != null && value.Equals(other) : other == null;
        public override int GetHashCode() => hasValue ? value.GetHashCode() : 0;
        public override string ToString() => hasValue ? value.ToString() : "";

        public static implicit operator T?(T value) => new T?(value);
        public static explicit operator T(T? value) => value.Value;

        /* The transpiler calls these for `(object)x` and `(T?)o`. */
        private static object Box(T? value) => value.hasValue ? (object)value.value : null;
        private static T? Unbox(object o) => o == null ? default(T?) : new T?((T)o);
    }

    public static class Nullable
    {
        public static int Compare<T>(T? n1, T? n2) where T : struct =>
            n1.HasValue ? n2.HasValue ? SevmRuntime.Compare(n1.value, n2.value) : 1 : n2.HasValue ? -1 : 0;

        public static bool Equals<T>(T? n1, T? n2) where T : struct =>
            n1.HasValue ? n2.HasValue && SevmRuntime.AreEqual(n1.value, n2.value) : !n2.HasValue;
    }

    internal static partial class SevmRuntime
    {
        /* Used by comparers and tuples. The transpiler replaces the first two for numbers, enums, strings, structs and every
         * type with IEquatable<T> or IComparable<T>, so that nothing gets a box. What is here is for the other types. */

        internal static bool AreEqual<T>(T a, T b) => Object.Equals(a, b);

        internal static int Compare<T>(T a, T b)
        {
            if (a == null)
                return b == null ? 0 : -1;
            if (b == null)
                return 1;
            object x = a, y = b;
            if (x is IComparable c)
                return c.CompareTo(y);
            if (y is IComparable d)
                return -d.CompareTo(x);
            throw new ArgumentException("At least one object must implement IComparable.");
        }

        internal static int HashOf<T>(T value) => value == null ? 0 : value.GetHashCode();
        internal static int CombineHashes(int a, int b) => (int)(((uint)a << 5 | (uint)a >> 27) + (uint)a) ^ b;
        internal static string TextOf<T>(T value) => value == null ? "" : value.ToString();
    }
}
