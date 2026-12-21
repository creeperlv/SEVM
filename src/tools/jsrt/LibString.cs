// String.
using System;
using sevmciltcore;

namespace Js
{
    public static unsafe partial class Rt
    {
        private static void CreateString()
        {
            StringProto = Of(NewBoxed(ObjectProto, Kind.String, Empty));
            ulong c = Constructor("String", &StringConstructor, 1, StringProto);
            ManyMethod(c, "fromCharCode", &StringFromCharCode, 1);
            ManyMethod(c, "fromCodePoint", &StringFromCodePoint, 1);
            ManyMethod(c, "raw", &StringRaw, 1);
            ulong p = StringProto;
            Method(p, "at", &StringAt, 1);
            Method(p, "charAt", &StringCharAt, 1);
            Method(p, "charCodeAt", &StringCharCodeAt, 1);
            Method(p, "codePointAt", &StringCodePointAt, 1);
            ManyMethod(p, "concat", &StringConcat, 1);
            Method(p, "endsWith", &StringEndsWith, 1);
            Method(p, "includes", &StringIncludes, 1);
            Method(p, "localeCompare", &StringLocaleCompare, 1);
            Method(p, "indexOf", &StringIndexOf, 1);
            Method(p, "lastIndexOf", &StringLastIndexOf, 1);
            Method(p, "padEnd", &StringPadEnd, 1);
            Method(p, "padStart", &StringPadStart, 1);
            Method(p, "repeat", &StringRepeat, 1);
            Method(p, "replace", &StringReplace, 2);
            Method(p, "replaceAll", &StringReplaceAll, 2);
            Method(p, "slice", &StringSlice, 2);
            Method(p, "split", &StringSplit, 2);
            Method(p, "startsWith", &StringStartsWith, 1);
            Method(p, "substr", &StringSubstr, 2);
            Method(p, "substring", &StringSubstring, 2);
            Method(p, "toLowerCase", &StringToLowerCase, 0);
            Method(p, "toLocaleLowerCase", &StringToLowerCase, 0);
            Method(p, "toString", &StringToString, 0);
            Method(p, "toUpperCase", &StringToUpperCase, 0);
            Method(p, "toLocaleUpperCase", &StringToUpperCase, 0);
            Method(p, "trim", &StringTrim, 0);
            Method(p, "trimEnd", &StringTrimEnd, 0);
            Method(p, "trimStart", &StringTrimStart, 0);
            Method(p, "valueOf", &StringToString, 0);
            Method(p, Names.Iterator, &StringIterator, 0);
        }

        private static ulong StringConstructor(ulong f, ulong self, uint argc, Value[] a)
        {
            bool isNew = (argc & IsNew) != 0;
            ulong v = (argc & ~IsNew) == 0 ? Empty : !isNew && IsSymbol(a[0].V) ? Of(SymbolText(a[0].V)) : ToStringOf(a[0].V);
            return v == Exception || !isNew ? v : BoxedInstance(Kind.String, StringProto, v);
        }

        private static ulong StringFromCharCode(ulong f, ulong self, uint argc, Value[] a)
        {
            Builder b = new Builder();
            for (uint i = 0; i < argc; i++)
            {
                double d = ToNumber(a[i].V);
                if (Pending != Undefined)
                    return Exception;
                b.Add((uint)ToInt32(d) & 0xFFFF);
            }
            return b.Finish();
        }

        private static ulong StringFromCodePoint(ulong f, ulong self, uint argc, Value[] a)
        {
            Builder b = new Builder();
            for (uint i = 0; i < argc; i++)
            {
                double d = ToNumber(a[i].V);
                if (Pending != Undefined)
                    return Exception;
                if (!(d >= 0 && d <= 0x10FFFF) || (uint)d != d)
                    return Throw(RangeError, "Invalid code point " + Display(a[i].V));
                b.AddCodePoint((uint)d);
            }
            return b.Finish();
        }

        private static ulong StringRaw(ulong f, ulong self, uint argc, Value[] a)
        {
            ulong raw = ToObject(a[0].V);
            if (raw != Exception)
                raw = Get(raw, Names.Raw);
            if (raw != Exception)
                raw = ToObject(raw);
            if (raw == Exception)
                return raw;
            uint n = ArrayLength(raw);
            if (Pending != Undefined)
                return Exception;
            Builder b = new Builder();
            for (uint i = 0; i < n; i++)
            {
                ulong part = At(raw, i);
                if (part != Exception)
                    part = ToStringOf(part);
                if (part == Exception)
                    return part;
                b.Add(AsStr(part << 32));
                if (i + 1 >= n || i + 1 >= argc)
                    continue;
                part = ToStringOf(a[i + 1].V);
                if (part == Exception)
                    return part;
                b.Add(AsStr(part << 32));
            }
            return b.Finish();
        }

        /* `this` as a flat string. Null after an exception. */
        private static Str ThisText(ulong self, string method)
        {
            if (IsString(self))
                return Flat(AsStr(self << 32));
            if (IsNullish(self))
            {
                Throw(TypeError, "String.prototype." + method + " called on null or undefined");
                return null;
            }
            self = ToStringOf(self);
            return self == Exception ? null : Flat(AsStr(self << 32));
        }

        /* An argument as a flat string. Null after an exception. */
        private static Str TextOf(ulong v)
        {
            v = ToStringOf(v);
            return v == Exception ? null : Flat(AsStr(v << 32));
        }

        private static ulong StringToString(ulong self, ulong a, ulong b, ulong c)
        {
            ulong v = Unbox(self, Kind.String);
            return v == Hole ? Throw(TypeError, "String.prototype.toString requires that 'this' be a String") : v;
        }

        private static ulong StringIterator(ulong self, ulong a, ulong b, ulong c)
        {
            Str s = ThisText(self, "[Symbol.iterator]");
            return s == null ? Exception : NewCursor(Of(s), Cursor.StringParts);
        }

        /* ---- One character ------------------------------------------------- */

        private const int CharAt = 0, CharCode = 1, CodePoint = 2, AtAny = 3;

        private static ulong Character(ulong self, ulong index, string method, int what)
        {
            Str s = ThisText(self, method);
            if (s == null)
                return Exception;
            double i = ToInteger(index);
            if (Pending != Undefined)
                return Exception;
            if (what == AtAny && i < 0)
                i += s.Length;
            if (i < 0 || i >= s.Length)
                return what == CharAt ? Empty : what == CharCode ? CanonicalNaN : Undefined;
            uint at = (uint)i, unit = UnitAt(s, at);
            if (what == CharCode)
                return Of(unit);
            if (what != CodePoint)
                return Single(unit);
            return Of(PairAt(s, at) ? 0x10000 + ((unit & 0x3FF) << 10) + (UnitAt(s, at + 1) & 0x3FF) : unit);
        }

        private static ulong StringAt(ulong self, ulong i, ulong b, ulong c) => Character(self, i, "at", AtAny);
        private static ulong StringCharAt(ulong self, ulong i, ulong b, ulong c) => Character(self, i, "charAt", CharAt);
        private static ulong StringCharCodeAt(ulong self, ulong i, ulong b, ulong c) => Character(self, i, "charCodeAt", CharCode);
        private static ulong StringCodePointAt(ulong self, ulong i, ulong b, ulong c) => Character(self, i, "codePointAt", CodePoint);

        /* ---- Search -------------------------------------------------------- */

        private static ulong StringIndexOf(ulong self, ulong what, ulong from, ulong c)
        {
            Str s = ThisText(self, "indexOf"), w = s == null ? null : TextOf(what);
            if (w == null)
                return Exception;
            double at = ToInteger(from);
            if (Pending != Undefined)
                return Exception;
            return Of(IndexOf(s, w, (uint)Math.Min(Math.Max(at, 0.0), (double)s.Length)));
        }

        private static ulong StringLastIndexOf(ulong self, ulong what, ulong from, ulong c)
        {
            Str s = ThisText(self, "lastIndexOf"), w = s == null ? null : TextOf(what);
            if (w == null)
                return Exception;
            double d = ToNumber(from);
            if (Pending != Undefined)
                return Exception;
            double start = Double.IsNaN(d) ? s.Length : Math.Min(Math.Max(d, 0.0), (double)s.Length);
            for (double i = Math.Min(MathOps.Floor(start), (double)s.Length - w.Length); i >= 0; i--)
                if (Matches(s, w, (uint)i))
                    return Of(i);
            return Of(-1);
        }

        private const int Starts = 0, Ends = 1, Contains = 2;

        private static ulong Test(ulong self, ulong what, ulong at, string method, int mode)
        {
            Str s = ThisText(self, method), w = s == null ? null : TextOf(what);
            if (w == null)
                return Exception;
            uint p = at == Undefined ? mode == Ends ? s.Length : 0 : (uint)Math.Min(Math.Max(ToInteger(at), 0.0), (double)s.Length);
            if (Pending != Undefined)
                return Exception;
            if (mode == Contains)
                return Of(IndexOf(s, w, p) >= 0);
            if (mode == Ends)
            {
                if (w.Length > p)
                    return False;
                p -= w.Length;
            }
            return Of(Matches(s, w, p));
        }

        private static ulong StringStartsWith(ulong self, ulong w, ulong at, ulong c) => Test(self, w, at, "startsWith", Starts);
        private static ulong StringEndsWith(ulong self, ulong w, ulong at, ulong c) => Test(self, w, at, "endsWith", Ends);
        private static ulong StringIncludes(ulong self, ulong w, ulong at, ulong c) => Test(self, w, at, "includes", Contains);

        /* The standard leaves the order open. This one is that of `<`. */
        private static ulong StringLocaleCompare(ulong self, ulong that, ulong b, ulong c)
        {
            Str s = ThisText(self, "localeCompare");
            if (s == null)
                return Exception;
            that = ToStringOf(that);
            if (that == Exception)
                return that;
            int order = Compare(s, Flat(AsStr(that << 32)));
            return Of(order < 0 ? -1 : order > 0 ? 1 : 0);
        }

        /* ---- Parts --------------------------------------------------------- */

        private static ulong StringSlice(ulong self, ulong from, ulong to, ulong c)
        {
            Str s = ThisText(self, "slice");
            if (s == null)
                return Exception;
            uint start = Position(from, s.Length, 0), end = Position(to, s.Length, s.Length);
            return Pending != Undefined ? Exception : Substring(s, start, end);
        }

        private static ulong StringSubstring(ulong self, ulong from, ulong to, ulong c)
        {
            Str s = ThisText(self, "substring");
            if (s == null)
                return Exception;
            uint start = (uint)Math.Min(Math.Max(ToInteger(from), 0.0), (double)s.Length);
            uint end = to == Undefined ? s.Length : (uint)Math.Min(Math.Max(ToInteger(to), 0.0), (double)s.Length);
            return Pending != Undefined ? Exception : Substring(s, Math.Min(start, end), Math.Max(start, end));
        }

        private static ulong StringSubstr(ulong self, ulong from, ulong length, ulong c)
        {
            Str s = ThisText(self, "substr");
            if (s == null)
                return Exception;
            uint start = Position(from, s.Length, 0);
            double n = length == Undefined ? s.Length : ToInteger(length);
            return Pending != Undefined ? Exception : Substring(s, start, (uint)Math.Min(Math.Max(start + n, 0.0), (double)s.Length));
        }

        private static ulong Trim(ulong self, string method, bool start, bool end)
        {
            Str s = ThisText(self, method);
            if (s == null)
                return Exception;
            uint from = start ? Rt.TrimStart(s, 0, s.Length) : 0;
            return Substring(s, from, end ? Rt.TrimEnd(s, from, s.Length) : s.Length);
        }

        private static ulong StringTrim(ulong self, ulong a, ulong b, ulong c) => Trim(self, "trim", true, true);
        private static ulong StringTrimStart(ulong self, ulong a, ulong b, ulong c) => Trim(self, "trimStart", true, false);
        private static ulong StringTrimEnd(ulong self, ulong a, ulong b, ulong c) => Trim(self, "trimEnd", false, true);

        private static ulong StringSplit(ulong self, ulong separator, ulong limit, ulong c)
        {
            Str s = ThisText(self, "split");
            if (s == null)
                return Exception;
            uint max = 0xFFFFFFFF;
            if (limit != Undefined)
                max = (uint)ToInt32(ToNumber(limit));
            if (Pending != Undefined)
                return Exception;
            Str by = TextOf(separator);
            if (by == null)
                return Exception;
            Obj result = NewArray(0, 0);
            if (max == 0)
                return Of(result);
            if (separator == Undefined)
            {
                Push(result, Of(s));
                return Of(result);
            }
            if (by.Length == 0)
            {
                for (uint i = 0; i < s.Length && i < max; i++)
                    Push(result, Single(UnitAt(s, i)));
                return Of(result);
            }
            uint from = 0;
            while (true)
            {
                int at = IndexOf(s, by, from);
                Push(result, Substring(s, from, at < 0 ? s.Length : (uint)at));
                if (at < 0 || result.Length == max)
                    return Of(result);
                from = (uint)at + by.Length;
            }
        }

        /* ---- New strings --------------------------------------------------- */

        private static ulong StringConcat(ulong f, ulong self, uint argc, Value[] a)
        {
            Str s = ThisText(self, "concat");
            if (s == null)
                return Exception;
            ulong r = Of(s);
            for (uint i = 0; i < argc && r != Exception; i++)
            {
                ulong part = ToStringOf(a[i].V);
                r = part == Exception ? part : Concat(r, part);
            }
            return r;
        }

        private static ulong StringRepeat(ulong self, ulong count, ulong b, ulong c)
        {
            Str s = ThisText(self, "repeat");
            if (s == null)
                return Exception;
            double n = ToInteger(count);
            if (Pending != Undefined)
                return Exception;
            if (n < 0 || !IsFinite(n))
                return Throw(RangeError, "Invalid count value: " + Display(count));
            return s.Length == 0 ? Empty : Repeated(s, n * s.Length);
        }

        /* The text over and over again, until this length. */
        private static ulong Repeated(Str s, double length)
        {
            if (length > Str.MaxLength)
                return Throw(RangeError, "Invalid string length");
            uint n = (uint)length;
            if (n == 0)
                return Empty;
            Str r = NewStr(n, s.Kind == Str.Wide);
            MemPtr to = DataOf(r);
            uint done = Math.Min(s.Length, n);
            CopyUnits(s, 0, done, to, 0, r.Kind == Str.Wide);
            for (int width = r.Kind; done < n;)
            {
                uint more = Math.Min(done, n - done);
                /* A length that is a multiple of the text keeps the pattern. */
                Memory.Copy(to, to + ((long)done << width), (ulong)more << width);
                done += more;
            }
            return Of(r);
        }

        private static ulong Pad(ulong self, ulong length, ulong with, string method, bool start)
        {
            Str s = ThisText(self, method);
            if (s == null)
                return Exception;
            double n = ToInteger(length);
            if (Pending != Undefined)
                return Exception;
            if (n <= s.Length)
                return Of(s);
            Str by = with == Undefined ? AsStr(Single(' ') << 32) : TextOf(with);
            if (by == null || by.Length == 0)
                return by == null ? Exception : Of(s);
            ulong fill = Repeated(by, n - s.Length);
            return fill == Exception ? fill : start ? Concat(fill, Of(s)) : Concat(Of(s), fill);
        }

        private static ulong StringPadStart(ulong self, ulong n, ulong with, ulong c) => Pad(self, n, with, "padStart", true);
        private static ulong StringPadEnd(ulong self, ulong n, ulong with, ulong c) => Pad(self, n, with, "padEnd", false);

        /* $$, $&, $` and $' in the new text */
        private static void Substitute(Builder b, Str s, uint at, uint length, Str with)
        {
            for (uint i = 0; i < with.Length; i++)
            {
                uint c = UnitAt(with, i), next = c == '$' && i + 1 < with.Length ? UnitAt(with, i + 1) : 0;
                if (next == '$')
                    b.Add(c);
                else if (next == '&')
                    b.Add(s, at, length);
                else if (next == '`')
                    b.Add(s, 0, at);
                else if (next == '\'')
                    b.Add(s, at + length, s.Length - at - length);
                else
                {
                    b.Add(c);
                    continue;
                }
                i++;
            }
        }

        private static ulong ReplaceText(ulong self, ulong what, ulong with, string method, bool all)
        {
            Str s = ThisText(self, method), w = s == null ? null : TextOf(what);
            if (w == null)
                return Exception;
            bool call = IsCallable(with);
            Str by = call ? null : TextOf(with);
            if (!call && by == null)
                return Exception;
            Builder b = new Builder();
            uint from = 0;
            for (int at = IndexOf(s, w, 0); at >= 0;)
            {
                uint p = (uint)at;
                b.Add(s, from, p - from);
                if (call)
                {
                    ulong r = Call3(with, Undefined, Of(w), Of(p), Of(s));
                    if (r != Exception)
                        r = ToStringOf(r);
                    if (r == Exception)
                        return r;
                    b.Add(AsStr(r << 32));
                }
                else
                    Substitute(b, s, p, w.Length, by);
                from = p + w.Length;
                uint next = p + Math.Max(w.Length, 1);
                if (!all || next > s.Length)
                    break;
                at = IndexOf(s, w, next);
            }
            b.Add(s, from, s.Length - from);
            return b.Finish();
        }

        private static ulong StringReplace(ulong self, ulong what, ulong with, ulong c) => ReplaceText(self, what, with, "replace", false);
        private static ulong StringReplaceAll(ulong self, ulong what, ulong with, ulong c) => ReplaceText(self, what, with, "replaceAll", true);

        /* ---- Upper and lower case ------------------------------------------ */

        private static uint Mapped(uint c, int[] ranges)
        {
            if (c < 128)
                return c;
            /* The last range that does not start behind the character */
            int low = 0, high = ranges.Length / 4 - 1;
            while (low < high)
            {
                int middle = (low + high + 1) / 2;
                if (ranges[middle * 4] <= (int)c)
                    low = middle;
                else
                    high = middle - 1;
            }
            int r = low * 4;
            return (int)c >= ranges[r] && (int)c <= ranges[r + 1] && ((int)c - ranges[r]) % ranges[r + 2] == 0 ? (uint)((int)c + ranges[r + 3]) : c;
        }

        /* Letters, as far as the rule for the Greek sigma at the end of a word needs them. */
        private static bool IsLetter(Str s, uint at)
        {
            uint c = UnitAt(s, at);
            if (c < 128)
                return (c | 32) - 'a' < 26;
            return Mapped(c, upperRanges) != c || Mapped(c, lowerRanges) != c;
        }

        private static ulong StringToUpperCase(ulong self, ulong a, ulong b, ulong c)
        {
            Str s = ThisText(self, "toUpperCase");
            return s == null ? Exception : ChangeCase(s, true);
        }

        private static ulong StringToLowerCase(ulong self, ulong a, ulong b, ulong c)
        {
            Str s = ThisText(self, "toLowerCase");
            return s == null ? Exception : ChangeCase(s, false);
        }

        private static ulong ChangeCase(Str s, bool upper)
        {
            uint first = upper ? 'a' : 'A';
            uint i = 0;
            for (; i < s.Length; i++)
            {
                uint c = UnitAt(s, i);
                if (c >= 128 || c - first < 26)
                    break;
            }
            if (i == s.Length)
                return Of(s);
            Builder b = new Builder();
            for (i = 0; i < s.Length; i++)
            {
                uint c = UnitAt(s, i);
                if (c < 128)
                {
                    b.Add(c - first < 26 ? c ^ 32 : c);
                    continue;
                }
                if (PairAt(s, i))
                {
                    c = 0x10000 + ((c & 0x3FF) << 10) + (UnitAt(s, ++i) & 0x3FF);
                    b.AddCodePoint(Mapped(c, upper ? upperRanges : lowerRanges));
                    continue;
                }
                if (upper && (c == 0xDF || c == 0x149 || c == 0x1F0 || c == 0x390 || c == 0x3B0 || c == 0x587 || c >= 0x1E96))
                {
                    int k = 0;
                    while (k < upperSpecial.Length && upperSpecial[k] != c)
                        k += 4;
                    if (k < upperSpecial.Length)
                    {
                        for (int j = 1; j < 4 && upperSpecial[k + j] != 0; j++)
                            b.Add(upperSpecial[k + j]);
                        continue;
                    }
                }
                if (!upper && c == 0x130)
                {
                    b.Add('i');
                    b.Add(0x307);
                    continue;
                }
                if (!upper && c == 0x3A3 && i > 0 && IsLetter(s, i - 1) && (i + 1 == s.Length || !IsLetter(s, i + 1)))
                {
                    b.Add(0x3C2);
                    continue;
                }
                b.Add(Mapped(c, upper ? upperRanges : lowerRanges));
            }
            return b.Finish();
        }
    }
}
