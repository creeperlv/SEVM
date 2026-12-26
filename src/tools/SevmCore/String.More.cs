using System.Collections.Generic;
using System.Globalization;
using System.Text;
using sevmciltcore;

namespace System
{
    /// <summary>Those of a culture are the same as the ordinal ones, as in .NET with an invariant culture.</summary>
    public enum StringComparison { CurrentCulture, CurrentCultureIgnoreCase, InvariantCulture, InvariantCultureIgnoreCase, Ordinal, OrdinalIgnoreCase }

    [Flags]
    public enum StringSplitOptions { None = 0, RemoveEmptyEntries = 1, TrimEntries = 2 }

    /* What only looks at the text, or makes a new one. Positions are in bytes. */
    public sealed partial class String
    {
        private static bool Ignores(StringComparison c)
        {
            if ((uint)c > (uint)StringComparison.OrdinalIgnoreCase)
                throw new ArgumentException("The string comparison type passed in is currently not supported.", "comparisonType");
            return ((int)c & 1) != 0;
        }

        /// <summary>The end of `part` in s from `at` on, or -1. The case does not matter.</summary>
        private static int EndOfMatch(string s, int at, string part)
        {
            for (int i = 0; i < part.Length;)
            {
                if (at >= s.Length)
                    return -1;
                int a = s[at], b = part[i], n = 1, m = 1;
                if ((a | b) >= 0x80)
                {
                    a = Unicode.Decode(s, at, out n);
                    b = Unicode.Decode(part, i, out m);
                }
                if (a != b && Unicode.ToUpper(a) != Unicode.ToUpper(b))
                    return -1;
                at += n;
                i += m;
            }
            return at;
        }

        internal static int CompareIgnoreCase(string a, string b)
        {
            if (a == null || b == null)
                return a == b ? 0 : a == null ? -1 : 1;
            int i = 0, k = 0;
            while (i < a.Length && k < b.Length)
            {
                int d = Unicode.ToUpper(Unicode.Decode(a, i, out int n)) - Unicode.ToUpper(Unicode.Decode(b, k, out int m));
                if (d != 0)
                    return d;
                i += n;
                k += m;
            }
            return (i < a.Length ? 1 : 0) - (k < b.Length ? 1 : 0);
        }

        public static int Compare(string strA, string strB, bool ignoreCase) => ignoreCase ? CompareIgnoreCase(strA, strB) : CompareOrdinal(strA, strB);
        public static int Compare(string strA, string strB, StringComparison comparisonType) => Compare(strA, strB, Ignores(comparisonType));
        public static bool Equals(string a, string b, StringComparison comparisonType) => Ignores(comparisonType) ? CompareIgnoreCase(a, b) == 0 : Equals(a, b);
        public bool Equals(string value, StringComparison comparisonType) => Equals(this, value, comparisonType);
        public bool Contains(string value, StringComparison comparisonType) => IndexOf(value, 0, comparisonType) >= 0;

        public bool StartsWith(string value, StringComparison comparisonType)
        {
            if (value == null)
                SevmRuntime.ArgumentNull("value");
            return Ignores(comparisonType) ? EndOfMatch(this, 0, value) >= 0 : StartsWith(value);
        }

        public bool EndsWith(string value, StringComparison comparisonType)
        {
            if (value == null)
                SevmRuntime.ArgumentNull("value");
            if (!Ignores(comparisonType))
                return EndsWith(value);
            for (int i = Length; i >= 0; i--)
                if ((i == Length || (this[i] & 0xC0) != 0x80) && EndOfMatch(this, i, value) == Length)
                    return true;
            return false;
        }

        public int IndexOf(string value, StringComparison comparisonType) => IndexOf(value, 0, comparisonType);

        public int IndexOf(string value, int startIndex, StringComparison comparisonType)
        {
            if (!Ignores(comparisonType))
                return IndexOf(value, startIndex);
            if (value == null)
                SevmRuntime.ArgumentNull("value");
            if (startIndex < 0 || startIndex > Length)
                SevmRuntime.ArgumentOutOfRange("startIndex");
            for (int i = startIndex; i <= Length; i++)
                if (EndOfMatch(this, i, value) >= 0)
                    return i;
            return -1;
        }

        public int IndexOf(char value, int startIndex, int count)
        {
            if (startIndex < 0 || startIndex > Length)
                SevmRuntime.ArgumentOutOfRange("startIndex");
            if (count < 0 || count > Length - startIndex)
                SevmRuntime.ArgumentOutOfRange("count");
            int at = IndexOf(value, startIndex);
            return at >= startIndex + count ? -1 : at;
        }

        public int LastIndexOf(string value)
        {
            if (value == null)
                SevmRuntime.ArgumentNull("value");
            for (int i = Length - value.Length; i >= 0; i--)
                if (Matches(this, i, value))
                    return i;
            return -1;
        }

        /* Without a set: white space */
        private static bool In(int c, char[] set)
        {
            if (set == null || set.Length == 0)
                return Unicode.IsWhiteSpace(c);
            for (int i = 0; i < set.Length; i++)
                if (set[i] == c)
                    return true;
            return false;
        }

        public int IndexOfAny(char[] anyOf) => IndexOfAny(anyOf, 0);

        public int IndexOfAny(char[] anyOf, int startIndex)
        {
            if (anyOf == null)
                SevmRuntime.ArgumentNull("anyOf");
            if (startIndex < 0 || startIndex > Length)
                SevmRuntime.ArgumentOutOfRange("startIndex");
            for (int i = startIndex, n; i < Length && anyOf.Length != 0; i += n)
                if (In(Unicode.Decode(this, i, out n), anyOf))
                    return i;
            return -1;
        }

        public int LastIndexOfAny(char[] anyOf)
        {
            if (anyOf == null)
                SevmRuntime.ArgumentNull("anyOf");
            for (int i = Length, n; i > 0 && anyOf.Length != 0; i -= n)
                if (In(Unicode.DecodeBefore(this, i, out n), anyOf))
                    return i - n;
            return -1;
        }

        public string Insert(int startIndex, string value)
        {
            if (value == null)
                SevmRuntime.ArgumentNull("value");
            if (startIndex < 0 || startIndex > Length)
                SevmRuntime.ArgumentOutOfRange("startIndex");
            return Concat(Substring(0, startIndex), value, Substring(startIndex));
        }

        public string Remove(int startIndex) => Remove(startIndex, Length - startIndex);

        public string Remove(int startIndex, int count)
        {
            if (startIndex < 0 || startIndex > Length)
                SevmRuntime.ArgumentOutOfRange("startIndex");
            if (count < 0 || count > Length - startIndex)
                SevmRuntime.ArgumentOutOfRange("count");
            return Concat(Substring(0, startIndex), Substring(startIndex + count));
        }

        public string PadLeft(int totalWidth) => PadLeft(totalWidth, ' ');
        public string PadRight(int totalWidth) => PadRight(totalWidth, ' ');

        public string PadLeft(int totalWidth, char paddingChar)
        {
            if (totalWidth < 0)
                SevmRuntime.ArgumentOutOfRange("totalWidth");
            return totalWidth <= Length ? this : Concat(Create(paddingChar, totalWidth - Length), this);
        }

        public string PadRight(int totalWidth, char paddingChar)
        {
            if (totalWidth < 0)
                SevmRuntime.ArgumentOutOfRange("totalWidth");
            return totalWidth <= Length ? this : Concat(this, Create(paddingChar, totalWidth - Length));
        }

        private string Change(bool upper)
        {
            int i = 0;
            while (i < Length && this[i] < 0x80 && (upper ? Unicode.ToUpper(this[i]) : Unicode.ToLower(this[i])) == this[i])
                i++;
            if (i == Length)
                return this;
            var b = new StringBuilder(Length + 4);
            b.Append(this, 0, i);
            while (i < Length)
            {
                int c = Unicode.Decode(this, i, out int size);
                Unicode.Append(b, upper ? Unicode.ToUpper(c) : Unicode.ToLower(c));
                i += size;
            }
            return b.ToString();
        }

        public string ToUpperInvariant() => Change(true);
        public string ToLowerInvariant() => Change(false);
        public string ToUpper() => Change(true);
        public string ToLower() => Change(false);
        public string ToUpper(CultureInfo culture) => Change(true);
        public string ToLower(CultureInfo culture) => Change(false);

        private string Trim(char[] chars, bool start, bool end)
        {
            int from = 0, to = Length, n;
            while (start && from < to && In(Unicode.Decode(this, from, out n), chars))
                from += n;
            while (end && to > from && In(Unicode.DecodeBefore(this, to, out n), chars))
                to -= n;
            return Substring(from, to - from);
        }

        public string Trim(char trimChar) => Trim(new[] { trimChar }, true, true);
        public string Trim(params char[] trimChars) => Trim(trimChars, true, true);
        public string TrimStart() => Trim(null, true, false);
        public string TrimStart(char trimChar) => Trim(new[] { trimChar }, true, false);
        public string TrimStart(params char[] trimChars) => Trim(trimChars, true, false);
        public string TrimEnd() => Trim(null, false, true);
        public string TrimEnd(char trimChar) => Trim(new[] { trimChar }, false, true);
        public string TrimEnd(params char[] trimChars) => Trim(trimChars, false, true);

        /* The length of a separator at this position, or 0. Without separators, white space separates. */
        private int SeparatorAt(int at, char[] chars, string[] texts)
        {
            if (texts != null)
            {
                foreach (string t in texts)
                    if (!IsNullOrEmpty(t) && t.Length <= Length - at && Matches(this, at, t))
                        return t.Length;
                return 0;
            }
            return In(Unicode.Decode(this, at, out int size), chars) ? size : 0;
        }

        private string[] Split(char[] chars, string[] texts, int count, StringSplitOptions options)
        {
            if (count < 0)
                SevmRuntime.ArgumentOutOfRange("count");
            if ((uint)options > 3)
                throw new ArgumentException("Illegal enum value: " + (int)options + ".", "options");
            bool remove = (options & StringSplitOptions.RemoveEmptyEntries) != 0, trim = (options & StringSplitOptions.TrimEntries) != 0;
            var parts = new List<string>();
            if (texts != null && texts.Length == 0)
                texts = null;
            if (count == 0)
                return parts.ToArray();
            int start = 0;
            for (int i = 0; i < Length && parts.Count < count - 1;)
            {
                int n = SeparatorAt(i, chars, texts);
                if (n == 0)
                {
                    i++;
                    continue;
                }
                AddPart(parts, Substring(start, i - start), remove, trim);
                start = i += n;
            }
            /* The last part is the rest of the text, without the empty ones before it. */
            while (remove && start < Length && parts.Count == count - 1)
            {
                int end = start;
                while (trim && end < Length && SeparatorAt(end, chars, texts) == 0 && In(this[end], null))
                    end++;
                int n = end < Length ? SeparatorAt(end, chars, texts) : 0;
                if (n == 0)
                    break;
                start = end + n;
            }
            AddPart(parts, Substring(start), remove, trim);
            return parts.ToArray();
        }

        private static void AddPart(List<string> parts, string part, bool remove, bool trim)
        {
            if (trim)
                part = part.Trim();
            if (!remove || part.Length != 0)
                parts.Add(part);
        }

        public string[] Split(params char[] separator) => Split(separator, null, Int32.MaxValue, StringSplitOptions.None);
        public string[] Split(char[] separator, int count) => Split(separator, null, count, StringSplitOptions.None);
        public string[] Split(char[] separator, StringSplitOptions options) => Split(separator, null, Int32.MaxValue, options);
        public string[] Split(char[] separator, int count, StringSplitOptions options) => Split(separator, null, count, options);
        public string[] Split(char separator, StringSplitOptions options) => Split(new[] { separator }, null, Int32.MaxValue, options);
        public string[] Split(char separator, int count, StringSplitOptions options = StringSplitOptions.None) => Split(new[] { separator }, null, count, options);
        public string[] Split(string separator, StringSplitOptions options = StringSplitOptions.None) => Split(null, new[] { separator ?? "" }, Int32.MaxValue, options);
        public string[] Split(string separator, int count, StringSplitOptions options = StringSplitOptions.None) => Split(null, new[] { separator ?? "" }, count, options);
        public string[] Split(string[] separator, StringSplitOptions options) => Split(null, separator, Int32.MaxValue, options);
        public string[] Split(string[] separator, int count, StringSplitOptions options) => Split(null, separator, count, options);

        public static string Join(char separator, params string[] value) => Join(separator.ToString(), value);
        public static string Join(char separator, params object[] values) => Join(separator.ToString(), values);
        public static string Join<T>(char separator, IEnumerable<T> values) => Join<T>(separator.ToString(), values);

        /// <summary>The characters of the text, where `foreach` gives its bytes.</summary>
        public StringRuneEnumerator EnumerateRunes() => new StringRuneEnumerator(this);
    }

    public abstract class StringComparer : IComparer<string>, IEqualityComparer<string>, Collections.IComparer, Collections.IEqualityComparer
    {
        private sealed class Exact : StringComparer
        {
            internal static readonly StringComparer Instance = new Exact();

            public override int Compare(string x, string y) => String.CompareOrdinal(x, y);
            public override bool Equals(string x, string y) => String.Equals(x, y);

            public override int GetHashCode(string obj)
            {
                if (obj == null)
                    SevmRuntime.ArgumentNull("obj");
                return obj.GetHashCode();
            }
        }

        private sealed class IgnoreCase : StringComparer
        {
            internal static readonly StringComparer Instance = new IgnoreCase();

            public override int Compare(string x, string y) => String.CompareIgnoreCase(x, y);
            public override bool Equals(string x, string y) => String.CompareIgnoreCase(x, y) == 0;

            public override int GetHashCode(string obj)
            {
                if (obj == null)
                    SevmRuntime.ArgumentNull("obj");
                int hash = 5381;
                for (int i = 0, n; i < obj.Length; i += n)
                    hash = hash * 33 ^ Unicode.ToUpper(Unicode.Decode(obj, i, out n));
                return hash;
            }
        }

        public static StringComparer Ordinal => Exact.Instance;
        public static StringComparer OrdinalIgnoreCase => IgnoreCase.Instance;
        public static StringComparer InvariantCulture => Ordinal;
        public static StringComparer InvariantCultureIgnoreCase => OrdinalIgnoreCase;
        public static StringComparer CurrentCulture => Ordinal;
        public static StringComparer CurrentCultureIgnoreCase => OrdinalIgnoreCase;

        public static StringComparer FromComparison(StringComparison comparisonType) => ((int)comparisonType & 1) != 0 ? OrdinalIgnoreCase : Ordinal;

        public abstract int Compare(string x, string y);
        public abstract bool Equals(string x, string y);
        public abstract int GetHashCode(string obj);

        int Collections.IComparer.Compare(object x, object y)
        {
            if (x == y || x == null || y == null)
                return x == y ? 0 : x == null ? -1 : 1;
            return x is string a && y is string b ? Compare(a, b) : Collections.Comparer.Default.Compare(x, y);
        }

        bool Collections.IEqualityComparer.Equals(object x, object y) => x == y || (x != null && y != null && (x is string a && y is string b ? Equals(a, b) : x.Equals(y)));

        int Collections.IEqualityComparer.GetHashCode(object obj)
        {
            if (obj == null)
                SevmRuntime.ArgumentNull("obj");
            return obj is string s ? GetHashCode(s) : obj.GetHashCode();
        }
    }
}
