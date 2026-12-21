// Values as text for people, in the form of console.log in Node.js. For modules that write it somewhere, such as jsrt-urt.
using System;
using sevmciltcore;

namespace Js
{
    /// <summary>The state of one text.</summary>
    public class Inspector
    {
        /// <summary>Objects around the current one.</summary>
        public List Stack = new List();
        /// <summary>Objects that contain themselves, in the order in which that was seen.</summary>
        public List Circular = new List();
        public int Indentation;
        public int CurrentDepth;
        public int MaxDepth = 2;
    }

    public static unsafe partial class Rt
    {
        /* As in Node.js */
        private const int BreakLength = 80, Compact = 3;
        private const uint MaxElements = 100;

        /// <summary>The arguments of console.log, from an array, as one string. Can throw, because a program can have getters
        /// with conversions.</summary>
        [SevmExport("js_format", Direct = true)]
        public static ulong Format(ulong arguments)
        {
            Obj a = AsObj(arguments << 32);
            Builder b = new Builder();
            uint next = 0;
            if (a.Length > 1 && IsString(a.Items[0].V))
            {
                /* %s and others in the first one take the next arguments. */
                Str f = Flat(AsStr(a.Items[0].V << 32));
                next = 1;
                for (uint i = 0; i < f.Length; i++)
                {
                    uint c = UnitAt(f, i);
                    uint what = c == '%' && i + 1 < f.Length ? UnitAt(f, i + 1) : 0;
                    if (what == '%')
                    {
                        b.Add('%');
                        i++;
                        continue;
                    }
                    if ((what != 's' && what != 'd' && what != 'i' && what != 'f' && what != 'j' && what != 'o' && what != 'O' && what != 'c') || next >= a.Length)
                    {
                        b.Add(c);
                        continue;
                    }
                    i++;
                    ulong v = a.Items[next++].V;
                    ulong text = Empty;
                    if (what == 's')
                        text = IsString(v) ? v : IsObject(v) && !IsCallable(v) && AsObj(v << 32).Kind != Kind.Error ? Inspected(v, 0) : IsNumber(v) ? NumberText(v) : IsSymbol(v) ? Of(SymbolText(v)) : ToStringOf(v);
                    else if (what == 'd')
                        text = IsObject(v) || IsSymbol(v) ? Names.NaN : NumberText(ToNumberValue(v));
                    else if (what == 'i')
                        text = IsObject(v) || IsSymbol(v) ? Names.NaN : NumberText(GlobalParseInt(0, v, Undefined, 0));
                    else if (what == 'f')
                        text = IsSymbol(v) ? Names.NaN : NumberText(GlobalParseFloat(0, v, 0, 0));
                    else if (what == 'j')
                        text = JsonStringify(0, v, Undefined, Undefined);
                    else if (what != 'c')
                        text = Inspected(v, what == 'o' ? 4 : 2);
                    if (text == Exception)
                        return text;
                    b.Add(AsStr((text == Undefined ? Names.Undefined : text) << 32));
                }
            }
            for (; next < a.Length; next++)
            {
                if (next > 0)
                    b.Add(' ');
                ulong v = a.Items[next].V;
                ulong text = IsString(v) ? v : Inspected(v, 2);
                if (text == Exception)
                    return text;
                b.Add(AsStr(text << 32));
            }
            return b.Finish();
        }

        [SevmExport("js_inspect", Direct = true)]
        public static ulong Inspected(ulong v, int depth)
        {
            Inspector x = new Inspector();
            x.MaxDepth = depth;
            return Inspect(x, v, 0, true);
        }

        private static ulong NumberText(ulong v) => v == 0x8000000000000000 ? Of("-0") : NumberToString(MathOps.DoubleOf(v));

        /* ---- Strings ------------------------------------------------------- */

        /* In quotes that need no escapes, if there are any. */
        private static ulong Quoted(ulong s)
        {
            Str f = Flat(AsStr(s << 32));
            bool one = false, two = false, back = false;
            for (uint i = 0; i < f.Length; i++)
            {
                uint c = UnitAt(f, i);
                one |= c == '\'';
                two |= c == '"';
                back |= c == '`' || (c == '$' && i + 1 < f.Length && UnitAt(f, i + 1) == '{');
            }
            uint quote = !one ? '\'' : !two ? '"' : !back ? '`' : '\'';
            Builder b = new Builder();
            b.Add(quote);
            for (uint i = 0; i < f.Length; i++)
            {
                uint c = UnitAt(f, i);
                bool pair = PairAt(f, i);
                if (c == quote || c == '\\')
                {
                    b.Add('\\');
                    b.Add(c);
                }
                else if (c < 32 || (c >= 127 && c < 160))
                {
                    b.Add('\\');
                    if (c == 8 || c == 9 || c == 10 || c == 12 || c == 13)
                        b.Add(c == 8 ? 'b' : c == 9 ? 't' : c == 10 ? 'n' : c == 12 ? 'f' : 'r');
                    else
                    {
                        b.Add('x');
                        b.Add(Upper(c >> 4));
                        b.Add(Upper(c & 15));
                    }
                }
                else if (!pair && (c & 0xF800) == 0xD800)
                {
                    b.Add("\\u");
                    for (int k = 12; k >= 0; k -= 4)
                        b.Add(DigitChar((int)((c >> k) & 15)));
                }
                else
                {
                    b.Add(c);
                    if (pair)
                        b.Add(UnitAt(f, ++i));
                }
            }
            b.Add(quote);
            return b.Finish();
        }

        private static uint Upper(uint digit) => digit < 10 ? '0' + digit : 'A' + digit - 10;

        private static bool IsIdentifier(Str f)
        {
            if (f.Length == 0)
                return false;
            for (uint i = 0; i < f.Length; i++)
            {
                uint c = UnitAt(f, i);
                bool isLetter = (c | 32) - 'a' < 26 || c == '_' || c == '$';
                if (c > 127 || (!isLetter && (i == 0 || c - '0' >= 10)))
                    return false;
            }
            return true;
        }

        /* ---- Values -------------------------------------------------------- */

        private static uint LengthOfText(ulong s) => AsStr(s << 32).Length;

        private static bool HasBreak(ulong s) => IndexOf(Flat(AsStr(s << 32)), AsStr(Single(10) << 32), 0) >= 0;

        private static ulong Joined(string a, ulong b, string c) => Concat(Concat(Of(a), b), Of(c));

        private static ulong Inspect(Inspector x, ulong v, int depth, bool isTop)
        {
            if (IsString(v))
            {
                if (LengthOfText(v) > 16 && !isTop && HasBreak(v))
                {
                    /* Long texts with several lines */
                    Str f = Flat(AsStr(v << 32));
                    if (f.Length > (uint)Math.Max(BreakLength - x.Indentation - 4, 0))
                    {
                        Builder b = new Builder();
                        uint start = 0;
                        for (uint i = 0; i < f.Length; i++)
                            if (UnitAt(f, i) == 10 || i + 1 == f.Length)
                            {
                                if (start > 0)
                                {
                                    b.Add(" +\n");
                                    for (int k = 0; k < x.Indentation + 2; k++)
                                        b.Add(' ');
                                }
                                b.Add(AsStr(Quoted(Substring(f, start, i + 1)) << 32));
                                start = i + 1;
                            }
                        return b.Finish();
                    }
                }
                return Quoted(v);
            }
            if (IsNumber(v))
                return NumberText(v);
            if (IsSymbol(v))
                return Of(SymbolText(v));
            if (!IsObject(v))
                return ToStringOf(v);
            for (int i = 0; i < x.Stack.Count; i++)
                if (x.Stack[i] == v)
                {
                    int at = 0;
                    while (at < x.Circular.Count && x.Circular[at] != v)
                        at++;
                    if (at == x.Circular.Count)
                        x.Circular.Add(v);
                    return Joined("[Circular *", Of(at + 1) == 0 ? Empty : NumberToString(at + 1), "]");
                }
            return InspectObject(x, v, depth);
        }

        /* The name of the class of an object, or undefined for one without prototype. */
        private static ulong ClassName(ulong v)
        {
            for (ulong o = v; o != Null; o = AsObj(o << 32).Shape.Proto)
            {
                int at = FindName(AsObj(o << 32), Names.Constructor);
                if (at < 0)
                    continue;
                ulong c = AsObj(o << 32).Slots[at].V;
                if (IsCallable(c) && AsFn(c << 32).Name != 0 && LengthOfText(AsFn(c << 32).Name) > 0)
                    return AsFn(c << 32).Name;
            }
            return Undefined;
        }

        private static ulong Prefix(ulong name, string fallback, uint size, bool hasSize)
        {
            ulong s = name == Undefined ? Joined("[", Of(fallback), ": null prototype]") : name;
            if (hasSize)
                s = Concat(s, Joined("(", NumberToString(size), ")"));
            return Concat(s, Single(' '));
        }

        private static bool Is(ulong s, string text) => IsString(s) && SameText(AsStr(s << 32), AsStr(Of(text) << 32));

        private static ulong FunctionBase(ulong v, ulong name)
        {
            Fn f = AsFn(v << 32);
            int at = FindName(f, Names.Name);
            ulong own = at >= 0 && IsString(f.Slots[at].V) ? f.Slots[at].V : Empty;
            bool hasName = LengthOfText(own) > 0;
            Builder b = new Builder();
            if ((f.Type & FnType.Class) != 0)
            {
                b.Add("[class ");
                b.Add(AsStr((hasName ? own : Of("(anonymous)")) << 32));
                ulong parent = f.Shape.Proto;
                if (IsCallable(parent) && AsFn(parent << 32).Name != 0 && LengthOfText(AsFn(parent << 32).Name) > 0)
                {
                    b.Add(" extends ");
                    b.Add(AsStr(AsFn(parent << 32).Name << 32));
                }
                else if (parent == Null)
                    b.Add(" extends null");
                b.Add("]");
                return b.Finish();
            }
            b.Add((f.Type & (FnType.Generator | FnType.Async)) == 0 ? "[Function" : (f.Type & FnType.Generator) == 0 ? "[AsyncFunction"
                : (f.Type & FnType.Async) == 0 ? "[GeneratorFunction" : "[AsyncGeneratorFunction");
            if (name == Undefined)
                b.Add(" (null prototype)");
            if (hasName)
            {
                b.Add(": ");
                b.Add(AsStr(own << 32));
            }
            else
                b.Add(" (anonymous)");
            b.Add("]");
            return b.Finish();
        }

        private static ulong InspectObject(Inspector x, ulong v, int depth)
        {
            Obj o = AsObj(v << 32);
            byte kind = o.Kind;
            ulong name = ClassName(v), prefix = Empty, basis = Empty;
            ulong tag = Get(v, Names.ToStringTag);
            if (tag == Exception)
                return tag;
            if (!IsString(tag) || LengthOfText(tag) == 0 || (name != Undefined && SameText(AsStr(tag << 32), AsStr(name << 32))))
                tag = Undefined;
            List keys = OwnKeys(o, KeyStrings | KeySymbols);
            uint skip = 0; /* elements, which are listed on their own */
            uint open = '{', close = '}';
            bool isArray = kind == Kind.Array, isEntry = false;
            if (isArray)
            {
                if (!Is(name, "Array") || tag != Undefined)
                    prefix = Prefix(name, "Array", o.Length, true);
                open = '[';
                close = ']';
                skip = 0xFFFFFFFF;
            }
            else if (kind == Kind.Map || kind == Kind.Set)
                prefix = Prefix(name, kind == Kind.Map ? "Map" : "Set", AsMap(v << 32).Size, true);
            else if (kind == Kind.Arguments)
            {
                prefix = Of("[Arguments] ");
                open = '[';
                close = ']';
                isArray = true;
                skip = 0xFFFFFFFF;
            }
            else if (IsCallable(v))
                basis = FunctionBase(v, name);
            else if (kind == Kind.Error)
            {
                basis = ToStringOf(v);
                if (basis == Exception)
                    return basis;
                /* Without a stack, which this runtime does not have */
                basis = Joined("[", basis, "]");
            }
            else if (kind == Kind.Boolean || kind == Kind.Number || kind == Kind.String || kind == Kind.Symbol)
            {
                ulong p = AsBoxed(v << 32).Primitive;
                string type = kind == Kind.Boolean ? "Boolean" : kind == Kind.Number ? "Number" : kind == Kind.String ? "String" : "Symbol";
                Builder b = new Builder();
                b.Add("[");
                b.Add(type);
                if (!Is(name, type))
                {
                    b.Add(" (");
                    b.Add(AsStr((name == Undefined ? Of("null prototype") : name) << 32));
                    b.Add(")");
                }
                b.Add(": ");
                b.Add(AsStr(Inspect(x, p, depth, false) << 32));
                b.Add("]");
                basis = b.Finish();
                if (kind == Kind.String)
                    skip = LengthOfText(p);
            }
            else if (kind == Kind.Promise)
                prefix = Prefix(name, "Promise", 0, false);
            else if (kind == Kind.Generator || kind == Kind.AsyncGenerator)
                prefix = Of("Object ");
            else if (kind == Kind.Iterator)
            {
                Cursor c = AsCursor(v << 32);
                prefix = c.What >= Cursor.MapKeys ? Of("[" + ToText(AsStr(tag << 32)) + "] ") : Of("Object ");
                if (c.What >= Cursor.MapKeys)
                    tag = Undefined;
                isEntry = c.What >= Cursor.MapKeys;
            }
            else if (kind == Kind.Namespace)
            {
                prefix = Of("[Module: null prototype] ");
                tag = Undefined;
            }
            else if (!Is(name, "Object") || tag != Undefined)
                prefix = Prefix(name, "Object", 0, false);
            if (tag != Undefined)
                prefix = Concat(prefix, Joined("[", tag, "] "));

            /* Names after the elements */
            List names = new List();
            for (int i = 0; i < keys.Count; i++)
            {
                ulong key = keys[i];
                if (IsNumber(key) && MathOps.DoubleOf(key) < skip)
                    continue;
                if (GetOwn(o, key) && (ownAttributes & Attr.Enumerable) != 0)
                    names.Add(key);
            }
            bool hasContent = names.Count > 0 || kind == Kind.Promise || (kind == Kind.Iterator && isEntry)
                || ((kind == Kind.Map || kind == Kind.Set) && AsMap(v << 32).Size > 0) || (isArray && (kind == Kind.Array ? o.Length : LengthOf(v)) > 0);
            if (!hasContent)
            {
                if (LengthOfText(basis) > 0)
                    return basis;
                return Concat(Concat(prefix, Single(open)), Single(close));
            }
            if (depth > x.MaxDepth)
            {
                ulong shown = LengthOfText(prefix) > 0 ? Substring(AsStr(prefix << 32), 0, LengthOfText(prefix) - 1) : isArray ? Of("Array") : Of("Object");
                if (kind == Kind.Array)
                    shown = Is(name, "Array") ? Of("Array") : shown;
                return Joined("[", shown, "]");
            }

            x.Stack.Add(v);
            x.CurrentDepth = depth;
            List output = new List();
            bool grouped = false;
            if (isArray)
                AddElements(x, v, depth, output);
            else if (kind == Kind.Map || kind == Kind.Set)
                AddEntries(x, AsMap(v << 32).Table, 0, kind == Kind.Map ? Cursor.MapEntries : Cursor.SetValues, depth, output);
            else if (kind == Kind.Iterator && isEntry)
            {
                Cursor c = AsCursor(v << 32);
                if (c.Table != null)
                    AddEntries(x, c.Table, c.Position, c.What, depth, output);
            }
            else if (kind == Kind.Promise)
            {
                Promise p = AsPromise(v << 32);
                if (p.State == Promise.Pending)
                    output.Add(Of("<pending>"));
                else
                {
                    x.Indentation += 2;
                    ulong r = Inspect(x, p.Result, depth + 1, false);
                    x.Indentation -= 2;
                    if (r == Exception)
                        return r;
                    output.Add(p.State == Promise.Rejected ? Concat(Of("<rejected> "), r) : r);
                }
            }
            for (int i = 0; i < output.Count; i++)
                if (output[i] == Exception)
                    return Exception;
            for (int i = 0; i < names.Count; i++)
            {
                ulong e = InspectProperty(x, v, names[i], depth);
                if (e == Exception)
                    return e;
                output.Add(e);
            }
            x.Stack.Count--;
            for (int i = 0; i < x.Circular.Count; i++)
                if (x.Circular[i] == v)
                {
                    ulong mark = Joined("<ref *", NumberToString(i + 1), "> ");
                    if (LengthOfText(basis) > 0)
                        basis = Concat(mark, basis);
                    else
                        prefix = Concat(mark, prefix);
                }
            int entries = output.Count;
            if (isArray && entries > 6)
            {
                output = Group(x, output, v);
                grouped = output.Count != entries;
            }

            /* On one line, if it is short and only a few levels are inside */
            ulong start = Concat(prefix, Single(open));
            if (x.CurrentDepth - depth < Compact && !grouped)
            {
                uint total = (uint)output.Count + (uint)output.Count + (uint)x.Indentation + LengthOfText(start) + LengthOfText(basis) + 10;
                bool fits = true;
                for (int i = 0; i < output.Count; i++)
                {
                    total += LengthOfText(output[i]);
                    fits &= !HasBreak(output[i]);
                }
                if (fits && total <= BreakLength)
                    return Lines(basis, start, output, Of(", "), Single(' '), close);
            }
            Builder space = new Builder();
            space.Add(10);
            for (int i = 0; i < x.Indentation; i++)
                space.Add(' ');
            ulong end = space.Finish();
            ulong before = Concat(end, Of("  "));
            return Concat(Lines(basis, Concat(start, before), output, Concat(Single(','), before), end, close), Empty);
        }

        private static ulong Lines(ulong basis, ulong start, List output, ulong between, ulong end, uint close)
        {
            Builder b = new Builder();
            if (LengthOfText(basis) > 0)
            {
                b.Add(AsStr(basis << 32));
                b.Add(' ');
            }
            b.Add(AsStr(start << 32));
            if (end == Single(' '))
                b.Add(' ');
            for (int i = 0; i < output.Count; i++)
            {
                if (i > 0)
                    b.Add(AsStr(between << 32));
                b.Add(AsStr(output[i] << 32));
            }
            b.Add(AsStr(end << 32));
            b.Add(close);
            return b.Finish();
        }

        private static ulong InspectProperty(Inspector x, ulong v, ulong key, int depth)
        {
            ulong text;
            GetOwn(AsObj(v << 32), key);
            if ((ownAttributes & Attr.Accessor) != 0 && Memory.IsNull(AsAccessor(ownValue << 32).Cell))
            {
                Accessor a = AsAccessor(ownValue << 32);
                text = Of(a.Set == Undefined ? "[Getter]" : a.Get == Undefined ? "[Setter]" : "[Getter/Setter]");
            }
            else
            {
                ulong e = (ownAttributes & Attr.Accessor) != 0 ? Memory.LoadUInt64(AsAccessor(ownValue << 32).Cell) : ownValue;
                x.Indentation += 2;
                text = e == Uninit ? Of("<uninitialized>") : Inspect(x, e, depth + 1, false);
                x.Indentation -= 2;
                if (text == Exception)
                    return text;
            }
            ulong name = IsSymbol(key) ? Of(SymbolText(key)) : KeyToValue(key);
            if (!IsSymbol(key) && !IsIdentifier(Flat(AsStr(name << 32))))
                name = Quoted(name);
            return Concat(Concat(name, Of(": ")), text);
        }

        private static void AddElements(Inspector x, ulong v, int depth, List output)
        {
            uint n = AsObj(v << 32).Kind == Kind.Array ? AsObj(v << 32).Length : (uint)LengthOf(v);
            uint i = 0;
            while (i < n && (uint)output.Count < MaxElements)
            {
                uint missing = 0;
                while (i < n && !GetOwn(AsObj(v << 32), Of(i)))
                {
                    missing++;
                    i++;
                }
                if (missing > 0)
                {
                    output.Add(Joined("<", NumberToString(missing), missing == 1 ? " empty item>" : " empty items>"));
                    continue;
                }
                ulong e = (ownAttributes & Attr.Accessor) != 0 ? Of("[Getter]") : ownValue;
                x.Indentation += 2;
                output.Add(Inspect(x, e, depth + 1, false));
                x.Indentation -= 2;
                if (output[output.Count - 1] == Exception)
                    return;
                i++;
            }
            if (i < n)
                output.Add(More(n - i));
        }

        private static ulong More(uint n) => Joined("... ", NumberToString(n), n == 1 ? " more item" : " more items");

        private static void AddEntries(Inspector x, MapTable t, uint position, byte what, int depth, List output)
        {
            t = Current(t, ref position);
            x.Indentation += 2;
            for (uint i = position; i < (uint)t.Used; i++)
            {
                if (t.Keys[i].V == Hole)
                    continue;
                ulong key = Inspect(x, what == Cursor.MapValues ? t.Values[i].V : t.Keys[i].V, depth + 1, false);
                if (key != Exception && (what == Cursor.MapEntries || what == Cursor.SetEntries))
                {
                    ulong e = Inspect(x, t.Values != null ? t.Values[i].V : t.Keys[i].V, depth + 1, false);
                    key = e == Exception ? e : Concat(Concat(key, Of(" => ")), e);
                }
                output.Add(key);
                if (key == Exception)
                    break;
            }
            x.Indentation -= 2;
        }

        /* Puts many short elements in columns. */
        private static List Group(Inspector x, List output, ulong v)
        {
            uint total = 0, longest = 0;
            int n = output.Count;
            uint length = AsObj(v << 32).Length;
            if (length > MaxElements && n > (int)MaxElements)
                n--; /* "... more items" */
            for (int i = 0; i < n; i++)
            {
                uint l = LengthOfText(output[i]);
                total += l + 2;
                longest = Math.Max(longest, l);
            }
            uint actual = longest + 2;
            if (actual * 3 + (uint)x.Indentation >= BreakLength || (total * 1.0 / actual <= 5 && longest > 6))
                return output;
            double bias = MathOps.Sqrt(actual - total * 1.0 / output.Count), biased = Math.Max(actual - 3 - bias, 1.0);
            double columns = Math.Min(MathOps.Floor(MathOps.Sqrt(2.5 * biased * n) / biased + 0.5), MathOps.Floor((double)(BreakLength - x.Indentation) / actual));
            columns = Math.Min(columns, Compact * 4.0);
            columns = Math.Min(columns, 15.0);
            int width = (int)columns;
            if (width <= 1)
                return output;
            bool numbers = true;
            for (uint i = 0; i < (uint)output.Count && i < length; i++)
                numbers &= GetOwn(AsObj(v << 32), Of(i)) && IsNumber(ownValue);
            List rows = new List();
            for (int i = 0; i < n; i += width)
            {
                int end = Math.Min(i + width, n);
                Builder b = new Builder();
                for (int k = i; k < end; k++)
                {
                    uint column = 0;
                    for (int r = k - i; r < output.Count; r += width)
                        if (r < n)
                            column = Math.Max(column, LengthOfText(output[r]));
                    uint padding = column - LengthOfText(output[k]);
                    if (numbers)
                        for (uint s = 0; s < padding; s++)
                            b.Add(' ');
                    b.Add(AsStr(output[k] << 32));
                    if (k == end - 1)
                        break;
                    b.Add(", ");
                    if (!numbers)
                        for (uint s = 0; s < padding; s++)
                            b.Add(' ');
                }
                rows.Add(b.Finish());
            }
            if (n < output.Count)
                rows.Add(output[n]);
            return rows;
        }

        /* ---- For modules of a host ------------------------------------------ */

        /// <summary>A function for programs: ulong F(ulong arguments), with an array. It can return js_throw(…).</summary>
        [SevmExport("js_host_function", Direct = true)]
        public static ulong NewHostFunction(ulong name, MemPtr code, int parameters)
        {
            Fn f = NewMany(ToKey(name), (ulong)(delegate*<ulong, ulong, uint, Value[], ulong>)&HostEntry, parameters);
            f.Extra = Of((uint)((ulong)code >> 32));
            f.Fields = Of((uint)(ulong)code);
            return Of(f);
        }

        /// <summary>Throws a TypeError with this message.</summary>
        [SevmExport("js_throw_type", Direct = true)]
        public static ulong ThrowTypeError(ulong message) => Throw(NewError(TypeError, message));

        private static ulong HostEntry(ulong f, ulong self, uint argc, Value[] a)
        {
            ulong code = (ulong)MathOps.DoubleOf(AsFn(f << 32).Extra) << 32 | (ulong)MathOps.DoubleOf(AsFn(f << 32).Fields);
            return ((delegate*<ulong, ulong>)code)(Of(ArrayOf(a, 0, argc & ~IsNew)));
        }
    }
}
