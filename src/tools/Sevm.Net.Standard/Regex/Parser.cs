using System.Collections.Generic;

namespace System.Text.RegularExpressions
{
    /// <summary>A set of characters, as in `[a-z\d-[aeiou]]`.</summary>
    internal sealed class CharSet
    {
        internal const int Space = 30;
        private const int Word = 0x1F | 1 << 5 | 1 << 8 | 1 << 18; /* letters, marks without a width, digits, connectors */

        internal bool Negated, IgnoreCase;
        internal CharSet Without;
        private readonly List<int> ranges = new List<int>();
        private readonly List<int> not = new List<int>(); /* each: everything except these categories */
        private int categories;
        private int[] ascii;

        internal void Add(int from, int to)
        {
            ranges.Add(from);
            ranges.Add(to);
            if (!IgnoreCase)
                return;
            int start = -1, last = -1;
            for (int c = from; c <= to && c < 0x1E944; c++) /* no letter behind these has a case */
            {
                int l = Unicode.ToLower(c);
                if (l == c || (l >= from && l <= to))
                    continue;
                if (l != last + 1)
                {
                    if (start >= 0)
                        AddRange(start, last);
                    start = l;
                }
                last = l;
            }
            if (start >= 0)
                AddRange(start, last);
        }

        private void AddRange(int from, int to)
        {
            ranges.Add(from);
            ranges.Add(to);
        }

        internal void AddCategories(int set, bool negated)
        {
            if (negated)
                not.Add(set);
            else
                categories |= set;
        }

        /// <summary>d, w or s, or a capital letter for all others</summary>
        internal void AddClass(char name, bool ecma)
        {
            bool negated = name < 'a';
            char c = (char)(name | 32);
            if (!ecma)
            {
                AddCategories(c == 'd' ? 1 << 8 : c == 'w' ? Word : 1 << Space, negated);
                return;
            }
            string set = c == 'd' ? "09" : c == 'w' ? "09AZ__az" : "\t\r  ";
            int next = 0;
            for (int i = 0; i < set.Length; i += 2)
            {
                if (!negated)
                    AddRange(set[i], set[i + 1]);
                else if (set[i] > next)
                    AddRange(next, set[i] - 1);
                next = set[i + 1] + 1;
            }
            if (negated)
                AddRange(next, 0x10FFFF);
        }

        internal bool Contains(int c)
        {
            if (c >= 0x80)
                return Find(c);
            if (ascii == null)
            {
                var bits = new int[4];
                for (int i = 0; i < 0x80; i++)
                    if (Find(i))
                        bits[i >> 5] |= 1 << (i & 31);
                ascii = bits;
            }
            return (ascii[c >> 5] >> (c & 31) & 1) != 0;
        }

        /* Runs once for each set before threads can share it. */
        internal void Prepare()
        {
            Contains(0);
            Without?.Prepare();
        }

        private bool Find(int c) => Any(c) != Negated && (Without == null || !Without.Contains(c));

        private bool Any(int c)
        {
            int l = IgnoreCase ? Unicode.ToLower(c) : c;
            for (int i = 0; i < ranges.Count; i += 2)
                if ((c >= ranges[i] && c <= ranges[i + 1]) || (l >= ranges[i] && l <= ranges[i + 1]))
                    return true;
            if (categories == 0 && not.Count == 0)
                return false;
            int bits = 1 << (int)Unicode.Category(c) | (Unicode.IsWhiteSpace(c) ? 1 << Space : 0);
            if ((categories & bits) != 0)
                return true;
            for (int i = 0; i < not.Count; i++)
                if ((not[i] & bits) == 0)
                    return true;
            return false;
        }

        internal static bool IsWord(int c, bool ecma)
        {
            if (c < 0x80)
                return (uint)((c | 32) - 'a') < 26 || (uint)(c - '0') < 10 || c == '_';
            return !ecma && (Word >> (int)Unicode.Category(c) & 1) != 0;
        }
    }

    internal enum NodeKind
    {
        Empty, Nothing, Char, Any, All, Set, Sequence, Choice, Loop, Capture, Atomic, Look, NotLook, Reference, IfGroup, IfMatch,
        Start, End, EndOrNewLine, LineStart, LineEnd, Last, Boundary, NotBoundary
    }

    internal sealed class Node
    {
        internal NodeKind Kind;
        internal bool Backwards, IgnoreCase, Lazy, Ecma;
        internal int Value, Other = -1, Min, Max; /* character or group; the group to remove; repetitions */
        internal CharSet Set;
        internal List<Node> Children;

        internal Node(NodeKind kind, RegexOptions options)
        {
            Kind = kind;
            Backwards = (options & RegexOptions.RightToLeft) != 0;
            IgnoreCase = (options & RegexOptions.IgnoreCase) != 0;
            Ecma = (options & RegexOptions.ECMAScript) != 0;
        }

        internal Node Add(Node child)
        {
            Children = Children ?? new List<Node>();
            Children.Add(child);
            return this;
        }

        internal bool IsOneCharacter => Kind == NodeKind.Char || Kind == NodeKind.Any || Kind == NodeKind.All || Kind == NodeKind.Set;
    }

    /// <summary>Reads a pattern twice: the first time only to find the groups, because `\1` and `\k` can stand before them.</summary>
    internal sealed class Parser
    {
        private const string CategoryNames = "LuLlLtLmLoMnMcMeNdNlNoZsZlZpCcCfCsCoPcPdPsPePiPfPoSmScSkSoCn";

        private readonly string text;
        private readonly RegexOptions first;
        private RegexOptions options;
        private int at, unnamed;
        private bool looking; /* the first time */

        internal readonly List<string> Names = new List<string>(); /* in the order of the pattern */
        internal readonly Dictionary<string, int> Numbers = new Dictionary<string, int>();
        internal readonly SortedSet<int> Groups = new SortedSet<int>();

        internal Parser(string pattern, RegexOptions options)
        {
            text = pattern;
            first = options;
        }

        internal Node Parse()
        {
            looking = true;
            Groups.Add(0);
            Pass();
            /* Names get the numbers that are free, in order. */
            int next = 1;
            foreach (string name in Names)
            {
                while (Groups.Contains(next))
                    next++;
                Groups.Add(next);
                Numbers[name] = next;
            }
            looking = false;
            return new Node(NodeKind.Capture, first).Add(Pass());
        }

        private Node Pass()
        {
            options = first;
            at = 0;
            unnamed = 1;
            Node result = Choice();
            if (at < text.Length)
            {
                at++;
                throw Error(RegexParseError.InsufficientOpeningParentheses, "Too many )'s.");
            }
            return result;
        }

        /* ---- helpers ---- */

        private Exception Error(RegexParseError error, string message) => ErrorAt(error, at, message);

        private Exception ErrorAt(RegexParseError error, int offset, string message) =>
            new RegexParseException(error, offset, "Invalid pattern '" + text + "' at offset " + offset + ". " + message);

        private bool Has(RegexOptions option) => (options & option) != 0;
        private int Left => text.Length - at;
        private bool Next(char c) => at < text.Length && text[at] == c;

        private bool Skip(char c)
        {
            if (!Next(c))
                return false;
            at++;
            return true;
        }

        private int Character()
        {
            int c = Unicode.Decode(text, at, out int size);
            at += size;
            return c;
        }

        private void Blank()
        {
            while (at < text.Length)
            {
                if (Has(RegexOptions.IgnorePatternWhitespace))
                {
                    int c = Unicode.Decode(text, at, out int size);
                    if (Unicode.IsWhiteSpace(c))
                    {
                        at += size;
                        continue;
                    }
                    if (c == '#')
                    {
                        while (at < text.Length && text[at] != '\n')
                            at++;
                        continue;
                    }
                }
                if (Left < 3 || text[at] != '(' || text[at + 1] != '?' || text[at + 2] != '#')
                    return;
                at = text.IndexOf(')', at);
                if (at < 0)
                {
                    at = text.Length;
                    throw Error(RegexParseError.UnterminatedComment, "Unterminated (?#...) comment.");
                }
                at++;
            }
        }

        private int Number()
        {
            long n = 0;
            while (at < text.Length && Char.IsDigit(text[at]))
            {
                n = n * 10 + (text[at++] - '0');
                if (n > Int32.MaxValue)
                    throw Error(RegexParseError.QuantifierOrCaptureGroupOutOfRange, "Quantifier and capture group numbers must be less than or equal to Int32.MaxValue.");
            }
            return (int)n;
        }

        private string Name()
        {
            int start = at;
            while (at < text.Length && CharSet.IsWord(Unicode.Decode(text, at, out int size), false))
                at += size;
            return text.Substring(start, at - start);
        }

        private bool IsGroup(int number) => looking || Groups.Contains(number);

        /* ---- the structure ---- */

        private Node Choice()
        {
            Node result = Sequence();
            if (!Next('|'))
                return result;
            result = new Node(NodeKind.Choice, options).Add(result);
            while (Skip('|'))
                result.Add(Sequence());
            return result;
        }

        private Node Sequence()
        {
            var result = new Node(NodeKind.Sequence, options);
            while (true)
            {
                Blank();
                if (at >= text.Length || text[at] == '|' || text[at] == ')')
                    return result;
                Node item = Item();
                if (item == null)
                    continue; /* (?i) */
                Blank();
                if (IsQuantifier())
                    item = Quantified(item);
                result.Add(item);
            }
        }

        private bool IsQuantifier()
        {
            if (at >= text.Length)
                return false;
            char c = text[at];
            if (c != '{')
                return c == '*' || c == '+' || c == '?';
            int i = at + 1;
            while (i < text.Length && Char.IsDigit(text[i]))
                i++;
            if (i == at + 1 || i == text.Length)
                return false;
            if (text[i] == ',')
                for (i++; i < text.Length && Char.IsDigit(text[i]);)
                    i++;
            return i < text.Length && text[i] == '}';
        }

        private Node Quantified(Node item)
        {
            int min = 0, max = Int32.MaxValue;
            char c = text[at++];
            if (c == '+')
            {
                min = 1;
            }
            else if (c == '?')
            {
                max = 1;
            }
            else if (c == '{')
            {
                min = max = Number();
                if (Skip(','))
                    max = Next('}') ? Int32.MaxValue : Number();
                at++;
            }
            Blank();
            bool lazy = Skip('?');
            if (min > max)
                throw Error(RegexParseError.ReversedQuantifierRange, "Illegal {x,y} with x > y.");
            Blank();
            if (IsQuantifier())
            {
                at++;
                throw Error(RegexParseError.NestedQuantifiersNotParenthesized, "Nested quantifier '" + text[at - 1] + "'.");
            }
            if (max == 0)
                return new Node(NodeKind.Empty, options);
            if (min == 1 && max == 1)
                return item;
            return new Node(NodeKind.Loop, options) { Min = min, Max = max, Lazy = lazy }.Add(item);
        }

        private Node Item()
        {
            bool quantifier = IsQuantifier();
            int c = Character();
            if (quantifier)
                throw Error(RegexParseError.QuantifierAfterNothing, "Quantifier '" + (char)c + "' following nothing.");
            switch (c)
            {
                case '(':
                    RegexOptions outer = options;
                    Node group = Group();
                    if (group == null)
                        return null; /* the options hold until the end of the group around it */
                    options = outer;
                    return group;
                case '[': return SetNode(Set());
                case '.': return new Node(Has(RegexOptions.Singleline) ? NodeKind.All : NodeKind.Any, options);
                case '^': return new Node(Has(RegexOptions.Multiline) ? NodeKind.LineStart : NodeKind.Start, options);
                case '$': return new Node(Has(RegexOptions.Multiline) ? NodeKind.LineEnd : NodeKind.EndOrNewLine, options);
                case '\\': return Escape();
                default: return One(c);
            }
        }

        private Node One(int c) => new Node(NodeKind.Char, options) { Value = Has(RegexOptions.IgnoreCase) ? Unicode.ToLower(c) : c };

        private Node SetNode(CharSet set) => new Node(NodeKind.Set, options) { Set = set };

        /* ---- groups ---- */

        private Exception NoGroup() => Error(RegexParseError.InvalidGroupingConstruct, "Unrecognized grouping construct.");

        private Node Rest(Node group)
        {
            group.Add(Choice());
            if (!Skip(')'))
                throw Error(RegexParseError.InsufficientClosingParentheses, "Not enough )'s.");
            return group;
        }

        private Node Unnamed()
        {
            if (Has(RegexOptions.ExplicitCapture))
                return new Node(NodeKind.Sequence, options);
            if (looking)
                Groups.Add(unnamed);
            return new Node(NodeKind.Capture, options) { Value = unnamed++ };
        }

        /* After `(`. Null for `(?i)`. */
        private Node Group()
        {
            if (!Next('?'))
                return Rest(Unnamed());
            if (Left > 1 && text[at + 1] == ')')
                return Rest(Unnamed()); /* `(?)`: a quantifier after nothing */
            at++;
            if (Left == 0)
                throw NoGroup();
            char c = text[at++];
            switch (c)
            {
                case ':': return Rest(new Node(NodeKind.Sequence, options));
                case '>': return Rest(new Node(NodeKind.Atomic, options));
                case '=':
                case '!':
                    options &= ~RegexOptions.RightToLeft;
                    return Rest(new Node(c == '=' ? NodeKind.Look : NodeKind.NotLook, options));
                case '(': return Condition();
                case '<':
                case '\'':
                    if (Left == 0)
                        throw NoGroup();
                    if (c == '<' && (text[at] == '=' || text[at] == '!'))
                    {
                        options |= RegexOptions.RightToLeft;
                        return Rest(new Node(text[at++] == '=' ? NodeKind.Look : NodeKind.NotLook, options));
                    }
                    return Named(c == '<' ? '>' : '\'');
            }
            at--;
            bool off = false;
            for (; at < text.Length; at++)
            {
                c = text[at];
                RegexOptions o = RegexOptions.None;
                switch ((char)(c | 32))
                {
                    case 'i': o = RegexOptions.IgnoreCase; break;
                    case 'm': o = RegexOptions.Multiline; break;
                    case 'n': o = RegexOptions.ExplicitCapture; break;
                    case 's': o = RegexOptions.Singleline; break;
                    case 'x': o = RegexOptions.IgnorePatternWhitespace; break;
                }
                if (c == '-' || c == '+')
                    off = c == '-';
                else if (o == RegexOptions.None)
                    break;
                else if (off)
                    options &= ~o;
                else
                    options |= o;
            }
            if (Skip(')'))
                return null;
            if (Skip(':'))
                return Rest(new Node(NodeKind.Sequence, options));
            if (at < text.Length)
                Character();
            throw NoGroup();
        }

        private Exception BadName() => Error(RegexParseError.CaptureGroupNameInvalid, "Invalid group name: Group names must begin with a word character.");

        /* A name or number, or -1 */
        private int GroupHere(bool define)
        {
            if (at < text.Length && Char.IsDigit(text[at]))
            {
                int n = Number();
                if (define)
                    Groups.Add(n);
                else if (!IsGroup(n))
                    throw Error(RegexParseError.UndefinedNumberedReference, "Reference to undefined group number " + n + ".");
                return n;
            }
            string name = Name();
            if (name.Length == 0)
                return -1;
            if (looking)
            {
                if (define && !Names.Contains(name))
                    Names.Add(name);
                return 0;
            }
            if (!Numbers.TryGetValue(name, out int number))
                throw Error(RegexParseError.UndefinedNamedReference, "Reference to undefined group name '" + name + "'.");
            return number;
        }

        private Node Named(char close)
        {
            int number = -1, other = -1, start = at;
            if (!Next('-'))
            {
                number = GroupHere(true);
                if (number < 0)
                    throw BadName();
                if (Left == 0)
                    throw NoGroup();
                if (text[at] != close && text[at] != '-')
                    throw BadName();
                if (number == 0 && Char.IsDigit(text[start]))
                    throw Error(RegexParseError.CaptureGroupOfZero, "Capture number cannot be zero.");
            }
            if (Skip('-'))
            {
                other = GroupHere(false);
                if (other < 0)
                    throw BadName();
                if (Left == 0)
                    throw NoGroup();
                if (text[at] != close)
                    throw BadName();
            }
            at++;
            return Rest(new Node(NodeKind.Capture, options) { Value = number, Other = other });
        }

        /* After `(?(` */
        private Node Condition()
        {
            Node result = null;
            int start = at;
            if (at < text.Length && Char.IsDigit(text[at]))
            {
                int n = Number();
                if (!Next(')'))
                    throw Error(RegexParseError.AlternationHasMalformedReference, "Conditional alternation is missing a closing parenthesis after the group number " + n + ".");
                at++;
                if (!IsGroup(n))
                    throw Error(RegexParseError.AlternationHasUndefinedReference, "Conditional alternation refers to an undefined group number " + n + ".");
                result = new Node(NodeKind.IfGroup, options) { Value = n };
            }
            else
            {
                string name = Name();
                if (name.Length != 0 && Next(')') && (looking ? Names.Contains(name) : Numbers.ContainsKey(name)))
                {
                    at++;
                    result = new Node(NodeKind.IfGroup, options) { Value = looking ? 0 : Numbers[name] };
                }
            }
            if (result == null)
            {
                at = start - 1; /* the condition is a pattern in parentheses */
                if (Left > 2 && text[at + 1] == '?')
                {
                    if (text[at + 2] == '#')
                        throw ErrorAt(RegexParseError.AlternationHasComment, at, "Alternation conditions cannot be comments.");
                    if (text[at + 2] == '\'' || (Left > 3 && text[at + 2] == '<' && text[at + 3] != '!' && text[at + 3] != '='))
                        throw ErrorAt(RegexParseError.AlternationHasNamedCapture, at, "Alternation conditions do not capture and cannot be named.");
                }
                at++;
                RegexOptions outer = options;
                options &= ~RegexOptions.RightToLeft;
                Node condition;
                if (Next('?'))
                    condition = Group() ?? new Node(NodeKind.Empty, options);
                else
                    condition = Rest(new Node(NodeKind.Sequence, options));
                options = outer;
                result = new Node(NodeKind.IfMatch, options).Add(condition);
            }
            result.Add(Sequence());
            result.Add(Skip('|') ? Sequence() : new Node(NodeKind.Empty, options));
            bool more = Next('|');
            while (Skip('|'))
                Sequence();
            if (!Skip(')'))
                throw Error(RegexParseError.InsufficientClosingParentheses, "Not enough )'s.");
            if (more && !looking)
                throw Error(RegexParseError.AlternationHasTooManyConditions, "Too many | in (?()|).");
            return result;
        }

        /* ---- escapes ---- */

        private Node Escape()
        {
            if (Left == 0)
                throw Error(RegexParseError.UnescapedEndingBackslash, "Illegal \\ at end of pattern.");
            char c = text[at];
            switch (c)
            {
                case 'b': at++; return new Node(NodeKind.Boundary, options);
                case 'B': at++; return new Node(NodeKind.NotBoundary, options);
                case 'A': at++; return new Node(NodeKind.Start, options);
                case 'G': at++; return new Node(NodeKind.Last, options);
                case 'Z': at++; return new Node(NodeKind.EndOrNewLine, options);
                case 'z': at++; return new Node(NodeKind.End, options);
                case 'w':
                case 'W':
                case 's':
                case 'S':
                case 'd':
                case 'D':
                case 'p':
                case 'P':
                    at++;
                    var set = new CharSet();
                    Class(set, c);
                    return SetNode(set);
            }
            return Reference() ?? One(EscapedCharacter());
        }

        private void Class(CharSet set, char c)
        {
            if ((c | 32) != 'p')
            {
                set.AddClass(c, Has(RegexOptions.ECMAScript));
                return;
            }
            if (Left < 3 || text[at] != '{')
                throw Error(RegexParseError.InvalidUnicodePropertyEscape, "Incomplete \\p{X} character escape.");
            int start = at++;
            while (at < text.Length && (CharSet.IsWord(text[at], false) || text[at] == '-'))
                at++;
            string name = text.Substring(start + 1, at - start - 1);
            if (!Skip('}'))
            {
                at = start;
                throw Error(RegexParseError.InvalidUnicodePropertyEscape, "Incomplete \\p{X} character escape.");
            }
            int categories = 0;
            if (name.Length == 1 || name.Length == 2)
                for (int i = 0; i < CategoryNames.Length; i += 2)
                    if (CategoryNames[i] == name[0] && (name.Length == 1 || CategoryNames[i + 1] == name[1]))
                        categories |= 1 << i / 2;
            if (categories == 0)
                throw Error(RegexParseError.UnrecognizedUnicodeProperty, "Unknown property '" + name + "'.");
            if (Has(RegexOptions.IgnoreCase) && (categories == 1 || categories == 2 || categories == 4))
                categories = 7;
            set.AddCategories(categories, c == 'P');
        }

        /* `\1`, `\k<name>`, or null */
        private Node Reference()
        {
            int start = at, number = -1;
            char c = text[at], close = '\0';
            if (c == 'k')
            {
                at++;
                if (Left < 2 || (text[at] != '<' && text[at] != '\''))
                {
                    if (Left == 0)
                        at--;
                    else
                        at++;
                    throw Error(RegexParseError.MalformedNamedReference, "Malformed \\k<...> named back reference.");
                }
                close = text[at++] == '<' ? '>' : '\'';
            }
            else if ((c == '<' || c == '\'') && Left > 1)
            {
                at++;
                close = c == '<' ? '>' : '\'';
            }
            if (close != '\0')
            {
                int name = at;
                bool digits = at < text.Length && Char.IsDigit(text[at]);
                if (digits)
                    number = Number();
                else
                    Name();
                string which = text.Substring(name, at - name);
                if (at > name && Skip(close))
                {
                    if (looking)
                        return ReferenceTo(0);
                    if (digits && !IsGroup(number))
                        throw Error(RegexParseError.UndefinedNumberedReference, "Reference to undefined group number " + number + ".");
                    if (!digits && !Numbers.TryGetValue(which, out number))
                        throw Error(RegexParseError.UndefinedNamedReference, "Reference to undefined group name '" + which + "'.");
                    return ReferenceTo(number);
                }
                at = start;
                return null;
            }
            if (c < '1' || c > '9')
                return null;
            if (Has(RegexOptions.ECMAScript))
            {
                /* as many digits as give a group */
                int best = -1, end = at;
                number = 0;
                while (at < text.Length && Char.IsDigit(text[at]) && number < 100000000)
                {
                    number = number * 10 + text[at++] - '0';
                    if (Groups.Contains(number) || looking)
                    {
                        best = number;
                        end = at;
                    }
                }
                at = end;
                if (best >= 0)
                    return ReferenceTo(best);
            }
            else
            {
                number = Number();
                if (IsGroup(number))
                    return ReferenceTo(number);
            }
            if (number <= 9)
            {
                at = start + 1;
                throw Error(RegexParseError.UndefinedNumberedReference, "Reference to undefined group number " + number + ".");
            }
            at = start;
            return null;
        }

        private Node ReferenceTo(int number) => new Node(NodeKind.Reference, options) { Value = number };

        private int Hex(int digits)
        {
            int n = 0, start = at;
            for (int i = 0; i < digits; i++, at++)
            {
                int c = at < text.Length ? text[at] | 32 : 0, d = c >= '0' && c <= '9' && text[at] >= '0' ? c - '0' : c >= 'a' && c <= 'f' ? c - 'a' + 10 : -1;
                if (d < 0)
                {
                    at = Left < digits - i ? start : at + 1;
                    throw Error(RegexParseError.InsufficientOrInvalidHexDigits, "Insufficient or invalid hexadecimal digits.");
                }
                n = n * 16 + d;
            }
            return n;
        }

        /* After the backslash */
        private int EscapedCharacter()
        {
            int c = Character();
            if (c >= '0' && c <= '7')
            {
                at--;
                int n = 0;
                for (int i = 0; i < 3 && at < text.Length && text[at] >= '0' && text[at] <= '7'; i++)
                {
                    n = n * 8 + text[at++] - '0';
                    if (Has(RegexOptions.ECMAScript) && n >= 0x20)
                        break;
                }
                return n & 0xFF;
            }
            switch (c)
            {
                case 'x': return Hex(2);
                case 'u':
                    int u = Hex(4);
                    if (u >= 0xD800 && u < 0xDC00 && Left >= 6 && text[at] == '\\' && text[at + 1] == 'u')
                    {
                        /* the two halves of a character of UTF-16 */
                        int before = at;
                        at += 2;
                        int low = Hex(4);
                        if (low >= 0xDC00 && low < 0xE000)
                            return 0x10000 + (u - 0xD800 << 10) + (low - 0xDC00);
                        at = before;
                    }
                    return u;
                case 'a': return 7;
                case 'b': return 8;
                case 'e': return 0x1B;
                case 'f': return 12;
                case 'n': return 10;
                case 'r': return 13;
                case 't': return 9;
                case 'v': return 11;
                case 'c':
                    if (Left == 0)
                        throw Error(RegexParseError.MissingControlCharacter, "Missing control character.");
                    c = Character();
                    if (c >= 'a' && c <= 'z')
                        c -= 32;
                    if (c < '@' || c > '_')
                        throw Error(RegexParseError.UnrecognizedControlCharacter, "Unrecognized control character.");
                    return c - '@';
            }
            if (!Has(RegexOptions.ECMAScript) && CharSet.IsWord(c, false))
                throw Error(RegexParseError.UnrecognizedEscape, "Unrecognized escape sequence \\" + new Rune(c) + ".");
            return c;
        }

        internal string Unescape()
        {
            var b = new StringBuilder(text.Length);
            while (at < text.Length)
            {
                int c = Character();
                if (c == '\\')
                {
                    if (Left == 0)
                        break; /* as .NET */
                    c = EscapedCharacter();
                }
                b.Append(Rune.IsValid(c) ? new Rune(c) : Rune.ReplacementChar);
            }
            return b.ToString();
        }

        /* ---- sets, after `[` ---- */

        private CharSet Set()
        {
            var set = new CharSet { IgnoreCase = Has(RegexOptions.IgnoreCase), Negated = Skip('^') };
            int from = 0;
            bool range = false;
            for (bool start = true; at < text.Length; start = false)
            {
                bool escaped = false;
                int c = Character();
                if (c == ']' && !start)
                {
                    if (range)
                    {
                        set.Add(from, from);
                        set.Add('-', '-');
                    }
                    set.Prepare();
                    return set;
                }
                if (c == '\\' && Left > 0)
                {
                    char k = text[at];
                    switch (k)
                    {
                        case 'w':
                        case 'W':
                        case 's':
                        case 'S':
                        case 'd':
                        case 'D':
                        case 'p':
                        case 'P':
                            at++;
                            if (range)
                                throw Error(RegexParseError.ShorthandClassInCharacterRange, "Cannot include class \\" + k + " in character range.");
                            Class(set, k);
                            continue;
                        case '-':
                            at++;
                            c = '-';
                            escaped = true;
                            break;
                        default:
                            c = EscapedCharacter();
                            escaped = true;
                            break;
                    }
                }
                if (range)
                {
                    range = false;
                    if (c == '[' && !escaped && !start)
                    {
                        set.Add(from, from); /* it was a subtraction */
                        Subtract(set);
                    }
                    else if (from > c)
                    {
                        throw Error(RegexParseError.ReversedCharacterRange, "[x-y] range in reverse order.");
                    }
                    else
                    {
                        set.Add(from, c);
                    }
                }
                else if (Left >= 2 && text[at] == '-' && text[at + 1] != ']')
                {
                    from = c;
                    range = true;
                    at++;
                }
                else if (c == '-' && !escaped && !start && Next('['))
                {
                    at++;
                    Subtract(set);
                }
                else
                {
                    set.Add(c, c);
                }
            }
            throw Error(RegexParseError.UnterminatedBracket, "Unterminated [] set.");
        }

        private void Subtract(CharSet set)
        {
            set.Without = Set();
            if (at < text.Length && text[at] != ']')
                throw Error(RegexParseError.ExclusionGroupNotLast, "A subtraction must be the last element in a character class.");
        }
    }
}
