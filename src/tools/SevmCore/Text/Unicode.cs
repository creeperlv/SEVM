using System.Text;

namespace System.Globalization
{
    public enum UnicodeCategory
    {
        UppercaseLetter, LowercaseLetter, TitlecaseLetter, ModifierLetter, OtherLetter, NonSpacingMark, SpacingCombiningMark, EnclosingMark,
        DecimalDigitNumber, LetterNumber, OtherNumber, SpaceSeparator, LineSeparator, ParagraphSeparator, Control, Format, Surrogate, PrivateUse,
        ConnectorPunctuation, DashPunctuation, OpenPunctuation, ClosePunctuation, InitialQuotePunctuation, FinalQuotePunctuation, OtherPunctuation,
        MathSymbol, CurrencySymbol, ModifierSymbol, OtherSymbol, OtherNotAssigned
    }

    public static class CharUnicodeInfo
    {
        public static UnicodeCategory GetUnicodeCategory(char ch) => Unicode.Category(ch);

        public static UnicodeCategory GetUnicodeCategory(int codePoint)
        {
            if (codePoint < 0 || codePoint > 0x10FFFF)
                SevmRuntime.ArgumentOutOfRange("codePoint");
            return Unicode.Category(codePoint);
        }

        /// <summary>The character that begins at this byte.</summary>
        public static UnicodeCategory GetUnicodeCategory(string s, int index) => Unicode.Category(Rune.GetRuneAt(s, index).Value);
    }

    /* The tables are unpacked at the start of a program that can use them. */

    internal static class PackedNumbers
    {
        internal static int Digit(char c) => c < '\\' ? c - 35 : c - 36;

        internal static int Next(string s, ref int at)
        {
            int value = 0, unit = 1, d;
            while ((d = Digit(s[at++])) >= 45)
            {
                value += (d - 45) * unit;
                unit *= 45;
            }
            return value + d * unit;
        }
    }

    internal static class UnicodeCategories
    {
        private static readonly int[] starts = new int[UnicodeData.Ranges];
        private static readonly byte[] categories = Unpack();

        private static byte[] Unpack()
        {
            var result = new byte[UnicodeData.Ranges];
            int start = 0, at = 0;
            for (int i = 0; i < result.Length; i++)
            {
                starts[i] = start;
                result[i] = (byte)PackedNumbers.Digit(UnicodeData.Categories[at++]);
                start += PackedNumbers.Next(UnicodeData.Categories, ref at);
            }
            return result;
        }

        internal static UnicodeCategory Of(int c)
        {
            int low = 0, high = starts.Length - 1;
            while (low < high)
            {
                int middle = (low + high + 1) >> 1;
                if (starts[middle] <= c)
                    low = middle;
                else
                    high = middle - 1;
            }
            return (UnicodeCategory)categories[low];
        }
    }

    internal static class UnicodeCases
    {
        private static int next;
        internal static readonly int[] Lower = Unpack(), Upper = Unpack(); /* start, end, step, change of each run */

        private static int Number() => PackedNumbers.Next(UnicodeData.Cases, ref next);

        private static int[] Unpack()
        {
            var runs = new int[UnicodeData.Runs * 4];
            int n = 0, end = 0;
            while (true)
            {
                int start = Number();
                if (start > 0x10FFFF)
                    break;
                start += end;
                int step = Number() + 1, count = Number(), change = Number();
                end = start + step * (count - 1);
                runs[n++] = start;
                runs[n++] = end;
                runs[n++] = step;
                runs[n++] = (change & 1) != 0 ? -(change >> 1) : change >> 1;
            }
            Array.Resize(ref runs, n);
            return runs;
        }

        internal static int Map(int[] runs, int c)
        {
            int low = 0, high = runs.Length / 4 - 1;
            while (low <= high)
            {
                int middle = (low + high) >> 1, r = middle * 4;
                if (c < runs[r])
                    high = middle - 1;
                else if (c > runs[r + 1])
                    low = middle + 1;
                else
                    return (c - runs[r]) % runs[r + 2] == 0 ? c + runs[r + 3] : c;
            }
            return c;
        }
    }

    internal static class Unicode
    {
        internal static UnicodeCategory Category(int c) => UnicodeCategories.Of(c);

        internal static int ToLower(int c)
        {
            if (c < 0x80)
                return c >= 'A' && c <= 'Z' ? c + 32 : c;
            return UnicodeCases.Map(UnicodeCases.Lower, c);
        }

        internal static int ToUpper(int c)
        {
            if (c < 0x80)
                return c >= 'a' && c <= 'z' ? c - 32 : c;
            return UnicodeCases.Map(UnicodeCases.Upper, c);
        }

        internal static bool IsLetter(int c) => c < 0x80 ? (uint)((c | 32) - 'a') < 26 : Category(c) <= UnicodeCategory.OtherLetter;
        internal static bool IsDigit(int c) => c < 0x80 ? (uint)(c - '0') < 10 : Category(c) == UnicodeCategory.DecimalDigitNumber;
        internal static bool IsUpper(int c) => c < 0x80 ? (uint)(c - 'A') < 26 : Category(c) == UnicodeCategory.UppercaseLetter;
        internal static bool IsLower(int c) => c < 0x80 ? (uint)(c - 'a') < 26 : Category(c) == UnicodeCategory.LowercaseLetter;

        internal static bool IsWhiteSpace(int c)
        {
            if (c < 0x100)
                return c == ' ' || (c >= '\t' && c <= '\r') || c == 0x85 || c == 0xA0;
            return c == 0x1680 || (c >= 0x2000 && c <= 0x200A) || c == 0x2028 || c == 0x2029 || c == 0x202F || c == 0x205F || c == 0x3000;
        }

        /* ---- UTF-8 ---- */

        /// <summary>The character at `at`, and its size. A byte that begins none counts as U+FFFD with size 1.</summary>
        internal static int Decode(string s, int at, out int size)
        {
            int c = s[at], left = s.Length - at;
            size = 1;
            if (c < 0x80)
                return c;
            if (c >= 0xC2 && c < 0xE0 && left > 1 && (s[at + 1] & 0xC0) == 0x80)
            {
                size = 2;
                return (c & 0x1F) << 6 | (s[at + 1] & 0x3F);
            }
            if (c >= 0xE0 && c < 0xF0 && left > 2 && (s[at + 1] & 0xC0) == 0x80 && (s[at + 2] & 0xC0) == 0x80)
            {
                int v = (c & 0x0F) << 12 | (s[at + 1] & 0x3F) << 6 | (s[at + 2] & 0x3F);
                if (v >= 0x800 && (v < 0xD800 || v >= 0xE000))
                {
                    size = 3;
                    return v;
                }
            }
            if (c >= 0xF0 && c < 0xF5 && left > 3 && (s[at + 1] & 0xC0) == 0x80 && (s[at + 2] & 0xC0) == 0x80 && (s[at + 3] & 0xC0) == 0x80)
            {
                int v = (c & 0x07) << 18 | (s[at + 1] & 0x3F) << 12 | (s[at + 2] & 0x3F) << 6 | (s[at + 3] & 0x3F);
                if (v >= 0x10000 && v <= 0x10FFFF)
                {
                    size = 4;
                    return v;
                }
            }
            return 0xFFFD;
        }

        /// <summary>The character that ends before `end`.</summary>
        internal static int DecodeBefore(string s, int end, out int size)
        {
            int at = end - 1;
            while (at > 0 && end - at < 4 && (s[at] & 0xC0) == 0x80)
                at--;
            int c = Decode(s, at, out size);
            if (at + size == end)
                return c;
            size = 1;
            return s[end - 1] < 0x80 ? s[end - 1] : 0xFFFD;
        }

        internal static int SizeOf(int c) => c < 0x80 ? 1 : c < 0x800 ? 2 : c < 0x10000 ? 3 : 4;

        internal static void Append(StringBuilder b, int c)
        {
            if (c < 0x80)
            {
                b.Append((char)c);
                return;
            }
            if (c < 0x800)
            {
                b.AppendByte(0xC0 | c >> 6);
            }
            else
            {
                if (c < 0x10000)
                {
                    b.AppendByte(0xE0 | c >> 12);
                }
                else
                {
                    b.AppendByte(0xF0 | c >> 18);
                    b.AppendByte(0x80 | (c >> 12 & 0x3F));
                }
                b.AppendByte(0x80 | (c >> 6 & 0x3F));
            }
            b.AppendByte(0x80 | (c & 0x3F));
        }
    }
}
