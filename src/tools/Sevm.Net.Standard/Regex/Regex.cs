using System.Collections;
using System.Collections.Generic;
using System.Threading;

namespace System.Text.RegularExpressions
{
    [Flags]
    public enum RegexOptions
    {
        None = 0, IgnoreCase = 1, Multiline = 2, ExplicitCapture = 4, Compiled = 8, Singleline = 16, IgnorePatternWhitespace = 32,
        RightToLeft = 64, ECMAScript = 256, CultureInvariant = 512, NonBacktracking = 1024
    }

    public enum RegexParseError
    {
        Unknown, AlternationHasTooManyConditions, AlternationHasMalformedCondition, InvalidUnicodePropertyEscape, MalformedUnicodePropertyEscape,
        UnrecognizedEscape, UnrecognizedControlCharacter, MissingControlCharacter, InsufficientOrInvalidHexDigits, QuantifierOrCaptureGroupOutOfRange,
        UndefinedNamedReference, UndefinedNumberedReference, MalformedNamedReference, UnescapedEndingBackslash, UnterminatedComment,
        InvalidGroupingConstruct, AlternationHasNamedCapture, AlternationHasComment, AlternationHasMalformedReference, AlternationHasUndefinedReference,
        CaptureGroupNameInvalid, CaptureGroupOfZero, UnterminatedBracket, ExclusionGroupNotLast, ReversedCharacterRange, ShorthandClassInCharacterRange,
        InsufficientClosingParentheses, ReversedQuantifierRange, NestedQuantifiersNotParenthesized, QuantifierAfterNothing, InsufficientOpeningParentheses,
        UnrecognizedUnicodeProperty
    }

    /// <summary>The offset is in bytes.</summary>
    public sealed class RegexParseException : ArgumentException
    {
        public RegexParseError Error { get; }
        public int Offset { get; }

        internal RegexParseException(RegexParseError error, int offset, string message) : base(message)
        {
            Error = error;
            Offset = offset;
        }
    }

    public class RegexMatchTimeoutException : TimeoutException
    {
        public string Input { get; } = "";
        public string Pattern { get; } = "";
        public TimeSpan MatchTimeout { get; } = Regex.InfiniteMatchTimeout;

        public RegexMatchTimeoutException() : base("The Regex engine has timed out while trying to match a pattern to an input string. This can occur for many reasons, including very large inputs or excessive backtracking caused by nested quantifiers, back-references and other factors.") { }
        public RegexMatchTimeoutException(string message) : base(message) { }
        public RegexMatchTimeoutException(string message, Exception inner) : base(message, inner) { }

        public RegexMatchTimeoutException(string regexInput, string regexPattern, TimeSpan matchTimeout) : this()
        {
            Input = regexInput;
            Pattern = regexPattern;
            MatchTimeout = matchTimeout;
        }
    }

    public delegate string MatchEvaluator(Match match);

    /// <summary>
    /// The patterns of .NET. Positions and lengths are in bytes, as in all strings here, but `.` and sets match whole
    /// characters, also those that are two `char` in .NET. The names of Unicode blocks (`\p{IsGreek}`) are unknown.
    /// </summary>
    public class Regex
    {
        private sealed class Entry
        {
            internal string Pattern;
            internal RegexOptions Options;
            internal TimeSpan Timeout;
            internal Regex Regex;
        }

        public static readonly TimeSpan InfiniteMatchTimeout = new TimeSpan(0, 0, 0, 0, -1);

        /* What the static methods have used last */
        private static readonly Entry[] cache = new Entry[16];
        private static int cached;

        private readonly string pattern;
        private readonly RegexOptions options;
        private readonly TimeSpan timeout;
        private readonly Program program;
        internal readonly int[] Numbers; /* of each group */
        internal readonly string[] Names;
        private Matcher spare;

        public Regex(string pattern) : this(pattern, RegexOptions.None, InfiniteMatchTimeout) { }
        public Regex(string pattern, RegexOptions options) : this(pattern, options, InfiniteMatchTimeout) { }

        public Regex(string pattern, RegexOptions options, TimeSpan matchTimeout)
        {
            if (pattern == null)
                UrtRuntime.ArgumentNull("pattern");
            const RegexOptions Ecma = RegexOptions.ECMAScript | RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.Compiled | RegexOptions.CultureInvariant;
            if ((int)options < 0 || (int)options >= 2048 || ((int)options & 128) != 0 || ((options & RegexOptions.ECMAScript) != 0 && (options & ~Ecma) != 0))
                UrtRuntime.ArgumentOutOfRange("options");
            if ((options & RegexOptions.NonBacktracking) != 0)
                throw new NotSupportedException("RegexOptions.NonBacktracking is not supported.");
            if (matchTimeout != InfiniteMatchTimeout && (matchTimeout.Ticks <= 0 || matchTimeout.TotalMilliseconds > Int32.MaxValue - 1))
                UrtRuntime.ArgumentOutOfRange("matchTimeout");
            if (matchTimeout != InfiniteMatchTimeout && !Clock.Exists())
                throw new NotSupportedException("This host has no clock.");
            this.pattern = pattern;
            this.options = options;
            timeout = matchTimeout;
            var parser = new Parser(pattern, options);
            Node root = parser.Parse();
            Numbers = new int[parser.Groups.Count];
            Names = new string[Numbers.Length];
            int n = 0;
            foreach (int number in parser.Groups)
            {
                Numbers[n] = number;
                Names[n++] = number.ToString();
            }
            foreach (KeyValuePair<string, int> name in parser.Numbers)
                Names[Array.BinarySearch(Numbers, name.Value)] = name.Key;
            program = new Program(root, Numbers);
        }

        public RegexOptions Options => options;
        public TimeSpan MatchTimeout => timeout;
        public bool RightToLeft => (options & RegexOptions.RightToLeft) != 0;
        public override string ToString() => pattern;
        public string[] GetGroupNames() => (string[])Names.Clone();
        public int[] GetGroupNumbers() => (int[])Numbers.Clone();

        public string GroupNameFromNumber(int i)
        {
            if (i < 0)
                UrtRuntime.ArgumentOutOfRange("i");
            int at = Array.BinarySearch(Numbers, i);
            return at < 0 ? "" : Names[at];
        }

        public int GroupNumberFromName(string name)
        {
            if (name == null)
                UrtRuntime.ArgumentNull("name");
            int at = Slot(name);
            return at < 0 ? -1 : Numbers[at];
        }

        internal int Slot(string name) => Array.IndexOf(Names, name);

        /* ---- matching ---- */

        internal bool Run(string input, int low, int high, int at, int last, out Matcher matcher)
        {
            matcher = Interlocked.Exchange(ref spare, null) ?? new Matcher(program, Numbers.Length);
            long end = timeout == InfiniteMatchTimeout ? 0 : Clock.Now() + timeout.Ticks * 100;
            try
            {
                return matcher.Find(input, low, high, at, last, RightToLeft, end);
            }
            catch (RegexMatchTimeoutException)
            {
                throw new RegexMatchTimeoutException(input, pattern, timeout);
            }
        }

        private void Done(Matcher matcher)
        {
            matcher.Forget();
            Volatile.Write(ref spare, matcher);
        }

        internal Match Find(string input, int low, int high, int at, int last)
        {
            Match result = Run(input, low, high, at, last, out Matcher matcher) ? new Match(this, input, low, high, matcher) : RegularExpressions.Match.Empty;
            Done(matcher);
            return result;
        }

        private static void Check(string input)
        {
            if (input == null)
                UrtRuntime.ArgumentNull("input");
        }

        private int Begin(string input)
        {
            Check(input);
            return RightToLeft ? input.Length : 0;
        }

        private static void CheckStart(string input, int startat)
        {
            Check(input);
            if ((uint)startat > (uint)input.Length)
                UrtRuntime.ArgumentOutOfRange("startat");
        }

        public bool IsMatch(string input) => IsMatch(input, Begin(input));

        public bool IsMatch(string input, int startat)
        {
            CheckStart(input, startat);
            bool result = Run(input, 0, input.Length, startat, startat, out Matcher matcher);
            Done(matcher);
            return result;
        }

        public Match Match(string input) => Match(input, Begin(input));

        public Match Match(string input, int startat)
        {
            CheckStart(input, startat);
            return Find(input, 0, input.Length, startat, startat);
        }

        /// <summary>Anchors match at the ends of this part of the text.</summary>
        public Match Match(string input, int beginning, int length)
        {
            Check(input);
            if ((uint)beginning > (uint)input.Length)
                UrtRuntime.ArgumentOutOfRange("beginning");
            if ((uint)length > (uint)(input.Length - beginning))
                UrtRuntime.ArgumentOutOfRange("length");
            int at = RightToLeft ? beginning + length : beginning;
            return Find(input, beginning, beginning + length, at, at);
        }

        public MatchCollection Matches(string input) => Matches(input, Begin(input));

        public MatchCollection Matches(string input, int startat)
        {
            CheckStart(input, startat);
            return new MatchCollection(this, input, startat);
        }

        public int Count(string input)
        {
            int n = 0;
            for (Match m = Match(input); m.Success; m = m.NextMatch())
                n++;
            return n;
        }

        /* ---- replacing ---- */

        public string Replace(string input, string replacement) => Replace(input, replacement, -1);
        public string Replace(string input, string replacement, int count) => Replace(input, replacement, count, Begin(input));

        public string Replace(string input, string replacement, int count, int startat)
        {
            if (replacement == null)
                UrtRuntime.ArgumentNull("replacement");
            return Replace(input, new Replacement(this, replacement), null, count, startat);
        }

        public string Replace(string input, MatchEvaluator evaluator) => Replace(input, evaluator, -1);
        public string Replace(string input, MatchEvaluator evaluator, int count) => Replace(input, evaluator, count, Begin(input));

        public string Replace(string input, MatchEvaluator evaluator, int count, int startat)
        {
            if (evaluator == null)
                UrtRuntime.ArgumentNull("evaluator");
            return Replace(input, null, evaluator, count, startat);
        }

        private string Replace(string input, Replacement replacement, MatchEvaluator evaluator, int count, int startat)
        {
            if (count < -1)
                throw new ArgumentOutOfRangeException("count", "Count cannot be less than -1.");
            CheckStart(input, startat);
            Match m = count == 0 ? RegularExpressions.Match.Empty : Match(input, startat);
            if (!m.Success)
                return input;
            var b = new StringBuilder(input.Length + 16);
            if (!RightToLeft)
            {
                int at = 0;
                for (; m.Success && count-- != 0; m = m.NextMatch())
                {
                    b.Append(input, at, m.Index - at);
                    at = m.Index + m.Length;
                    if (evaluator != null)
                        b.Append(evaluator(m));
                    else
                        replacement.Append(b, m);
                }
                return b.Append(input, at, input.Length - at).ToString();
            }
            var parts = new List<string>();
            int end = input.Length;
            for (; m.Success && count-- != 0; m = m.NextMatch())
            {
                parts.Add(input.Substring(m.Index + m.Length, end - m.Index - m.Length));
                end = m.Index;
                parts.Add(evaluator != null ? evaluator(m) : m.Result(replacement));
            }
            b.Append(input, 0, end);
            for (int i = parts.Count - 1; i >= 0; i--)
                b.Append(parts[i]);
            return b.ToString();
        }

        public string[] Split(string input) => Split(input, 0);
        public string[] Split(string input, int count) => Split(input, count, Begin(input));

        public string[] Split(string input, int count, int startat)
        {
            if (count < 0)
                throw new ArgumentOutOfRangeException("count", "Count cannot be less than -1.");
            CheckStart(input, startat);
            var parts = new List<string>();
            if (count == 1)
                return new[] { input };
            int at = 0, end = input.Length;
            for (Match m = Match(input, startat); m.Success; m = m.NextMatch())
            {
                parts.Add(RightToLeft ? input.Substring(m.Index + m.Length, end - m.Index - m.Length) : input.Substring(at, m.Index - at));
                at = m.Index + m.Length;
                end = m.Index;
                for (int i = 1; i < Numbers.Length; i++)
                    if (m.Groups.At(i).Success)
                        parts.Add(m.Groups.At(i).Value);
                if (--count == 1)
                    break;
            }
            if (parts.Count == 0)
                return new[] { input };
            parts.Add(RightToLeft ? input.Substring(0, end) : input.Substring(at));
            if (RightToLeft)
                parts.Reverse();
            return parts.ToArray();
        }

        /* ---- static ---- */

        private static Regex Cached(string pattern, RegexOptions options, TimeSpan timeout)
        {
            if (pattern == null)
                UrtRuntime.ArgumentNull("pattern");
            using (new Gate(cache))
            {
                foreach (Entry e in cache)
                    if (e != null && e.Options == options && e.Pattern == pattern && e.Timeout == timeout)
                        return e.Regex;
            }
            var entry = new Entry { Pattern = pattern, Options = options, Timeout = timeout, Regex = new Regex(pattern, options, timeout) };
            using (new Gate(cache))
            {
                cache[cached] = entry;
                cached = (cached + 1) & 15;
            }
            return entry.Regex;
        }

        public static bool IsMatch(string input, string pattern) => Cached(pattern, RegexOptions.None, InfiniteMatchTimeout).IsMatch(input);
        public static bool IsMatch(string input, string pattern, RegexOptions options) => Cached(pattern, options, InfiniteMatchTimeout).IsMatch(input);
        public static bool IsMatch(string input, string pattern, RegexOptions options, TimeSpan matchTimeout) => Cached(pattern, options, matchTimeout).IsMatch(input);
        public static Match Match(string input, string pattern) => Cached(pattern, RegexOptions.None, InfiniteMatchTimeout).Match(input);
        public static Match Match(string input, string pattern, RegexOptions options) => Cached(pattern, options, InfiniteMatchTimeout).Match(input);
        public static Match Match(string input, string pattern, RegexOptions options, TimeSpan matchTimeout) => Cached(pattern, options, matchTimeout).Match(input);
        public static MatchCollection Matches(string input, string pattern) => Cached(pattern, RegexOptions.None, InfiniteMatchTimeout).Matches(input);
        public static MatchCollection Matches(string input, string pattern, RegexOptions options) => Cached(pattern, options, InfiniteMatchTimeout).Matches(input);
        public static MatchCollection Matches(string input, string pattern, RegexOptions options, TimeSpan matchTimeout) => Cached(pattern, options, matchTimeout).Matches(input);
        public static int Count(string input, string pattern) => Cached(pattern, RegexOptions.None, InfiniteMatchTimeout).Count(input);
        public static int Count(string input, string pattern, RegexOptions options) => Cached(pattern, options, InfiniteMatchTimeout).Count(input);
        public static string Replace(string input, string pattern, string replacement) => Cached(pattern, RegexOptions.None, InfiniteMatchTimeout).Replace(input, replacement);
        public static string Replace(string input, string pattern, string replacement, RegexOptions options) => Cached(pattern, options, InfiniteMatchTimeout).Replace(input, replacement);
        public static string Replace(string input, string pattern, string replacement, RegexOptions options, TimeSpan matchTimeout) => Cached(pattern, options, matchTimeout).Replace(input, replacement);
        public static string Replace(string input, string pattern, MatchEvaluator evaluator) => Cached(pattern, RegexOptions.None, InfiniteMatchTimeout).Replace(input, evaluator);
        public static string Replace(string input, string pattern, MatchEvaluator evaluator, RegexOptions options) => Cached(pattern, options, InfiniteMatchTimeout).Replace(input, evaluator);
        public static string Replace(string input, string pattern, MatchEvaluator evaluator, RegexOptions options, TimeSpan matchTimeout) => Cached(pattern, options, matchTimeout).Replace(input, evaluator);
        public static string[] Split(string input, string pattern) => Cached(pattern, RegexOptions.None, InfiniteMatchTimeout).Split(input);
        public static string[] Split(string input, string pattern, RegexOptions options) => Cached(pattern, options, InfiniteMatchTimeout).Split(input);
        public static string[] Split(string input, string pattern, RegexOptions options, TimeSpan matchTimeout) => Cached(pattern, options, matchTimeout).Split(input);

        public static string Escape(string str)
        {
            if (str == null)
                UrtRuntime.ArgumentNull("str");
            var b = new StringBuilder(str.Length + 8);
            int start = 0;
            for (int i = 0; i < str.Length; i++)
            {
                char c = str[i];
                int white = "\n\r\t\f".IndexOf(c);
                if (white < 0 && "\\*+?|{[()^$.# ".IndexOf(c) < 0)
                    continue;
                b.Append(str, start, i - start).Append('\\').Append(white < 0 ? c : "nrtf"[white]);
                start = i + 1;
            }
            return start == 0 ? str : b.Append(str, start, str.Length - start).ToString();
        }

        public static string Unescape(string str)
        {
            if (str == null)
                UrtRuntime.ArgumentNull("str");
            return str.IndexOf('\\') < 0 ? str : new Parser(str, RegexOptions.None).Unescape();
        }
    }
}
