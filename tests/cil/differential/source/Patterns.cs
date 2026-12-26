using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace TextTests
{
    internal static class Patterns
    {
        private static string Try(Func<string> f)
        {
            try { return f(); }
            catch (ArgumentOutOfRangeException e) { return "out of range: " + e.ParamName; } /* .NET adds the value in some places */
            catch (Exception e) { return (e is ArgumentException ? "argument: " : "error: ") + e.Message; }
        }

        private static string Describe(string pattern, string input, RegexOptions options)
        {
            var b = new StringBuilder();
            var regex = new Regex(pattern, options);
            foreach (Match m in regex.Matches(input))
            {
                b.Append(m.Index).Append('+').Append(m.Length).Append("='").Append(m.Value).Append('\'');
                for (int i = 1; i < m.Groups.Count; i++)
                {
                    Group g = m.Groups[regex.GetGroupNumbers()[i]];
                    b.Append(' ').Append(g.Name).Append(g.Success ? "=" : "-");
                    foreach (Capture c in g.Captures)
                        b.Append(c.Index).Append('+').Append(c.Length).Append('\'').Append(c.Value).Append('\'');
                }
                b.Append("; ");
            }
            return b.ToString();
        }

        private static void Match(string pattern, string input, RegexOptions options = RegexOptions.None) =>
            Show.Line(pattern, Try(() => Describe(pattern, input, options)));

        internal static void Run()
        {
            Basics();
            Groups();
            Around();
            Options();
            Unicode();
            Errors();
            Replacing();
            Splitting();
            Api();
            Hard();
        }

        private static void Basics()
        {
            Match("abc", "xabcabcab");
            Match("a.c", "abc a\nc axc");
            Match("a*", "aaabaa");
            Match("a+?", "aaa");
            Match("a??b", "aab");
            Match("a{2}", "aaaaa");
            Match("a{2,}", "aaaaa a");
            Match("a{1,3}?b", "aaaab");
            Match("a{,3}", "a{,3}");
            Match("a{x", "a{x");
            Match("cat|dog|", "a dog cat");
            Match("(cat|category)s", "categorys");
            Match("[abc]+", "xxabcabx");
            Match("[^abc]+", "xxabcabx");
            Match("[a-cx-z]+", "axbycz-w");
            Match("[-a]+", "-a-b");
            Match("[a-]+", "-a-b");
            Match("[]a]+", "]a]b");
            Match("[^]a]+", "]a]bcd");
            Match(@"[\]\-a]+", "]-a]b");
            Match("[a-z-[aeiou]]+", "hello world");
            Match("[a-z-[b-y-[m]]]+", "abmzy");
            Match(@"[\w-[\d]]+", "abc123_x");
            Match(@"[\d-x]+", "12-x3");
            Match(@"\d+", "a12b345");
            Match(@"\D+", "a12b345");
            Match(@"\w+", "hello, big_world 42");
            Match(@"\W+", "hello, big world");
            Match(@"\s+", "a \t\nb");
            Match(@"\S+", "a \t\nbc");
            Match(@"^\w+", "one two\nthree");
            Match(@"\w+$", "one two\n");
            Match(@"\w+\z", "one two\n");
            Match(@"\w+\Z", "one two\n");
            Match(@"\A\w", "ab\nc");
            Match(@"\b\w", "one two-three");
            Match(@"\B\w", "one two");
            Match(@"\bis\b", "this is island is");
            Match(@"\Ga", "aaba");
            Match(@"\x41\u0042\103\t\e\cA\a\f\v", "ABC\t\x1b\x01\a\f\v");
            Match(@"\.\*\\\[\]\(\)\{\}\^\$\|\?\+\/\-", @".*\[](){}^$|?+/-");
            Match("", "ab");
            Match("(?:)", "ab");
            Match("x*", "axb");
            Match("(?:a|ab)(?:c|bcd)(?:d*)", "abcd");
            Match("(?:a*)*", "aab");
            Match("(?:a*)+b", "aab");
            Match("(?:a|b)*?c", "abac");
            Match("(?:ab){2,3}", "abababab");
            Match("(?:ab){2,3}?", "abababab");
            Match("(?:ab){0}c", "abc");
            Match(@"[+-]?\d+(?:\.\d+)?(?:[eE][+-]?\d+)?", "1 -2.5 3e10 +4.25E-3 .5");
            Match(@"""(?:[^""\\]|\\.)*""", "say \"a \\\"b\\\" c\" and \"d\"");
            Match("^.*x", "abxcxd");
            Match("^.*?x", "abxcxd");
            Match(".*c", "abcabc\nabcab");
            Match(@"^*a", "aa");
            Match("a|b|c|d|[e-g]", "gfedcbah");
        }

        private static void Groups()
        {
            Match("(a)(b)?", "abaab");
            Match("(a|b)+", "abba");
            Match("((a)|(b))+", "abba");
            Match("(?<x>a)(b)(?<y>c)(d)", "abcd");
            Match("(?'q'a)(?<3>b)(c)", "abc");
            Match("(?<n>a)|(?<n>b)", "ab");
            Match(@"(\w)\1", "aabbcdd");
            Match(@"(?<c>\w)\k<c>", "aabbcdd");
            Match(@"(?<c>\w)\k'c'\<c>", "aaabbb");
            Match(@"(a)?\1b", "aabb");
            Match(@"(a)\10", "aa0 a\b");
            Match(@"(a)\018", "a\u00018");
            Match(@"(?<2>a)\2(b)\1", "aabb");
            Match("(a*)*", "aab");
            Match("(a*)+", "aab");
            Match("(a*?)*?b", "aab");
            Match("(a?){3}", "a");
            Match("(a|(b))*c", "abac");
            Match("(?:(a)|b)*", "ab");
            Match("(?>a+)b", "aaab");
            Match("(?>a+)ab", "aaab");
            Match("(?>(a)|ab)(c|b)", "abc");
            Match(@"^(?:(?<o>\()|(?<-o>\))|[^()])*(?(o)(?!))$", "(a(b)c)(d)");
            Match(@"^(?:(?<o>\()|(?<-o>\))|[^()])*(?(o)(?!))$", "(a(b)c(d)");
            Match(@"(?:(?<open>\()|(?<in-open>\))|\w)+", "(a(bc)d)");
            Match(@"(?<a>x)(?<b-a>y+)z", "xyyz");
            Match(@"(?<a>x)(?<-a>y)(?(a)n|z)", "xyz");
            Match(@"(a)?(?(1)b|c)", "abcb");
            Match(@"(?<q>"")?\w+(?(q)""|;)", "\"abc\" abc; \"abc;");
            Match("(?(a)ab|cd)", "abcdab");
            Match("(?(?=a)ab|cd)", "abcdab");
            Match("(?(?!a)cd|ab)", "abcdab");
            Match("(?((a))ab|cd)", "abcdab");
            Match("(?(x)a)", "ba");
            Match("(?(z)a|b)(?<z>c)?", "abc");
            Match("(((((((((((a)))))))))))\\11", "aa");
        }

        private static void Around()
        {
            Match(@"\w+(?=;)", "ab; cd ef;");
            Match(@"\w+(?!;)\b", "ab; cd ef;");
            Match(@"(?<=\$)\d+", "$12 34 $56");
            Match(@"(?<!\$)\b\d+", "$12 34 $56");
            Match(@"(?<=(\w)(\w+))x", "abcx");
            Match(@"(?<=a.*)b", "a123b45b");
            Match(@"(?<=^|,)[^,]*", "a,,b");
            Match(@"(?=(a+))a*b\1", "baaabac");
            Match(@"(?=(a))ab", "ab");
            Match(@"(?!(a)b)\w", "abac");
            Match(@"(?<=(?<k>\d)\k<k>)x", "11x12x");
            Match(@"(?<=\k<k>(?<k>\d))x", "11x12x");
            Match(@"(?<=ab|c)d", "abdcdd");
            Match(@"\d{1,3}(?=(\d{3})+\b)", "1234567 12");
            Match(@"(?<=(?=b)..)c", "bac abc");
            Match(@"(?<=\Ga)a", "aaa");
            Match("(?:(?=(a))a)+b", "aab");
            Match(@"(?<!^)(?=[A-Z])", "camelCaseWord");
        }

        private static void Options()
        {
            Match("abc", "ABC aBc", RegexOptions.IgnoreCase);
            Match("[a-c]+", "ABCD", RegexOptions.IgnoreCase);
            Match("[^a-c]+", "ABCD", RegexOptions.IgnoreCase);
            Match(@"(\w)\1", "aA bB", RegexOptions.IgnoreCase);
            Match("^a$", "a\nb\na", RegexOptions.Multiline);
            Match("^", "a\nb\n", RegexOptions.Multiline);
            Match("$", "a\nb\n", RegexOptions.Multiline);
            Match("$", "a\nb\n");
            Match("a.b", "a\nb", RegexOptions.Singleline);
            Match("(a)(?<x>b)", "ab", RegexOptions.ExplicitCapture);
            Match(" a b # c\n [ ] c (?# d ) + ", "ab c ab ccc", RegexOptions.IgnorePatternWhitespace);
            Match("a (?x) b c (?-x) d", "a bc d");
            Match("a(?i)b|c", "aB C ab c");
            Match("a(?i:b)c", "aBc aBC");
            Match("(?i)a(?-i)b", "Ab AB ab");
            Match("(?s).(?-s).", "\na\n\n");
            Match("(?m:^)a", "a\na");
            Match("(?n)(a)(?<b>b)(?-n)(c)", "abc");
            Match("(a(?i)b)c", "aBc aBC");
            Match(@"\d+", "a12b345", RegexOptions.RightToLeft);
            Match(@"(\w)(\w)?", "abcde", RegexOptions.RightToLeft);
            Match("a*?b", "aaab", RegexOptions.RightToLeft);
            Match("(a|ab)(c|bcd)?", "abcd", RegexOptions.RightToLeft);
            Match(@"\w+(?=;)", "ab; cd;", RegexOptions.RightToLeft);
            Match(@"\1(a)", "aaa", RegexOptions.RightToLeft);
            Match("", "ab", RegexOptions.RightToLeft);
            Match("^ab", "abab", RegexOptions.RightToLeft);
            Match(@"\w\d\s", "a1 é١\u2003", RegexOptions.ECMAScript);
            Match(@"(\1a)+", "aaa", RegexOptions.ECMAScript);
            Match(@"(a)\12", "a\n aa2", RegexOptions.ECMAScript);
            Match(@"[\W]+[\D]", "ab, 1", RegexOptions.ECMAScript);
            Match("a", "a", RegexOptions.Compiled | RegexOptions.CultureInvariant);
            Show.Line("options", Try(() => new Regex("a", (RegexOptions)4096).ToString()) + Try(() => new Regex("a", RegexOptions.ECMAScript | RegexOptions.RightToLeft).ToString()) + Try(() => new Regex(null).ToString()));
        }

        /* Without positions: SEVM counts bytes */
        private static void Characters(string pattern, string input, RegexOptions options = RegexOptions.None) =>
            Show.Line(pattern, Try(() => string.Join("|", Regex.Matches(input, pattern, options).Select(m => m.Value + (m.Groups.Count > 1 ? "(" + m.Groups[1].Value + ")" : "")))));

        private static void Unicode()
        {
            Characters("é", "café É é");
            Characters("é", "café É é", RegexOptions.IgnoreCase);
            Characters("ß|σ|k", "ẞß Σςσ KkK", RegexOptions.IgnoreCase);
            Characters("[ß-é]+", "ÀßÉáZ", RegexOptions.IgnoreCase);
            Characters("[^é]", "aéb→");
            Characters(".", "a→é");
            Characters(".{2}", "→é→é");
            Characters(".*?é", "→é→é");
            Characters("(→|é)+", "→é→é→");
            Characters(@"\w+", "Straße Привет 日本語 x̀ a‿b ½ a·b ١٢ ⅷ");
            Characters(@"\d+", "12 ١٢٣ ½");
            Characters(@"\s", "a\u00a0b\u2003c\u200bd\u0085e");
            Characters(@"\b\w", "élan été");
            Characters(@"\p{Lu}+", "ABÉÜab");
            Characters(@"\P{Lu}+", "ABÉÜab");
            Characters(@"\p{Lu}+", "ABÉÜab", RegexOptions.IgnoreCase);
            Characters(@"[\p{L}\p{Nd}-[a-f]]+", "abcxyz123é");
            Characters(@"\p{P}+|\p{S}+", "a,.+-=€→«»");
            Characters(@"[^\P{L}é]+", "aébc→d");
            Characters(@"\p{Sc}\d+", "€10 $20 £30 #40");
            Characters("(?<=é)→", "é→a→");
            Characters("→é", "a→é→é", RegexOptions.RightToLeft);
            Characters("é+", "aééé", RegexOptions.RightToLeft);
            Characters(@"\u00e9\xe9", "éé");
            Characters("[а-яё]+", "ПРИВЕТ ёжик", RegexOptions.IgnoreCase);
            Characters(@"\ud83d\ude00", "a😀b");
        }

        private static void Errors()
        {
            foreach (string p in new[] {
                "*a", "a**", "a{2}{3}", "a{2,1}", "(a", "a)", "[a", "[b-a]", @"\", @"\3", @"(a)\2", @"\k<x>", @"\y", "(?x", "(?q)", "(?<", "(?<>a)", "(?<1a>b)", "(?<0>b)",
                @"\xg", @"\x1", @"\u12", @"\c", @"\c1", @"\p", @"\p{", @"\p{Xx}", @"\pL", @"[a-\w]", "(?#abc", "(?(1)a|b|c)", "(?(1)a|b)", "(?(x)a|b|c)", "[a-[b]c]", "{2}", "x{99999999999}",
                "(?<a-b>x)", @"\k<7>", "[a-z-[aeiou]x]", "(?<a", @"\k", @"\k<", @"\8", @"[\8]", "(?", "(?:", "(?=", "(?(", "(?i)*", "[]", "[^]", @"\p{L", "a|*", "(*)", @"(?<n>.)\k<n", @"[\x]", @"[z-\d]", "(?<a.b>c)", "(?<=a",
                @"\_", @"[\y]", @"\k{n}", "a{2}?+", "a+?*", "[a-z-[aeiou]", "(?P<n>a)", "(?R)", "(?(?<n>a)b)", "(?(?#c)b)", "(?-)a", "()*", "^*", @"\18", @"\400", "a{", "{", "(?()a)" })
                Show.Line(p, Try(() =>
                {
                    try { return new Regex(p).ToString() + " is a pattern"; }
                    catch (RegexParseException e) { return e.Error + " " + e.Offset + " " + e.Message; }
                }));
        }

        private static void Replacing()
        {
            Show.Line("replace", Regex.Replace("a1b22", @"\d+", "#") + " " + Regex.Replace("abc", "", "-") + " " + Regex.Replace("abc", "x", "-") + " " + Regex.Replace("John Smith", @"(\w+) (\w+)", "$2, $1") + " " + Regex.Replace("John Smith", @"(?<f>\w+) (?<l>\w+)", "${l}, ${f}") + " " + new Regex("a").Replace("aaaa", "b", 2) + " " + new Regex("a").Replace("aaaa", "b", 3, 2) + " " + new Regex("a", RegexOptions.RightToLeft).Replace("aaaa", "b", 2));
            Show.Line("special", Regex.Replace("abcd", "b(c)", "[$&|$`|$'|$+|$_|$$|$0|$1|$2|$10|${1}|${x}|$|$x|${1|$1a]") + Regex.Replace("ab", "(?<n>a)", "${n}${n}") + Regex.Replace("ab", "(a)(z)?", "<$2>"));
            Show.Line("evaluator", Regex.Replace("one two", @"\w+", m => m.Value.ToUpper() + m.Index) + " " + new Regex(@"\w+").Replace("a b c", m => "<" + m + ">", 2) + " " + Regex.Replace("a b c", @"\w", m => m.Index.ToString(), RegexOptions.RightToLeft) + " " + Regex.Replace("ABC", "b", "x", RegexOptions.IgnoreCase));
            Show.Line("result", Regex.Match("John Smith", @"(\w+) (\w+)").Result("$2-$1") + Try(() => System.Text.RegularExpressions.Match.Empty.Result("x")) + Try(() => Regex.Replace("a", "a", (string)null)));
        }

        private static string All(string[] s) => "[" + string.Join("|", s) + "]";

        private static void Splitting()
        {
            Show.Line("split", All(Regex.Split("a, b;c", @"[,;]\s*")) + All(Regex.Split("a1b2c", @"(\d)")) + All(Regex.Split("abc", "")) + All(Regex.Split("abc", "x")) + All(Regex.Split(",a,", ",")) + All(new Regex(",").Split("a,b,c,d", 2)) + All(new Regex(",").Split("a,b,c,d", 3, 3)) + All(new Regex(",", RegexOptions.RightToLeft).Split("a,b,c", 2)) + All(new Regex("(,)", RegexOptions.RightToLeft).Split("a,b,c")) + All(Regex.Split("axbyc", "(x)|(y)")) + All(Regex.Split("camelCaseWord", "(?=[A-Z])")) + All(new Regex(",").Split("a,b", 1)));
            Show.Line("escape", Regex.Escape("a.b*c[d]{e}(f) #g\t\n\\|?+^$-") + " " + Regex.Unescape(@"a\.b\tc\x41\u0042\\") + Try(() => Regex.Unescape(@"a\")) + Regex.Escape("abc"));
        }

        private static void Api()
        {
            var r = new Regex(@"(?<year>\d{4})-(?<month>\d\d)(-(\d\d))?", RegexOptions.CultureInvariant);
            Match m = r.Match("on 2024-05-17 and 2025-12");
            Show.Line("names", string.Join(",", r.GetGroupNames()) + " " + string.Join(",", r.GetGroupNumbers()) + " " + r.GroupNameFromNumber(3) + r.GroupNameFromNumber(9) + "|" + r.GroupNumberFromName("month") + r.GroupNumberFromName("x") + r.GroupNumberFromName("1") + " " + r + " " + r.Options + r.RightToLeft + r.MatchTimeout);
            Show.Line("match", m.Success + " " + m.Name + m.Groups["year"] + m.Groups["month"].Index + m.Groups["none"].Success + m.Groups[77].Success + m.Groups.Count + m.Groups.ContainsKey("year") + m.Groups.TryGetValue("zz", out Group g) + (g == null) + " " + string.Join(",", m.Groups.Keys) + " " + string.Join(",", m.Groups.Values) + " " + m.Captures.Count + m.Groups[1].Captures[0].Value);
            m = m.NextMatch();
            Show.Line("next", m.Value + m.Groups[1].Success + m.Groups[1].Value + "|" + m.Groups[1].Index + m.Groups[1].Captures.Count + m.NextMatch().Success + m.NextMatch().NextMatch().Success + m.NextMatch().Groups.Count + m.NextMatch().Value + "|");
            Show.Line("part", new Regex("^b.$").Match("abcd", 1, 2).ToString() + new Regex("^b").Match("ab", 1).Success + new Regex(@"\Gb").Match("ab", 1).Success + new Regex(@"(?<=a)b").Match("ab", 1).Success + new Regex(@"(?<=a)b").Match("ab", 1, 1).Success + new Regex("b").IsMatch("abc", 2) + new Regex("a").Matches("aaaa", 1).Count + Try(() => new Regex("a").Match("a", 2).Value) + Try(() => new Regex("a").IsMatch(null).ToString()));
            MatchCollection all = Regex.Matches("a1b2c3", @"\d");
            Show.Line("collection", all[1].Value + all.Count + string.Join("", all.Select(x => x.Value)) + all.Cast<Match>().Last().Index + Try(() => all[3].Value) + Regex.Count("aXbX", "x", RegexOptions.IgnoreCase) + Regex.IsMatch("abc", "^A", RegexOptions.IgnoreCase));
            Show.Line("deconstructed", Regex.Match("k=v", "(.)=(.)").Groups is IReadOnlyList<Group> list ? list.Count + list[2].Value : "");
        }

        private static void Hard()
        {
            var b = new StringBuilder();
            for (int i = 0; i < 900; i++)
                b.Append(i % 7 == 0 ? "ab" : "a");
            string s = b.ToString();
            Show.Line("long", Regex.Match(new string('a', 9000), "(?:a|b)*").Length + " " + Regex.Match(s, "(a|b)*$").Groups[1].Captures.Count + " " + Regex.Match(s, "(?:a|ab)*?$").Length + " " + Regex.Matches(s, "ab").Count + " " + Regex.Match(s, "^(?:(?=a)a|b)+$").Length + " " + Regex.Replace(s, "a+", "").Length);
            Show.Line("slow", Regex.IsMatch("aaaaaaaaaaaaab", "^(a+)+$") + " " + Regex.Match("aaaaaaaaaaaa", "(a?){12}a{12}").Value);
            string log = "2024-05-17 12:00:01 [WARN] net.http: timeout after 30s (url=http://example.com/a?b=c)";
            Show.Line("log", Regex.Replace(log, @"^(?<date>[\d-]+) (?<time>[\d:]+) \[(?<level>\w+)\] (?<source>[\w.]+): (?<text>.*?)(?: \((?<args>.*)\))?$", "${level}/${source}/${text}/${args}/${date}"));
            Show.Line("mail", string.Join(" ", Regex.Matches("a@b.c, x.y+z@example.org; no@ @no", @"[\w.+-]+@[\w-]+(?:\.[\w-]+)+").Select(m => m.Value)));
            Show.Line("timeout", Try(() => Regex.IsMatch(new string('a', 60) + "b", "^(a+)+$", RegexOptions.None, TimeSpan.FromMilliseconds(30)).ToString()));
        }
    }
}
