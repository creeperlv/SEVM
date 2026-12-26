using System.Collections;
using System.Collections.Generic;
using System.Globalization;

namespace System.Text
{
    /// <summary>One Unicode character. A `char` of a string is only a byte of it, so this is how to look at text that is not ASCII.</summary>
    public struct Rune : IComparable, IComparable<Rune>, IEquatable<Rune>
    {
        private readonly int value;

        public Rune(int value)
        {
            if (!IsValid(value))
                SevmRuntime.ArgumentOutOfRange("value");
            this.value = value;
        }

        public Rune(uint value) : this(value > Int32.MaxValue ? -1 : (int)value) { }
        public Rune(char ch) : this((int)ch) { }

        private Rune(int value, bool valid) { this.value = value; }

        public int Value => value;
        public bool IsAscii => value < 0x80;
        public bool IsBmp => value < 0x10000;
        public int Utf8SequenceLength => Unicode.SizeOf(value);
        public int Utf16SequenceLength => value < 0x10000 ? 1 : 2;
        public static Rune ReplacementChar => new Rune(0xFFFD, true);

        public static bool IsValid(int value) => (uint)value < 0xD800 || (value >= 0xE000 && value <= 0x10FFFF);

        /// <summary>The character that begins at this byte.</summary>
        public static Rune GetRuneAt(string input, int index)
        {
            if (!TryGetRuneAt(input, index, out Rune value))
                throw new ArgumentException("Cannot extract a Unicode scalar value from the specified index in the input.", "index");
            return value;
        }

        public static bool TryGetRuneAt(string input, int index, out Rune value)
        {
            if (input == null)
                SevmRuntime.ArgumentNull("input");
            if ((uint)index >= (uint)input.Length)
                SevmRuntime.ArgumentOutOfRange("index");
            int c = Unicode.Decode(input, index, out int size);
            bool valid = c != 0xFFFD || size == 3;
            value = new Rune(valid ? c : 0, true);
            return valid;
        }

        /// <summary>Not in .NET. The character that begins at this byte, and its size. A byte that begins none gives U+FFFD and 1.</summary>
        public static int DecodeAt(string input, int index, out int size) => Unicode.Decode(input, index, out size);

        /// <summary>Not in .NET. The character that ends before this byte, and its size.</summary>
        public static int DecodeBefore(string input, int index, out int size) => Unicode.DecodeBefore(input, index, out size);

        public static UnicodeCategory GetUnicodeCategory(Rune value) => Unicode.Category(value.value);
        public static bool IsLetter(Rune value) => Unicode.IsLetter(value.value);
        public static bool IsDigit(Rune value) => Unicode.IsDigit(value.value);
        public static bool IsUpper(Rune value) => Unicode.IsUpper(value.value);
        public static bool IsLower(Rune value) => Unicode.IsLower(value.value);
        public static bool IsWhiteSpace(Rune value) => Unicode.IsWhiteSpace(value.value);
        public static bool IsControl(Rune value) => value.value < 0x20 || (value.value >= 0x7F && value.value < 0xA0);

        public static bool IsLetterOrDigit(Rune value)
        {
            UnicodeCategory c = GetUnicodeCategory(value);
            return c <= UnicodeCategory.OtherLetter || c == UnicodeCategory.DecimalDigitNumber;
        }

        public static bool IsNumber(Rune value)
        {
            UnicodeCategory c = GetUnicodeCategory(value);
            return c >= UnicodeCategory.DecimalDigitNumber && c <= UnicodeCategory.OtherNumber;
        }

        public static bool IsPunctuation(Rune value)
        {
            UnicodeCategory c = GetUnicodeCategory(value);
            return c >= UnicodeCategory.ConnectorPunctuation && c <= UnicodeCategory.OtherPunctuation;
        }

        public static bool IsSymbol(Rune value)
        {
            UnicodeCategory c = GetUnicodeCategory(value);
            return c >= UnicodeCategory.MathSymbol && c <= UnicodeCategory.OtherSymbol;
        }

        public static Rune ToUpperInvariant(Rune value) => new Rune(Unicode.ToUpper(value.value), true);
        public static Rune ToLowerInvariant(Rune value) => new Rune(Unicode.ToLower(value.value), true);

        public override string ToString()
        {
            var b = new StringBuilder(4);
            Unicode.Append(b, value);
            return b.ToString();
        }

        public bool Equals(Rune other) => value == other.value;
        public override bool Equals(object obj) => obj is Rune r && value == r.value;
        public override int GetHashCode() => value;
        public int CompareTo(Rune other) => value - other.value;

        int IComparable.CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is Rune r))
                throw new ArgumentException("Object must be of type Rune.");
            return value - r.value;
        }

        public static bool operator ==(Rune left, Rune right) => left.value == right.value;
        public static bool operator !=(Rune left, Rune right) => left.value != right.value;
        public static bool operator <(Rune left, Rune right) => left.value < right.value;
        public static bool operator >(Rune left, Rune right) => left.value > right.value;
        public static bool operator <=(Rune left, Rune right) => left.value <= right.value;
        public static bool operator >=(Rune left, Rune right) => left.value >= right.value;
        public static explicit operator Rune(char ch) => new Rune(ch);
        public static explicit operator Rune(int value) => new Rune(value);
    }

    /// <summary>The characters of a string. Bytes that are not UTF-8 give U+FFFD.</summary>
    public struct StringRuneEnumerator : IEnumerable<Rune>, IEnumerator<Rune>
    {
        private readonly string text;
        private Rune current;
        private int next;

        internal StringRuneEnumerator(string text)
        {
            this.text = text;
            current = default(Rune);
            next = 0;
        }

        public Rune Current => current;
        object IEnumerator.Current => current;
        public StringRuneEnumerator GetEnumerator() => this;
        IEnumerator<Rune> IEnumerable<Rune>.GetEnumerator() => this;
        IEnumerator IEnumerable.GetEnumerator() => this;

        public bool MoveNext()
        {
            if (next >= text.Length)
            {
                current = default(Rune);
                return false;
            }
            current = new Rune(Unicode.Decode(text, next, out int size));
            next += size;
            return true;
        }

        void IEnumerator.Reset() => next = 0;
        void IDisposable.Dispose() { }
    }
}
