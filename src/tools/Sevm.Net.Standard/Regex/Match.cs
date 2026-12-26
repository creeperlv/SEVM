using System.Collections;
using System.Collections.Generic;

namespace System.Text.RegularExpressions
{
    public class Capture
    {
        internal readonly string Text;

        internal Capture(string text, int index, int length)
        {
            Text = text;
            Index = index;
            Length = length;
        }

        /// <summary>In bytes, like Length</summary>
        public int Index { get; }
        public int Length { get; }
        public string Value => Text.Substring(Index, Length);
        public override string ToString() => Value;
    }

    public class CaptureCollection : IReadOnlyList<Capture>, ICollection<Capture>, ICollection
    {
        private readonly Capture[] items;

        internal CaptureCollection(Capture[] items) { this.items = items; }

        public int Count => items.Length;
        public bool IsReadOnly => true;
        public bool IsSynchronized => false;
        public object SyncRoot => this;

        public Capture this[int i]
        {
            get
            {
                if ((uint)i >= (uint)items.Length)
                    UrtRuntime.ArgumentOutOfRange("i");
                return items[i];
            }
        }

        public void CopyTo(Capture[] array, int arrayIndex) => ((ICollection<Capture>)items).CopyTo(array, arrayIndex);
        public void CopyTo(Array array, int arrayIndex) => ((ICollection)items).CopyTo(array, arrayIndex);
        public IEnumerator GetEnumerator() => ((IEnumerable)items).GetEnumerator();
        IEnumerator<Capture> IEnumerable<Capture>.GetEnumerator() => ((IEnumerable<Capture>)items).GetEnumerator();
        bool ICollection<Capture>.Contains(Capture item) => Array.IndexOf(items, item) >= 0;
        void ICollection<Capture>.Add(Capture item) => throw new NotSupportedException("Collection is read-only.");
        void ICollection<Capture>.Clear() => throw new NotSupportedException("Collection is read-only.");
        bool ICollection<Capture>.Remove(Capture item) => throw new NotSupportedException("Collection is read-only.");
    }

    public class Group : Capture
    {
        private readonly Capture[] all; /* without the last one, which is this group */

        internal Group(string text, string name, int index, int length, Capture[] all) : base(text, index, length)
        {
            Name = name;
            this.all = all;
        }

        public bool Success => all != null;
        public string Name { get; }

        public CaptureCollection Captures
        {
            get
            {
                if (all == null)
                    return new CaptureCollection(new Capture[0]);
                var items = new Capture[all.Length + 1];
                Array.Copy(all, items, all.Length);
                items[all.Length] = this;
                return new CaptureCollection(items);
            }
        }
    }

    public class GroupCollection : IReadOnlyList<Group>, IReadOnlyDictionary<string, Group>, ICollection<Group>, ICollection
    {
        private static readonly Group none = new Group("", "", 0, 0, null);
        private readonly Regex regex;
        private readonly Group[] items;

        internal GroupCollection(Regex regex, Group[] items)
        {
            this.regex = regex;
            this.items = items;
        }

        internal Group At(int slot) => items[slot];

        public int Count => items.Length;
        public bool IsReadOnly => true;
        public bool IsSynchronized => false;
        public object SyncRoot => this;

        private int Slot(string name)
        {
            if (name == null)
                UrtRuntime.ArgumentNull("groupname");
            return regex == null ? -1 : regex.Slot(name);
        }

        /// <summary>By the number of the group. Without such a group, it has no success.</summary>
        public Group this[int groupnum]
        {
            get
            {
                int at = regex == null ? groupnum == 0 ? 0 : -1 : Array.BinarySearch(regex.Numbers, groupnum);
                return at < 0 ? none : items[at];
            }
        }

        public Group this[string groupname]
        {
            get
            {
                int at = Slot(groupname);
                return at < 0 ? none : items[at];
            }
        }

        public bool ContainsKey(string key) => Slot(key) >= 0;

        public bool TryGetValue(string key, out Group value)
        {
            int at = Slot(key);
            value = at < 0 ? null : items[at];
            return at >= 0;
        }

        public IEnumerable<string> Keys
        {
            get
            {
                foreach (Group g in items)
                    yield return g.Name;
            }
        }

        public IEnumerable<Group> Values => items;

        public void CopyTo(Group[] array, int arrayIndex) => ((ICollection<Group>)items).CopyTo(array, arrayIndex);
        public void CopyTo(Array array, int arrayIndex) => ((ICollection)items).CopyTo(array, arrayIndex);
        public IEnumerator GetEnumerator() => ((IEnumerable)items).GetEnumerator();
        IEnumerator<Group> IEnumerable<Group>.GetEnumerator() => ((IEnumerable<Group>)items).GetEnumerator();

        IEnumerator<KeyValuePair<string, Group>> IEnumerable<KeyValuePair<string, Group>>.GetEnumerator()
        {
            foreach (Group g in items)
                yield return new KeyValuePair<string, Group>(g.Name, g);
        }

        bool ICollection<Group>.Contains(Group item) => Array.IndexOf(items, item) >= 0;
        void ICollection<Group>.Add(Group item) => throw new NotSupportedException("Collection is read-only.");
        void ICollection<Group>.Clear() => throw new NotSupportedException("Collection is read-only.");
        bool ICollection<Group>.Remove(Group item) => throw new NotSupportedException("Collection is read-only.");
    }

    public class Match : Group
    {
        private readonly Regex regex;
        private readonly int low, high;
        private readonly GroupCollection groups;

        public static Match Empty { get; } = new Match();

        private Match() : base("", "0", 0, 0, null) { groups = new GroupCollection(null, new Group[] { this }); }

        internal Match(Regex regex, string text, int low, int high, Matcher found)
            : base(text, "0", found.CaptureStart(found.LastCapture[0]), found.CaptureEnd(found.LastCapture[0]) - found.CaptureStart(found.LastCapture[0]), new Capture[0])
        {
            this.regex = regex;
            this.low = low;
            this.high = high;
            var items = new Group[found.LastCapture.Length];
            items[0] = this;
            for (int i = 1; i < items.Length; i++)
            {
                int last = found.LastCapture[i], n = -1;
                if (last < 0)
                {
                    items[i] = new Group("", regex.Names[i], 0, 0, null);
                    continue;
                }
                for (int c = last; c >= 0; c = found.CaptureBefore(c))
                    n++;
                var all = new Capture[n];
                for (int c = found.CaptureBefore(last); c >= 0; c = found.CaptureBefore(c))
                    all[--n] = new Capture(text, found.CaptureStart(c), found.CaptureEnd(c) - found.CaptureStart(c));
                items[i] = new Group(text, regex.Names[i], found.CaptureStart(last), found.CaptureEnd(last) - found.CaptureStart(last), all);
            }
            groups = new GroupCollection(regex, items);
        }

        public virtual GroupCollection Groups => groups;

        public Match NextMatch()
        {
            if (regex == null)
                return this;
            int last = regex.RightToLeft ? Index : Index + Length, at = last;
            if (Length == 0)
            {
                if (at == (regex.RightToLeft ? low : high))
                    return Empty;
                at += regex.RightToLeft ? -Unicode.SizeBefore(Text, at) : Unicode.SizeAt(Text, at);
            }
            return regex.Find(Text, low, high, at, last);
        }

        public virtual string Result(string replacement)
        {
            if (replacement == null)
                UrtRuntime.ArgumentNull("replacement");
            if (regex == null)
                throw new NotSupportedException("Result cannot be called on a failed Match.");
            return Result(new Replacement(regex, replacement));
        }

        internal string Result(Replacement replacement)
        {
            var b = new StringBuilder();
            replacement.Append(b, this);
            return b.ToString();
        }
    }

    /// <summary>Finds each match when it is needed.</summary>
    public class MatchCollection : IReadOnlyList<Match>, ICollection<Match>, ICollection
    {
        private readonly List<Match> found = new List<Match>();
        private readonly Regex regex;
        private readonly string text;
        private readonly int start;
        private bool done;

        internal MatchCollection(Regex regex, string text, int start)
        {
            this.regex = regex;
            this.text = text;
            this.start = start;
        }

        private bool Has(int i)
        {
            while (found.Count <= i && !done)
            {
                Match m = found.Count == 0 ? regex.Match(text, start) : found[found.Count - 1].NextMatch();
                if (m.Success)
                    found.Add(m);
                else
                    done = true;
            }
            return i < found.Count;
        }

        public int Count
        {
            get
            {
                Has(Int32.MaxValue);
                return found.Count;
            }
        }

        public bool IsReadOnly => true;
        public bool IsSynchronized => false;
        public object SyncRoot => this;

        public virtual Match this[int i]
        {
            get
            {
                if (i < 0 || !Has(i))
                    UrtRuntime.ArgumentOutOfRange("i");
                return found[i];
            }
        }

        public void CopyTo(Match[] array, int arrayIndex)
        {
            Has(Int32.MaxValue);
            found.CopyTo(array, arrayIndex);
        }

        public void CopyTo(Array array, int arrayIndex)
        {
            Has(Int32.MaxValue);
            ((ICollection)found).CopyTo(array, arrayIndex);
        }

        public IEnumerator GetEnumerator() => Enumerate();
        IEnumerator<Match> IEnumerable<Match>.GetEnumerator() => Enumerate();

        private IEnumerator<Match> Enumerate()
        {
            for (int i = 0; Has(i); i++)
                yield return found[i];
        }

        bool ICollection<Match>.Contains(Match item)
        {
            Has(Int32.MaxValue);
            return found.Contains(item);
        }

        void ICollection<Match>.Add(Match item) => throw new NotSupportedException("Collection is read-only.");
        void ICollection<Match>.Clear() => throw new NotSupportedException("Collection is read-only.");
        bool ICollection<Match>.Remove(Match item) => throw new NotSupportedException("Collection is read-only.");
    }

    /// <summary>`$1`, `${name}`, `$$`, `$&amp;`, `` $` ``, `$'`, `$+` and `$_`</summary>
    internal sealed class Replacement
    {
        private const int Whole = -1, Before = -2, After = -3, LastGroup = -4, Input = -5;

        private readonly List<string> texts = new List<string>(); /* null: a group or one of the above */
        private readonly List<int> values = new List<int>();

        private void Add(string text, int value)
        {
            if (text != null && text.Length == 0)
                return;
            texts.Add(text);
            values.Add(value);
        }

        internal Replacement(Regex regex, string s)
        {
            int start = 0, at = 0;
            while ((at = s.IndexOf('$', at)) >= 0)
            {
                int value = Special(regex, s, at + 1, out int end);
                if (value == Int32.MinValue)
                {
                    at++;
                    continue;
                }
                Add(s.Substring(start, at - start), 0);
                if (value == Int32.MaxValue)
                    Add("$", 0);
                else
                    Add(null, value);
                start = at = end;
            }
            Add(s.Substring(start), 0);
        }

        private static int Special(Regex regex, string s, int at, out int end)
        {
            end = at + 1;
            if (at == s.Length)
                return Int32.MinValue;
            switch (s[at])
            {
                case '$': return Int32.MaxValue;
                case '&': return Whole;
                case '`': return Before;
                case '\'': return After;
                case '+': return LastGroup;
                case '_': return Input;
            }
            bool braces = s[at] == '{';
            if (braces)
                at++;
            int from = at, slot = -1;
            if (at < s.Length && Char.IsDigit(s[at]))
            {
                /* ECMAScript, without braces: as many digits as give a group */
                bool ecma = !braces && (regex.Options & RegexOptions.ECMAScript) != 0;
                long number = 0;
                for (; at < s.Length && Char.IsDigit(s[at]); at++)
                {
                    number = number * 10 + (s[at] - '0');
                    if (number > Int32.MaxValue)
                        return Int32.MinValue;
                    int found = Array.BinarySearch(regex.Numbers, (int)number);
                    if (!ecma || found >= 0)
                    {
                        slot = found;
                        end = at + 1;
                    }
                }
                if (!braces)
                    return slot < 0 ? Int32.MinValue : slot;
            }
            else if (braces)
            {
                while (at < s.Length && s[at] != '}')
                    at++;
                slot = regex.Slot(s.Substring(from, at - from));
            }
            if (slot < 0 || at == s.Length || s[at] != '}')
                return Int32.MinValue;
            end = at + 1;
            return slot;
        }

        internal void Append(StringBuilder b, Match m)
        {
            for (int i = 0; i < texts.Count; i++)
            {
                if (texts[i] != null)
                {
                    b.Append(texts[i]);
                    continue;
                }
                int v = values[i];
                switch (v)
                {
                    case Before: b.Append(m.Text, 0, m.Index); continue;
                    case After: b.Append(m.Text, m.Index + m.Length, m.Text.Length - m.Index - m.Length); continue;
                    case Input: b.Append(m.Text); continue;
                    case Whole: v = 0; break;
                    case LastGroup: v = m.Groups.Count - 1; break;
                }
                Group g = m.Groups.At(v);
                if (g.Success)
                    b.Append(g.Text, g.Index, g.Length);
            }
        }
    }
}
