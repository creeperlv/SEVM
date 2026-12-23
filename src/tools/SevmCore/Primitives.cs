// The integer types, Boolean and Char. The transpiler treats their values as primitives.
using sevmciltcore;

namespace System
{
    public struct SByte : IComparable
    {
        public const sbyte MaxValue = 127;
        public const sbyte MinValue = -128;

        public override string ToString() => Number.Format(this < 0 ? 0 - (ulong)this : (ulong)this, this < 0);
        public bool Equals(sbyte other) => this == other;
        public override bool Equals(object obj) => obj is sbyte other && this == other;
        public override int GetHashCode() => this;
        public int CompareTo(sbyte other) => this < other ? -1 : this > other ? 1 : 0;

        public int CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is sbyte))
                SevmRuntime.FailFast("System.ArgumentException: Object must be of type SByte.");
            return CompareTo((sbyte)obj);
        }

        public static sbyte Parse(string s)
        {
            switch (Number.ParseSigned(s, MinValue, MaxValue, out long value))
            {
                case Number.Ok: break;
                case Number.Null: SevmRuntime.FailFast("System.ArgumentNullException: Value cannot be null."); break;
                case Number.Overflow: SevmRuntime.FailFast("System.OverflowException: Value was either too large or too small for a SByte."); break;
                default: SevmRuntime.FailFast("System.FormatException: The input string was not in a correct format."); break;
            }
            return (sbyte)value;
        }

        public static bool TryParse(string s, out sbyte result)
        {
            bool ok = Number.ParseSigned(s, MinValue, MaxValue, out long value) == Number.Ok;
            result = ok ? (sbyte)value : (sbyte)0;
            return ok;
        }
    }

    public struct Byte : IComparable
    {
        public const byte MaxValue = 255;
        public const byte MinValue = 0;

        public override string ToString() => Number.Format(this, false);
        public bool Equals(byte other) => this == other;
        public override bool Equals(object obj) => obj is byte other && this == other;
        public override int GetHashCode() => this;
        public int CompareTo(byte other) => this < other ? -1 : this > other ? 1 : 0;

        public int CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is byte))
                SevmRuntime.FailFast("System.ArgumentException: Object must be of type Byte.");
            return CompareTo((byte)obj);
        }

        public static byte Parse(string s)
        {
            switch (Number.ParseUnsigned(s, MaxValue, out ulong value))
            {
                case Number.Ok: break;
                case Number.Null: SevmRuntime.FailFast("System.ArgumentNullException: Value cannot be null."); break;
                case Number.Overflow: SevmRuntime.FailFast("System.OverflowException: Value was either too large or too small for a Byte."); break;
                default: SevmRuntime.FailFast("System.FormatException: The input string was not in a correct format."); break;
            }
            return (byte)value;
        }

        public static bool TryParse(string s, out byte result)
        {
            bool ok = Number.ParseUnsigned(s, MaxValue, out ulong value) == Number.Ok;
            result = ok ? (byte)value : (byte)0;
            return ok;
        }
    }

    public struct Int16 : IComparable
    {
        public const short MaxValue = 32767;
        public const short MinValue = -32768;

        public override string ToString() => Number.Format(this < 0 ? 0 - (ulong)this : (ulong)this, this < 0);
        public bool Equals(short other) => this == other;
        public override bool Equals(object obj) => obj is short other && this == other;
        public override int GetHashCode() => this;
        public int CompareTo(short other) => this < other ? -1 : this > other ? 1 : 0;

        public int CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is short))
                SevmRuntime.FailFast("System.ArgumentException: Object must be of type Int16.");
            return CompareTo((short)obj);
        }

        public static short Parse(string s)
        {
            switch (Number.ParseSigned(s, MinValue, MaxValue, out long value))
            {
                case Number.Ok: break;
                case Number.Null: SevmRuntime.FailFast("System.ArgumentNullException: Value cannot be null."); break;
                case Number.Overflow: SevmRuntime.FailFast("System.OverflowException: Value was either too large or too small for an Int16."); break;
                default: SevmRuntime.FailFast("System.FormatException: The input string was not in a correct format."); break;
            }
            return (short)value;
        }

        public static bool TryParse(string s, out short result)
        {
            bool ok = Number.ParseSigned(s, MinValue, MaxValue, out long value) == Number.Ok;
            result = ok ? (short)value : (short)0;
            return ok;
        }
    }

    public struct UInt16 : IComparable
    {
        public const ushort MaxValue = 65535;
        public const ushort MinValue = 0;

        public override string ToString() => Number.Format(this, false);
        public bool Equals(ushort other) => this == other;
        public override bool Equals(object obj) => obj is ushort other && this == other;
        public override int GetHashCode() => this;
        public int CompareTo(ushort other) => this < other ? -1 : this > other ? 1 : 0;

        public int CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is ushort))
                SevmRuntime.FailFast("System.ArgumentException: Object must be of type UInt16.");
            return CompareTo((ushort)obj);
        }

        public static ushort Parse(string s)
        {
            switch (Number.ParseUnsigned(s, MaxValue, out ulong value))
            {
                case Number.Ok: break;
                case Number.Null: SevmRuntime.FailFast("System.ArgumentNullException: Value cannot be null."); break;
                case Number.Overflow: SevmRuntime.FailFast("System.OverflowException: Value was either too large or too small for a UInt16."); break;
                default: SevmRuntime.FailFast("System.FormatException: The input string was not in a correct format."); break;
            }
            return (ushort)value;
        }

        public static bool TryParse(string s, out ushort result)
        {
            bool ok = Number.ParseUnsigned(s, MaxValue, out ulong value) == Number.Ok;
            result = ok ? (ushort)value : (ushort)0;
            return ok;
        }
    }

    public struct Int32 : IComparable
    {
        public const int MaxValue = 2147483647;
        public const int MinValue = -2147483648;

        public override string ToString() => Number.Format(this < 0 ? 0 - (ulong)this : (ulong)this, this < 0);
        public bool Equals(int other) => this == other;
        public override bool Equals(object obj) => obj is int other && this == other;
        public override int GetHashCode() => this;
        public int CompareTo(int other) => this < other ? -1 : this > other ? 1 : 0;

        public int CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is int))
                SevmRuntime.FailFast("System.ArgumentException: Object must be of type Int32.");
            return CompareTo((int)obj);
        }

        public static int Parse(string s)
        {
            switch (Number.ParseSigned(s, MinValue, MaxValue, out long value))
            {
                case Number.Ok: break;
                case Number.Null: SevmRuntime.FailFast("System.ArgumentNullException: Value cannot be null."); break;
                case Number.Overflow: SevmRuntime.FailFast("System.OverflowException: Value was either too large or too small for an Int32."); break;
                default: SevmRuntime.FailFast("System.FormatException: The input string was not in a correct format."); break;
            }
            return (int)value;
        }

        public static bool TryParse(string s, out int result)
        {
            bool ok = Number.ParseSigned(s, MinValue, MaxValue, out long value) == Number.Ok;
            result = ok ? (int)value : (int)0;
            return ok;
        }
    }

    public struct UInt32 : IComparable
    {
        public const uint MaxValue = 4294967295;
        public const uint MinValue = 0;

        public override string ToString() => Number.Format(this, false);
        public bool Equals(uint other) => this == other;
        public override bool Equals(object obj) => obj is uint other && this == other;
        public override int GetHashCode() => (int)this;
        public int CompareTo(uint other) => this < other ? -1 : this > other ? 1 : 0;

        public int CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is uint))
                SevmRuntime.FailFast("System.ArgumentException: Object must be of type UInt32.");
            return CompareTo((uint)obj);
        }

        public static uint Parse(string s)
        {
            switch (Number.ParseUnsigned(s, MaxValue, out ulong value))
            {
                case Number.Ok: break;
                case Number.Null: SevmRuntime.FailFast("System.ArgumentNullException: Value cannot be null."); break;
                case Number.Overflow: SevmRuntime.FailFast("System.OverflowException: Value was either too large or too small for a UInt32."); break;
                default: SevmRuntime.FailFast("System.FormatException: The input string was not in a correct format."); break;
            }
            return (uint)value;
        }

        public static bool TryParse(string s, out uint result)
        {
            bool ok = Number.ParseUnsigned(s, MaxValue, out ulong value) == Number.Ok;
            result = ok ? (uint)value : (uint)0;
            return ok;
        }
    }

    public struct Int64 : IComparable
    {
        public const long MaxValue = 9223372036854775807;
        public const long MinValue = -9223372036854775808;

        public override string ToString() => Number.Format(this < 0 ? 0 - (ulong)this : (ulong)this, this < 0);
        public bool Equals(long other) => this == other;
        public override bool Equals(object obj) => obj is long other && this == other;
        public override int GetHashCode() => (int)this ^ (int)(this >> 32);
        public int CompareTo(long other) => this < other ? -1 : this > other ? 1 : 0;

        public int CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is long))
                SevmRuntime.FailFast("System.ArgumentException: Object must be of type Int64.");
            return CompareTo((long)obj);
        }

        public static long Parse(string s)
        {
            switch (Number.ParseSigned(s, MinValue, MaxValue, out long value))
            {
                case Number.Ok: break;
                case Number.Null: SevmRuntime.FailFast("System.ArgumentNullException: Value cannot be null."); break;
                case Number.Overflow: SevmRuntime.FailFast("System.OverflowException: Value was either too large or too small for an Int64."); break;
                default: SevmRuntime.FailFast("System.FormatException: The input string was not in a correct format."); break;
            }
            return (long)value;
        }

        public static bool TryParse(string s, out long result)
        {
            bool ok = Number.ParseSigned(s, MinValue, MaxValue, out long value) == Number.Ok;
            result = ok ? (long)value : (long)0;
            return ok;
        }
    }

    public struct UInt64 : IComparable
    {
        public const ulong MaxValue = 18446744073709551615;
        public const ulong MinValue = 0;

        public override string ToString() => Number.Format(this, false);
        public bool Equals(ulong other) => this == other;
        public override bool Equals(object obj) => obj is ulong other && this == other;
        public override int GetHashCode() => (int)this ^ (int)(this >> 32);
        public int CompareTo(ulong other) => this < other ? -1 : this > other ? 1 : 0;

        public int CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is ulong))
                SevmRuntime.FailFast("System.ArgumentException: Object must be of type UInt64.");
            return CompareTo((ulong)obj);
        }

        public static ulong Parse(string s)
        {
            switch (Number.ParseUnsigned(s, MaxValue, out ulong value))
            {
                case Number.Ok: break;
                case Number.Null: SevmRuntime.FailFast("System.ArgumentNullException: Value cannot be null."); break;
                case Number.Overflow: SevmRuntime.FailFast("System.OverflowException: Value was either too large or too small for a UInt64."); break;
                default: SevmRuntime.FailFast("System.FormatException: The input string was not in a correct format."); break;
            }
            return (ulong)value;
        }

        public static bool TryParse(string s, out ulong result)
        {
            bool ok = Number.ParseUnsigned(s, MaxValue, out ulong value) == Number.Ok;
            result = ok ? (ulong)value : (ulong)0;
            return ok;
        }
    }

    public struct Boolean : IComparable
    {
        public static readonly string TrueString = "True";
        public static readonly string FalseString = "False";

        public override string ToString() => this ? "True" : "False";
        public bool Equals(bool other) => this == other;
        public override bool Equals(object obj) => obj is bool other && this == other;
        public override int GetHashCode() => this ? 1 : 0;
        public int CompareTo(bool other) => this == other ? 0 : this ? 1 : -1;

        public int CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is bool))
                SevmRuntime.FailFast("System.ArgumentException: Object must be of type Boolean.");
            return CompareTo((bool)obj);
        }

        public static bool Parse(string s)
        {
            if (s == null)
                SevmRuntime.FailFast("System.ArgumentNullException: Value cannot be null.");
            if (!TryParse(s, out bool result))
                SevmRuntime.FailFast("System.FormatException: String was not recognized as a valid Boolean.");
            return result;
        }

        public static bool TryParse(string s, out bool result)
        {
            result = Matches(s, "true");
            return result || Matches(s, "false");
        }

        private static bool Matches(string s, string lower)
        {
            if (s == null)
                return false;
            int from = 0, to = s.Length;
            while (from < to && Char.IsWhiteSpace(s[from]))
                from++;
            while (to > from && Char.IsWhiteSpace(s[to - 1]))
                to--;
            if (to - from != lower.Length)
                return false;
            for (int i = 0; i < lower.Length; i++)
                if (Char.ToLowerInvariant(s[from + i]) != lower[i])
                    return false;
            return true;
        }
    }

    /// <summary>A UTF-16 code unit. Characters of a string are bytes, see String.</summary>
    public struct Char : IComparable
    {
        public const char MaxValue = '\uFFFF';
        public const char MinValue = '\0';

        /// <summary>The UTF-8 text of this character.</summary>
        public override string ToString() => String.Create(this, 1);
        public static string ToString(char c) => String.Create(c, 1);
        public bool Equals(char other) => this == other;
        public override bool Equals(object obj) => obj is char other && this == other;
        public override int GetHashCode() => this | this << 16;
        public int CompareTo(char other) => this - other;

        public int CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is char))
                SevmRuntime.FailFast("System.ArgumentException: Object must be of type Char.");
            return CompareTo((char)obj);
        }

        /* Classification knows ASCII only. */
        public static bool IsDigit(char c) => c >= '0' && c <= '9';
        public static bool IsUpper(char c) => c >= 'A' && c <= 'Z';
        public static bool IsLower(char c) => c >= 'a' && c <= 'z';
        public static bool IsLetter(char c) => IsUpper(c) || IsLower(c);
        public static bool IsLetterOrDigit(char c) => IsLetter(c) || IsDigit(c);
        public static bool IsWhiteSpace(char c) => c == ' ' || (c >= '\t' && c <= '\r');
        public static char ToUpperInvariant(char c) => IsLower(c) ? (char)(c - 32) : c;
        public static char ToLowerInvariant(char c) => IsUpper(c) ? (char)(c + 32) : c;
        public static char ToUpper(char c) => ToUpperInvariant(c);
        public static char ToLower(char c) => ToLowerInvariant(c);
    }

    public struct Single : IComparable
    {
        public override string ToString()
        {
            /* STUB(S-005): Formatting floating-point numbers is implemented in BCL-16 */
            SevmRuntime.FailFast("System.NotImplementedException: Formatting floating-point numbers is not implemented (S-005)");
            return null;
        }

        /// <summary>NaN equals NaN here, unlike with ==.</summary>
        public bool Equals(float other) => this == other || (IsNaN(this) && IsNaN(other));
        public override bool Equals(object obj) => obj is float other && Equals(other);

        public override int GetHashCode()
        {
            if (this == 0 || IsNaN(this))
                return IsNaN(this) ? 1 : 0; /* one hash for 0 and -0, and for every NaN */
            return MathOps.BitsOf(this).GetHashCode();
        }

        /// <summary>NaN comes before all numbers.</summary>
        public int CompareTo(float other) => this < other ? -1 : this > other ? 1 : this == other ? 0 : IsNaN(this) ? (IsNaN(other) ? 0 : -1) : 1;

        public int CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is float))
                SevmRuntime.FailFast("System.ArgumentException: Object must be of type Single.");
            return CompareTo((float)obj);
        }

        public const float MaxValue = 3.40282346638528859e+38f;
        public const float MinValue = -3.40282346638528859e+38f;
        public const float Epsilon = 1.4e-45f;
        public const float NaN = 0.0f / 0.0f;
        public const float PositiveInfinity = 1.0f / 0.0f;
        public const float NegativeInfinity = -1.0f / 0.0f;
#pragma warning disable CS1718 // NaN is the one value that differs from itself
        public static bool IsNaN(float f) => f != f;
#pragma warning restore CS1718
        public static bool IsInfinity(float f) => f == PositiveInfinity || f == NegativeInfinity;
    }

    public struct Double : IComparable
    {
        public override string ToString()
        {
            /* STUB(S-005): Formatting floating-point numbers is implemented in BCL-16 */
            SevmRuntime.FailFast("System.NotImplementedException: Formatting floating-point numbers is not implemented (S-005)");
            return null;
        }

        /// <summary>NaN equals NaN here, unlike with ==.</summary>
        public bool Equals(double other) => this == other || (IsNaN(this) && IsNaN(other));
        public override bool Equals(object obj) => obj is double other && Equals(other);

        public override int GetHashCode()
        {
            if (this == 0 || IsNaN(this))
                return IsNaN(this) ? 1 : 0; /* one hash for 0 and -0, and for every NaN */
            return MathOps.BitsOf(this).GetHashCode();
        }

        /// <summary>NaN comes before all numbers.</summary>
        public int CompareTo(double other) => this < other ? -1 : this > other ? 1 : this == other ? 0 : IsNaN(this) ? (IsNaN(other) ? 0 : -1) : 1;

        public int CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is double))
                SevmRuntime.FailFast("System.ArgumentException: Object must be of type Double.");
            return CompareTo((double)obj);
        }

        public const double MaxValue = 1.7976931348623157E+308;
        public const double MinValue = -1.7976931348623157E+308;
        public const double Epsilon = 4.9406564584124654E-324;
        public const double NaN = 0.0 / 0.0;
        public const double PositiveInfinity = 1.0 / 0.0;
        public const double NegativeInfinity = -1.0 / 0.0;
#pragma warning disable CS1718 // NaN is the one value that differs from itself
        public static bool IsNaN(double d) => d != d;
#pragma warning restore CS1718
        public static bool IsInfinity(double d) => d == PositiveInfinity || d == NegativeInfinity;
    }

    internal static class Number
    {
        public const int Ok = 0, Null = 1, Format_ = 2, Overflow = 3;

        public static string Format(ulong value, bool negative)
        {
            int length = negative ? 2 : 1;
            for (ulong rest = value; rest >= 10; rest /= 10)
                length++;
            MemPtr s = String.Allocate(length), at = s + 4 + length;
            do
            {
                at = at - 1;
                Memory.Store(at, (byte)('0' + (int)(value % 10)));
                value /= 10;
            } while (value != 0);
            if (negative)
                Memory.Store(s + 4, (byte)'-');
            return Memory.AsString(s);
        }

        private static int Parse(string s, bool sign, out ulong value, out bool negative)
        {
            value = 0;
            negative = false;
            if (s == null)
                return Null;
            int i = 0, end = s.Length;
            while (i < end && Char.IsWhiteSpace(s[i]))
                i++;
            while (end > i && Char.IsWhiteSpace(s[end - 1]))
                end--;
            if (i < end && (s[i] == '-' || s[i] == '+'))
                negative = s[i++] == '-';
            if (i == end)
                return Format_;
            bool overflow = false;
            for (; i < end; i++)
            {
                if (!Char.IsDigit(s[i]))
                    return Format_;
                ulong digit = (ulong)(s[i] - '0');
                if (value > (UInt64.MaxValue - digit) / 10)
                    overflow = true;
                value = value * 10 + digit;
            }
            return overflow || (negative && !sign && value != 0) ? Overflow : Ok;
        }

        public static int ParseUnsigned(string s, ulong max, out ulong value)
        {
            int result = Parse(s, false, out value, out _);
            return result == Ok && value > max ? Overflow : result;
        }

        public static int ParseSigned(string s, long min, long max, out long value)
        {
            int result = Parse(s, true, out ulong digits, out bool negative);
            value = negative ? (long)(0 - digits) : (long)digits;
            return result == Ok && digits > (negative ? 0 - (ulong)min : (ulong)max) ? Overflow : result;
        }
    }
}
