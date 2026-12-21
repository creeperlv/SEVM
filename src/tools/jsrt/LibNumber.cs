// Number, Math, and the global functions for numbers.
//
// exp, expm1, log, log1p, log10, log2, asin, acos, atan, sinh, cosh, tanh, asinh, acosh, atanh and cbrt follow fdlibm:
//   Copyright (C) 1993 by Sun Microsystems, Inc. All rights reserved.
//   Developed at SunSoft, a Sun Microsystems, Inc. business.
//   Permission to use, copy, modify, and distribute this software is freely granted, provided that this notice is preserved.
using System;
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
            OneNumber(m, "acos", &Acos);
            OneNumber(m, "acosh", &Acosh);
            OneNumber(m, "asin", &Asin);
            OneNumber(m, "asinh", &Asinh);
            OneNumber(m, "atan", &Atan);
            OneNumber(m, "atanh", &Atanh);
            OneNumber(m, "cbrt", &Cbrt);
            OneNumber(m, "ceil", &Ceil);
            OneNumber(m, "clz32", &Clz32);
            OneNumber(m, "cos", &Cos);
            OneNumber(m, "cosh", &Cosh);
            OneNumber(m, "exp", &Exp_);
            OneNumber(m, "expm1", &Expm1);
            OneNumber(m, "floor", &Floor);
            OneNumber(m, "fround", &Fround);
            OneNumber(m, "log", &Log);
            OneNumber(m, "log10", &Log10);
            OneNumber(m, "log1p", &Log1p);
            OneNumber(m, "log2", &Log2);
            OneNumber(m, "round", &RoundUp);
            OneNumber(m, "sign", &Sign);
            OneNumber(m, "sin", &Sin);
            OneNumber(m, "sinh", &Sinh);
            OneNumber(m, "sqrt", &Sqrt);
            OneNumber(m, "tan", &Tan);
            OneNumber(m, "tanh", &Tanh);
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

        private static uint High(double x) => (uint)(MathOps.BitsOf(x) >> 32);
        private static uint Low(double x) => (uint)MathOps.BitsOf(x);
        private static double WithHigh(double x, uint high) => MathOps.DoubleOf((ulong)high << 32 | (uint)MathOps.BitsOf(x));
        private static double WithoutLow(double x) => MathOps.DoubleOf(MathOps.BitsOf(x) >> 32 << 32);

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

        private const double Ln2High = 6.93147180369123816490e-01, Ln2Low = 1.90821492927058770002e-10, InvLn2 = 1.44269504088896338700e+00;

        private static double Exp_(double x)
        {
            const double P1 = 1.66666666666666019037e-01, P2 = -2.77777777770155933842e-03, P3 = 6.61375632143793436117e-05,
                P4 = -1.65339022054652515390e-06, P5 = 4.13813679705723846039e-08;
            if (Double.IsNaN(x))
                return x;
            if (x > 7.09782712893383973096e+02)
                return Infinity;
            if (x < -7.45133219101941108420e+02)
                return 0;
            double hi = 0, lo = 0, t, y;
            int k = 0;
            uint hx = High(x) & 0x7FFFFFFF;
            if (hx > 0x3FD62E42)
            {
                if (hx < 0x3FF0A2B2)
                {
                    if (x == 1)
                        return 2.718281828459045;
                    k = x < 0 ? -1 : 1;
                    hi = x - k * Ln2High;
                    lo = k * Ln2Low;
                }
                else
                {
                    k = (int)(InvLn2 * x + (x < 0 ? -0.5 : 0.5));
                    t = k;
                    hi = x - t * Ln2High;
                    lo = t * Ln2Low;
                }
                x = hi - lo;
            }
            else if (hx < 0x3E300000)
                return 1 + x;
            t = x * x;
            double twopk = MathOps.DoubleOf((ulong)(uint)(0x3FF00000 + ((k >= -1021 ? k : k + 1000) << 20)) << 32);
            double c = x - t * (P1 + t * (P2 + t * (P3 + t * (P4 + t * P5))));
            if (k == 0)
                return 1 - (x * c / (c - 2.0) - x);
            y = 1 - (lo - x * c / (2.0 - c) - hi);
            if (k >= -1021)
                return k == 1024 ? y * 2.0 * 8.98846567431158e307 : y * twopk;
            return y * twopk * 9.33263618503218878990e-302;
        }

        private static double Expm1(double x)
        {
            const double Q1 = -3.33333333333331316428e-02, Q2 = 1.58730158725481460165e-03, Q3 = -7.93650757867487942473e-05,
                Q4 = 4.00821782732936239552e-06, Q5 = -2.01099218183624371326e-07;
            uint hx = High(x);
            bool negative = hx >> 31 != 0;
            hx &= 0x7FFFFFFF;
            if (hx >= 0x4043687A)
            {
                if (hx >= 0x40862E42)
                {
                    if (hx >= 0x7FF00000)
                        return Double.IsNaN(x) ? x : negative ? -1.0 : x;
                    if (x > 7.09782712893383973096e+02)
                        return Infinity;
                }
                if (negative)
                    return -1.0;
            }
            double hi, lo, c = 0, t, e, y;
            int k;
            if (hx > 0x3FD62E42)
            {
                if (hx < 0x3FF0A2B2)
                {
                    k = negative ? -1 : 1;
                    hi = negative ? x + Ln2High : x - Ln2High;
                    lo = negative ? -Ln2Low : Ln2Low;
                }
                else
                {
                    k = (int)(InvLn2 * x + (negative ? -0.5 : 0.5));
                    t = k;
                    hi = x - t * Ln2High;
                    lo = t * Ln2Low;
                }
                x = hi - lo;
                c = hi - x - lo;
            }
            else if (hx < 0x3C900000)
                return x;
            else
                k = 0;
            double hfx = 0.5 * x, hxs = x * hfx;
            double r1 = 1 + hxs * (Q1 + hxs * (Q2 + hxs * (Q3 + hxs * (Q4 + hxs * Q5))));
            t = 3.0 - r1 * hfx;
            e = hxs * ((r1 - t) / (6.0 - x * t));
            if (k == 0)
                return x - (x * e - hxs);
            double twopk = MathOps.DoubleOf((ulong)(uint)(0x3FF00000 + (k << 20)) << 32);
            e = x * (e - c) - c;
            e -= hxs;
            if (k == -1)
                return 0.5 * (x - e) - 0.5;
            if (k == 1)
                return x < -0.25 ? -2.0 * (e - (x + 0.5)) : 1 + 2.0 * (x - e);
            if (k <= -2 || k > 56)
            {
                y = 1 - (e - x);
                y = k == 1024 ? y * 2.0 * 8.98846567431158e307 : y * twopk;
                return y - 1;
            }
            if (k < 20)
            {
                t = MathOps.DoubleOf((ulong)(uint)(0x3FF00000 - (0x200000 >> k)) << 32);
                return (t - (e - x)) * twopk;
            }
            t = MathOps.DoubleOf((ulong)(uint)((0x3FF - k) << 20) << 32);
            return (x - (e + t) + 1) * twopk;
        }

        private const double Lg1 = 6.666666666666735130e-01, Lg2 = 3.999999999940941908e-01, Lg3 = 2.857142874366239149e-01, Lg4 = 2.222219843214978396e-01,
            Lg5 = 1.818357216161805012e-01, Lg6 = 1.531383769920937332e-01, Lg7 = 1.479819860511658591e-01;
        private const double TwoTo54 = 1.80143985094819840000e+16;

        private static double Log(double x)
        {
            int hx = (int)High(x), k = 0;
            if (hx < 0x00100000)
            {
                if (x == 0)
                    return -Infinity;
                if (hx < 0)
                    return NaN;
                k -= 54;
                x *= TwoTo54;
                hx = (int)High(x);
            }
            if (hx >= 0x7FF00000)
                return x;
            k += (hx >> 20) - 1023;
            hx &= 0x000FFFFF;
            int i = (hx + 0x95F64) & 0x100000;
            x = WithHigh(x, (uint)(hx | (i ^ 0x3FF00000)));
            k += i >> 20;
            double f = x - 1.0, dk = k, r;
            if ((0x000FFFFF & (2 + hx)) < 3)
            {
                if (f == 0)
                    return k == 0 ? 0 : dk * Ln2High + dk * Ln2Low;
                r = f * f * (0.5 - 0.33333333333333333 * f);
                return k == 0 ? f - r : dk * Ln2High - (r - dk * Ln2Low - f);
            }
            double s = f / (2.0 + f), z = s * s, w = z * z;
            double t1 = w * (Lg2 + w * (Lg4 + w * Lg6)), t2 = z * (Lg1 + w * (Lg3 + w * (Lg5 + w * Lg7)));
            r = t2 + t1;
            if (((hx - 0x6147A) | (0x6B851 - hx)) > 0)
            {
                double hfsq = 0.5 * f * f;
                return k == 0 ? f - (hfsq - s * (hfsq + r))
                    : dk * Ln2High - (hfsq - (s * (hfsq + r) + dk * Ln2Low) - f);
            }
            return k == 0 ? f - s * (f - r) : dk * Ln2High - (s * (f - r) - dk * Ln2Low - f);
        }

        private static double Log1p(double x)
        {
            int hx = (int)High(x), ax = hx & 0x7FFFFFFF, k = 1, hu = 0;
            double f = 0, c = 0, u;
            if (hx < 0x3FDA827A)
            {
                if (ax >= 0x3FF00000)
                    return x == -1.0 ? -Infinity : NaN;
                if (ax < 0x3E200000)
                    return ax < 0x3C900000 ? x : x - x * x * 0.5;
                if (hx > 0 || hx <= unchecked((int)0xBFD2BEC4))
                {
                    k = 0;
                    f = x;
                    hu = 1;
                }
            }
            if (hx >= 0x7FF00000)
                return x;
            if (k != 0)
            {
                if (hx < 0x43400000)
                {
                    u = 1.0 + x;
                    hu = (int)High(u);
                    k = (hu >> 20) - 1023;
                    c = (k > 0 ? 1.0 - (u - x) : x - (u - 1.0)) / u;
                }
                else
                {
                    u = x;
                    hu = (int)High(u);
                    k = (hu >> 20) - 1023;
                }
                hu &= 0x000FFFFF;
                if (hu < 0x6A09E)
                    u = WithHigh(u, (uint)hu | 0x3FF00000);
                else
                {
                    k++;
                    u = WithHigh(u, (uint)hu | 0x3FE00000);
                    hu = (0x00100000 - hu) >> 2;
                }
                f = u - 1.0;
            }
            double hfsq = 0.5 * f * f, r;
            if (hu == 0)
            {
                if (f == 0)
                    return k == 0 ? 0 : k * Ln2High + (c + k * Ln2Low);
                r = hfsq * (1.0 - 0.66666666666666666 * f);
                return k == 0 ? f - r : k * Ln2High - (r - (k * Ln2Low + c) - f);
            }
            double s = f / (2.0 + f), z = s * s;
            r = z * (Lg1 + z * (Lg2 + z * (Lg3 + z * (Lg4 + z * (Lg5 + z * (Lg6 + z * Lg7))))));
            return k == 0 ? f - (hfsq - s * (hfsq + r)) : k * Ln2High - (hfsq - (s * (hfsq + r) + (k * Ln2Low + c)) - f);
        }

        private static double Log2(double x)
        {
            const double IvHigh = 1.44269504072144627571e+00, IvLow = 1.67517131648865118353e-10;
            int hx = (int)High(x), k = 0;
            if (hx < 0x00100000)
            {
                if (x == 0)
                    return -Infinity;
                if (hx < 0)
                    return NaN;
                k -= 54;
                x *= TwoTo54;
                hx = (int)High(x);
            }
            if (hx >= 0x7FF00000)
                return x;
            if (x == 1)
                return 0;
            k += (hx >> 20) - 1023;
            hx &= 0x000FFFFF;
            int i = (hx + 0x95F64) & 0x100000;
            x = WithHigh(x, (uint)(hx | (i ^ 0x3FF00000)));
            k += i >> 20;
            double y = k, f = x - 1.0, hfsq = 0.5 * f * f, s = f / (2.0 + f), z = s * s, w = z * z;
            double r = z * (Lg1 + w * (Lg3 + w * (Lg5 + w * Lg7))) + w * (Lg2 + w * (Lg4 + w * Lg6));
            r = s * (hfsq + r);
            double hi = WithoutLow(f - hfsq), lo = f - hi - hfsq + r;
            double valHigh = hi * IvHigh, valLow = (lo + hi) * IvLow + lo * IvHigh;
            w = y + valHigh;
            valLow += y - w + valHigh;
            return valLow + w;
        }

        private static double Log10(double x)
        {
            const double IvLn10 = 4.34294481903251816668e-01, Log10High = 3.01029995663611771306e-01, Log10Low = 3.69423907715893078616e-13;
            int hx = (int)High(x), k = 0;
            if (hx < 0x00100000)
            {
                if (x == 0)
                    return -Infinity;
                if (hx < 0)
                    return NaN;
                k -= 54;
                x *= TwoTo54;
                hx = (int)High(x);
            }
            if (hx >= 0x7FF00000)
                return x;
            if (x == 1)
                return 0;
            k += (hx >> 20) - 1023;
            int i = (int)((uint)k >> 31);
            x = WithHigh(x, (uint)((hx & 0x000FFFFF) | ((0x3FF - i) << 20)));
            double y = k + i, z = y * Log10Low + IvLn10 * Log(x);
            return z + y * Log10High;
        }

        private const double Half = 1.57079632679489655800e+00, HalfLow = 6.12323399573676603587e-17, Quarter = 7.85398163397448278999e-01;
        private const double PS0 = 1.66666666666666657415e-01, PS1 = -3.25565818622400915405e-01, PS2 = 2.01212532134862925881e-01, PS3 = -4.00555345006794114027e-02,
            PS4 = 7.91534994289814532176e-04, PS5 = 3.47933107596021167570e-05, QS1 = -2.40339491173441421878e+00, QS2 = 2.02094576023350569471e+00,
            QS3 = -6.88283971605453293030e-01, QS4 = 7.70381505559019352791e-02;

        private static double SineRatio(double t) =>
            t * (PS0 + t * (PS1 + t * (PS2 + t * (PS3 + t * (PS4 + t * PS5))))) / (1 + t * (QS1 + t * (QS2 + t * (QS3 + t * QS4))));

        private static double Asin(double x)
        {
            double a = Math.Abs(x);
            if (!(a <= 1))
                return NaN;
            if (a == 1)
                return x * Half + x * HalfLow;
            if (a < 0.5)
                return High(a) < 0x3E400000 ? x : x + x * SineRatio(x * x);
            double t = (1 - a) * 0.5, r = SineRatio(t), s = MathOps.Sqrt(t);
            if (High(a) >= 0x3FEF3333)
                t = Half - (2.0 * (s + s * r) - HalfLow);
            else
            {
                double w = WithoutLow(s), c = (t - w * w) / (s + w);
                double p = 2.0 * s * r - (HalfLow - 2.0 * c), q = Quarter - 2.0 * w;
                t = Quarter - (p - q);
            }
            return x > 0 ? t : -t;
        }

        private static double Acos(double x)
        {
            double a = Math.Abs(x);
            if (!(a <= 1))
                return NaN;
            if (a == 1)
                return x > 0 ? 0 : Pi + 2.0 * HalfLow;
            if (a < 0.5)
                return High(a) <= 0x3C600000 ? Half + HalfLow : Half - (x - (HalfLow - x * SineRatio(x * x)));
            double z = (1 - a) * 0.5, s = MathOps.Sqrt(z), r = SineRatio(z);
            if (x < 0)
                return Pi - 2.0 * (s + (r * s - HalfLow));
            double df = WithoutLow(s), c = (z - df * df) / (s + df);
            return 2.0 * (df + (r * s + c));
        }

        private static readonly double[] atanHigh = { 4.63647609000806093515e-01, 7.85398163397448278999e-01, 9.82793723247329054082e-01, 1.57079632679489655800e+00 };
        private static readonly double[] atanLow = { 2.26987774529616870924e-17, 3.06161699786838301793e-17, 1.39033110312309984516e-17, 6.12323399573676603587e-17 };
        private static readonly double[] atanParts = { 3.33333333333329318027e-01, -1.99999999998764832476e-01, 1.42857142725034663711e-01, -1.11111104054623557880e-01,
            9.09088713343650656196e-02, -7.69187620504482999495e-02, 6.66107313738753120669e-02, -5.83357013379057348645e-02, 4.97687799461593236017e-02,
            -3.65315727442169155270e-02, 1.62858201153657823623e-02 };

        private static double Atan(double x)
        {
            uint hx = High(x), ix = hx & 0x7FFFFFFF;
            bool negative = hx >> 31 != 0;
            if (ix >= 0x44100000)
                return Double.IsNaN(x) ? x : negative ? -atanHigh[3] - atanLow[3] : atanHigh[3] + atanLow[3];
            int id = -1;
            if (ix < 0x3FDC0000)
            {
                if (ix < 0x3E400000)
                    return x;
            }
            else
            {
                x = Math.Abs(x);
                if (ix < 0x3FF30000)
                {
                    id = ix < 0x3FE60000 ? 0 : 1;
                    x = id == 0 ? (2.0 * x - 1) / (2.0 + x) : (x - 1) / (x + 1);
                }
                else
                {
                    id = ix < 0x40038000 ? 2 : 3;
                    x = id == 2 ? (x - 1.5) / (1 + 1.5 * x) : -1.0 / x;
                }
            }
            double z = x * x, w = z * z;
            double s1 = z * (atanParts[0] + w * (atanParts[2] + w * (atanParts[4] + w * (atanParts[6] + w * (atanParts[8] + w * atanParts[10])))));
            double s2 = w * (atanParts[1] + w * (atanParts[3] + w * (atanParts[5] + w * (atanParts[7] + w * atanParts[9]))));
            if (id < 0)
                return x - x * (s1 + s2);
            z = atanHigh[id] - (x * (s1 + s2) - atanLow[id] - x);
            return negative ? -z : z;
        }

        private static double Sinh(double x)
        {
            uint ix = High(x) & 0x7FFFFFFF;
            if (ix >= 0x7FF00000)
                return x;
            double h = x < 0 ? -0.5 : 0.5, a = Math.Abs(x);
            if (a < 22)
            {
                if (ix < 0x3E300000)
                    return x;
                double t = Expm1(a);
                return a < 1 ? h * (2.0 * t - t * t / (t + 1)) : h * (t + t / (t + 1));
            }
            if (a < 709.7822265625)
                return h * Exp_(a);
            double w = Exp_(0.5 * a);
            return a <= 710.4758600739439 ? h * w * w : x * Infinity;
        }

        private static double Cosh(double x)
        {
            double a = Math.Abs(x);
            uint ix = High(a);
            if (ix >= 0x7FF00000)
                return x * x;
            if (a < 22)
            {
                if (ix < 0x3FD62E43)
                {
                    double t = Expm1(a), w = 1 + t;
                    return ix < 0x3C800000 ? w : 1 + t * t / (w + w);
                }
                double e = Exp_(a);
                return 0.5 * e + 0.5 / e;
            }
            if (a < 709.7822265625)
                return 0.5 * Exp_(a);
            double r = Exp_(0.5 * a);
            return a <= 710.4758600739439 ? 0.5 * r * r : Infinity;
        }

        private static double Tanh(double x)
        {
            uint ix = High(x) & 0x7FFFFFFF;
            if (ix >= 0x7FF00000)
                return Double.IsNaN(x) ? x : x > 0 ? 1 : -1;
            double z = 1, a = Math.Abs(x);
            if (a < 22)
            {
                if (ix < 0x3E300000)
                    return x;
                double t = Expm1(a >= 1 ? 2 * a : -2 * a);
                z = a >= 1 ? 1 - 2 / (t + 2) : -t / (t + 2);
            }
            return x < 0 ? -z : z;
        }

        private static double Asinh(double x)
        {
            uint ix = High(x) & 0x7FFFFFFF;
            if (ix >= 0x7FF00000 || ix < 0x3E300000)
                return x;
            double a = Math.Abs(x), t = x * x, w;
            if (ix > 0x41B00000)
                w = Log(a) + 6.93147180559945286227e-01;
            else if (ix > 0x40000000)
                w = Log(2.0 * a + 1 / (MathOps.Sqrt(t + 1) + a));
            else
                w = Log1p(a + t / (1 + MathOps.Sqrt(1 + t)));
            return x > 0 ? w : -w;
        }

        private static double Acosh(double x)
        {
            if (!(x >= 1))
                return NaN;
            if (x == 1)
                return 0;
            if (x >= 268435456)
                return x == Infinity ? x : Log(x) + 6.93147180559945286227e-01;
            double t = x * x;
            if (x > 2)
                return Log(2.0 * x - 1 / (x + MathOps.Sqrt(t - 1)));
            t = x - 1;
            return Log1p(t + MathOps.Sqrt(2.0 * t + t * t));
        }

        private static double Atanh(double x)
        {
            double a = Math.Abs(x);
            if (!(a <= 1))
                return NaN;
            if (a == 1)
                return x * Infinity;
            if (High(a) < 0x3E300000)
                return x;
            double t = a + a;
            t = a < 0.5 ? 0.5 * Log1p(t + t * a / (1 - a)) : 0.5 * Log1p(t / (1 - a));
            return x < 0 ? -t : t;
        }

        private static double Cbrt(double x)
        {
            const double P0 = 1.87595182427177009643, P1 = -1.88497979543377169875, P2 = 1.621429720105354466140, P3 = -0.758397934778766047437, P4 = 0.145996192886612446982;
            uint hx = High(x) & 0x7FFFFFFF, sign = High(x) & 0x80000000;
            if (hx >= 0x7FF00000 || x == 0)
                return x;
            double t;
            if (hx < 0x00100000)
            {
                t = MathOps.DoubleOf((ulong)0x43500000 << 32) * x;
                t = MathOps.DoubleOf((ulong)(sign | ((High(t) & 0x7FFFFFFF) / 3 + 696219795)) << 32);
            }
            else
                t = MathOps.DoubleOf((ulong)(sign | (hx / 3 + 715094163)) << 32);
            double r = t * t * (t / x);
            t *= P0 + r * (P1 + r * P2) + r * r * r * (P3 + r * P4);
            t = MathOps.DoubleOf((MathOps.BitsOf(t) + 0x80000000) & 0xFFFFFFFFC0000000);
            double s = t * t;
            r = x / s;
            double w = t + t;
            r = (r - t) / (w + r);
            return t + t * r;
        }
    }
}
