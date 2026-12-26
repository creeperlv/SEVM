using sevmciltcore;

namespace System.Text
{
    /// <summary>Text to bytes and back. In memory, strings are UTF-8 already. What cannot be converted becomes U+FFFD or `?`.</summary>
    public abstract class Encoding
    {
        public static Encoding UTF8 { get; } = new UTF8Encoding(true);
        public static Encoding ASCII { get; } = new ASCIIEncoding();
        public static Encoding Latin1 { get; } = new Latin1Encoding();
        public static Encoding Unicode { get; } = new UnicodeEncoding(false, true);
        public static Encoding BigEndianUnicode { get; } = new UnicodeEncoding(true, true);
        public static Encoding Default => UTF8;

        public abstract string WebName { get; }
        public virtual byte[] GetPreamble() => new byte[0];
        public abstract byte[] GetBytes(string s);
        public virtual int GetByteCount(string s) => GetBytes(s).Length;
        public byte[] GetBytes(char[] chars) => GetBytes(new string(chars));

        public string GetString(byte[] bytes)
        {
            if (bytes == null)
                SevmRuntime.ArgumentNull("bytes");
            return Decode(bytes, 0, bytes.Length);
        }

        public string GetString(byte[] bytes, int index, int count)
        {
            if (bytes == null)
                SevmRuntime.ArgumentNull("bytes");
            if (index < 0)
                SevmRuntime.ArgumentOutOfRange("index");
            if (count < 0)
                SevmRuntime.ArgumentOutOfRange("count");
            if (count > bytes.Length - index)
                SevmRuntime.ArgumentOutOfRange("bytes");
            return Decode(bytes, index, count);
        }

        public int GetBytes(string s, int charIndex, int charCount, byte[] bytes, int byteIndex)
        {
            byte[] all = GetBytes(s.Substring(charIndex, charCount));
            if (all.Length > bytes.Length - byteIndex)
                throw new ArgumentException("The output byte buffer is too small to contain the encoded data.", "bytes");
            Array.Copy(all, 0, bytes, byteIndex, all.Length);
            return all.Length;
        }

        internal abstract string Decode(byte[] bytes, int index, int count);

        public static Encoding GetEncoding(string name)
        {
            if (name == null)
                SevmRuntime.ArgumentNull("name");
            switch (name.ToLowerInvariant())
            {
                case "utf-8":
                case "utf8": return UTF8;
                case "us-ascii":
                case "ascii": return ASCII;
                case "iso-8859-1":
                case "latin1": return Latin1;
                case "utf-16":
                case "utf-16le":
                case "unicode": return Unicode;
                case "utf-16be": return BigEndianUnicode;
                default: throw new ArgumentException("'" + name + "' is not a supported encoding name.", "name");
            }
        }

        public static byte[] Convert(Encoding srcEncoding, Encoding dstEncoding, byte[] bytes) => dstEncoding.GetBytes(srcEncoding.GetString(bytes));
    }

    public class UTF8Encoding : Encoding
    {
        private readonly bool mark, strict;

        public UTF8Encoding() { }
        public UTF8Encoding(bool encoderShouldEmitUTF8Identifier) { mark = encoderShouldEmitUTF8Identifier; }
        public UTF8Encoding(bool encoderShouldEmitUTF8Identifier, bool throwOnInvalidBytes) : this(encoderShouldEmitUTF8Identifier) { strict = throwOnInvalidBytes; }

        public override string WebName => "utf-8";
        public override byte[] GetPreamble() => mark ? new byte[] { 0xEF, 0xBB, 0xBF } : new byte[0];

        public override byte[] GetBytes(string s)
        {
            if (s == null)
                SevmRuntime.ArgumentNull("s");
            var result = new byte[s.Length];
            Memory.Copy(Memory.DataOf(s), Memory.DataOf(result), (ulong)s.Length);
            return result;
        }

        public override int GetByteCount(string s) => s.Length;

        /* How many bytes of a broken character belong together, as the standard and .NET count them */
        private static int Broken(string s, int at)
        {
            int c = s[at], more = c >= 0xC2 && c < 0xE0 ? 1 : c >= 0xE0 && c < 0xF0 ? 2 : c >= 0xF0 && c < 0xF5 ? 3 : 0, n = 1;
            for (; n <= more && at + n < s.Length; n++)
            {
                int low = n == 1 && c == 0xE0 ? 0xA0 : n == 1 && c == 0xF0 ? 0x90 : 0x80, high = n == 1 && c == 0xED ? 0x9F : n == 1 && c == 0xF4 ? 0x8F : 0xBF;
                if (s[at + n] < low || s[at + n] > high)
                    break;
            }
            return n;
        }

        internal override string Decode(byte[] bytes, int index, int count)
        {
            MemPtr p = String.Allocate(count);
            Memory.Copy(Memory.DataOf(bytes) + index, p + 4, (ulong)count);
            string s = Memory.AsString(p);
            StringBuilder b = null;
            int start = 0;
            for (int i = 0, n; i < s.Length; i += n)
            {
                n = 1;
                if (s[i] < 0x80 || Globalization.Unicode.Decode(s, i, out n) != 0xFFFD || n == 3)
                    continue;
                if (strict)
                    throw new ArgumentException("Unable to translate bytes at index " + i + " from specified code page to Unicode.");
                n = Broken(s, i);
                b = b ?? new StringBuilder(count + 8);
                b.Append(s, start, i - start).Append('\uFFFD');
                start = i + n;
            }
            return b == null ? s : b.Append(s, start, s.Length - start).ToString();
        }
    }

    internal class Latin1Encoding : Encoding
    {
        internal virtual int Last => 0xFF;
        public override string WebName => "iso-8859-1";

        public override byte[] GetBytes(string s)
        {
            if (s == null)
                SevmRuntime.ArgumentNull("s");
            var result = new byte[s.Length];
            int length = 0;
            for (int i = 0, n; i < s.Length; i += n)
            {
                int c = Globalization.Unicode.Decode(s, i, out n);
                result[length++] = (byte)(c <= Last ? c : '?');
                if (c >= 0x10000)
                    result[length++] = (byte)'?'; /* two characters in .NET */
            }
            Array.Resize(ref result, length);
            return result;
        }

        internal override string Decode(byte[] bytes, int index, int count)
        {
            var b = new StringBuilder(count + 8);
            for (int i = 0; i < count; i++)
                b.Append(bytes[index + i] <= Last ? (char)bytes[index + i] : '?');
            return b.ToString();
        }
    }

    internal sealed class ASCIIEncoding : Latin1Encoding
    {
        internal override int Last => 0x7F;
        public override string WebName => "us-ascii";
    }

    public class UnicodeEncoding : Encoding
    {
        private readonly bool big, mark;

        public UnicodeEncoding() : this(false, true) { }

        public UnicodeEncoding(bool bigEndian, bool byteOrderMark)
        {
            big = bigEndian;
            mark = byteOrderMark;
        }

        public override string WebName => big ? "utf-16BE" : "utf-16";
        public override byte[] GetPreamble() => !mark ? new byte[0] : big ? new byte[] { 0xFE, 0xFF } : new byte[] { 0xFF, 0xFE };

        private void Put(byte[] to, ref int at, int unit)
        {
            to[at++] = (byte)(big ? unit >> 8 : unit);
            to[at++] = (byte)(big ? unit : unit >> 8);
        }

        public override byte[] GetBytes(string s)
        {
            if (s == null)
                SevmRuntime.ArgumentNull("s");
            var result = new byte[s.Length * 2];
            int length = 0;
            for (int i = 0, n; i < s.Length; i += n)
            {
                int c = Globalization.Unicode.Decode(s, i, out n);
                if (c < 0x10000)
                {
                    Put(result, ref length, c);
                    continue;
                }
                Put(result, ref length, 0xD800 + (c - 0x10000 >> 10));
                Put(result, ref length, 0xDC00 + (c & 0x3FF));
            }
            Array.Resize(ref result, length);
            return result;
        }

        private int Unit(byte[] bytes, int at) => big ? bytes[at] << 8 | bytes[at + 1] : bytes[at] | bytes[at + 1] << 8;

        internal override string Decode(byte[] bytes, int index, int count)
        {
            var b = new StringBuilder(count + 8);
            int end = index + count;
            for (; index + 1 < end; index += 2)
            {
                int c = Unit(bytes, index);
                if (c >= 0xD800 && c < 0xE000)
                {
                    int next = c < 0xDC00 && index + 3 < end ? Unit(bytes, index + 2) : 0;
                    if (next >= 0xDC00 && next < 0xE000)
                    {
                        c = 0x10000 + (c - 0xD800 << 10) + (next - 0xDC00);
                        index += 2;
                    }
                    else
                    {
                        c = 0xFFFD;
                    }
                }
                Globalization.Unicode.Append(b, c);
            }
            if (index < end)
                b.Append('\uFFFD');
            return b.ToString();
        }
    }
}
