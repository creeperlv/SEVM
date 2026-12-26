using System.Runtime.CompilerServices;
using sevmciltcore;

namespace System
{
    /// <summary>
    /// UTF-8 text. Length and the indexer count bytes, which equals .NET for ASCII text only.
    /// Memory: uint length, the bytes, NUL.
    /// </summary>
    public sealed class String : Collections.Generic.IEnumerable<char>, IComparable, IComparable<string>, IEquatable<string>
    {
        Collections.IEnumerator Collections.IEnumerable.GetEnumerator() => new Enumerator(this);
        Collections.Generic.IEnumerator<char> Collections.Generic.IEnumerable<char>.GetEnumerator() => new Enumerator(this);

        /* The C# compiler makes foreach over a string a loop with an index. This is for IEnumerable. */
        private sealed class Enumerator : Collections.Generic.IEnumerator<char>
        {
            private readonly string text;
            private int at = -1;

            public Enumerator(string text) { this.text = text; }

            object Collections.IEnumerator.Current => Current;
            public void Dispose() { }

            public char Current
            {
                get
                {
                    if (at < 0 || at >= text.Length)
                        throw new InvalidOperationException("Enumeration has either not started or has already finished.");
                    return text[at];
                }
            }

            public bool MoveNext() => at < text.Length && ++at < text.Length;
            public void Reset() { at = -1; }
        }

        public static readonly string Empty = "";

        public extern int Length { [SevmIntrinsic] get; }

        [IndexerName("Chars")]
        public extern char this[int index] { [SevmIntrinsic] get; }

        /* `new String(...)` calls Create with the same parameters. */
        [SevmIntrinsic] public extern String(char c, int count);
        [SevmIntrinsic] public extern String(char[] value);

        internal static MemPtr Allocate(int length)
        {
            MemPtr s = Memory.AllocData((ulong)length + 5);
            if (Memory.IsNull(s))
                SevmRuntime.OutOfMemory();
            Memory.Store(s, length);
            return s;
        }

        internal static string Create(char c, int count)
        {
            if (count < 0)
                SevmRuntime.ArgumentOutOfRange("count");
            int size = Utf8Size(c);
            MemPtr s = Allocate(size * count);
            for (int i = 0; i < count; i++)
                WriteUtf8(s + 4 + i * size, c);
            return Memory.AsString(s);
        }

        internal static string Create(char[] value)
        {
            int length = 0, at = 0;
            if (value == null)
                return "";
            for (int i = 0; i < value.Length; i++)
                length += Utf8Size(value[i]);
            MemPtr s = Allocate(length);
            for (int i = 0; i < value.Length; i++)
            {
                WriteUtf8(s + 4 + at, value[i]);
                at += Utf8Size(value[i]);
            }
            return Memory.AsString(s);
        }

        private static int Utf8Size(char c) => c < 0x80 ? 1 : c < 0x800 ? 2 : 3;

        /* Half of a surrogate pair is no character: U+FFFD. */
        private static void WriteUtf8(MemPtr p, char c)
        {
            if (c >= 0xD800 && c < 0xE000)
                c = (char)0xFFFD;
            if (c < 0x80)
            {
                Memory.Store(p, (byte)c);
            }
            else if (c < 0x800)
            {
                Memory.Store(p, (byte)(0xC0 | c >> 6));
                Memory.Store(p + 1, (byte)(0x80 | c & 0x3F));
            }
            else
            {
                Memory.Store(p, (byte)(0xE0 | c >> 12));
                Memory.Store(p + 1, (byte)(0x80 | c >> 6 & 0x3F));
                Memory.Store(p + 2, (byte)(0x80 | c & 0x3F));
            }
        }

        public static bool IsNullOrEmpty(string value) => value == null || value.Length == 0;

        public static bool IsNullOrWhiteSpace(string value) => value == null || value.Trim().Length == 0;

        public static string Concat(object a) => a == null ? "" : a.ToString();
        public static string Concat(object a, object b) => Concat(Concat(a), Concat(b));
        public static string Concat(object a, object b, object c) => Concat(Concat(a), Concat(b), Concat(c));

        public static string Concat(params object[] args)
        {
            if (args == null)
                SevmRuntime.ArgumentNull("args");
            Text.StringBuilder b = new Text.StringBuilder(16);
            for (int i = 0; i < args.Length; i++)
                b.Append(args[i]);
            return b.ToString();
        }

        public static string Concat(string a, string b)
        {
            if (IsNullOrEmpty(a))
                return b ?? "";
            if (IsNullOrEmpty(b))
                return a;
            MemPtr s = Allocate(a.Length + b.Length);
            Append(s, 0, a);
            Append(s, a.Length, b);
            return Memory.AsString(s);
        }

        public static string Concat(string a, string b, string c)
        {
            a = a ?? "";
            b = b ?? "";
            c = c ?? "";
            MemPtr s = Allocate(a.Length + b.Length + c.Length);
            Append(s, 0, a);
            Append(s, a.Length, b);
            Append(s, a.Length + b.Length, c);
            return Memory.AsString(s);
        }

        public static string Concat(string a, string b, string c, string d)
        {
            a = a ?? "";
            b = b ?? "";
            c = c ?? "";
            d = d ?? "";
            MemPtr s = Allocate(a.Length + b.Length + c.Length + d.Length);
            Append(s, 0, a);
            Append(s, a.Length, b);
            Append(s, a.Length + b.Length, c);
            Append(s, a.Length + b.Length + c.Length, d);
            return Memory.AsString(s);
        }

        public static string Concat(params string[] values) => Join("", values);

        public static string Join(string separator, params string[] value)
        {
            int length = 0, at = 0;
            if (value == null)
                SevmRuntime.ArgumentNull("value");
            separator = separator ?? "";
            for (int i = 0; i < value.Length; i++)
                length += (value[i] ?? "").Length + (i == 0 ? 0 : separator.Length);
            MemPtr s = Allocate(length);
            for (int i = 0; i < value.Length; i++)
            {
                string v = value[i] ?? "";
                if (i != 0)
                {
                    Append(s, at, separator);
                    at += separator.Length;
                }
                Append(s, at, v);
                at += v.Length;
            }
            return Memory.AsString(s);
        }

        private static void Append(MemPtr target, int at, string s)
        {
            Memory.Copy(Memory.DataOf(s), target + 4 + at, (ulong)s.Length);
        }

        public static string Join(string separator, Collections.Generic.IEnumerable<string> values) => Join<string>(separator, values);

        public static string Join<T>(string separator, Collections.Generic.IEnumerable<T> values)
        {
            if (values == null)
                SevmRuntime.ArgumentNull("values");
            var text = new Text.StringBuilder();
            bool first = true;
            foreach (T t in values)
            {
                if (!first)
                    text.Append(separator);
                first = false;
                text.Append(SevmRuntime.TextOf(t));
            }
            return text.ToString();
        }

        public static string Join(string separator, params object[] values)
        {
            if (values == null)
                SevmRuntime.ArgumentNull("values");
            var texts = new string[values.Length];
            for (int i = 0; i < texts.Length; i++)
                texts[i] = Concat(values[i]);
            return Join(separator, texts);
        }

        public static string Concat(Collections.Generic.IEnumerable<string> values) => Join<string>("", values);
        public static string Concat<T>(Collections.Generic.IEnumerable<T> values) => Join<T>("", values);

        public static string Format(string format, params object[] args)
        {
            var b = new Text.StringBuilder(format == null ? 16 : format.Length + 16);
            SevmRuntime.AppendFormat(b, format, args);
            return b.ToString();
        }

        public static string Format(string format, object arg0) => Format(format, new[] { arg0 });
        public static string Format(string format, object arg0, object arg1) => Format(format, new[] { arg0, arg1 });
        public static string Format(string format, object arg0, object arg1, object arg2) => Format(format, new[] { arg0, arg1, arg2 });
        public static string Format(IFormatProvider provider, string format, params object[] args) => Format(format, args);
        public static string Format(IFormatProvider provider, string format, object arg0) => Format(format, new[] { arg0 });
        public static string Format(IFormatProvider provider, string format, object arg0, object arg1) => Format(format, new[] { arg0, arg1 });
        public static string Format(IFormatProvider provider, string format, object arg0, object arg1, object arg2) => Format(format, new[] { arg0, arg1, arg2 });

        /// <summary>The bytes of the text, as with the indexer.</summary>
        public char[] ToCharArray()
        {
            var result = new char[Length];
            for (int i = 0; i < result.Length; i++)
                result[i] = this[i];
            return result;
        }

        public static bool operator ==(string a, string b) => Equals(a, b);
        public static bool operator !=(string a, string b) => !Equals(a, b);

        public static bool Equals(string a, string b)
        {
            if ((object)a == (object)b)
                return true;
            if ((object)a == null || (object)b == null || a.Length != b.Length)
                return false;
            return Matches(a, 0, b);
        }

        public bool Equals(string value) => Equals(this, value);

        /// <summary>Objects that are not strings cannot be recognised, so this compares addresses.</summary>
        public override bool Equals(object obj) => obj is string other && Equals(this, other);

        public override int GetHashCode()
        {
            uint hash = 2166136261;
            for (int i = 0; i < Length; i++)
                hash = (hash ^ this[i]) * 16777619;
            return (int)hash;
        }

        public override string ToString() => this;

        /// <summary>Order of the bytes, which is the order of the code points.</summary>
        public static int CompareOrdinal(string a, string b)
        {
            if ((object)a == (object)b)
                return 0;
            if ((object)a == null)
                return -1;
            if ((object)b == null)
                return 1;
            for (int i = 0; i < a.Length && i < b.Length; i++)
                if (a[i] != b[i])
                    return a[i] - b[i];
            return a.Length - b.Length;
        }

        /// <summary>.NET follows the rules of a language here. This is always the order of the bytes.</summary>
        public static int Compare(string strA, string strB) => CompareOrdinal(strA, strB);
        public int CompareTo(string strB) => CompareOrdinal(this, strB);

        public int CompareTo(object value)
        {
            if (value == null)
                return 1;
            if (!(value is string))
                throw new ArgumentException("Object must be of type String.");
            return CompareOrdinal(this, (string)value);
        }

        /* s has at least `at + part.Length` bytes. */
        private static bool Matches(string s, int at, string part)
        {
            for (int i = 0; i < part.Length; i++)
                if (s[at + i] != part[i])
                    return false;
            return true;
        }

        public string Substring(int startIndex)
        {
            if (startIndex < 0 || startIndex > Length)
                SevmRuntime.ArgumentOutOfRange("startIndex");
            return Substring(startIndex, Length - startIndex);
        }

        public string Substring(int startIndex, int length)
        {
            if (startIndex < 0 || startIndex > Length)
                SevmRuntime.ArgumentOutOfRange("startIndex");
            if (length < 0 || length > Length - startIndex)
                SevmRuntime.ArgumentOutOfRange("length");
            if (length == 0)
                return "";
            if (length == Length)
                return this;
            MemPtr s = Allocate(length);
            Memory.Copy(Memory.DataOf(this) + startIndex, s + 4, (ulong)length);
            return Memory.AsString(s);
        }

        /// <summary>Only finds characters below 0x80, because others take several bytes.</summary>
        public int IndexOf(char value) => IndexOf(value, 0);

        public int IndexOf(char value, int startIndex)
        {
            if (startIndex < 0 || startIndex > Length)
                SevmRuntime.ArgumentOutOfRange("startIndex");
            for (int i = startIndex; value < 0x80 && i < Length; i++)
                if (this[i] == value)
                    return i;
            return -1;
        }

        public int IndexOf(string value) => IndexOf(value, 0);

        public int IndexOf(string value, int startIndex)
        {
            if (value == null)
                SevmRuntime.ArgumentNull("value");
            if (startIndex < 0 || startIndex > Length)
                SevmRuntime.ArgumentOutOfRange("startIndex");
            for (int i = startIndex; i <= Length - value.Length; i++)
                if (Matches(this, i, value))
                    return i;
            return -1;
        }

        public int LastIndexOf(char value)
        {
            int i = value < 0x80 ? Length - 1 : -1;
            while (i >= 0 && this[i] != value)
                i--;
            return i;
        }

        public bool Contains(char value) => IndexOf(value) >= 0;
        public bool StartsWith(char value) => Length != 0 && value < 0x80 && this[0] == value;
        public bool EndsWith(char value) => Length != 0 && value < 0x80 && this[Length - 1] == value;

        /// <summary>The separator must be below 0x80. The parts can be empty.</summary>
        public string[] Split(char separator)
        {
            int count = 1, start = 0, at = 0;
            for (int i = IndexOf(separator); i >= 0; i = IndexOf(separator, i + 1))
                count++;
            string[] result = new string[count];
            for (; at < count - 1; at++)
            {
                int end = IndexOf(separator, start);
                result[at] = Substring(start, end - start);
                start = end + 1;
            }
            result[at] = Substring(start);
            return result;
        }

        public string Replace(char oldChar, char newChar) => Replace(oldChar.ToString(), newChar.ToString());

        public string Replace(string oldValue, string newValue)
        {
            if (oldValue == null)
                SevmRuntime.ArgumentNull("oldValue");
            if (oldValue.Length == 0)
                throw new ArgumentException("The value cannot be an empty string.", "oldValue");
            int at = IndexOf(oldValue), start = 0;
            if (at < 0)
                return this;
            Text.StringBuilder b = new Text.StringBuilder(Length + 16);
            for (; at >= 0; at = IndexOf(oldValue, start))
            {
                b.Append(this, start, at - start).Append(newValue);
                start = at + oldValue.Length;
            }
            return b.Append(this, start, Length - start).ToString();
        }

        public bool Contains(string value) => IndexOf(value) >= 0;

        public bool StartsWith(string value)
        {
            if (value == null)
                SevmRuntime.ArgumentNull("value");
            return value.Length <= Length && Matches(this, 0, value);
        }

        public bool EndsWith(string value)
        {
            if (value == null)
                SevmRuntime.ArgumentNull("value");
            return value.Length <= Length && Matches(this, Length - value.Length, value);
        }

        public string Trim()
        {
            int from = 0, to = Length;
            while (from < to && Char.IsWhiteSpace(this[from]))
                from++;
            while (to > from && Char.IsWhiteSpace(this[to - 1]))
                to--;
            return Substring(from, to - from);
        }
    }
}
