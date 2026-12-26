// Numbers and text. All conversions are exact: the text of a number is the shortest one that gives the
// same number again, and a number from text is the nearest one.
using System;
using Sevm.Numbers;
using sevmciltcore;

namespace Js
{
    public static partial class Rt
    {
        public const double NaN = 0.0 / 0.0, Infinity = 1.0 / 0.0;

        /* The last conversion */
        private static readonly Digits number = new Digits();

        /* ---- Number to text ------------------------------------------------ */

        private static void AddDigits(Builder b, int from, int to)
        {
            for (int i = from; i < to; i++)
                b.Add('0' + (i < number.Count ? (uint)number.Items[i] : 0u));
        }

        private static void AddExponent(Builder b, int e)
        {
            b.Add('e');
            b.Add(e < 0 ? '-' : '+');
            AddInteger(b, (ulong)(e < 0 ? -e : e));
        }

        public static void AddInteger(Builder b, ulong v)
        {
            if (v >= 10)
                AddInteger(b, v / 10);
            b.Add('0' + (uint)(v % 10));
        }

        private static ulong Special(double v) => Double.IsNaN(v) ? Names.NaN : v < 0 ? Names.MinusInfinity : Names.Infinity;
        public static bool IsFinite(double v) => v - v == 0;

        public static ulong NumberToString(double v)
        {
            if (v == 0)
                return Single('0');
            if (!IsFinite(v))
                return Special(v);
            if (v > 0 && v < 10 && (int)v == v)
                return Single('0' + (uint)v);
            Builder b = new Builder();
            if (v < 0)
            {
                b.Add('-');
                v = -v;
            }
            if (v < 9007199254740992 && MathOps.Floor(v) == v)
            {
                AddInteger(b, (ulong)v);
                return b.Finish();
            }
            number.Shortest(v);
            if (number.Point > 0 && number.Point <= 21)
            {
                AddDigits(b, 0, number.Point);
                if (number.Count > number.Point)
                {
                    b.Add('.');
                    AddDigits(b, number.Point, number.Count);
                }
            }
            else if (number.Point <= 0 && number.Point > -6)
            {
                b.Add("0.");
                for (int i = number.Point; i < 0; i++)
                    b.Add('0');
                AddDigits(b, 0, number.Count);
            }
            else
            {
                AddDigits(b, 0, 1);
                if (number.Count > 1)
                {
                    b.Add('.');
                    AddDigits(b, 1, number.Count);
                }
                AddExponent(b, number.Point - 1);
            }
            return b.Finish();
        }

        /// <summary>Number.prototype.toFixed for 0 to 100 digits.</summary>
        public static ulong ToFixed(double v, int count)
        {
            if (!IsFinite(v) || MathOps.Abs(v) >= 1e21)
                return NumberToString(v);
            number.Rounded(MathOps.Abs(v), count, false);
            Builder b = new Builder();
            if (v < 0)
                b.Add('-');
            int whole = number.Count - count;
            if (whole <= 0)
                b.Add('0');
            else
                AddDigits(b, 0, whole);
            if (count > 0)
            {
                b.Add('.');
                for (int i = whole; i < 0; i++)
                    b.Add('0');
                AddDigits(b, Math.Max(whole, 0), number.Count);
            }
            return b.Finish();
        }

        /// <summary>Number.prototype.toExponential. Below 0: as many digits as necessary.</summary>
        public static ulong ToExponential(double v, int count)
        {
            if (!IsFinite(v))
                return Special(v);
            double a = MathOps.Abs(v);
            if (count >= 0)
                number.Precise(a, count + 1, false);
            else if (a == 0)
            {
                number.Precise(0, 1, false);
                count = 0;
            }
            else
                number.Shortest(a);
            Builder b = new Builder();
            if (v < 0)
                b.Add('-');
            AddDigits(b, 0, 1);
            int n = count < 0 ? number.Count : count + 1;
            if (n > 1)
            {
                b.Add('.');
                AddDigits(b, 1, n);
            }
            AddExponent(b, number.Point - 1);
            return b.Finish();
        }

        /// <summary>Number.prototype.toPrecision for 1 to 100 digits.</summary>
        public static ulong ToPrecision(double v, int count)
        {
            if (!IsFinite(v))
                return Special(v);
            number.Precise(MathOps.Abs(v), count, false);
            Builder b = new Builder();
            if (v < 0)
                b.Add('-');
            int e = number.Point - 1;
            if (e < -6 || e >= count)
            {
                AddDigits(b, 0, 1);
                if (count > 1)
                {
                    b.Add('.');
                    AddDigits(b, 1, count);
                }
                AddExponent(b, e);
            }
            else if (e < 0)
            {
                b.Add("0.");
                for (int i = e + 1; i < 0; i++)
                    b.Add('0');
                AddDigits(b, 0, count);
            }
            else
            {
                AddDigits(b, 0, number.Point);
                if (count > number.Point)
                {
                    b.Add('.');
                    AddDigits(b, number.Point, count);
                }
            }
            return b.Finish();
        }

        private static uint DigitChar(int d) => (uint)(d < 10 ? '0' + d : 'a' + d - 10);

        /// <summary>Number.prototype.toString with a radix. The standard leaves the digits of fractions open; this is close to
        /// the algorithm of V8, which stops as soon as the number is clear.</summary>
        public static ulong ToRadix(double v, int radix)
        {
            if (radix == 10 || !IsFinite(v))
                return NumberToString(v);
            if (v == 0)
                return Single('0');
            uint[] text = new uint[2200];
            int middle = 1100, first = middle, end = middle;
            double a = MathOps.Abs(v), whole = MathOps.Floor(a), fraction = a - whole;
            double delta = Math.Max(0.5 * (MathOps.DoubleOf(MathOps.BitsOf(a) + 1) - a), Double.Epsilon);
            if (fraction >= delta)
            {
                text[end++] = '.';
                do
                {
                    fraction *= radix;
                    delta *= radix;
                    int digit = (int)fraction;
                    text[end++] = DigitChar(digit);
                    fraction -= digit;
                    if ((fraction > 0.5 || (fraction == 0.5 && (digit & 1) != 0)) && fraction + delta > 1)
                    {
                        /* Round up, with a carry. */
                        while (true)
                        {
                            end--;
                            if (end == middle)
                            {
                                whole += 1;
                                break;
                            }
                            digit = DigitOf(text[end]);
                            if (digit + 1 < radix)
                            {
                                text[end++] = DigitChar(digit + 1);
                                break;
                            }
                        }
                        break;
                    }
                } while (fraction >= delta);
            }
            while (Digits.Exponent(whole) > 0)
            {
                whole /= radix;
                text[--first] = '0';
            }
            do
            {
                double rest = whole % radix;
                text[--first] = DigitChar((int)rest);
                whole = (whole - rest) / radix;
            } while (whole > 0);
            if (v < 0)
                text[--first] = '-';
            Builder b = new Builder();
            for (int i = first; i < end; i++)
                b.Add(text[i]);
            return b.Finish();
        }

        /* ---- Text to number ------------------------------------------------ */

        /// <summary>White space and line ends of the language.</summary>
        public static bool IsSpace(uint c) =>
            c == ' ' || (c >= 9 && c <= 13) || c == 0xA0 || c == 0xFEFF || c == 0x1680 || (c >= 0x2000 && c <= 0x200A)
            || c == 0x2028 || c == 0x2029 || c == 0x202F || c == 0x205F || c == 0x3000;

        /* Position after the last number that was read, or -1 if there was none. */
        private static int scanEnd;

        /// <summary>Reads a decimal number at the start of a range, as far as it goes.</summary>
        private static double ScanDecimal(Str s, uint at, uint end)
        {
            uint i = at;
            bool negative = false;
            scanEnd = -1;
            if (i < end && (UnitAt(s, i) == '-' || UnitAt(s, i) == '+'))
                negative = UnitAt(s, i++) == '-';
            if (i < end && UnitAt(s, i) == 'I')
            {
                if (end - i < 8 || !Matches(s, AsStr(Names.Infinity << 32), i))
                    return NaN;
                scanEnd = (int)i + 8;
                return negative ? -Infinity : Infinity;
            }
            uint first = i;
            ulong m = 0;
            int e = 0, used = 0;
            bool any = false, dot = false, exact = true;
            for (; i < end; i++)
            {
                uint c = UnitAt(s, i);
                if (c == '.' && !dot)
                {
                    dot = true;
                    continue;
                }
                if (c - '0' >= 10)
                    break;
                any = true;
                if (used < 19)
                {
                    m = m * 10 + (c - '0');
                    if (m != 0)
                        used++;
                    if (dot)
                        e--;
                }
                else
                {
                    if (c != '0')
                        exact = false;
                    if (!dot)
                        e++;
                }
            }
            if (!any)
                return NaN;
            uint last = i;
            if (i < end && (UnitAt(s, i) | 32) == 'e')
            {
                uint k = i + 1;
                bool down = false;
                if (k < end && (UnitAt(s, k) == '-' || UnitAt(s, k) == '+'))
                    down = UnitAt(s, k++) == '-';
                if (k < end && UnitAt(s, k) - '0' < 10)
                {
                    int n = 0;
                    for (; k < end && UnitAt(s, k) - '0' < 10; k++)
                        n = Math.Min(n * 10 + (int)(UnitAt(s, k) - '0'), 10000000);
                    e += down ? -n : n;
                    i = k;
                }
            }
            scanEnd = (int)i;
            double v = FromDecimal(m, e, exact, s, first, last);
            return negative ? -v : v;
        }

        /* m * 10^e, where m has the first 19 digits. If there are more, they are in the text. */
        private static double FromDecimal(ulong m, int e, bool exact, Str s, uint first, uint last)
        {
            if (exact || m == 0)
                return Digits.Nearest(m, e);
            number.Clear();
            for (uint i = first; i < last; i++)
                if (UnitAt(s, i) != '.')
                    number.Add(UnitAt(s, i) - '0');
            return number.Nearest(e + 19);
        }

        private static int DigitOf(uint c)
        {
            if (c - '0' < 10)
                return (int)(c - '0');
            c |= 32;
            return c >= 'a' && c <= 'z' ? (int)(c - 'a') + 10 : 99;
        }

        /* An integer in another radix. */
        private static double ScanRadix(Str s, uint at, uint end, int radix)
        {
            uint i = at;
            ulong m = 0;
            bool large = false;
            for (; i < end; i++)
            {
                int d = DigitOf(UnitAt(s, i));
                if (d >= radix)
                    break;
                large |= m >= 1UL << 47;
                if (!large)
                    m = m * (ulong)radix + (ulong)d;
            }
            scanEnd = i == at ? -1 : (int)i;
            if (!large)
                return i == at ? NaN : m;
            Big n = new Big(0);
            for (uint k = at; k < i; k++)
                n.Multiply((uint)radix, (uint)DigitOf(UnitAt(s, k)));
            return n.ToDouble();
        }

        public static uint TrimStart(Str s, uint start, uint end)
        {
            while (start < end && IsSpace(UnitAt(s, start)))
                start++;
            return start;
        }
        public static uint TrimEnd(Str s, uint start, uint end)
        {
            while (start < end && IsSpace(UnitAt(s, end - 1)))
                end--;
            return end;
        }

        /// <summary>The number that a whole string stands for.</summary>
        public static double StringToNumber(Str s)
        {
            if (s.IsIndex)
                return s.Index;
            s = Flat(s);
            uint start = TrimStart(s, 0, s.Length), end = TrimEnd(s, start, s.Length);
            if (start == end)
                return 0;
            double v;
            uint c = end - start > 2 && UnitAt(s, start) == '0' ? UnitAt(s, start + 1) | 32 : 0u;
            if (c == 'x' || c == 'o' || c == 'b')
                v = ScanRadix(s, start + 2, end, c == 'x' ? 16 : c == 'o' ? 8 : 2);
            else
                v = ScanDecimal(s, start, end);
            return scanEnd == (int)end ? v : NaN;
        }

        public static double ParseFloat(Str s)
        {
            s = Flat(s);
            return ScanDecimal(s, TrimStart(s, 0, s.Length), s.Length);
        }

        public static double ParseInt(Str s, int radix)
        {
            s = Flat(s);
            uint i = TrimStart(s, 0, s.Length), end = s.Length;
            bool negative = false;
            if (i < end && (UnitAt(s, i) == '-' || UnitAt(s, i) == '+'))
                negative = UnitAt(s, i++) == '-';
            if (radix != 0 && (radix < 2 || radix > 36))
                return NaN;
            if ((radix == 0 || radix == 16) && end - i >= 2 && UnitAt(s, i) == '0' && (UnitAt(s, i + 1) | 32) == 'x')
            {
                i += 2;
                radix = 16;
            }
            if (radix == 0)
                radix = 10;
            double v;
            if (radix == 10)
            {
                uint last = i;
                while (last < end && UnitAt(s, last) - '0' < 10)
                    last++;
                v = i == last ? NaN : ScanDecimal(s, i, last);
            }
            else
                v = ScanRadix(s, i, end, radix);
            return negative ? -v : v;
        }
    }
}
