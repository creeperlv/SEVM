using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace TextTests
{
    /* SEVM counts bytes, so this prints no lengths and positions of texts that are not ASCII. */
    internal static class Texts
    {
        private static string Try(Func<string> f)
        {
            try { return f(); }
            catch (ArgumentOutOfRangeException e) { return "out of range: " + e.ParamName; } /* .NET adds the value in some places */
            catch (Exception e) { return (e is ArgumentException ? "argument: " : "error: ") + e.Message; }
        }

        private static string All(IEnumerable<string> s) => "[" + string.Join("|", s) + "]";

        internal static void Run()
        {
            Strings();
            Splits();
            Characters();
            Encodings();
            Patterns.Run();
        }

        private static void Strings()
        {
            string s = "Hello, World";
            Show.Line("case", s.ToUpper() + s.ToLower() + "Straße ÉÀ ωΩ Привет ǅ".ToUpperInvariant() + "Straße ÉÀ ωΩ Привет ǅ İ".ToLowerInvariant() + "x".ToUpper(CultureInfo.InvariantCulture));
            Show.Line("pad", "[" + s.PadLeft(15) + "][" + s.PadRight(15, '.') + "][" + s.PadLeft(3) + "][" + "7".PadLeft(3, '0') + "][" + "ab".PadRight(4, '→') + "]" + Try(() => s.PadLeft(-1)));
            Show.Line("trim", "[" + "  a b\t\n".Trim() + "][" + " a ".TrimStart() + "][" + " a ".TrimEnd() + "][" + "xxaxyx".Trim('x') + "][" + "xyaxy".Trim('x', 'y') + "][" + "→a→".Trim('→') + "][" + "\u00a0\u3000a\u2003".Trim() + "][" + "xax".TrimStart('x') + "][" + "xax".TrimEnd('x', 'a') + "][" + "   ".Trim() + "]");
            Show.Line("index", s.IndexOf('o') + " " + s.IndexOf('o', 5) + " " + s.IndexOf('o', 0, 4) + " " + s.IndexOf("World") + " " + s.IndexOf("WORLD", StringComparison.OrdinalIgnoreCase) + " " + s.LastIndexOf('o') + " " + s.LastIndexOf("o") + " " + s.IndexOfAny(new[] { 'W', ',' }) + " " + s.LastIndexOfAny(new[] { 'l', 'e' }) + " " + s.IndexOfAny(new char[0]) + " " + "a→b".IndexOf('→') + " " + s.IndexOf("") + " " + s.IndexOf('o', 1, 3));
            Show.Line("contains", s.Contains("wor", StringComparison.OrdinalIgnoreCase) + " " + s.StartsWith("HELL", StringComparison.OrdinalIgnoreCase) + s.EndsWith("RLD", StringComparison.InvariantCultureIgnoreCase) + s.EndsWith("RLD", StringComparison.Ordinal) + "ÉA".EndsWith("éa", StringComparison.OrdinalIgnoreCase) + "ÉA".StartsWith("é", StringComparison.OrdinalIgnoreCase) + "x→".EndsWith('→') + "→x".StartsWith('→') + "a→".Contains('→') + "a→".Contains('x'));
            Show.Line("change", s.Insert(5, "!") + " " + s.Remove(5) + " " + s.Remove(1, 3) + " " + s.Replace('l', '→') + " " + "a→b→".Replace('→', '-') + " " + Try(() => s.Insert(20, "x")) + " " + Try(() => s.Remove(3, 20)));
            Show.Line("compare", string.Compare("abc", "ABC", true) + " " + Math.Sign(string.Compare("abc", "abd", StringComparison.OrdinalIgnoreCase)) + Math.Sign(string.Compare("b", "AB", StringComparison.OrdinalIgnoreCase)) + Math.Sign(string.Compare("a", null, true)) + string.Equals("É", "é", StringComparison.OrdinalIgnoreCase) + "a".Equals("A", StringComparison.CurrentCultureIgnoreCase) + "a".Equals("A", StringComparison.Ordinal) + "a".Equals(null, StringComparison.OrdinalIgnoreCase));
            var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["Ärger"] = 1, ["b"] = 2 };
            d["äRGER"] = 3;
            Show.Line("comparer", d.Count + " " + d["ÄRGER"] + d.ContainsKey("B") + StringComparer.Ordinal.Equals("a", "A") + StringComparer.FromComparison(StringComparison.OrdinalIgnoreCase).Equals("a", "A") + StringComparer.InvariantCultureIgnoreCase.Compare("a", "A") + All(new[] { "b", "C", "a", "B" }.OrderBy(x => x, StringComparer.OrdinalIgnoreCase)));
        }

        private static void Splits()
        {
            Show.Line("split", All("a,b,,c,".Split(',')) + All("a,b;c".Split(',', ';')) + All("a b\tc  d".Split()) + All("a b".Split(null)) + All("a, b ,,c ".Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) + All("a, ,b".Split(',', StringSplitOptions.TrimEntries)) + All("a, ,b".Split(',', StringSplitOptions.RemoveEmptyEntries)));
            Show.Line("count", All("a,b,c,d".Split(',', 2)) + All("a,b".Split(',', 1)) + All("a,b".Split(',', 0)) + All(",,a,,b,,c".Split(',', 2, StringSplitOptions.RemoveEmptyEntries)) + All(",,a, ,b,,c".Split(',', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) + All(",a,,".Split(',', 2, StringSplitOptions.RemoveEmptyEntries)) + All(",, ,".Split(',', 3, StringSplitOptions.RemoveEmptyEntries)) + Try(() => All("a".Split(',', -1))));
            Show.Line("texts", All("a<>b<>c".Split("<>")) + All("a<>b--c".Split(new[] { "--", "<>" }, StringSplitOptions.None)) + All("a b".Split("")) + All("abab".Split("ab")) + All("a→b→".Split('→')) + All("a→b;c".Split('→', ';')) + All("a<>b<>c".Split("<>", 2)) + All("".Split(',')) + All("".Split(',', StringSplitOptions.RemoveEmptyEntries)) + All("a b c".Split(new string[0], StringSplitOptions.None)));
            Show.Line("join", string.Join(',', new[] { "a", "b" }) + string.Join(';', 1, 'x', null) + string.Join('-', new List<int> { 1, 2 }));
        }

        private static void Characters()
        {
            uint categories = 17, cases = 17, kinds = 17;
            for (int i = 0; i <= 0x10FFFF; i += i < 0x3000 ? 1 : i < 0x20000 ? 37 : 1009)
            {
                if (!Rune.IsValid(i))
                    continue;
                var r = new Rune(i);
                categories = categories * 31 + (uint)CharUnicodeInfo.GetUnicodeCategory(i);
                cases = (cases * 31 + (uint)Rune.ToUpperInvariant(r).Value) * 31 + (uint)Rune.ToLowerInvariant(r).Value;
                kinds = kinds * 31 + (Rune.IsLetter(r) ? 1u : 0) + (Rune.IsDigit(r) ? 2u : 0) + (Rune.IsUpper(r) ? 4u : 0) + (Rune.IsLower(r) ? 8u : 0) + (Rune.IsWhiteSpace(r) ? 16u : 0) + (Rune.IsControl(r) ? 32u : 0) + (Rune.IsLetterOrDigit(r) ? 64u : 0) + (Rune.IsNumber(r) ? 128u : 0) + (Rune.IsPunctuation(r) ? 256u : 0) + (Rune.IsSymbol(r) ? 512u : 0);
            }
            Show.Line("unicode", categories + " " + cases + " " + kinds);
            var b = new StringBuilder();
            foreach (Rune r in "aé→😀".EnumerateRunes())
                b.Append(r.Value).Append(' ').Append(r.Utf8SequenceLength).Append(r.Utf16SequenceLength).Append(r.IsAscii).Append(r.IsBmp).Append(r).Append(';');
            Show.Line("runes", b.ToString() + new Rune('x') + Rune.ReplacementChar + (new Rune(65) == new Rune('A')) + new Rune(65).CompareTo(new Rune(70)) + new Rune(65).Equals('A') + (new Rune(1) < new Rune(2)) + Rune.GetRuneAt("→a", 0) + Rune.IsValid(0xD800) + Try(() => new Rune(0x110000).ToString()) + "aé→😀".EnumerateRunes().Count());
        }

        private static string Hex(byte[] b) => string.Join("", b.Select(x => x.ToString("x2")));

        private static void Encodings()
        {
            string s = "aé→😀";
            foreach (Encoding e in new[] { Encoding.UTF8, Encoding.ASCII, Encoding.Latin1, Encoding.Unicode, Encoding.BigEndianUnicode })
                Show.Line(e.WebName, Hex(e.GetBytes(s)) + " " + e.GetByteCount(s) + " " + e.GetString(e.GetBytes(s)) + " " + Hex(e.GetPreamble()) + " " + (Encoding.GetEncoding(e.WebName).WebName == e.WebName));
            foreach (var bytes in new[] { new byte[] { 0x61, 0x80, 0x62 }, new byte[] { 0xE2, 0x86 }, new byte[] { 0xE2, 0x86, 0x61 }, new byte[] { 0xC0, 0x80 }, new byte[] { 0xED, 0xA0, 0x80 }, new byte[] { 0xF0, 0x9F, 0x98, 0x61 }, new byte[] { 0xF4, 0x90, 0x80, 0x80 }, new byte[] { 0xFF, 0xFE, 0x41 }, new byte[] { 0x3D, 0xD8, 0x41, 0 } })
                Show.Line("broken", Encoding.UTF8.GetString(bytes) + "," + Encoding.Unicode.GetString(bytes) + "," + Encoding.ASCII.GetString(bytes) + "," + Encoding.Latin1.GetString(bytes));
            Show.Line("part", Encoding.UTF8.GetString(new byte[] { 65, 66, 67, 68 }, 1, 2) + Try(() => Encoding.UTF8.GetString(new byte[2], 1, 2)) + Hex(Encoding.Convert(Encoding.UTF8, Encoding.Unicode, new byte[] { 65, 0xC3, 0xA9 })) + new UTF8Encoding().GetPreamble().Length);
        }
    }
}
