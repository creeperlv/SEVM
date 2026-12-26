// The integer types, Boolean and Char. The transpiler treats their values as primitives.
using System.Globalization;
using sevmciltcore;

namespace System
{
    public struct SByte : IFormattable, IComparable, IComparable<sbyte>, IEquatable<sbyte>
    {
        public const sbyte MaxValue = 127;
        public const sbyte MinValue = -128;

        public override string ToString() => Number.Format(this < 0 ? 0 - (ulong)this : (ulong)this, this < 0);
        public string ToString(string format) => NumberFormat.Signed(this, 1, format);
        public string ToString(IFormatProvider provider) => ToString();
        public string ToString(string format, IFormatProvider provider) => ToString(format);
        public bool Equals(sbyte other) => this == other;
        public override bool Equals(object obj) => obj is sbyte other && this == other;
        public override int GetHashCode() => this;
        public int CompareTo(sbyte other) => this < other ? -1 : this > other ? 1 : 0;

        public int CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is sbyte))
                throw new ArgumentException("Object must be of type SByte.");
            return CompareTo((sbyte)obj);
        }

        public static sbyte Parse(string s)
        {
            int status = Number.ParseSigned(s, MinValue, MaxValue, out long value);
            if (status != Number.Ok)
                Number.Fail(status, s, "a signed byte");
            return (sbyte)value;
        }

        public static bool TryParse(string s, out sbyte result)
        {
            bool ok = Number.ParseSigned(s, MinValue, MaxValue, out long value) == Number.Ok;
            result = ok ? (sbyte)value : (sbyte)0;
            return ok;
        }

        public static sbyte Parse(string s, IFormatProvider provider) => Parse(s);
        public static sbyte Parse(string s, NumberStyles style, IFormatProvider provider) => Parse(s, style);

        public static sbyte Parse(string s, NumberStyles style)
        {
            int status = Number.ParseSigned(s, style, MinValue, MaxValue, out long value);
            if (status != Number.Ok)
                Number.Fail(status, s, "a signed byte");
            return (sbyte)value;
        }

        public static bool TryParse(string s, NumberStyles style, IFormatProvider provider, out sbyte result)
        {
            bool ok = Number.ParseSigned(s, style, MinValue, MaxValue, out long value) == Number.Ok;
            result = ok ? (sbyte)value : (sbyte)0;
            return ok;
        }
    }

    public struct Byte : IFormattable, IComparable, IComparable<byte>, IEquatable<byte>
    {
        public const byte MaxValue = 255;
        public const byte MinValue = 0;

        public override string ToString() => Number.Format(this, false);
        public string ToString(string format) => NumberFormat.Unsigned(this, format);
        public string ToString(IFormatProvider provider) => ToString();
        public string ToString(string format, IFormatProvider provider) => ToString(format);
        public bool Equals(byte other) => this == other;
        public override bool Equals(object obj) => obj is byte other && this == other;
        public override int GetHashCode() => this;
        public int CompareTo(byte other) => this < other ? -1 : this > other ? 1 : 0;

        public int CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is byte))
                throw new ArgumentException("Object must be of type Byte.");
            return CompareTo((byte)obj);
        }

        public static byte Parse(string s)
        {
            int status = Number.ParseUnsigned(s, MaxValue, out ulong value);
            if (status != Number.Ok)
                Number.Fail(status, s, "an unsigned byte");
            return (byte)value;
        }

        public static bool TryParse(string s, out byte result)
        {
            bool ok = Number.ParseUnsigned(s, MaxValue, out ulong value) == Number.Ok;
            result = ok ? (byte)value : (byte)0;
            return ok;
        }

        public static byte Parse(string s, IFormatProvider provider) => Parse(s);
        public static byte Parse(string s, NumberStyles style, IFormatProvider provider) => Parse(s, style);

        public static byte Parse(string s, NumberStyles style)
        {
            int status = Number.ParseUnsigned(s, style, MaxValue, out ulong value);
            if (status != Number.Ok)
                Number.Fail(status, s, "an unsigned byte");
            return (byte)value;
        }

        public static bool TryParse(string s, NumberStyles style, IFormatProvider provider, out byte result)
        {
            bool ok = Number.ParseUnsigned(s, style, MaxValue, out ulong value) == Number.Ok;
            result = ok ? (byte)value : (byte)0;
            return ok;
        }
    }

    public struct Int16 : IFormattable, IComparable, IComparable<short>, IEquatable<short>
    {
        public const short MaxValue = 32767;
        public const short MinValue = -32768;

        public override string ToString() => Number.Format(this < 0 ? 0 - (ulong)this : (ulong)this, this < 0);
        public string ToString(string format) => NumberFormat.Signed(this, 2, format);
        public string ToString(IFormatProvider provider) => ToString();
        public string ToString(string format, IFormatProvider provider) => ToString(format);
        public bool Equals(short other) => this == other;
        public override bool Equals(object obj) => obj is short other && this == other;
        public override int GetHashCode() => this;
        public int CompareTo(short other) => this < other ? -1 : this > other ? 1 : 0;

        public int CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is short))
                throw new ArgumentException("Object must be of type Int16.");
            return CompareTo((short)obj);
        }

        public static short Parse(string s)
        {
            int status = Number.ParseSigned(s, MinValue, MaxValue, out long value);
            if (status != Number.Ok)
                Number.Fail(status, s, "an Int16");
            return (short)value;
        }

        public static bool TryParse(string s, out short result)
        {
            bool ok = Number.ParseSigned(s, MinValue, MaxValue, out long value) == Number.Ok;
            result = ok ? (short)value : (short)0;
            return ok;
        }

        public static short Parse(string s, IFormatProvider provider) => Parse(s);
        public static short Parse(string s, NumberStyles style, IFormatProvider provider) => Parse(s, style);

        public static short Parse(string s, NumberStyles style)
        {
            int status = Number.ParseSigned(s, style, MinValue, MaxValue, out long value);
            if (status != Number.Ok)
                Number.Fail(status, s, "an Int16");
            return (short)value;
        }

        public static bool TryParse(string s, NumberStyles style, IFormatProvider provider, out short result)
        {
            bool ok = Number.ParseSigned(s, style, MinValue, MaxValue, out long value) == Number.Ok;
            result = ok ? (short)value : (short)0;
            return ok;
        }
    }

    public struct UInt16 : IFormattable, IComparable, IComparable<ushort>, IEquatable<ushort>
    {
        public const ushort MaxValue = 65535;
        public const ushort MinValue = 0;

        public override string ToString() => Number.Format(this, false);
        public string ToString(string format) => NumberFormat.Unsigned(this, format);
        public string ToString(IFormatProvider provider) => ToString();
        public string ToString(string format, IFormatProvider provider) => ToString(format);
        public bool Equals(ushort other) => this == other;
        public override bool Equals(object obj) => obj is ushort other && this == other;
        public override int GetHashCode() => this;
        public int CompareTo(ushort other) => this < other ? -1 : this > other ? 1 : 0;

        public int CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is ushort))
                throw new ArgumentException("Object must be of type UInt16.");
            return CompareTo((ushort)obj);
        }

        public static ushort Parse(string s)
        {
            int status = Number.ParseUnsigned(s, MaxValue, out ulong value);
            if (status != Number.Ok)
                Number.Fail(status, s, "a UInt16");
            return (ushort)value;
        }

        public static bool TryParse(string s, out ushort result)
        {
            bool ok = Number.ParseUnsigned(s, MaxValue, out ulong value) == Number.Ok;
            result = ok ? (ushort)value : (ushort)0;
            return ok;
        }

        public static ushort Parse(string s, IFormatProvider provider) => Parse(s);
        public static ushort Parse(string s, NumberStyles style, IFormatProvider provider) => Parse(s, style);

        public static ushort Parse(string s, NumberStyles style)
        {
            int status = Number.ParseUnsigned(s, style, MaxValue, out ulong value);
            if (status != Number.Ok)
                Number.Fail(status, s, "a UInt16");
            return (ushort)value;
        }

        public static bool TryParse(string s, NumberStyles style, IFormatProvider provider, out ushort result)
        {
            bool ok = Number.ParseUnsigned(s, style, MaxValue, out ulong value) == Number.Ok;
            result = ok ? (ushort)value : (ushort)0;
            return ok;
        }
    }

    public struct Int32 : IFormattable, IComparable, IComparable<int>, IEquatable<int>
    {
        public const int MaxValue = 2147483647;
        public const int MinValue = -2147483648;

        public override string ToString() => Number.Format(this < 0 ? 0 - (ulong)this : (ulong)this, this < 0);
        public string ToString(string format) => NumberFormat.Signed(this, 4, format);
        public string ToString(IFormatProvider provider) => ToString();
        public string ToString(string format, IFormatProvider provider) => ToString(format);
        public bool Equals(int other) => this == other;
        public override bool Equals(object obj) => obj is int other && this == other;
        public override int GetHashCode() => this;
        public int CompareTo(int other) => this < other ? -1 : this > other ? 1 : 0;

        public int CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is int))
                throw new ArgumentException("Object must be of type Int32.");
            return CompareTo((int)obj);
        }

        public static int Parse(string s)
        {
            int status = Number.ParseSigned(s, MinValue, MaxValue, out long value);
            if (status != Number.Ok)
                Number.Fail(status, s, "an Int32");
            return (int)value;
        }

        public static bool TryParse(string s, out int result)
        {
            bool ok = Number.ParseSigned(s, MinValue, MaxValue, out long value) == Number.Ok;
            result = ok ? (int)value : (int)0;
            return ok;
        }

        public static int Parse(string s, IFormatProvider provider) => Parse(s);
        public static int Parse(string s, NumberStyles style, IFormatProvider provider) => Parse(s, style);

        public static int Parse(string s, NumberStyles style)
        {
            int status = Number.ParseSigned(s, style, MinValue, MaxValue, out long value);
            if (status != Number.Ok)
                Number.Fail(status, s, "an Int32");
            return (int)value;
        }

        public static bool TryParse(string s, NumberStyles style, IFormatProvider provider, out int result)
        {
            bool ok = Number.ParseSigned(s, style, MinValue, MaxValue, out long value) == Number.Ok;
            result = ok ? (int)value : (int)0;
            return ok;
        }
    }

    public struct UInt32 : IFormattable, IComparable, IComparable<uint>, IEquatable<uint>
    {
        public const uint MaxValue = 4294967295;
        public const uint MinValue = 0;

        public override string ToString() => Number.Format(this, false);
        public string ToString(string format) => NumberFormat.Unsigned(this, format);
        public string ToString(IFormatProvider provider) => ToString();
        public string ToString(string format, IFormatProvider provider) => ToString(format);
        public bool Equals(uint other) => this == other;
        public override bool Equals(object obj) => obj is uint other && this == other;
        public override int GetHashCode() => (int)this;
        public int CompareTo(uint other) => this < other ? -1 : this > other ? 1 : 0;

        public int CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is uint))
                throw new ArgumentException("Object must be of type UInt32.");
            return CompareTo((uint)obj);
        }

        public static uint Parse(string s)
        {
            int status = Number.ParseUnsigned(s, MaxValue, out ulong value);
            if (status != Number.Ok)
                Number.Fail(status, s, "a UInt32");
            return (uint)value;
        }

        public static bool TryParse(string s, out uint result)
        {
            bool ok = Number.ParseUnsigned(s, MaxValue, out ulong value) == Number.Ok;
            result = ok ? (uint)value : (uint)0;
            return ok;
        }

        public static uint Parse(string s, IFormatProvider provider) => Parse(s);
        public static uint Parse(string s, NumberStyles style, IFormatProvider provider) => Parse(s, style);

        public static uint Parse(string s, NumberStyles style)
        {
            int status = Number.ParseUnsigned(s, style, MaxValue, out ulong value);
            if (status != Number.Ok)
                Number.Fail(status, s, "a UInt32");
            return (uint)value;
        }

        public static bool TryParse(string s, NumberStyles style, IFormatProvider provider, out uint result)
        {
            bool ok = Number.ParseUnsigned(s, style, MaxValue, out ulong value) == Number.Ok;
            result = ok ? (uint)value : (uint)0;
            return ok;
        }
    }

    public struct Int64 : IFormattable, IComparable, IComparable<long>, IEquatable<long>
    {
        public const long MaxValue = 9223372036854775807;
        public const long MinValue = -9223372036854775808;

        public override string ToString() => Number.Format(this < 0 ? 0 - (ulong)this : (ulong)this, this < 0);
        public string ToString(string format) => NumberFormat.Signed(this, 8, format);
        public string ToString(IFormatProvider provider) => ToString();
        public string ToString(string format, IFormatProvider provider) => ToString(format);
        public bool Equals(long other) => this == other;
        public override bool Equals(object obj) => obj is long other && this == other;
        public override int GetHashCode() => (int)this ^ (int)(this >> 32);
        public int CompareTo(long other) => this < other ? -1 : this > other ? 1 : 0;

        public int CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is long))
                throw new ArgumentException("Object must be of type Int64.");
            return CompareTo((long)obj);
        }

        public static long Parse(string s)
        {
            int status = Number.ParseSigned(s, MinValue, MaxValue, out long value);
            if (status != Number.Ok)
                Number.Fail(status, s, "an Int64");
            return (long)value;
        }

        public static bool TryParse(string s, out long result)
        {
            bool ok = Number.ParseSigned(s, MinValue, MaxValue, out long value) == Number.Ok;
            result = ok ? (long)value : (long)0;
            return ok;
        }

        public static long Parse(string s, IFormatProvider provider) => Parse(s);
        public static long Parse(string s, NumberStyles style, IFormatProvider provider) => Parse(s, style);

        public static long Parse(string s, NumberStyles style)
        {
            int status = Number.ParseSigned(s, style, MinValue, MaxValue, out long value);
            if (status != Number.Ok)
                Number.Fail(status, s, "an Int64");
            return value;
        }

        public static bool TryParse(string s, NumberStyles style, IFormatProvider provider, out long result)
        {
            bool ok = Number.ParseSigned(s, style, MinValue, MaxValue, out long value) == Number.Ok;
            result = ok ? value : (long)0;
            return ok;
        }
    }

    public struct UInt64 : IFormattable, IComparable, IComparable<ulong>, IEquatable<ulong>
    {
        public const ulong MaxValue = 18446744073709551615;
        public const ulong MinValue = 0;

        public override string ToString() => Number.Format(this, false);
        public string ToString(string format) => NumberFormat.Unsigned(this, format);
        public string ToString(IFormatProvider provider) => ToString();
        public string ToString(string format, IFormatProvider provider) => ToString(format);
        public bool Equals(ulong other) => this == other;
        public override bool Equals(object obj) => obj is ulong other && this == other;
        public override int GetHashCode() => (int)this ^ (int)(this >> 32);
        public int CompareTo(ulong other) => this < other ? -1 : this > other ? 1 : 0;

        public int CompareTo(object obj)
        {
            if (obj == null)
                return 1;
            if (!(obj is ulong))
                throw new ArgumentException("Object must be of type UInt64.");
            return CompareTo((ulong)obj);
        }

        public static ulong Parse(string s)
        {
            int status = Number.ParseUnsigned(s, MaxValue, out ulong value);
            if (status != Number.Ok)
                Number.Fail(status, s, "a UInt64");
            return (ulong)value;
        }

        public static bool TryParse(string s, out ulong result)
        {
            bool ok = Number.ParseUnsigned(s, MaxValue, out ulong value) == Number.Ok;
            result = ok ? (ulong)value : (ulong)0;
            return ok;
        }

        public static ulong Parse(string s, IFormatProvider provider) => Parse(s);
        public static ulong Parse(string s, NumberStyles style, IFormatProvider provider) => Parse(s, style);

        public static ulong Parse(string s, NumberStyles style)
        {
            int status = Number.ParseUnsigned(s, style, MaxValue, out ulong value);
            if (status != Number.Ok)
                Number.Fail(status, s, "a UInt64");
            return value;
        }

        public static bool TryParse(string s, NumberStyles style, IFormatProvider provider, out ulong result)
        {
            bool ok = Number.ParseUnsigned(s, style, MaxValue, out ulong value) == Number.Ok;
            result = ok ? value : (ulong)0;
            return ok;
        }
    }

    public struct Boolean : IComparable, IComparable<bool>, IEquatable<bool>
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
                throw new ArgumentException("Object must be of type Boolean.");
            return CompareTo((bool)obj);
        }

        public static bool Parse(string s)
        {
            if (s == null)
                SevmRuntime.ArgumentNull("value");
            if (!TryParse(s, out bool result))
                throw new FormatException("String '" + s + "' was not recognized as a valid Boolean.");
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
    public struct Char : IComparable, IComparable<char>, IEquatable<char>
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
                throw new ArgumentException("Object must be of type Char.");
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

    public struct Single : IFormattable, IComparable, IComparable<float>, IEquatable<float>
    {
        public override string ToString() => NumberFormat.Real(this, true, null);
        public string ToString(string format) => NumberFormat.Real(this, true, format);
        public string ToString(IFormatProvider provider) => ToString();
        public string ToString(string format, IFormatProvider provider) => ToString(format);

        public static float Parse(string s) => Parse(s, NumberStyles.Float | NumberStyles.AllowThousands);
        public static float Parse(string s, IFormatProvider provider) => Parse(s);
        public static float Parse(string s, NumberStyles style, IFormatProvider provider) => Parse(s, style);

        public static float Parse(string s, NumberStyles style)
        {
            int status = TryParse(s, style, out float value);
            if (status != Number.Ok)
                Number.Fail(status, s, null);
            return value;
        }

        public static bool TryParse(string s, out float result) => TryParse(s, NumberStyles.Float | NumberStyles.AllowThousands, out result) == Number.Ok;
        public static bool TryParse(string s, NumberStyles style, IFormatProvider provider, out float result) => TryParse(s, style, out result) == Number.Ok;

        private static int TryParse(string s, NumberStyles style, out float result)
        {
            int status = Number.ParseReal(s, style, out Sevm.Numbers.Digits number, out bool negative, out double special);
            if (status != Number.Ok)
                result = 0;
            else if (number == null)
                result = (float)special;
            else
            {
                result = number.NearestSingle(number.Point);
                if (negative)
                    result = -result;
            }
            return status;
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
                throw new ArgumentException("Object must be of type Single.");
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

    public struct Double : IFormattable, IComparable, IComparable<double>, IEquatable<double>
    {
        public override string ToString() => NumberFormat.Real(this, false, null);
        public string ToString(string format) => NumberFormat.Real(this, false, format);
        public string ToString(IFormatProvider provider) => ToString();
        public string ToString(string format, IFormatProvider provider) => ToString(format);

        public static double Parse(string s) => Parse(s, NumberStyles.Float | NumberStyles.AllowThousands);
        public static double Parse(string s, IFormatProvider provider) => Parse(s);
        public static double Parse(string s, NumberStyles style, IFormatProvider provider) => Parse(s, style);

        public static double Parse(string s, NumberStyles style)
        {
            int status = TryParse(s, style, out double value);
            if (status != Number.Ok)
                Number.Fail(status, s, null);
            return value;
        }

        public static bool TryParse(string s, out double result) => TryParse(s, NumberStyles.Float | NumberStyles.AllowThousands, out result) == Number.Ok;
        public static bool TryParse(string s, NumberStyles style, IFormatProvider provider, out double result) => TryParse(s, style, out result) == Number.Ok;

        private static int TryParse(string s, NumberStyles style, out double result)
        {
            int status = Number.ParseReal(s, style, out Sevm.Numbers.Digits number, out bool negative, out double special);
            if (status != Number.Ok)
                result = 0;
            else if (number == null)
                result = (double)special;
            else
            {
                result = number.Nearest(number.Point);
                if (negative)
                    result = -result;
            }
            return status;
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
                throw new ArgumentException("Object must be of type Double.");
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

        /* The styles are those of .NET, except for currencies. */
        private static int Parse(string s, NumberStyles style, bool sign, out ulong value, out bool negative)
        {
            value = 0;
            negative = false;
            if (s == null)
                return Null;
            if ((style & (NumberStyles.AllowExponent | NumberStyles.AllowDecimalPoint)) != 0)
            {
                int status = ParseReal(s, style, out Sevm.Numbers.Digits number, out negative, out _);
                if (status != Ok || number == null)
                    return Format_;
                number.DropZeros();
                if (number.Count > number.Point)
                    return Overflow; /* a fraction */
                for (int k = 0; k < number.Point && number.Count != 0; k++)
                {
                    ulong next = k < number.Count ? number.Items[k] : 0u;
                    if (value > (UInt64.MaxValue - next) / 10)
                        return Overflow;
                    value = value * 10 + next;
                }
                return negative && !sign && value != 0 ? Overflow : Ok;
            }
            int i = 0, end = s.Length;
            Trim(s, style, ref i, ref end);
            Sign(s, style, ref i, ref end, ref negative);
            if (i == end)
                return Format_;
            bool overflow = false, hex = (style & NumberStyles.AllowHexSpecifier) != 0;
            uint radix = hex ? 16u : 10u;
            for (int first = i; i < end; i++)
            {
                char c = s[i];
                if (c == ',' && i != first && (style & NumberStyles.AllowThousands) != 0)
                    continue;
                uint digit = Char.IsDigit(c) ? (uint)(c - '0') : hex && (c | 32) >= 'a' && (c | 32) <= 'f' ? (uint)((c | 32) - 'a' + 10) : 99u;
                if (digit == 99)
                    return Format_;
                if (value > (UInt64.MaxValue - digit) / radix)
                    overflow = true;
                value = value * radix + digit;
            }
            return overflow || (negative && !sign && value != 0) ? Overflow : Ok;
        }

        private static void Trim(string s, NumberStyles style, ref int i, ref int end)
        {
            if ((style & NumberStyles.AllowLeadingWhite) != 0)
                while (i < end && Char.IsWhiteSpace(s[i]))
                    i++;
            if ((style & NumberStyles.AllowTrailingWhite) != 0)
                while (end > i && Char.IsWhiteSpace(s[end - 1]))
                    end--;
        }

        private static void Sign(string s, NumberStyles style, ref int i, ref int end, ref bool negative)
        {
            if (i == end)
                return;
            char last = s[end - 1];
            if ((style & NumberStyles.AllowLeadingSign) != 0 && (s[i] == '-' || s[i] == '+'))
                negative = s[i++] == '-';
            else if ((style & NumberStyles.AllowTrailingSign) != 0 && (last == '-' || last == '+'))
            {
                negative = last == '-';
                end--;
            }
            else if ((style & NumberStyles.AllowParentheses) != 0 && s[i] == '(' && last == ')')
            {
                negative = true;
                i++;
                end--;
            }
        }

        private static bool Is(string s, int i, int end, string lower)
        {
            if (end - i != lower.Length)
                return false;
            for (int k = 0; k < lower.Length; k++)
                if (Char.ToLowerInvariant(s[i + k]) != lower[k])
                    return false;
            return true;
        }

        /// <summary>number is null for NaN and infinity. They are in special.</summary>
        internal static int ParseReal(string s, NumberStyles style, out Sevm.Numbers.Digits number, out bool negative, out double special)
        {
            number = null;
            negative = false;
            special = 0;
            if (s == null)
                return Null;
            int i = 0, end = s.Length;
            Trim(s, style, ref i, ref end);
            Sign(s, style, ref i, ref end, ref negative);
            if (Is(s, i, end, "nan"))
                special = Double.NaN;
            else if (Is(s, i, end, "infinity"))
                special = negative ? Double.NegativeInfinity : Double.PositiveInfinity;
            else
                return Decimal(s, i, end, style, out number);
            return Ok;
        }

        private static int Decimal(string s, int i, int end, NumberStyles style, out Sevm.Numbers.Digits number)
        {
            number = new Sevm.Numbers.Digits();
            bool any = false, dot = false;
            int point = 0;
            for (; i < end; i++)
            {
                char c = s[i];
                if (c == '.' && !dot && (style & NumberStyles.AllowDecimalPoint) != 0)
                    dot = true;
                else if (c == ',' && any && !dot && (style & NumberStyles.AllowThousands) != 0)
                    continue;
                else if (Char.IsDigit(c))
                {
                    any = true;
                    number.Add((uint)(c - '0'));
                    if (dot ? number.Count == 0 : number.Count != 0)
                        point += dot ? -1 : 1;
                }
                else
                    break;
            }
            if (!any)
                return Format_;
            if (i < end && (s[i] | 32) == 'e' && (style & NumberStyles.AllowExponent) != 0)
            {
                int k = i + 1, e = 0;
                bool down = k < end && s[k] == '-';
                if (k < end && (s[k] == '-' || s[k] == '+'))
                    k++;
                if (k < end && Char.IsDigit(s[k]))
                {
                    for (; k < end && Char.IsDigit(s[k]); k++)
                        e = Math.Min(e * 10 + s[k] - '0', 100000000);
                    point += down ? -e : e;
                    i = k;
                }
            }
            number.Point = point;
            return i == end ? Ok : Format_;
        }

        /// <summary>For Parse. The status is not Ok.</summary>
        public static void Fail(int status, string s, string type)
        {
            if (status == Null)
                SevmRuntime.ArgumentNull("s");
            if (status == Overflow)
                throw new OverflowException("Value was either too large or too small for " + type + ".");
            throw new FormatException("The input string '" + s + "' was not in a correct format.");
        }

        public static int ParseUnsigned(string s, ulong max, out ulong value) => ParseUnsigned(s, NumberStyles.Integer, max, out value);

        public static int ParseUnsigned(string s, NumberStyles style, ulong max, out ulong value)
        {
            int result = Parse(s, style, false, out value, out _);
            return result == Ok && value > max ? Overflow : result;
        }

        public static int ParseSigned(string s, long min, long max, out long value) => ParseSigned(s, NumberStyles.Integer, min, max, out value);

        public static int ParseSigned(string s, NumberStyles style, long min, long max, out long value)
        {
            int result = Parse(s, style, true, out ulong digits, out bool negative);
            if ((style & NumberStyles.AllowHexSpecifier) != 0)
            {
                /* The digits are the bits of the number: FF is -1 for an sbyte. */
                ulong all = ((ulong)max << 1) + 1;
                value = (long)digits;
                if (digits > (ulong)max)
                    value |= (long)~all;
                return result == Ok && digits > all ? Overflow : result;
            }
            value = negative ? (long)(0 - digits) : (long)digits;
            return result == Ok && digits > (negative ? 0 - (ulong)min : (ulong)max) ? Overflow : result;
        }
    }
}
