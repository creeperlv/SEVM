using System;

namespace Sevm.Numbers
{
    /// <summary>A natural number of any size, for exact conversions between numbers and text.</summary>
    public sealed class Big
    {
        private uint[] limbs;
        private int count;

        public Big(ulong value)
        {
            limbs = new uint[40];
            limbs[0] = (uint)value;
            limbs[1] = (uint)(value >> 32);
            count = 2;
            Trim();
        }

        public bool IsZero => count == 0;
        public uint Low => count == 0 ? 0 : limbs[0];

        private void Trim()
        {
            while (count > 0 && limbs[count - 1] == 0)
                count--;
        }

        private void Reserve(int n)
        {
            if (n <= limbs.Length)
                return;
            uint[] more = new uint[n + 40];
            for (int i = 0; i < count; i++)
                more[i] = limbs[i];
            limbs = more;
        }

        /// <summary>this = this * factor + add</summary>
        public void Multiply(uint factor, uint add)
        {
            Reserve(count + 1);
            ulong carry = add;
            for (int i = 0; i < count; i++)
            {
                carry += (ulong)limbs[i] * factor;
                limbs[i] = (uint)carry;
                carry >>= 32;
            }
            if (carry != 0)
                limbs[count++] = (uint)carry;
        }

        /// <summary>this = this * 10^n</summary>
        public void MultiplyPow10(int n)
        {
            for (; n >= 9; n -= 9)
                Multiply(1000000000, 0);
            uint rest = 1;
            for (; n > 0; n--)
                rest *= 10;
            if (rest != 1)
                Multiply(rest, 0);
        }

        /// <summary>this = this * b</summary>
        public void MultiplyBy(Big b)
        {
            uint[] result = new uint[count + b.count + 40];
            for (int i = 0; i < count; i++)
            {
                ulong carry = 0, factor = limbs[i];
                for (int k = 0; k < b.count; k++)
                {
                    carry += factor * b.limbs[k] + result[i + k];
                    result[i + k] = (uint)carry;
                    carry >>= 32;
                }
                result[i + b.count] = (uint)carry;
            }
            limbs = result;
            count += b.count;
            Trim();
        }

        /// <summary>this = this * 2^n</summary>
        public void ShiftLeft(int n)
        {
            if (count == 0 || n == 0)
                return;
            int words = n >> 5, bits = n & 31;
            Reserve(count + words + 1);
            limbs[count + words] = 0;
            for (int i = count - 1; i >= 0; i--)
            {
                ulong v = (ulong)limbs[i] << bits;
                limbs[i + words + 1] |= (uint)(v >> 32);
                limbs[i + words] = (uint)v;
            }
            for (int i = 0; i < words; i++)
                limbs[i] = 0;
            count += words + 1;
            Trim();
        }

        /// <summary>this = floor(this / 2^n). Returns whether there was a rest.</summary>
        public bool ShiftRight(int n)
        {
            int words = n >> 5, bits = n & 31;
            bool rest = false;
            for (int i = 0; i < words && i < count; i++)
                rest |= limbs[i] != 0;
            if (words >= count)
            {
                count = 0;
                return rest;
            }
            rest |= (limbs[words] & ((1u << bits) - 1)) != 0;
            for (int i = words; i < count; i++)
            {
                ulong v = limbs[i];
                if (i + 1 < count)
                    v |= (ulong)limbs[i + 1] << 32;
                limbs[i - words] = (uint)(v >> bits);
            }
            count -= words;
            Trim();
            return rest;
        }

        /// <summary>this = floor(this / divisor). Returns the rest.</summary>
        public uint Divide(uint divisor)
        {
            ulong rest = 0;
            for (int i = count - 1; i >= 0; i--)
            {
                rest = rest << 32 | limbs[i];
                limbs[i] = (uint)(rest / divisor);
                rest %= divisor;
            }
            Trim();
            return (uint)rest;
        }

        /// <summary>Sign of a - b.</summary>
        public static int Compare(Big a, Big b)
        {
            if (a.count != b.count)
                return a.count < b.count ? -1 : 1;
            for (int i = a.count - 1; i >= 0; i--)
                if (a.limbs[i] != b.limbs[i])
                    return a.limbs[i] < b.limbs[i] ? -1 : 1;
            return 0;
        }

        /// <summary>Sign of a + factor * b - c.</summary>
        public static int CompareSum(Big a, Big b, uint factor, Big c)
        {
            int n = Math.Max(Math.Max(a.count, b.count), c.count) + 1;
            ulong carry = 0;
            long borrow = 0;
            bool different = false;
            for (int i = 0; i < n; i++)
            {
                if (i < a.count)
                    carry += a.limbs[i];
                if (i < b.count)
                    carry += (ulong)b.limbs[i] * factor;
                long d = (long)(uint)carry - (i < c.count ? c.limbs[i] : 0u) + borrow;
                carry >>= 32;
                if ((uint)d != 0)
                    different = true;
                borrow = d >> 32;
            }
            return borrow < 0 ? -1 : different ? 1 : 0;
        }

        /// <summary>this -= b, which is not larger.</summary>
        public void Subtract(Big b)
        {
            long borrow = 0;
            for (int i = 0; i < count && (i < b.count || borrow != 0); i++)
            {
                long d = (long)limbs[i] - (i < b.count ? b.limbs[i] : 0u) + borrow;
                limbs[i] = (uint)d;
                borrow = d >> 32;
            }
            Trim();
        }

        private uint BitAt(int i) => limbs[i >> 5] >> (i & 31) & 1;

        /// <summary>The nearest double. A half goes to the even one.</summary>
        public double ToDouble()
        {
            int bits = count * 32;
            while (bits > 0 && BitAt(bits - 1) == 0)
                bits--;
            if (bits > 1024)
                return Double.PositiveInfinity;
            int drop = Math.Max(bits - 55, 0);
            ulong m = 0, rest = 0;
            for (int i = bits - 1; i >= drop; i--)
                m = m << 1 | BitAt(i);
            for (int i = 0; i < drop && rest == 0; i++)
                rest = BitAt(i);
            if (drop > 0)
            {
                ulong half = m & 3 | rest;
                m >>= 2;
                if (half > 2 || (half == 2 && (m & 1) != 0))
                    m++;
                drop += 2;
            }
            double v = m;
            for (; drop > 0; drop--)
                v *= 2;
            return v;
        }
    }
}
