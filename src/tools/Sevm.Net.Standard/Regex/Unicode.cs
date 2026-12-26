using System.Globalization;

namespace System.Text.RegularExpressions
{
    /// <summary>Half of a pair of UTF-16 can stand in a pattern as `\ud800`. It is no character, and matches nothing.</summary>
    internal static class Unicode
    {
        internal static int Decode(string s, int at, out int size) => Rune.DecodeAt(s, at, out size);
        internal static int DecodeBefore(string s, int end, out int size) => Rune.DecodeBefore(s, end, out size);

        internal static int SizeAt(string s, int at)
        {
            Rune.DecodeAt(s, at, out int size);
            return size;
        }

        internal static int SizeBefore(string s, int end)
        {
            Rune.DecodeBefore(s, end, out int size);
            return size;
        }

        internal static UnicodeCategory Category(int c) => CharUnicodeInfo.GetUnicodeCategory(c);
        internal static bool IsLetter(int c) => c < 0x80 ? (uint)((c | 32) - 'a') < 26 : Category(c) <= UnicodeCategory.OtherLetter;
        internal static bool IsWhiteSpace(int c) => Rune.IsValid(c) && Rune.IsWhiteSpace(new Rune(c));

        internal static int ToLower(int c)
        {
            if (c < 0x80)
                return c >= 'A' && c <= 'Z' ? c + 32 : c;
            return Rune.IsValid(c) ? Rune.ToLowerInvariant(new Rune(c)).Value : c;
        }
    }
}
