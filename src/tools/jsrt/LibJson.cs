// JSON.
using System;
using sevmciltcore;

namespace Js
{
    /// <summary>What JSON.stringify needs everywhere.</summary>
    public class JsonWriter
    {
        public Builder Text = new Builder();
        [SevmTagged] public ulong Replacer = Rt.Undefined;
        public List Only;   /* the only names that count, or null */
        public Str Gap;
        public List Stack = new List();
    }

    public static unsafe partial class Rt
    {
        /* The VM limits the depth of calls, and an exception is better than the end of the program. */
        private const int MaxJsonDepth = 400;
        private const uint EndOfText = 0xFFFFFFFF;

        private static void CreateJson()
        {
            ulong j = Of(NewObject());
            Append(AsObj(Global << 32), Atom("JSON"), Attr.Hidden, j);
            Method(j, "parse", &JsonParse, 2);
            Method(j, "stringify", &JsonStringify, 3);
            Tag(j, "JSON");
        }

        /* ---- parse --------------------------------------------------------- */

        private static Str jsonText;
        private static uint jsonAt;
        private static int jsonDepth;

        private static ulong JsonError(string what) => Throw(SyntaxError, what + " in JSON at position " + Display(Of(jsonAt)));

        private static ulong JsonFail()
        {
            if (jsonAt >= jsonText.Length)
                return Throw(SyntaxError, "Unexpected end of JSON input");
            return JsonError("Unexpected token '" + ToText(AsStr(Single(UnitAt(jsonText, jsonAt)) << 32)) + "'");
        }

        private static uint JsonUnit() => jsonAt < jsonText.Length ? UnitAt(jsonText, jsonAt) : EndOfText;

        private static uint JsonPeek()
        {
            while (true)
            {
                uint c = JsonUnit();
                if (c != ' ' && c != '\n' && c != '\r' && c != '\t')
                    return c;
                jsonAt++;
            }
        }

        private static ulong JsonWord(string word, ulong value)
        {
            for (int i = 0; i < word.Length; i++, jsonAt++)
                if (JsonUnit() != word[i])
                    return JsonFail();
            return value;
        }

        private static bool JsonDigits()
        {
            uint start = jsonAt;
            while (JsonUnit() - '0' < 10)
                jsonAt++;
            return jsonAt > start;
        }

        private static ulong JsonNumber()
        {
            uint start = jsonAt;
            if (JsonUnit() == '-')
                jsonAt++;
            if (JsonUnit() == '0')
                jsonAt++;
            else if (!JsonDigits())
                return JsonFail();
            if (JsonUnit() == '.')
            {
                jsonAt++;
                if (!JsonDigits())
                    return JsonFail();
            }
            if ((JsonUnit() | 32) == 'e')
            {
                jsonAt++;
                if (JsonUnit() == '+' || JsonUnit() == '-')
                    jsonAt++;
                if (!JsonDigits())
                    return JsonFail();
            }
            return Clean(ScanDecimal(jsonText, start, jsonAt));
        }

        private static ulong JsonString()
        {
            uint start = ++jsonAt;
            Builder b = null;
            while (true)
            {
                uint c = JsonUnit();
                if (c == EndOfText)
                    return JsonError("Unterminated string");
                if (c < ' ')
                    return JsonError("Bad control character in string literal");
                if (c != '"' && c != '\\')
                {
                    jsonAt++;
                    continue;
                }
                if (c == '"' && b == null)
                    return Substring(jsonText, start, jsonAt++);
                if (b == null)
                    b = new Builder();
                b.Add(jsonText, start, jsonAt - start);
                jsonAt++;
                if (c == '"')
                    return b.Finish();
                c = JsonUnit();
                if (c == '"' || c == '\\' || c == '/')
                    b.Add(c);
                else if (c == 'b')
                    b.Add(8);
                else if (c == 'f')
                    b.Add(12);
                else if (c == 'n')
                    b.Add(10);
                else if (c == 'r')
                    b.Add(13);
                else if (c == 't')
                    b.Add(9);
                else if (c == 'u')
                {
                    uint unit = 0;
                    for (int i = 0; i < 4; i++)
                    {
                        jsonAt++;
                        int d = DigitOf(JsonUnit());
                        if (d < 0 || d >= 16)
                            return JsonError("Bad Unicode escape");
                        unit = unit * 16 + (uint)d;
                    }
                    b.Add(unit);
                }
                else
                    return JsonError("Bad escaped character");
                start = ++jsonAt;
            }
        }

        private static ulong JsonValue()
        {
            uint c = JsonPeek();
            if (c == '"')
                return JsonString();
            if (c == 't')
                return JsonWord("true", True);
            if (c == 'f')
                return JsonWord("false", False);
            if (c == 'n')
                return JsonWord("null", Null);
            if (c != '[' && c != '{')
                return c == '-' || c - '0' < 10 ? JsonNumber() : JsonFail();
            if (++jsonDepth > MaxJsonDepth)
                return Throw(RangeError, "JSON is nested too deeply");
            bool list = c == '[';
            uint end = list ? ']' : '}';
            Obj o = list ? NewArray(0, 0) : NewObject();
            jsonAt++;
            if (JsonPeek() == end)
                jsonAt++;
            else
                while (true)
                {
                    ulong key = 0;
                    if (!list)
                    {
                        if (JsonPeek() != '"')
                            return JsonFail();
                        key = JsonString();
                        if (key == Exception)
                            return key;
                        key = ToKey(key);
                        if (JsonPeek() != ':')
                            return JsonFail();
                        jsonAt++;
                    }
                    ulong v = JsonValue();
                    if (v == Exception)
                        return v;
                    if (list)
                        Push(o, v);
                    else
                        Define(o, key, v);
                    c = JsonPeek();
                    if (c != ',' && c != end)
                        return JsonFail();
                    jsonAt++;
                    if (c == end)
                        break;
                }
            jsonDepth--;
            return Of(o);
        }

        private static ulong JsonParse(ulong self, ulong text, ulong reviver, ulong c)
        {
            Str s = TextOf(text);
            if (s == null)
                return Exception;
            jsonText = s;
            jsonAt = 0;
            jsonDepth = 0;
            ulong v = JsonValue();
            if (v != Exception && JsonPeek() != EndOfText)
                v = Throw(SyntaxError, "Unexpected non-whitespace character after JSON at position " + Display(Of(jsonAt)));
            jsonText = null;
            if (v == Exception || !IsCallable(reviver))
                return v;
            Obj root = NewObject();
            Define(root, Empty, v);
            return Revive(Of(root), Empty, reviver);
        }

        private static ulong Revive(ulong holder, ulong key, ulong f)
        {
            ulong v = Get(holder, key);
            if (v == Exception)
                return v;
            if (IsObject(v))
            {
                Obj o = AsObj(v << 32);
                List keys = OwnKeys(o, KeyStrings);
                for (int i = 0; i < keys.Count; i++)
                {
                    ulong r = Revive(v, keys[i], f);
                    if (r == Exception)
                        return r;
                    if (r != Undefined)
                        Define(o, keys[i], r);
                    else if (GetOwn(o, keys[i]) && (ownAttributes & Attr.Configurable) != 0)
                        Delete(v, keys[i]);
                }
            }
            return Call2(f, holder, KeyToValue(key), v);
        }

        /* ---- stringify ----------------------------------------------------- */

        private static ulong JsonStringify(ulong self, ulong v, ulong replacer, ulong space)
        {
            JsonWriter w = new JsonWriter();
            if (IsCallable(replacer))
                w.Replacer = replacer;
            else if (IsObject(replacer) && AsObj(replacer << 32).Kind == Kind.Array)
            {
                w.Only = new List();
                uint n = ArrayLength(replacer);
                for (uint i = 0; i < n; i++)
                {
                    ulong name = At(replacer, i);
                    if (name == Exception)
                        return name;
                    byte kind = IsObject(name) ? AsObj(name << 32).Kind : Kind.Plain;
                    if (!IsString(name) && !IsNumber(name) && kind != Kind.String && kind != Kind.Number)
                        continue;
                    name = ToStringOf(name);
                    if (name == Exception)
                        return name;
                    name = ToKey(name);
                    bool known = false;
                    for (int k = 0; k < w.Only.Count; k++)
                        known |= w.Only[k] == name;
                    if (!known)
                        w.Only.Add(name);
                }
            }
            if (IsObject(space))
            {
                byte kind = AsObj(space << 32).Kind;
                space = kind == Kind.Number ? ToNumberValue(space) : kind == Kind.String ? ToStringOf(space) : Undefined;
                if (space == Exception)
                    return space;
            }
            if (IsNumber(space))
                w.Gap = AsStr(Repeated(AsStr(Single(' ') << 32), Math.Min(Math.Max(ToInteger(space), 0.0), 10.0)) << 32);
            else if (IsString(space))
                w.Gap = AsStr(Substring(AsStr(space << 32), 0, Math.Min(AsStr(space << 32).Length, 10)) << 32);
            if (w.Gap != null && w.Gap.Length == 0)
                w.Gap = null;
            Obj root = NewObject();
            Define(root, Empty, v);
            ulong r = JsonWrite(w, Of(root), Empty, v);
            return r == True ? w.Text.Finish() : r == False ? Undefined : r;
        }

        private static void JsonLine(JsonWriter w)
        {
            if (w.Gap == null)
                return;
            w.Text.Add(10);
            for (int i = 0; i < w.Stack.Count; i++)
                w.Text.Add(w.Gap);
        }

        private static void JsonQuote(Builder b, Str s)
        {
            s = Flat(s);
            b.Add('"');
            for (uint i = 0; i < s.Length; i++)
            {
                uint c = UnitAt(s, i);
                bool pair = PairAt(s, i);
                if (c == '"' || c == '\\')
                {
                    b.Add('\\');
                    b.Add(c);
                }
                else if (c < ' ' || (!pair && (c & 0xF800) == 0xD800))
                {
                    b.Add('\\');
                    uint letter = c == 8 ? 'b' : c == 9 ? 't' : c == 10 ? 'n' : c == 12 ? 'f' : c == 13 ? 'r' : 'u';
                    b.Add(letter);
                    if (letter == 'u')
                        for (int k = 12; k >= 0; k -= 4)
                            b.Add(DigitChar((int)(c >> k) & 15));
                }
                else
                {
                    b.Add(c);
                    if (pair)
                        b.Add(UnitAt(s, ++i));
                }
            }
            b.Add('"');
        }

        /* Writes a value. False if there is none in JSON, or the exception mark. */
        private static ulong JsonWrite(JsonWriter w, ulong holder, ulong key, ulong v)
        {
            if (IsObject(v))
            {
                ulong f = Get(v, Names.ToJson);
                if (f == Exception)
                    return f;
                if (IsCallable(f))
                {
                    v = Call1(f, v, KeyToValue(key));
                    if (v == Exception)
                        return v;
                }
            }
            if (w.Replacer != Undefined)
            {
                v = Call2(w.Replacer, holder, KeyToValue(key), v);
                if (v == Exception)
                    return v;
            }
            if (IsObject(v))
            {
                byte kind = AsObj(v << 32).Kind;
                if (kind == Kind.Number)
                    v = ToNumberValue(v);
                else if (kind == Kind.String)
                    v = ToStringOf(v);
                else if (kind == Kind.Boolean)
                    v = AsBoxed(v << 32).Primitive;
                if (v == Exception)
                    return v;
            }
            if (IsString(v))
            {
                JsonQuote(w.Text, AsStr(v << 32));
                return True;
            }
            if (IsNumber(v) || v == Null || v == True || v == False)
            {
                if (IsNumber(v) && !IsFinite(MathOps.DoubleOf(v)))
                    v = Null;
                w.Text.Add(AsStr(ToStringOf(v) << 32));
                return True;
            }
            if (!IsObject(v) || IsCallable(v))
                return False;
            for (int i = 0; i < w.Stack.Count; i++)
                if (w.Stack[i] == v)
                    return Throw(TypeError, "Converting circular structure to JSON");
            if (w.Stack.Count >= MaxJsonDepth)
                return Throw(RangeError, "An object is nested too deeply for JSON");
            w.Stack.Add(v);
            bool list = AsObj(v << 32).Kind == Kind.Array, any = false;
            w.Text.Add(list ? '[' : '{');
            List keys = list ? null : w.Only != null ? w.Only : OwnKeys(AsObj(v << 32), KeyStrings);
            uint n = list ? ArrayLength(v) : (uint)keys.Count;
            for (uint i = 0; i < n; i++)
            {
                ulong name = list ? Of(i) : keys[(int)i];
                ulong e = Get(v, name);
                if (e == Exception)
                    return e;
                uint before = w.Text.Length;
                if (any)
                    w.Text.Add(',');
                JsonLine(w);
                if (!list)
                {
                    JsonQuote(w.Text, AsStr(KeyToValue(name) << 32));
                    w.Text.Add(':');
                    if (w.Gap != null)
                        w.Text.Add(' ');
                }
                ulong r = JsonWrite(w, v, name, e);
                if (r == Exception)
                    return r;
                if (r == False && !list)
                {
                    w.Text.Length = before;
                    continue;
                }
                if (r == False)
                    w.Text.Add("null");
                any = true;
            }
            w.Stack.Count--;
            if (any)
                JsonLine(w);
            w.Text.Add(list ? ']' : '}');
            return True;
        }
    }
}
