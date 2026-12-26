using System.Text;
using Sevm.Numbers;
using sevmciltcore;

namespace System
{
    /// <summary>A culture. It has no effect, because all text is that of the invariant culture.</summary>
    public interface IFormatProvider { }

    public interface IFormattable
    {
        string ToString(string format, IFormatProvider formatProvider);
    }

    /// <summary>The text of numbers with a format, as in the invariant culture.</summary>
    internal static class NumberFormat
    {
        /* The number, and how its digits are found. */
        private struct Source
        {
            internal bool Negative, IsReal, IsSingle;
            internal ulong Integer;
            internal double Real; /* not negative */
            internal Digits Digits;

            internal bool IsZero => IsReal ? Real == 0 : Integer == 0;

            /* 0: all that are necessary */
            internal void Precise(int count)
            {
                if (!IsReal)
                {
                    Digits.Set(Integer, 0);
                    if (count > 0)
                        Digits.Round(count);
                }
                else if (Real == 0)
                    Digits.Clear();
                else if (count > 0)
                    Digits.Precise(Real, count, true);
                else if (IsSingle)
                    Digits.Shortest((float)Real);
                else
                    Digits.Shortest(Real);
            }

            internal void Rounded(int decimals)
            {
                if (IsReal)
                    Digits.Rounded(Real, decimals, true);
                else
                    Digits.Set(Integer, 0);
            }
        }

        private static FormatException Invalid() => new FormatException("Format specifier was invalid.");

        internal static string Real(double value, bool isSingle, string format)
        {
            if (value - value != 0)
                return value > 0 ? "Infinity" : value < 0 ? "-Infinity" : "NaN";
            ulong bits = MathOps.BitsOf(value);
            var s = new Source { IsReal = true, IsSingle = isSingle, Negative = bits >> 63 != 0, Real = MathOps.Abs(value), Digits = new Digits() };
            return Text(ref s, format, 0, 0);
        }

        internal static string Signed(long value, int size, string format)
        {
            if (String.IsNullOrEmpty(format))
                return value.ToString();
            var s = new Source { Negative = value < 0, Integer = value < 0 ? 0 - (ulong)value : (ulong)value, Digits = new Digits() };
            return Text(ref s, format, size == 8 ? (ulong)value : (ulong)value & (1UL << 8 * size) - 1, size);
        }

        internal static string Unsigned(ulong value, string format)
        {
            if (String.IsNullOrEmpty(format))
                return value.ToString();
            var s = new Source { Integer = value, Digits = new Digits() };
            return Text(ref s, format, value, 8);
        }

        private static string Text(ref Source s, string format, ulong bits, int size)
        {
            char kind = 'G';
            int precision = -1;
            if (!String.IsNullOrEmpty(format))
            {
                kind = format[0];
                bool standard = Char.IsLetter(kind);
                for (int i = 1; i < format.Length && standard; i++)
                {
                    standard = Char.IsDigit(format[i]);
                    precision = (precision < 0 ? 0 : precision) * 10 + format[i] - '0';
                    if (standard && precision > 999999999)
                        throw Invalid();
                }
                if (!standard)
                    return Custom(ref s, format);
            }
            var b = new StringBuilder();
            char upper = Char.ToUpperInvariant(kind);
            if (precision > 2000 && s.IsReal)
                precision = Math.Min(precision, 100000);
            switch (upper)
            {
                case 'R':
                case 'G':
                    General(b, ref s, upper == 'R' ? 0 : precision, (char)(kind == 'g' || kind == 'r' ? 'e' : 'E'));
                    return b.ToString();
                case 'E':
                    s.Precise((precision < 0 ? 6 : precision) + 1);
                    if (s.Negative)
                        b.Append('-');
                    Scientific(b, s.Digits, (precision < 0 ? 6 : precision) + 1, kind, 3);
                    return b.ToString();
                case 'F':
                case 'N':
                case 'C':
                case 'P':
                    Fixed(b, ref s, upper, precision < 0 ? 2 : precision);
                    return b.ToString();
                case 'D':
                    if (s.IsReal)
                        break;
                    if (s.Negative)
                        b.Append('-');
                    string digits = s.Integer.ToString();
                    return b.Append('0', Math.Max(precision - digits.Length, 0)).Append(digits).ToString();
                case 'X':
                case 'B':
                    if (s.IsReal)
                        break;
                    int shift = upper == 'X' ? 4 : 1, count = 1;
                    while (count * shift < 64 && bits >> count * shift != 0)
                        count++;
                    b.Append('0', Math.Max(precision - count, 0));
                    for (int i = count - 1; i >= 0; i--)
                    {
                        int digit = (int)(bits >> i * shift) & ((1 << shift) - 1);
                        b.Append((char)(digit < 10 ? '0' + digit : kind + digit - 10 - ('X' - 'A')));
                    }
                    return b.ToString();
            }
            throw Invalid();
        }

        private static void Put(StringBuilder b, Digits d, int from, int to)
        {
            for (int i = from; i < to; i++)
                b.Append((char)('0' + (i >= 0 && i < d.Count ? d.Items[i] : 0)));
        }

        private static void Exponent(StringBuilder b, int e, char kind, int least, bool plus)
        {
            b.Append(kind);
            if (e < 0)
                b.Append('-');
            else if (plus)
                b.Append('+');
            string text = Math.Abs(e).ToString();
            b.Append('0', Math.Max(least - text.Length, 0)).Append(text);
        }

        private static void Scientific(StringBuilder b, Digits d, int count, char kind, int least)
        {
            Put(b, d, 0, 1);
            if (count > 1)
            {
                b.Append('.');
                Put(b, d, 1, count);
            }
            Exponent(b, d.Count == 0 ? 0 : d.Point - 1, kind, least, true);
        }

        private static void General(StringBuilder b, ref Source s, int precision, char exponent)
        {
            if (precision < 0)
                precision = 0;
            s.Precise(precision);
            Digits d = s.Digits;
            d.DropZeros();
            if (s.Negative)
                b.Append('-');
            if (d.Count == 0)
            {
                b.Append('0');
                return;
            }
            int most = precision > 0 ? precision : !s.IsReal ? 100 : s.IsSingle ? 9 : 17;
            if (d.Point > most || d.Point < -3)
            {
                Scientific(b, d, d.Count, exponent, 2);
                return;
            }
            if (d.Point <= 0)
                b.Append('0');
            else
                Put(b, d, 0, d.Point);
            if (d.Count > d.Point)
            {
                b.Append('.');
                Put(b, d, Math.Min(d.Point, 0), 0);
                Put(b, d, Math.Max(d.Point, 0), d.Count);
            }
        }

        private static void Fixed(StringBuilder b, ref Source s, char kind, int decimals)
        {
            s.Rounded(kind == 'P' ? decimals + 2 : decimals);
            Digits d = s.Digits;
            if (kind == 'P')
                d.Point += 2;
            bool brackets = kind == 'C' && s.Negative;
            if (s.Negative)
                b.Append(brackets ? '(' : '-');
            if (kind == 'C')
                b.Append("¤");
            if (d.Count == 0)
                d.Point = 0;
            int whole = Math.Max(d.Point, 1);
            for (int i = d.Point - whole; i < d.Point; i++)
            {
                Put(b, d, i, i + 1);
                int left = d.Point - i - 1;
                if (kind != 'F' && left > 0 && left % 3 == 0)
                    b.Append(',');
            }
            if (decimals > 0)
            {
                b.Append('.');
                Put(b, d, d.Point, d.Point + decimals);
            }
            if (kind == 'P')
                b.Append(" %");
            if (brackets)
                b.Append(')');
        }

        /* ---- Formats such as #,##0.00 ------------------------------------------ */

        /* The start of a part between semicolons, or 0 if it does not exist or is empty. */
        private static int Section(string f, int section)
        {
            if (section == 0)
                return 0;
            for (int i = 0; i < f.Length;)
            {
                char c = f[i++];
                if (c == '\'' || c == '"')
                {
                    while (i < f.Length && f[i++] != c) { }
                }
                else if (c == '\\')
                    i++;
                else if (c == ';' && --section == 0)
                    return i < f.Length && f[i] != ';' ? i : 0;
            }
            return 0;
        }

        private static bool IsPerMille(string f, int after) =>
            f[after - 1] == 0xE2 && after + 1 < f.Length && f[after] == 0x80 && f[after + 1] == 0xB0;

        private static bool IsExponent(string f, int i) =>
            i < f.Length && (f[i] == '0' || (i + 1 < f.Length && (f[i] == '+' || f[i] == '-') && f[i + 1] == '0'));

        private static string Custom(ref Source s, string f)
        {
            s.Precise(!s.IsReal ? 0 : s.IsSingle ? 7 : 15);
            Digits d = s.Digits;
            d.DropZeros();
            bool negative = s.Negative;
            int section = Section(f, d.Count == 0 ? 2 : negative ? 1 : 0), scale = d.Count == 0 ? 0 : d.Point;
            int places, decimalPlace, first, last;
            bool scientific, groups;
            while (true)
            {
                int groupPlace = -1, groupCount = 0, adjusted = 0;
                places = last = 0;
                decimalPlace = -1;
                first = Int32.MaxValue;
                scientific = groups = false;
                for (int i = section; i < f.Length && f[i] != ';';)
                {
                    char c = f[i++];
                    switch (c)
                    {
                        case '#':
                            places++;
                            break;
                        case '0':
                            if (first == Int32.MaxValue)
                                first = places;
                            last = ++places;
                            break;
                        case '.':
                            if (decimalPlace < 0)
                                decimalPlace = places;
                            break;
                        case ',':
                            if (places == 0 || decimalPlace >= 0)
                                break;
                            if (groupPlace == places)
                            {
                                groupCount++;
                                break;
                            }
                            groups |= groupPlace >= 0;
                            groupPlace = places;
                            groupCount = 1;
                            break;
                        case '%':
                            adjusted += 2;
                            break;
                        case '\'':
                        case '"':
                            while (i < f.Length && f[i++] != c) { }
                            break;
                        case '\\':
                            i++;
                            break;
                        case 'E':
                        case 'e':
                            if (!IsExponent(f, i))
                                break;
                            while (++i < f.Length && f[i] == '0') { }
                            scientific = true;
                            break;
                        default:
                            if (IsPerMille(f, i))
                            {
                                adjusted += 3;
                                i += 2;
                            }
                            break;
                    }
                }
                if (decimalPlace < 0)
                    decimalPlace = places;
                if (groupPlace >= 0)
                {
                    if (groupPlace == decimalPlace)
                        adjusted -= groupCount * 3;
                    else
                        groups = true;
                }
                if (d.Count != 0)
                {
                    scale += adjusted;
                    d.Point = 0;
                    d.Round(scientific ? places : scale + places - decimalPlace);
                    scale += d.Point; /* 9.99 became 10 */
                    d.DropZeros();
                    if (d.Count == 0)
                    {
                        scale = 0;
                        int other = Section(f, 2);
                        if (other != section)
                        {
                            section = other;
                            continue;
                        }
                    }
                }
                break;
            }
            first = first < decimalPlace ? decimalPlace - first : 0;
            last = last > decimalPlace ? decimalPlace - last : 0;
            int place = scientific || scale <= decimalPlace ? decimalPlace : scale, extra = scientific ? 0 : scale - decimalPlace, used = 0;
            var b = new StringBuilder();
            bool dot = false;
            for (int i = section; i < f.Length && f[i] != ';';)
            {
                char c = f[i++];
                switch (c)
                {
                    case '#':
                    case '0':
                    case '.':
                        for (; extra > 0; extra--)
                        {
                            Put(b, d, used, used + 1);
                            used++;
                            place = Next(b, place, groups);
                        }
                        if (c == '.')
                        {
                            if (place == 0 && !dot && (last < 0 || (decimalPlace < places && used < d.Count)))
                            {
                                b.Append('.');
                                dot = true;
                            }
                            break;
                        }
                        bool shown;
                        if (extra < 0)
                        {
                            extra++;
                            shown = place <= first;
                            if (shown)
                                b.Append('0');
                        }
                        else
                        {
                            shown = used < d.Count || place > last;
                            if (shown)
                                Put(b, d, used, used + 1);
                            used++;
                        }
                        place = shown ? Next(b, place, groups) : place - 1;
                        break;
                    case ',':
                        break;
                    case '\'':
                    case '"':
                        while (i < f.Length && f[i] != c)
                            b.Append(f, i++, 1);
                        i++;
                        break;
                    case '\\':
                        if (i < f.Length)
                            b.Append(f, i++, 1);
                        break;
                    case 'E':
                    case 'e':
                        if (scientific && IsExponent(f, i))
                        {
                            bool plus = f[i] == '+';
                            int least = f[i] == '0' ? 1 : 0;
                            while (++i < f.Length && f[i] == '0')
                                least++;
                            Exponent(b, d.Count == 0 ? 0 : scale - decimalPlace, c, Math.Min(least, 10), plus);
                            scientific = false;
                            break;
                        }
                        b.Append(c);
                        if (!scientific && i < f.Length && (f[i] == '+' || f[i] == '-'))
                            b.Append(f[i++]);
                        while (!scientific && i < f.Length && f[i] == '0')
                            b.Append(f[i++]);
                        break;
                    default:
                        b.Append(f, i - 1, 1);
                        break;
                }
            }
            if (negative && section == 0 && b.Length != 0 && (s.IsReal || d.Count != 0))
                b.Insert(0, "-");
            return b.ToString();
        }

        /* After a digit with this many places to the end of the integer. */
        private static int Next(StringBuilder b, int place, bool groups)
        {
            if (groups && place > 1 && (place - 1) % 3 == 0)
                b.Append(',');
            return place - 1;
        }
    }

    internal static partial class SevmRuntime
    {
        private static void BadComposite() => throw new FormatException("Input string was not in a correct format.");

        /// <summary>The text of a value in string.Format and in an interpolated string.</summary>
        internal static string TextOf(object value, string format)
        {
            if (value == null)
                return "";
            return value is IFormattable f ? f.ToString(format, null) : value.ToString();
        }

        /* UTF-16 units, so that columns are as wide as in .NET. */
        private static int Width(string s)
        {
            int width = 0;
            for (int i = 0; i < s.Length; i++)
                width += (s[i] & 0xC0) == 0x80 ? 0 : s[i] >= 0xF0 ? 2 : 1;
            return width;
        }

        internal static void AppendAligned(StringBuilder b, string text, int alignment)
        {
            int space = alignment == 0 ? 0 : Math.Abs(alignment) - Width(text);
            if (alignment > 0 && space > 0)
                b.Append(' ', space);
            b.Append(text);
            if (alignment < 0 && space > 0)
                b.Append(' ', space);
        }

        internal static void AppendFormat(StringBuilder b, string format, object[] args)
        {
            if (format == null)
                ArgumentNull("format");
            if (args == null)
                ArgumentNull("args");
            int i = 0, plain = 0;
            while (i < format.Length)
            {
                char c = format[i++];
                if (c != '{' && c != '}')
                    continue;
                b.Append(format, plain, i - 1 - plain);
                if (i < format.Length && format[i] == c)
                {
                    plain = i++;
                    continue;
                }
                if (c == '}')
                    BadComposite();
                int index = Integer(format, ref i), alignment = 0;
                if (index >= args.Length)
                    throw new FormatException("Index (zero based) must be greater than or equal to zero and less than the size of the argument list.");
                SkipSpaces(format, ref i);
                if (i < format.Length && format[i] == ',')
                {
                    i++;
                    SkipSpaces(format, ref i);
                    bool left = i < format.Length && format[i] == '-';
                    if (left)
                        i++;
                    alignment = Integer(format, ref i);
                    if (left)
                        alignment = -alignment;
                    SkipSpaces(format, ref i);
                }
                string itemFormat = null;
                if (i < format.Length && format[i] == ':')
                {
                    int start = ++i;
                    while (i < format.Length && format[i] != '}')
                        if (format[i++] == '{')
                            BadComposite();
                    itemFormat = format.Substring(start, i - start);
                }
                if (i >= format.Length || format[i++] != '}')
                    BadComposite();
                AppendAligned(b, TextOf(args[index], itemFormat), alignment);
                plain = i;
            }
            b.Append(format, plain, format.Length - plain);
        }

        private static void SkipSpaces(string s, ref int i)
        {
            while (i < s.Length && s[i] == ' ')
                i++;
        }

        private static int Integer(string s, ref int i)
        {
            if (i >= s.Length || !Char.IsDigit(s[i]))
                BadComposite();
            int value = 0;
            for (; i < s.Length && Char.IsDigit(s[i]); i++)
                if ((value = value * 10 + s[i] - '0') >= 1000000)
                    BadComposite();
            return value;
        }
    }

    /// <summary>What `FormattableString.Invariant($"…")` takes.</summary>
    public abstract class FormattableString : IFormattable
    {
        public abstract string Format { get; }
        public abstract int ArgumentCount { get; }
        public abstract object GetArgument(int index);
        public abstract object[] GetArguments();
        public abstract string ToString(IFormatProvider formatProvider);
        string IFormattable.ToString(string ignored, IFormatProvider formatProvider) => ToString(formatProvider);
        public override string ToString() => ToString(null);

        public static string Invariant(FormattableString formattable)
        {
            if (formattable == null)
                SevmRuntime.ArgumentNull("formattable");
            return formattable.ToString(null);
        }
    }
}

namespace System.Globalization
{
    [Flags]
    public enum NumberStyles
    {
        None = 0, AllowLeadingWhite = 1, AllowTrailingWhite = 2, AllowLeadingSign = 4, AllowTrailingSign = 8, AllowParentheses = 16,
        AllowDecimalPoint = 32, AllowThousands = 64, AllowExponent = 128, AllowCurrencySymbol = 256, AllowHexSpecifier = 512,
        Integer = 7, HexNumber = 515, Number = 111, Float = 167, Currency = 383, Any = 511
    }

    /// <summary>There is only the invariant culture.</summary>
    public class CultureInfo : IFormatProvider
    {
        private CultureInfo() { }
        public static CultureInfo InvariantCulture { get; } = new CultureInfo();
        public static CultureInfo CurrentCulture => InvariantCulture;
        public static CultureInfo CurrentUICulture => InvariantCulture;
        public string Name => "";
        public override string ToString() => "";
    }
}

namespace System.Runtime.CompilerServices
{
    /// <summary>What `$"…"` uses from C# 10 on. Numbers without a format need no box.</summary>
    public struct DefaultInterpolatedStringHandler
    {
        private readonly StringBuilder text;

        public DefaultInterpolatedStringHandler(int literalLength, int formattedCount) { text = new StringBuilder(literalLength + formattedCount * 11); }
        public DefaultInterpolatedStringHandler(int literalLength, int formattedCount, IFormatProvider provider) : this(literalLength, formattedCount) { }
        public void AppendLiteral(string value) => text.Append(value);
        public void AppendFormatted(string value) => text.Append(value);
        public void AppendFormatted<T>(T value) => text.Append(SevmRuntime.TextOf(value));
        public void AppendFormatted<T>(T value, string format) => text.Append(SevmRuntime.TextOf(value, format));
        public void AppendFormatted<T>(T value, int alignment) => SevmRuntime.AppendAligned(text, SevmRuntime.TextOf(value), alignment);
        public void AppendFormatted<T>(T value, int alignment, string format) => SevmRuntime.AppendAligned(text, SevmRuntime.TextOf(value, format), alignment);
        public void AppendFormatted(object value, int alignment = 0, string format = null) => SevmRuntime.AppendAligned(text, SevmRuntime.TextOf(value, format), alignment);
        public void AppendFormatted(string value, int alignment = 0, string format = null) => SevmRuntime.AppendAligned(text, value, alignment);
        public override string ToString() => text.ToString();

        public string ToStringAndClear()
        {
            string result = text.ToString();
            text.Clear();
            return result;
        }
    }

    public static class FormattableStringFactory
    {
        private sealed class Concrete : FormattableString
        {
            private readonly string format;
            private readonly object[] arguments;

            internal Concrete(string format, object[] arguments)
            {
                this.format = format;
                this.arguments = arguments;
            }

            public override string Format => format;
            public override int ArgumentCount => arguments.Length;
            public override object GetArgument(int index) => arguments[index];
            public override object[] GetArguments() => arguments;
            public override string ToString(IFormatProvider formatProvider) => String.Format(format, arguments);
        }

        public static FormattableString Create(string format, params object[] arguments)
        {
            if (format == null)
                SevmRuntime.ArgumentNull("format");
            if (arguments == null)
                SevmRuntime.ArgumentNull("arguments");
            return new Concrete(format, arguments);
        }
    }
}
