using System;
using sevmciltcore;

namespace Sevm.Numbers
{
    /// <summary>
    /// The decimal digits of a number: 0.d1d2d3... * 10^Point. All conversions are exact. The shortest digits give the same
    /// number again, and a number from digits is the nearest one.
    /// </summary>
    public sealed class Digits
    {
        private static readonly double[] pow10 = { 1, 1e1, 1e2, 1e3, 1e4, 1e5, 1e6, 1e7, 1e8, 1e9, 1e10, 1e11,
            1e12, 1e13, 1e14, 1e15, 1e16, 1e17, 1e18, 1e19, 1e20, 1e21, 1e22 };

        private const int Most = 800; /* that count when they become a number */

        public byte[] Items = new byte[32];
        public int Count, Point;
        private bool more; /* digits that are not 0 after the last one */

        public void Clear()
        {
            Count = 0;
            Point = 0;
            more = false;
        }

        private void Put(int digit)
        {
            if (Count == Items.Length)
                Array.Resize(ref Items, 2 * Count);
            Items[Count++] = (byte)digit;
        }

        /// <summary>Adds a digit at the end, without zeros at the front.</summary>
        public void Add(uint digit)
        {
            if (Count == 0 && digit == 0)
                return;
            if (Count < Most)
                Put((int)digit);
            else if (digit != 0)
                more = true;
        }

        /// <summary>The digits of value / 10^scale.</summary>
        public void Set(ulong value, int scale)
        {
            Clear();
            for (ulong v = value; v != 0; v /= 10)
                Put(0);
            Point = Count - scale;
            for (int n = Count; n > 0; value /= 10)
                Items[--n] = (byte)(value % 10);
        }

        public void DropZeros()
        {
            while (Count > 0 && Items[Count - 1] == 0)
                Count--;
        }

        /// <summary>Keeps this many digits. A half goes upwards.</summary>
        public void Round(int count)
        {
            if (count >= Count)
                return;
            bool up = count >= 0 && Items[count] >= 5;
            Count = Math.Max(count, 0);
            if (!up)
                return;
            while (Count > 0 && Items[Count - 1] == 9)
                Count--;
            if (Count > 0)
            {
                Items[Count - 1]++;
                return;
            }
            Put(1);
            Point++;
        }

        /* ---- From a number ---------------------------------------------------- */

        /// <summary>v = Fraction * 2^Exponent</summary>
        public static ulong Fraction(double v)
        {
            ulong bits = MathOps.BitsOf(v), f = bits & 0xFFFFFFFFFFFFF;
            return (bits >> 52 & 0x7FF) == 0 ? f : f | 0x10000000000000;
        }

        public static int Exponent(double v)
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

        /// <summary>The shortest digits that give this positive number.</summary>
        public void Shortest(double v)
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
                        Set((ulong)m, k);
                        DropZeros();
                        return;
                    }
                }
            }
            ulong f = Fraction(v);
            int e = Exponent(v);
            Shortest(f, e, f == 0x10000000000000 && e > -1074);
        }

        /// <summary>The same for a number of type float.</summary>
        public void Shortest(float v)
        {
            if (v < 1e6f && v >= 1e-5f)
            {
                for (int k = 0; k <= 11; k++)
                {
                    double m = MathOps.Round(v * pow10[k]);
                    if (m > 1e6)
                        break;
                    if ((float)(m / pow10[k]) == v)
                    {
                        Set((ulong)m, k);
                        DropZeros();
                        return;
                    }
                }
            }
            uint bits = MathOps.BitsOf(v), f = bits & 0x7FFFFF;
            int e = (int)(bits >> 23 & 0xFF);
            if (e != 0)
                f |= 0x800000;
            Shortest(f, (e == 0 ? 1 : e) - 150, f == 0x800000 && e > 1);
        }

        /* f * 2^e. Steele and White, with the improvements by Burger and Dybvig.
           uneven: the next smaller number is nearer than the next larger one. */
        private void Shortest(ulong f, int e, bool uneven)
        {
            bool even = (f & 1) == 0;
            int extra = uneven ? 2 : 1;
            Big r = new Big(f), s = new Big(1), low = new Big(1);
            r.ShiftLeft(Math.Max(e, 0) + extra);
            s.ShiftLeft(Math.Max(-e, 0) + extra);
            low.ShiftLeft(Math.Max(e, 0));
            uint highFactor = uneven ? 2u : 1u;
            Clear();
            Point = EstimatePoint(f, e);
            if (Point >= 0)
                s.MultiplyPow10(Point);
            else
            {
                r.MultiplyPow10(-Point);
                low.MultiplyPow10(-Point);
            }
            int c = Big.CompareSum(r, low, highFactor, s);
            if (c > 0 || (c == 0 && even))
                Point++;
            else
            {
                r.Multiply(10, 0);
                low.Multiply(10, 0);
            }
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
                    Put(d);
                    return;
                }
                Put(d);
                r.Multiply(10, 0);
                low.Multiply(10, 0);
            }
        }

        /// <summary>The digits of v * 10^scale, rounded to an integer. The point is that of v. A half goes to the even number, or upwards.</summary>
        public void Rounded(double v, int scale, bool even)
        {
            Big n = new Big(Fraction(v));
            int e = Exponent(v) + 1; /* twice the value, for the half */
            n.MultiplyPow10(Math.Max(scale, 0));
            if (e > 0)
                n.ShiftLeft(e);
            bool rest = false;
            for (int k = -scale; k > 0; k -= 9)
            {
                uint divisor = 1;
                for (int i = Math.Min(k, 9); i > 0; i--)
                    divisor *= 10;
                rest |= n.Divide(divisor) != 0;
            }
            if (e < 0)
                rest |= n.ShiftRight(-e);
            if (!even || rest || (n.Low & 3) != 1)
                n.Multiply(1, 1);
            n.ShiftRight(1);
            Clear();
            while (!n.IsZero)
            {
                uint part = n.Divide(1000000000);
                for (int i = 0; i < 9; i++)
                {
                    Put((int)(part % 10));
                    part /= 10;
                }
            }
            DropZeros(); /* the first ones, because the order is reversed */
            for (int i = 0, k = Count - 1; i < k; i++, k--)
            {
                byte t = Items[i];
                Items[i] = Items[k];
                Items[k] = t;
            }
            Point = Count - scale;
        }

        /// <summary>Exactly this many digits.</summary>
        public void Precise(double v, int count, bool even)
        {
            if (v == 0)
            {
                Clear();
                Point = 1;
                return;
            }
            int e = EstimatePoint(Fraction(v), Exponent(v));
            Rounded(v, count - e, even);
            if (Count > count)
                Rounded(v, count - e - 1, even); /* the estimate was too small, or 9.99 became 10.0 */
        }

        /* ---- To a number ------------------------------------------------------ */

        /// <summary>The nearest number to these digits. `point`: how many of them are before the point.</summary>
        public double Nearest(int point)
        {
            Big n = new Big(0);
            for (int i = 0; i < Count; i++)
                n.Multiply(10, Items[i]);
            int e = point - Count;
            if (more)
            {
                n.Multiply(10, 1);
                e--;
            }
            ulong m = 0;
            int used = Math.Min(Count, 19);
            for (int i = 0; i < used; i++)
                m = m * 10 + Items[i];
            return Nearest(m, point - used, n, e);
        }

        /// <summary>The nearest number to m * 10^e.</summary>
        public static double Nearest(ulong m, int e)
        {
            if (m <= 9007199254740992 && e >= -22 && e <= 22)
                return e < 0 ? m / pow10[-e] : m * pow10[e];
            return Nearest(m, e, new Big(m), e);
        }

        /* n * 10^exponent. About the same is m * 10^e. */
        private static double Nearest(ulong m, int e, Big n, int exponent)
        {
            if (m == 0 || e < -345)
                return 0;
            if (e > 310)
                return Double.PositiveInfinity;
            double v = m;
            int left = e;
            for (; left >= 22; left -= 22)
                v *= 1e22;
            for (; left <= -22; left += 22)
                v /= 1e22;
            v = left < 0 ? v / pow10[-left] : v * pow10[left];
            if (v > Double.MaxValue)
                v = Double.MaxValue;
            Big divisor = new Big(1);
            n.MultiplyPow10(Math.Max(exponent, 0));
            divisor.MultiplyPow10(Math.Max(-exponent, 0));
            /* v is near. Move it until the text is between the middles to its neighbours. */
            while (true)
            {
                int c = CompareMiddle(n, divisor, v);
                if (c > 0 || (c == 0 && (MathOps.BitsOf(v) & 1) != 0))
                {
                    v = MathOps.DoubleOf(MathOps.BitsOf(v) + 1);
                    if (v > Double.MaxValue)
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
        private static int CompareMiddle(Big n, Big divisor, double v) => Compare(n, divisor, Fraction(v) * 2 + 1, Exponent(v) - 1);

        /* Sign of n / divisor - f * 2^e */
        private static int Compare(Big n, Big divisor, ulong f, int e)
        {
            Big right = new Big(f), left = n;
            right.MultiplyBy(divisor);
            if (e >= 0)
                right.ShiftLeft(e);
            else
            {
                left = new Big(1);
                left.MultiplyBy(n);
                left.ShiftLeft(-e);
            }
            return Big.Compare(left, right);
        }

        /// <summary>The nearest float. Rounding twice would be wrong where the double is just between two of them.</summary>
        public float NearestSingle(int point)
        {
            double v = Nearest(point);
            if (v == 0 || v > Double.MaxValue)
                return (float)v;
            ulong bits = MathOps.BitsOf(v);
            /* Only an exact tie of the double can hide on which side the digits are. */
            Big n = new Big(0), divisor = new Big(1);
            for (int i = 0; i < Count; i++)
                n.Multiply(10, Items[i]);
            int e = point - Count;
            if (more)
            {
                n.Multiply(10, 1);
                e--;
            }
            n.MultiplyPow10(Math.Max(e, 0));
            divisor.MultiplyPow10(Math.Max(-e, 0));
            int side = Compare(n, divisor, Fraction(v), Exponent(v));
            /* An odd last bit keeps the side: 53 bits are more than twice the 24 of a float. */
            if (side != 0 && (bits & 1) == 0)
                bits = side > 0 ? bits + 1 : bits - 1;
            return (float)MathOps.DoubleOf(bits);
        }
    }
}
