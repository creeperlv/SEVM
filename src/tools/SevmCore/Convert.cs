using System.Text;

namespace System
{
    [Flags]
    public enum Base64FormattingOptions { None = 0, InsertLineBreaks = 1 }

    /// <summary>Bytes as text and back, and numbers in another base</summary>
    public static class Convert
    {
        private const string Letters = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
        private const string Digits = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";

        private static void Check(byte[] inArray, int offset, int length)
        {
            if (inArray == null)
                SevmRuntime.ArgumentNull("inArray");
            if (length < 0)
                SevmRuntime.ArgumentOutOfRange("length");
            if (offset < 0 || offset > inArray.Length - length)
                SevmRuntime.ArgumentOutOfRange("offset");
        }

        public static string ToBase64String(byte[] inArray) => ToBase64String(inArray, Base64FormattingOptions.None);

        public static string ToBase64String(byte[] inArray, Base64FormattingOptions options)
        {
            if (inArray == null)
                SevmRuntime.ArgumentNull("inArray");
            return ToBase64String(inArray, 0, inArray.Length, options);
        }

        public static string ToBase64String(byte[] inArray, int offset, int length) => ToBase64String(inArray, offset, length, Base64FormattingOptions.None);

        /// <summary>Lines have 76 letters.</summary>
        public static string ToBase64String(byte[] inArray, int offset, int length, Base64FormattingOptions options)
        {
            Check(inArray, offset, length);
            var b = new StringBuilder(length / 3 * 4 + 4);
            for (int i = 0; i < length; i += 3)
            {
                if (i != 0 && i % 57 == 0 && options != Base64FormattingOptions.None)
                    b.Append("\r\n");
                int left = length - i, n = inArray[offset + i] << 16;
                if (left > 1)
                    n |= inArray[offset + i + 1] << 8;
                if (left > 2)
                    n |= inArray[offset + i + 2];
                b.Append(Letters[n >> 18]).Append(Letters[n >> 12 & 63]).Append(left > 1 ? Letters[n >> 6 & 63] : '=').Append(left > 2 ? Letters[n & 63] : '=');
            }
            return b.ToString();
        }

        private static int Value(char c) => c >= 'A' && c <= 'Z' ? c - 'A' : c >= 'a' && c <= 'z' ? c - 'a' + 26 : c >= '0' && c <= '9' ? c - '0' + 52 : c == '+' ? 62 : c == '/' ? 63 : -1;

        /// <summary>Ignores white space.</summary>
        public static byte[] FromBase64String(string s)
        {
            if (s == null)
                SevmRuntime.ArgumentNull("s");
            int letters = 0, padding = 0;
            foreach (char c in s)
            {
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n')
                    continue;
                if (c == '=' ? ++padding > 2 : padding != 0 || Value(c) < 0)
                    throw Bad();
                letters++;
            }
            if (letters % 4 != 0)
                throw Bad();
            var result = new byte[letters / 4 * 3 - padding];
            int bits = 0, n = 0, at = 0;
            foreach (char c in s)
            {
                if (Value(c) < 0)
                    continue;
                n = n << 6 | Value(c);
                bits += 6;
                if (bits >= 8)
                {
                    bits -= 8;
                    result[at++] = (byte)(n >> bits);
                }
            }
            return result;
        }

        private static Exception Bad() => new FormatException("The input is not a valid Base-64 string as it contains a non-base 64 character, more than two padding characters, or an illegal character among the padding characters.");

        public static string ToHexString(byte[] inArray)
        {
            if (inArray == null)
                SevmRuntime.ArgumentNull("inArray");
            return ToHexString(inArray, 0, inArray.Length);
        }

        public static string ToHexString(byte[] inArray, int offset, int length)
        {
            Check(inArray, offset, length);
            var b = new StringBuilder(length * 2);
            for (int i = offset; i < offset + length; i++)
                b.Append(Digits[inArray[i] >> 4]).Append(Digits[inArray[i] & 15]);
            return b.ToString();
        }

        private static int Digit(char c) => c >= '0' && c <= '9' ? c - '0' : c >= 'A' && c <= 'Z' ? c - 'A' + 10 : c >= 'a' && c <= 'z' ? c - 'a' + 10 : 99;

        public static byte[] FromHexString(string s)
        {
            if (s == null)
                SevmRuntime.ArgumentNull("s");
            if (s.Length % 2 != 0)
                throw new FormatException("The input is not a valid hex string as its length is not a multiple of 2.");
            var result = new byte[s.Length / 2];
            for (int i = 0; i < result.Length; i++)
            {
                int high = Digit(s[i * 2]), low = Digit(s[i * 2 + 1]);
                if (high > 15 || low > 15)
                    throw new FormatException("The input is not a valid hex string as it contains a non-hex character.");
                result[i] = (byte)(high << 4 | low);
            }
            return result;
        }

        /* ---- numbers in base 2, 8, 10 or 16 ---- */

        private static ulong Parse(string value, int fromBase, ulong max)
        {
            if (fromBase != 2 && fromBase != 8 && fromBase != 16)
                throw new ArgumentException("Invalid Base.");
            int start = fromBase == 16 && (value.StartsWith("0x") || value.StartsWith("0X")) ? 2 : 0;
            if (value.Length == start)
                throw new ArgumentOutOfRangeException("startIndex", "Index was out of range. Must be non-negative and less than the size of the collection.");
            if (value[0] == '-')
                throw new ArgumentException("String cannot contain a minus sign if the base is not 10.");
            ulong n = 0;
            for (int i = start; i < value.Length; i++)
            {
                int d = Digit(value[i]);
                if (d >= fromBase)
                    throw new FormatException(i == start ? "Could not find any recognizable digits." : "Additional non-parsable characters are at the end of the string.");
                if (n > (max - (ulong)d) / (ulong)fromBase)
                    throw new OverflowException(max == UInt32.MaxValue ? "Value was either too large or too small for a UInt32." : "Value was either too large or too small for a UInt64.");
                n = n * (ulong)fromBase + (ulong)d;
            }
            return n;
        }

        public static int ToInt32(string value) => value == null ? 0 : Int32.Parse(value);
        public static long ToInt64(string value) => value == null ? 0 : Int64.Parse(value);
        public static double ToDouble(string value) => value == null ? 0 : Double.Parse(value);
        public static bool ToBoolean(string value) => value != null && Boolean.Parse(value);
        public static int ToInt32(string value, int fromBase) => value == null ? 0 : fromBase == 10 ? Int32.Parse(value) : (int)(uint)Parse(value, fromBase, UInt32.MaxValue);
        public static long ToInt64(string value, int fromBase) => value == null ? 0 : fromBase == 10 ? Int64.Parse(value) : (long)Parse(value, fromBase, UInt64.MaxValue);
        public static string ToString(int value, int toBase) => toBase == 10 ? value.ToString() : Text((uint)value, toBase);
        public static string ToString(long value, int toBase) => toBase == 10 ? value.ToString() : Text((ulong)value, toBase);

        private static string Text(ulong value, int toBase)
        {
            if (toBase != 2 && toBase != 8 && toBase != 16)
                throw new ArgumentException("Invalid Base.");
            string result = "";
            do
            {
                result = "0123456789abcdef"[(int)(value % (ulong)toBase)] + result;
                value /= (ulong)toBase;
            }
            while (value != 0);
            return result;
        }

        /// <summary>To the nearest number, and in the middle to the even one</summary>
        public static int ToInt32(double value)
        {
            double r = Math.Round(value);
            if (!(r >= Int32.MinValue && r <= Int32.MaxValue))
                throw new OverflowException("Value was either too large or too small for an Int32.");
            return (int)r;
        }
    }
}
