// Number, Math, and the global functions for numbers.
using System;
using Sevm.Numbers;
using sevmciltcore;

namespace Js
{
    public static unsafe partial class Rt
    {

        private static void CreateNumber()
        {
            NumberProto = Of(NewBoxed(ObjectProto, Kind.Number, Of(0)));
            ulong c = Constructor("Number", &NumberConstructor, 1, NumberProto);
            Constant(c, "EPSILON", Of(2.220446049250313e-16));
            Constant(c, "MAX_SAFE_INTEGER", Of(9007199254740991.0));
            Constant(c, "MAX_VALUE", Of(1.7976931348623157e308));
            Constant(c, "MIN_SAFE_INTEGER", Of(-9007199254740991.0));
            Constant(c, "MIN_VALUE", 1);
            Constant(c, "NEGATIVE_INFINITY", Of(-Infinity));
            Constant(c, "NaN", CanonicalNaN);
            Constant(c, "POSITIVE_INFINITY", Of(Infinity));
            Method(c, "isFinite", &NumberIsFinite, 1);
            Method(c, "isInteger", &NumberIsInteger, 1);
            Method(c, "isNaN", &NumberIsNaN, 1);
            Method(c, "isSafeInteger", &NumberIsSafeInteger, 1);
            ulong parseFloat = Method(Global, "parseFloat", &GlobalParseFloat, 1), parseInt = Method(Global, "parseInt", &GlobalParseInt, 2);
            Append(AsObj(c << 32), Atom("parseFloat"), Attr.Hidden, parseFloat);
            Append(AsObj(c << 32), Atom("parseInt"), Attr.Hidden, parseInt);
            Method(Global, "isFinite", &GlobalIsFinite, 1);
            Method(Global, "isNaN", &GlobalIsNaN, 1);
            ulong p = NumberProto;
            Method(p, "toExponential", &NumberToExponential, 1);
            Method(p, "toFixed", &NumberToFixed, 1);
            Method(p, "toPrecision", &NumberToPrecision, 1);
            Method(p, "toString", &NumberToStringMethod, 1);
            Method(p, "valueOf", &NumberValueOf, 0);
        }

        private static ulong NumberConstructor(ulong f, ulong self, uint argc, Value[] a)
        {
            ulong v = (argc & ~IsNew) == 0 ? Of(0) : ToNumberValue(a[0].V);
            return v == Exception || (argc & IsNew) == 0 ? v : BoxedInstance(Kind.Number, NumberProto, v);
        }

        private static ulong NumberIsFinite(ulong self, ulong v, ulong b, ulong c) => Of(IsNumber(v) && IsFinite(MathOps.DoubleOf(v)));
        private static ulong NumberIsNaN(ulong self, ulong v, ulong b, ulong c) => Of(IsNumber(v) && Double.IsNaN(MathOps.DoubleOf(v)));
        private static bool IsInteger(ulong v) => IsNumber(v) && IsFinite(MathOps.DoubleOf(v)) && MathOps.Floor(MathOps.DoubleOf(v)) == MathOps.DoubleOf(v);
        private static ulong NumberIsInteger(ulong self, ulong v, ulong b, ulong c) => Of(IsInteger(v));
        private static ulong NumberIsSafeInteger(ulong self, ulong v, ulong b, ulong c) => Of(IsInteger(v) && Math.Abs(MathOps.DoubleOf(v)) <= 9007199254740991);

        private static ulong GlobalIsFinite(ulong self, ulong v, ulong b, ulong c)
        {
            double d = ToNumber(v);
            return Pending != Undefined ? Exception : Of(IsFinite(d));
        }

        private static ulong GlobalIsNaN(ulong self, ulong v, ulong b, ulong c)
        {
            double d = ToNumber(v);
            return Pending != Undefined ? Exception : Of(Double.IsNaN(d));
        }

        private static ulong GlobalParseFloat(ulong self, ulong v, ulong b, ulong c)
        {
            Str s = TextOf(v);
            return s == null ? Exception : Clean(ParseFloat(s));
        }

        private static ulong GlobalParseInt(ulong self, ulong v, ulong radix, ulong c)
        {
            Str s = TextOf(v);
            if (s == null)
                return Exception;
            int r = ToInt32(ToNumber(radix));
            return Pending != Undefined ? Exception : Clean(ParseInt(s, r));
        }

        private static ulong NumberValueOf(ulong self, ulong a, ulong b, ulong c)
        {
            ulong v = Unbox(self, Kind.Number);
            return v == Hole ? Throw(TypeError, "Number.prototype.valueOf requires that 'this' be a Number") : v;
        }

        private static ulong NumberToStringMethod(ulong self, ulong radix, ulong b, ulong c)
        {
            ulong v = Unbox(self, Kind.Number);
            if (v == Hole)
                return Throw(TypeError, "Number.prototype.toString requires that 'this' be a Number");
            double r = radix == Undefined ? 10 : ToInteger(radix);
            if (Pending != Undefined)
                return Exception;
            if (r < 2 || r > 36)
                return Throw(RangeError, "toString() radix must be between 2 and 36");
            return r == 10 ? NumberToString(MathOps.DoubleOf(v)) : ToRadix(MathOps.DoubleOf(v), (int)r);
        }

        private const int Fixed = 0, Exponential = 1, Precision = 2;

        private static ulong Formatted(ulong self, ulong digits, string method, int what)
        {
            ulong v = Unbox(self, Kind.Number);
            if (v == Hole)
                return Throw(TypeError, "Number.prototype." + method + " requires that 'this' be a Number");
            double d = MathOps.DoubleOf(v);
            double n = ToInteger(digits);
            if (Pending != Undefined)
                return Exception;
            if (what == Precision && digits == Undefined)
                return NumberToString(d);
            if (what != Fixed && !IsFinite(d))
                return NumberToString(d);
            if (n < (what == Precision ? 1 : 0) || n > 100)
                return Throw(RangeError, what == Fixed ? "toFixed() digits argument must be between 0 and 100"
                    : what == Exponential ? "toExponential() argument must be between 0 and 100" : "toPrecision() argument must be between 1 and 100");
            if (what == Exponential)
                return ToExponential(d, digits == Undefined ? -1 : (int)n);
            return what == Precision ? ToPrecision(d, (int)n) : !IsFinite(d) || Math.Abs(d) >= 1e21 ? NumberToString(d) : ToFixed(d, (int)n);
        }

        private static ulong NumberToFixed(ulong self, ulong n, ulong b, ulong c) => Formatted(self, n, "toFixed", Fixed);
        private static ulong NumberToExponential(ulong self, ulong n, ulong b, ulong c) => Formatted(self, n, "toExponential", Exponential);
        private static ulong NumberToPrecision(ulong self, ulong n, ulong b, ulong c) => Formatted(self, n, "toPrecision", Precision);

        /* ---- Math ---------------------------------------------------------- */

        private static void CreateMath()
        {
            ulong m = Of(NewObject());
            Append(AsObj(Global << 32), Atom("Math"), Attr.Hidden, m);
            Constant(m, "E", Of(2.718281828459045));
            Constant(m, "LN10", Of(2.302585092994046));
            Constant(m, "LN2", Of(0.6931471805599453));
            Constant(m, "LOG10E", Of(0.4342944819032518));
            Constant(m, "LOG2E", Of(1.4426950408889634));
            Constant(m, "PI", Of(Pi));
            Constant(m, "SQRT1_2", Of(0.7071067811865476));
            Constant(m, "SQRT2", Of(1.4142135623730951));
            Tag(m, "Math");
            OneNumber(m, "abs", &Abs);
            OneNumber(m, "acos", &Elementary.Acos);
            OneNumber(m, "acosh", &Elementary.Acosh);
            OneNumber(m, "asin", &Elementary.Asin);
            OneNumber(m, "asinh", &Elementary.Asinh);
            OneNumber(m, "atan", &Elementary.Atan);
            OneNumber(m, "atanh", &Elementary.Atanh);
            OneNumber(m, "cbrt", &Elementary.Cbrt);
            OneNumber(m, "ceil", &Ceil);
            OneNumber(m, "clz32", &Clz32);
            OneNumber(m, "cos", &Cos);
            OneNumber(m, "cosh", &Elementary.Cosh);
            OneNumber(m, "exp", &Elementary.Exp);
            OneNumber(m, "expm1", &Elementary.Expm1);
            OneNumber(m, "floor", &Floor);
            OneNumber(m, "fround", &Fround);
            OneNumber(m, "log", &Elementary.Log);
            OneNumber(m, "log10", &Elementary.Log10);
            OneNumber(m, "log1p", &Elementary.Log1p);
            OneNumber(m, "log2", &Elementary.Log2);
            OneNumber(m, "round", &RoundUp);
            OneNumber(m, "sign", &Sign);
            OneNumber(m, "sin", &Sin);
            OneNumber(m, "sinh", &Elementary.Sinh);
            OneNumber(m, "sqrt", &Sqrt);
            OneNumber(m, "tan", &Tan);
            OneNumber(m, "tanh", &Elementary.Tanh);
            OneNumber(m, "trunc", &Trunc);
            Method(m, "atan2", &MathAtan2, 2);
            Method(m, "imul", &MathImul, 2);
            Method(m, "pow", &MathPow, 2);
            Method(m, "random", &MathRandom, 0);
            ManyMethod(m, "hypot", &MathHypot, 2);
            ManyMethod(m, "max", &MathMax, 2);
            ManyMethod(m, "min", &MathMin, 2);
        }

        private static void OneNumber(ulong target, string name, delegate*<double, double> code)
        {
            ulong key = Atom(name);
            Fn f = NewNative(key, (MemPtr)(ulong)(delegate*<ulong, ulong, uint, ulong, ulong>)&OneNumberEntry, 1);
            f.Native = (MemPtr)(ulong)code;
            Append(AsObj(target << 32), key, Attr.Hidden, Of(f));
        }

        private static ulong OneNumberEntry(ulong f, ulong self, uint argc, ulong v)
        {
            double x;
            if ((argc & ~IsNew) == 0)
                x = NaN;
            else if (v < Undefined)
                x = MathOps.DoubleOf(v);
            else
            {
                x = ToNumber(v);
                if (Pending != Undefined)
                    return Exception;
            }
            return Clean(((delegate*<double, double>)(ulong)AsFn(f << 32).Native)(x));
        }

        private static bool TwoNumbers(ulong a, ulong b, out double x, out double y)
        {
            x = ToNumber(a);
            y = 0;
            if (Pending == Undefined)
                y = ToNumber(b);
            return Pending == Undefined;
        }

        private static ulong MathAtan2(ulong self, ulong a, ulong b, ulong c)
        {
            double y, x;
            return TwoNumbers(a, b, out y, out x) ? Clean(MathOps.Atan2(y, x)) : Exception;
        }

        private static ulong MathImul(ulong self, ulong a, ulong b, ulong c)
        {
            double x, y;
            return TwoNumbers(a, b, out x, out y) ? Of(ToInt32(x) * ToInt32(y)) : Exception;
        }

        private static ulong MathPow(ulong self, ulong a, ulong b, ulong c)
        {
            double x, y;
            return TwoNumbers(a, b, out x, out y) ? Clean(Power(x, y)) : Exception;
        }

        private static ulong MinMax(uint argc, Value[] a, bool max)
        {
            double r = max ? -Infinity : Infinity;
            for (uint i = 0; i < (argc & ~IsNew); i++)
            {
                double d = ToNumber(a[i].V);
                if (Pending != Undefined)
                    return Exception;
                r = max ? Math.Max(r, d) : Math.Min(r, d);
            }
            return Clean(r);
        }

        private static ulong MathMax(ulong f, ulong self, uint argc, Value[] a) => MinMax(argc, a, true);
        private static ulong MathMin(ulong f, ulong self, uint argc, Value[] a) => MinMax(argc, a, false);

        private static ulong MathHypot(ulong f, ulong self, uint argc, Value[] a)
        {
            uint n = argc & ~IsNew;
            double largest = 0;
            bool nan = false;
            for (uint i = 0; i < n; i++)
            {
                double d = Math.Abs(ToNumber(a[i].V));
                if (Pending != Undefined)
                    return Exception;
                a[i].V = Clean(d);
                nan |= Double.IsNaN(d);
                if (d > largest)
                    largest = d;
            }
            if (largest == Infinity)
                return Of(largest);
            if (nan)
                return CanonicalNaN;
            if (largest == 0)
                return Of(0);
            double sum = 0, lost = 0;
            for (uint i = 0; i < n; i++)
            {
                double q = MathOps.DoubleOf(a[i].V) / largest, term = q * q - lost, next = sum + term;
                lost = next - sum - term;
                sum = next;
            }
            return Of(MathOps.Sqrt(sum) * largest);
        }

        private static ulong random0 = 0x9E3779B97F4A7C15, random1 = 0xBF58476D1CE4E5B9;

        /// <summary>Starts Math.random at another place. Without this, all runs give the same numbers.</summary>
        [SevmExport("js_seed", Direct = true)]
        public static void Seed(ulong seed)
        {
            random0 = (seed ^ seed >> 30) * 0xBF58476D1CE4E5B9 | 1;
            random1 = (seed ^ seed >> 27) * 0x94D049BB133111EB | 1;
        }

        private static ulong MathRandom(ulong self, ulong a, ulong b, ulong c)
        {
            ulong x = random0, y = random1;
            random0 = y;
            x ^= x << 23;
            random1 = x ^ y ^ x >> 17 ^ y >> 26;
            return Of(((random1 + y) >> 11) * (1.0 / 9007199254740992.0));
        }

        /* ---- Functions of one number ---------------------------------------- */

        public const double Pi = 3.141592653589793;

        private static double Abs(double x) => MathOps.Abs(x);
        private static double Sqrt(double x) => MathOps.Sqrt(x);
        private static double Sin(double x) => MathOps.Sin(x);
        private static double Cos(double x) => MathOps.Cos(x);
        private static double Tan(double x) => MathOps.Tan(x);
        private static double Floor(double x) => MathOps.Floor(x);
        private static double Ceil(double x) => MathOps.Ceiling(x);
        private static double Trunc(double x) => x < 0 ? MathOps.Ceiling(x) : MathOps.Floor(x);
        private static double Sign(double x) => x > 0 ? 1 : x < 0 ? -1 : x;
        private static double Fround(double x) => (float)x;

        private static double RoundUp(double x)
        {
            double r = MathOps.Floor(x);
            if (r == x || Double.IsNaN(x))
                return x;
            r = x - r >= 0.5 ? r + 1 : r;
            return r == 0 && x < 0 ? -0.0 : r;
        }

        private static double Clz32(double x)
        {
            uint v = (uint)ToInt32(x);
            int n = 32;
            for (; v != 0; v >>= 1)
                n--;
            return n;
        }
    }
}
