// Conversions and operators. Compiled code handles numbers itself and calls these for the rest.
using System;
using sevmciltcore;

namespace Js
{
    public static partial class Rt
    {
        /* ---- Exceptions ---------------------------------------------------- */

        public const int BaseError = 0, TypeError = 1, RangeError = 2, SyntaxError = 3, ReferenceError = 4, EvalError = 5, UriError = 6, AggregateError = 7;

        /// <summary>The exception on its way, or undefined. For a thrown undefined it is Uninit.</summary>
        [SevmTagged] public static ulong Pending = Undefined;
        private static readonly Value[] errorProtos = new Value[8];

        [SevmExport("js_throw", Direct = true)]
        public static ulong Throw(ulong value)
        {
            Pending = value == Undefined ? Uninit : value;
            return Exception;
        }

        public static ulong Throw(int type, string message) => Throw(NewError(type, Of(message)));

        public static ulong NewError(int type, ulong message)
        {
            Obj o = NewObject(errorProtos[type].V, Kind.Error);
            Append(o, Names.Message, Attr.Hidden, message);
            return Of(o);
        }

        /// <summary>Takes the exception, for `catch`.</summary>
        [SevmExport("js_catch", Direct = true)]
        public static ulong Catch()
        {
            ulong v = Pending;
            Pending = Undefined;
            return v == Uninit ? Undefined : v;
        }

        /// <summary>A value in messages.</summary>
        public static string Display(ulong v)
        {
            if (IsObject(v))
                return IsCallable(v) ? (AsFn(v << 32).Type & FnType.Class) != 0 ? "class " + FunctionName(v) : FunctionName(v).Length == 0 ? "(intermediate value)" : FunctionName(v)
                    : DisplayObject(v);
            if (IsSymbol(v))
                return SymbolText(v);
            ulong s = ToStringOf(v);
            return ToText(AsStr(s << 32));
        }

        private static string FunctionName(ulong f)
        {
            ulong name = AsFn(f << 32).Name;
            return IsString(name) ? ToText(AsStr(name << 32)) : "";
        }

        private static string DisplayObject(ulong v)
        {
            if (!IsObject(v))
                return Display(v);
            Obj o = AsObj(v << 32);
            if (o.Kind == Kind.Array)
                return "[object Array]";
            if (o.Kind == Kind.Namespace)
                return "[object Module]";
            /* The name of its class, without running code of the program */
            for (; o.Shape.Proto != Null; o = AsObj(o.Shape.Proto << 32))
            {
                int at = AsObj(o.Shape.Proto << 32).Shape.Find(Names.Constructor);
                if (at >= 0 && IsCallable(AsObj(o.Shape.Proto << 32).Slots[at].V))
                    return "#<" + FunctionName(AsObj(o.Shape.Proto << 32).Slots[at].V) + ">";
            }
            return "[object Object]";
        }

        /* ---- Conversions --------------------------------------------------- */

        public const int HintDefault = 0, HintNumber = 1, HintString = 2;

        public static ulong ToPrimitive(ulong v, int hint)
        {
            if (!IsObject(v))
                return v;
            ulong f = Get(v, Names.ToPrimitive);
            if (f == Exception)
                return f;
            if (!IsNullish(f))
            {
                ulong r = Call1(f, v, hint == HintDefault ? Names.Default : hint == HintNumber ? Names.Number : Names.String);
                return IsObject(r) ? Throw(TypeError, "Cannot convert object to primitive value") : r;
            }
            for (int i = 0; i < 2; i++)
            {
                f = Get(v, (hint == HintString) == (i == 0) ? Names.ToStringName : Names.ValueOf);
                if (f == Exception)
                    return f;
                if (!IsCallable(f))
                    continue;
                ulong r = Call(f, v);
                if (!IsObject(r))
                    return r;
            }
            return Throw(TypeError, "Cannot convert object to primitive value");
        }

        /// <summary>After an exception, `Pending` is set and the result has no meaning.</summary>
        public static double ToNumber(ulong v)
        {
            if (v < Undefined)
                return MathOps.DoubleOf(v);
            if (v == Undefined)
                return NaN;
            if (v == Null || v == False)
                return 0;
            if (v == True)
                return 1;
            if (IsString(v))
                return StringToNumber(AsStr(v << 32));
            if (IsSymbol(v))
            {
                Throw(TypeError, "Cannot convert a Symbol value to a number");
                return NaN;
            }
            v = ToPrimitive(v, HintNumber);
            return v == Exception ? NaN : ToNumber(v);
        }

        /// <summary>The same as a value, so that it can be the exception mark.</summary>
        [SevmExport("js_to_number", Direct = true)]
        public static ulong ToNumberValue(ulong v)
        {
            if (v < Undefined)
                return v;
            double d = ToNumber(v);
            return Pending != Undefined ? Exception : Of(d);
        }

        public static int ToInt32(double d)
        {
            if (d > -9e18 && d < 9e18)
                return (int)(long)d;
            if (!IsFinite(d))
                return 0;
            d %= 4294967296.0;
            return (int)(long)d;
        }

        [SevmExport("js_to_int32", Direct = true)]
        public static int ToInt32Slow(double d) => ToInt32(d);

        /// <summary>Rounds towards 0. NaN becomes 0.</summary>
        public static double ToInteger(ulong v)
        {
            double d = ToNumber(v);
            return Double.IsNaN(d) ? 0 : d < 0 ? MathOps.Ceiling(d) + 0.0 : MathOps.Floor(d);
        }

        [SevmExport("js_truthy", Direct = true)]
        public static bool Truthy(ulong v)
        {
            if (v < Undefined)
                return MathOps.DoubleOf(v) < 0 || MathOps.DoubleOf(v) > 0;
            if (v < FirstReference)
                return v == True;
            return !IsString(v) || AsStr(v << 32).Length != 0;
        }

        /// <summary>A string, or the exception mark.</summary>
        [SevmExport("js_to_string", Direct = true)]
        public static ulong ToStringOf(ulong v)
        {
            if (v < Undefined)
                return NumberToString(MathOps.DoubleOf(v));
            uint tag = (uint)(v >> 48);
            if (tag == StringTag)
                return v;
            if (tag == SymbolTag)
                return Throw(TypeError, "Cannot convert a Symbol value to a string");
            if (tag == ObjectTag)
            {
                v = ToPrimitive(v, HintString);
                return v == Exception ? v : ToStringOf(v);
            }
            return v == Undefined ? Names.Undefined : v == Null ? Names.Null : v == True ? Names.True : v == False ? Names.False : v;
        }

        public static ulong ToObject(ulong v)
        {
            if (IsObject(v))
                return v;
            if (IsNullish(v))
                return Throw(TypeError, "Cannot convert undefined or null to object");
            Boxed b = new Boxed();
            Obj proto = PrototypeOfPrimitive(v);
            b.Shape = RootOf(Of(proto));
            b.Kind = IsString(v) ? Kind.String : IsSymbol(v) ? Kind.Symbol : IsNumber(v) ? Kind.Number : Kind.Boolean;
            b.Primitive = v;
            return Of(b);
        }

        [SevmExport("js_typeof", Direct = true)]
        public static ulong TypeOf(ulong v) =>
            v < Undefined ? Names.Number : v == Undefined ? Names.Undefined : v == True || v == False ? Names.Boolean
            : IsString(v) ? Names.String : IsSymbol(v) ? Names.Symbol : IsCallable(v) ? Names.Function : Names.Object;

        /* ---- Operators ----------------------------------------------------- */

        [SevmExport("js_add", Direct = true)]
        public static ulong Add(ulong a, ulong b)
        {
            if (IsString(a) && IsString(b))
                return Concat(a, b);
            if (a < Undefined && b < Undefined)
                return Clean(MathOps.DoubleOf(a) + MathOps.DoubleOf(b));
            a = ToPrimitive(a, HintDefault);
            if (a == Exception)
                return a;
            b = ToPrimitive(b, HintDefault);
            if (b == Exception)
                return b;
            if (IsString(a) || IsString(b))
            {
                a = ToStringOf(a);
                if (a == Exception)
                    return a;
                b = ToStringOf(b);
                return b == Exception ? b : Concat(a, b);
            }
            double x = ToNumber(a);
            if (Pending != Undefined)
                return Exception;
            double y = ToNumber(b);
            return Pending != Undefined ? Exception : Clean(x + y);
        }

        public const int Sub = 1, Mul = 2, Div = 3, Mod = 4, Exp = 5, BitAnd = 6, BitOr = 7, BitXor = 8, Shl = 9, Shr = 10, Ushr = 11;

        /// <summary>All operators whose operands become numbers.</summary>
        [SevmExport("js_arithmetic", Direct = true)]
        public static ulong Arithmetic(ulong a, ulong b, int op)
        {
            double x = ToNumber(a);
            if (Pending != Undefined)
                return Exception;
            double y = ToNumber(b);
            if (Pending != Undefined)
                return Exception;
            switch (op)
            {
                case Sub: return Clean(x - y);
                case Mul: return Clean(x * y);
                case Div: return Clean(x / y);
                case Mod: return Clean(x % y);
                case Exp: return Clean(Power(x, y));
            }
            int l = ToInt32(x), r = ToInt32(y);
            switch (op)
            {
                case BitAnd: return Of(l & r);
                case BitOr: return Of(l | r);
                case BitXor: return Of(l ^ r);
                case Shl: return Of(l << (r & 31));
                case Shr: return Of(l >> (r & 31));
                default: return Of((uint)l >> (r & 31));
            }
        }

        public static double Power(double x, double y)
        {
            if (Double.IsNaN(y) || (!IsFinite(y) && (x == 1 || x == -1)))
                return NaN; /* the C library gives 1 */
            return MathOps.Pow(x, y);
        }

        [SevmExport("js_strict_equals", Direct = true)]
        public static bool StrictEquals(ulong a, ulong b)
        {
            if (a < Undefined && b < Undefined)
                return MathOps.DoubleOf(a) == MathOps.DoubleOf(b);
            return a == b || (IsString(a) && IsString(b) && SameText(AsStr(a << 32), AsStr(b << 32)));
        }

        /// <summary>Object.is: NaN is the same as itself, and -0 is not 0.</summary>
        public static bool SameValue(ulong a, ulong b)
        {
            if (a < Undefined && b < Undefined)
                return a == b || (Double.IsNaN(MathOps.DoubleOf(a)) && Double.IsNaN(MathOps.DoubleOf(b)));
            return StrictEquals(a, b);
        }

        /// <summary>`==`: 0 or 1, or a value above for an exception.</summary>
        [SevmExport("js_equals", Direct = true)]
        public static int LooseEquals(ulong a, ulong b)
        {
            while (true)
            {
                if (IsNullish(a) || IsNullish(b))
                    return IsNullish(a) && IsNullish(b) ? 1 : 0;
                uint x = TypeClass(a), y = TypeClass(b);
                if (x == y)
                    return StrictEquals(a, b) ? 1 : 0;
                if (a == True || a == False)
                    a = a == True ? Of(1) : Of(0);
                else if (b == True || b == False)
                    b = b == True ? Of(1) : Of(0);
                else if (x == 4)
                {
                    a = ToPrimitive(a, HintDefault);
                    if (a == Exception)
                        return 2;
                }
                else if (y == 4)
                {
                    b = ToPrimitive(b, HintDefault);
                    if (b == Exception)
                        return 2;
                }
                else if (x == 3 || y == 3)
                    return 0;
                else
                    return ToNumber(a) == ToNumber(b) ? 1 : 0;
            }
        }

        private static uint TypeClass(ulong v) => v < Undefined ? 1u : IsString(v) ? 2u : IsSymbol(v) ? 3u : IsObject(v) ? 4u : 5u;

        /// <summary>Compares a and b: 0 for less, 1 for equal, 2 for greater, 3 if one is NaN, 4 for an exception.
        /// Converts the left one first.</summary>
        [SevmExport("js_compare", Direct = true)]
        public static int CompareValues(ulong a, ulong b)
        {
            a = ToPrimitive(a, HintNumber);
            if (a == Exception)
                return 4;
            b = ToPrimitive(b, HintNumber);
            if (b == Exception)
                return 4;
            if (IsString(a) && IsString(b))
                return Compare(AsStr(a << 32), AsStr(b << 32)) + 1;
            double x = ToNumber(a);
            if (Pending != Undefined)
                return 4;
            double y = ToNumber(b);
            if (Pending != Undefined)
                return 4;
            return x < y ? 0 : x == y ? 1 : x > y ? 2 : 3;
        }

        [SevmExport("js_instanceof", Direct = true)]
        public static ulong InstanceOf(ulong v, ulong type)
        {
            if (!IsObject(type))
                return Throw(TypeError, "Right-hand side of 'instanceof' is not callable");
            ulong f = Get(type, Names.HasInstance);
            if (f == Exception)
                return f;
            if (!IsNullish(f) && f != FunctionHasInstance)
            {
                f = Call1(f, type, v);
                return f == Exception ? f : Of(Truthy(f));
            }
            if (!IsCallable(type))
                return Throw(TypeError, "Right-hand side of 'instanceof' is not callable");
            return OrdinaryHasInstance(type, v);
        }

        public static ulong OrdinaryHasInstance(ulong type, ulong v)
        {
            if (!IsCallable(type))
                return False;
            Fn f = AsFn(type << 32);
            if ((f.Type & FnType.Bound) != 0)
                return InstanceOf(v, f.Fields);
            if (!IsObject(v))
                return False;
            ulong proto = Get(type, Names.Prototype);
            if (proto == Exception)
                return proto;
            if (!IsObject(proto))
                return Throw(TypeError, "Function has non-object prototype '" + Display(proto) + "' in instanceof check");
            for (ulong p = AsObj(v << 32).Shape.Proto; p != Null; p = AsObj(p << 32).Shape.Proto)
                if (p == proto)
                    return True;
            return False;
        }

        [SevmExport("js_in", Direct = true)]
        public static ulong In(ulong key, ulong target)
        {
            if (!IsObject(target))
                return Throw(TypeError, "Cannot use 'in' operator to search for '" + Display(key) + "' in " + Display(target));
            key = ToKey(key);
            return key == Exception ? key : Of(Has(AsObj(target << 32), key));
        }

        /* ---- Properties, as compiled code uses them ------------------------- */

        [SevmExport("js_get", Direct = true)]
        public static ulong GetValue(ulong target, ulong key)
        {
            if (key < Undefined && IsObject(target))
            {
                Obj o = AsObj(target << 32);
                double d = MathOps.DoubleOf(key);
                uint i = (uint)d;
                if (i == d && o.Items != null && i < (uint)o.Items.Length)
                {
                    ulong v = o.Items[i].V;
                    if (v != Hole)
                        return v;
                }
            }
            else if (key < Undefined && IsString(target))
            {
                Str s = AsStr(target << 32);
                double d = MathOps.DoubleOf(key);
                uint i = (uint)d;
                if (i == d && i < s.Length)
                    return Single(UnitAt(Flat(s), i));
            }
            if (IsNullish(target))
                return Throw(TypeError, "Cannot read properties of " + Display(target) + " (reading '" + Display(key) + "')");
            key = ToKey(key);
            return key == Exception ? key : Get(target, key);
        }

        [SevmExport("js_get_name", Direct = true)]
        public static ulong GetName(ulong target, ulong atom) => Get(target, atom);

        [SevmExport("js_set", Direct = true)]
        public static ulong SetValue(ulong target, ulong key, ulong value)
        {
            if (key < Undefined && IsObject(target))
            {
                Obj o = AsObj(target << 32);
                double d = MathOps.DoubleOf(key);
                uint i = (uint)d;
                if (i == d && o.Items != null && i < (uint)o.Items.Length && (o.Flags & Flag.FrozenItems) == 0 && o.Items[i].V != Hole)
                {
                    o.Items[i].V = value;
                    return Undefined;
                }
            }
            if (IsNullish(target))
                return Throw(TypeError, "Cannot set properties of " + Display(target) + " (setting '" + Display(key) + "')");
            key = ToKey(key);
            return key == Exception ? key : Set(target, key, value);
        }

        [SevmExport("js_set_name", Direct = true)]
        public static ulong SetName(ulong target, ulong atom, ulong value) => Set(target, atom, value);

        [SevmExport("js_delete", Direct = true)]
        public static ulong DeleteValue(ulong target, ulong key)
        {
            key = ToKey(key);
            return key == Exception ? key : Delete(target, key);
        }
    }
}
