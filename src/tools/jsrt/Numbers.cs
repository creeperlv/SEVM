// Numbers and text. All conversions are exact: the text of a number is the shortest one that gives the
// same number again, and a number from text is the nearest one.
using System;
using sevmciltcore;

namespace Js
{
    public static partial class Rt
    {
        public const double NaN = 0.0 / 0.0, Infinity = 1.0 / 0.0;

        private static readonly double[] pow10 = { 1, 1e1, 1e2, 1e3, 1e4, 1e5, 1e6, 1e7, 1e8, 1e9, 1e10, 1e11,
            1e12, 1e13, 1e14, 1e15, 1e16, 1e17, 1e18, 1e19, 1e20, 1e21, 1e22 };

        /* Decimal digits of the last conversion: 0.d1d2d3... * 10^point */
        private static readonly byte[] digits = new byte[1200];
        private static int digitCount, point;

        private static void SetDigits(ulong value, int scale)
        {
            int n = 0;
            for (ulong v = value; v != 0; v /= 10)
                n++;
            digitCount = n;
            point = n - scale;
            while (n > 0)
            {
                digits[--n] = (byte)(value % 10);
                value /= 10;
            }
        }

        private static void DropZeros()
        {
            while (digitCount > 0 && digits[digitCount - 1] == 0)
                digitCount--;
        }

        /* v = fraction * 2^exponent */
        private static ulong Fraction(double v)
        {
            ulong bits = MathOps.BitsOf(v), f = bits & 0xFFFFFFFFFFFFF;
            return (bits >> 52 & 0x7FF) == 0 ? f : f | 0x10000000000000;
        }
        private static int Exponent(double v)
        {
            int e = (int)(MathOps.BitsOf(v) >> 52 & 0x7FF);
            return (e == 0 ? 1 : e) - 1075;
        }

        /* A lower estimate of the position of the point, at most 1 too small. */
        private static int EstimatePoint(ulong fraction, int exponent)
        {
            int bits = exponent;
            for (ulong f = fraction; f != 0; f >>= 1)
                bits++;
            return (int)MathOps.Ceiling((bits - 1) * 0.30102999566398114 - 1e-10);
        }

        /// <summary>The shortest digits that give this positive number. Steele and White, with the improvements by Burger and Dybvig.</summary>
        private static void Shortest(double v)
        {
            if (v < 1e15 && v >= 1e-7)
            {
                /* At most 15 digits: there is only one such text for each number. */
                for (int k = 0; k <= 22; k++)
                {
                    double m = MathOps.Round(v * pow10[k]);
                    if (m > 1e15)
                        break;
                    if (m / pow10[k] == v)
                    {
                        SetDigits((ulong)m, k);
                        DropZeros();
                        return;
                    }
                }
            }
            ulong f = Fraction(v);
            int e = Exponent(v);
            bool even = (f & 1) == 0;
            /* The next smaller number is nearer than the next larger one. */
            bool uneven = f == 0x10000000000000 && e > -1074;
            int extra = uneven ? 2 : 1;
            Big r = new Big(f), s = new Big(1), low = new Big(1);
            r.ShiftLeft(Math.Max(e, 0) + extra);
            s.ShiftLeft(Math.Max(-e, 0) + extra);
            low.ShiftLeft(Math.Max(e, 0));
            uint highFactor = uneven ? 2u : 1u;
            point = EstimatePoint(f, e);
            if (point >= 0)
                s.MultiplyPow10(point);
            else
            {
                r.MultiplyPow10(-point);
                low.MultiplyPow10(-point);
            }
            int c = Big.CompareSum(r, low, highFactor, s);
            if (c > 0 || (c == 0 && even))
                point++;
            else
            {
                r.Multiply(10, 0);
                low.Multiply(10, 0);
            }
            digitCount = 0;
            while (true)
            {
                int d = 0;
                while (Big.Compare(r, s) >= 0)
                {
                    r.Subtract(s);
                    d++;
                }
                int a = Big.Compare(r, low), b = Big.CompareSum(r, low, highFactor, s);
                bool tooLow = a < 0 || (a == 0 && even), tooHigh = b > 0 || (b == 0 && even);
                if (tooLow || tooHigh)
                {
                    int half = tooLow && tooHigh ? Big.CompareSum(r, r, 1, s) : tooHigh ? 1 : -1;
                    if (half > 0 || (half == 0 && (d & 1) != 0))
                        d++;
                    digits[digitCount++] = (byte)d;
                    return;
                }
                digits[digitCount++] = (byte)d;
                r.Multiply(10, 0);
                low.Multiply(10, 0);
            }
        }

        /// <summary>The digits of v * 10^scale, rounded to an integer, a half upwards. The point is that of v.</summary>
        private static void Rounded(double v, int scale)
        {
            Big n = new Big(Fraction(v));
            int e = Exponent(v) + 1; /* twice the value, for the half */
            n.MultiplyPow10(Math.Max(scale, 0));
            if (e > 0)
                n.ShiftLeft(e);
            for (int k = -scale; k > 0; k -= 9)
            {
                uint divisor = 1;
                for (int i = Math.Min(k, 9); i > 0; i--)
                    divisor *= 10;
                n.Divide(divisor);
            }
            if (e < 0)
                n.ShiftRight(-e);
            n.Multiply(1, 1);
            n.ShiftRight(1);
            digitCount = 0;
            while (!n.IsZero)
            {
                uint part = n.Divide(1000000000);
                for (int i = 0; i < 9; i++)
                {
                    digits[digitCount++] = (byte)(part % 10);
                    part /= 10;
                }
            }
            DropZeros(); /* the first ones, because the order is reversed */
            for (int i = 0, k = digitCount - 1; i < k; i++, k--)
            {
                byte t = digits[i];
                digits[i] = digits[k];
                digits[k] = t;
            }
            point = digitCount - scale;
        }

        /* ---- Number to text ------------------------------------------------ */

        private static void AddDigits(Builder b, int from, int to)
        {
            for (int i = from; i < to; i++)
                b.Add('0' + (i < digitCount ? (uint)digits[i] : 0u));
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
            Shortest(v);
            if (point > 0 && point <= 21)
            {
                AddDigits(b, 0, point);
                if (digitCount > point)
                {
                    b.Add('.');
                    AddDigits(b, point, digitCount);
                }
            }
            else if (point <= 0 && point > -6)
            {
                b.Add("0.");
                for (int i = point; i < 0; i++)
                    b.Add('0');
                AddDigits(b, 0, digitCount);
            }
            else
            {
                AddDigits(b, 0, 1);
                if (digitCount > 1)
                {
                    b.Add('.');
                    AddDigits(b, 1, digitCount);
                }
                AddExponent(b, point - 1);
            }
            return b.Finish();
        }

        /// <summary>Number.prototype.toFixed for 0 to 100 digits.</summary>
        public static ulong ToFixed(double v, int count)
        {
            if (!IsFinite(v) || MathOps.Abs(v) >= 1e21)
                return NumberToString(v);
            Rounded(MathOps.Abs(v), count);
            Builder b = new Builder();
            if (v < 0)
                b.Add('-');
            int whole = digitCount - count;
            if (whole <= 0)
                b.Add('0');
            else
                AddDigits(b, 0, whole);
            if (count > 0)
            {
                b.Add('.');
                for (int i = whole; i < 0; i++)
                    b.Add('0');
                AddDigits(b, Math.Max(whole, 0), digitCount);
            }
            return b.Finish();
        }

        /* Exactly `count` digits. */
        private static void Precise(double v, int count)
        {
            if (v == 0)
            {
                digitCount = 0;
                point = 1;
                return;
            }
            int e = EstimatePoint(Fraction(v), Exponent(v));
            Rounded(v, count - e);
            if (digitCount > count)
                Rounded(v, count - e - 1); /* the estimate was too small, or 9.99 became 10.0 */
        }

        /// <summary>Number.prototype.toExponential. Below 0: as many digits as necessary.</summary>
        public static ulong ToExponential(double v, int count)
        {
            if (!IsFinite(v))
                return Special(v);
            double a = MathOps.Abs(v);
            if (count >= 0)
                Precise(a, count + 1);
            else if (a == 0)
            {
                Precise(0, 1);
                count = 0;
            }
            else
                Shortest(a);
            Builder b = new Builder();
            if (v < 0)
                b.Add('-');
            AddDigits(b, 0, 1);
            int n = count < 0 ? digitCount : count + 1;
            if (n > 1)
            {
                b.Add('.');
                AddDigits(b, 1, n);
            }
            AddExponent(b, point - 1);
            return b.Finish();
        }

        /// <summary>Number.prototype.toPrecision for 1 to 100 digits.</summary>
        public static ulong ToPrecision(double v, int count)
        {
            if (!IsFinite(v))
                return Special(v);
            Precise(MathOps.Abs(v), count);
            Builder b = new Builder();
            if (v < 0)
                b.Add('-');
            int e = point - 1;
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
                AddDigits(b, 0, point);
                if (count > point)
                {
                    b.Add('.');
                    AddDigits(b, point, count);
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
            while (Exponent(whole) > 0)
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
            if (m == 0)
                return 0;
            if (exact && m <= 9007199254740992 && e >= -22 && e <= 22)
                return e < 0 ? m / pow10[-e] : m * pow10[e];
            if (e > 310)
                return Infinity;
            if (e < -345)
                return 0;
            double v = m;
            int left = e;
            for (; left >= 22; left -= 22)
                v *= 1e22;
            for (; left <= -22; left += 22)
                v /= 1e22;
            v = left < 0 ? v / pow10[-left] : v * pow10[left];
            if (!IsFinite(v))
                v = Double.MaxValue;

            Big n = new Big(m);
            if (!exact)
            {
                /* All digits, but no more than 800: further ones only count if they are not 0. */
                n = new Big(0);
                int count = 0;
                bool more = false;
                for (uint i = first; i < last; i++)
                {
                    uint c = UnitAt(s, i);
                    if (c == '.' || (count == 0 && c == '0'))
                        continue;
                    if (count < 800)
                    {
                        n.Multiply(10, c - '0');
                        if (++count > 19)
                            e--;
                    }
                    else if (c != '0')
                        more = true;
                }
                if (more)
                {
                    n.Multiply(10, 1);
                    e--;
                }
            }
            Big divisor = new Big(1);
            n.MultiplyPow10(Math.Max(e, 0));
            divisor.MultiplyPow10(Math.Max(-e, 0));
            /* v is near. Move it until the text is between the middles to its neighbours. */
            while (true)
            {
                int c = CompareMiddle(n, divisor, v);
                if (c > 0 || (c == 0 && (MathOps.BitsOf(v) & 1) != 0))
                {
                    v = MathOps.DoubleOf(MathOps.BitsOf(v) + 1);
                    if (v == Infinity)
                        return v;
                    continue;
                }
                if (v == 0)
                    return v;
                double below = MathOps.DoubleOf(MathOps.BitsOf(v) - 1);
                c = CompareMiddle(n, divisor, below);
                if (c > 0 || (c == 0 && (MathOps.BitsOf(v) & 1) == 0))
                    return v;
                v = below;
            }
        }

        /* Sign of n / divisor - (the middle between v and the next larger number). */
        private static int CompareMiddle(Big n, Big divisor, double v)
        {
            Big middle = new Big(Fraction(v) * 2 + 1), left = n;
            int e = Exponent(v) - 1;
            middle.MultiplyBy(divisor);
            if (e >= 0)
                middle.ShiftLeft(e);
            else
            {
                left = new Big(1);
                left.MultiplyBy(n);
                left.ShiftLeft(-e);
            }
            return Big.Compare(left, middle);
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
