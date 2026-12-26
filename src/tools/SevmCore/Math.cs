using Sevm.Numbers;
using sevmciltcore;

namespace System
{
    public enum MidpointRounding { ToEven, AwayFromZero }

    public static class Math
    {
        public const double PI = 3.14159265358979323846;
        public const double E = 2.7182818284590452354;

        public static double Abs(double x) => MathOps.Abs(x);
        public static double Sqrt(double x) => MathOps.Sqrt(x);
        public static double Sin(double x) => MathOps.Sin(x);
        public static double Cos(double x) => MathOps.Cos(x);
        public static double Tan(double x) => MathOps.Tan(x);
        public static double Floor(double x) => MathOps.Floor(x);
        public static double Ceiling(double x) => MathOps.Ceiling(x);
        public static double Round(double x) => MathOps.Round(x);
        public static double Pow(double x, double y) => MathOps.Pow(x, y);
        public static double Atan2(double y, double x) => MathOps.Atan2(y, x);
        public static double Exp(double d) => Elementary.Exp(d);
        public static double Log(double d) => Elementary.Log(d);
        public static double Log(double a, double newBase) => newBase == 1 || (a != 1 && (newBase == 0 || newBase == Double.PositiveInfinity)) ? Double.NaN : Log(a) / Log(newBase);
        public static double Log10(double d) => Elementary.Log10(d);
        public static double Asin(double d) => Elementary.Asin(d);
        public static double Acos(double d) => Elementary.Acos(d);
        public static double Atan(double d) => Elementary.Atan(d);
        public static double Sinh(double value) => Elementary.Sinh(value);
        public static double Cosh(double value) => Elementary.Cosh(value);
        public static double Tanh(double value) => Elementary.Tanh(value);
        public static double Truncate(double d) => d < 0 ? MathOps.Ceiling(d) : MathOps.Floor(d);
        public static double Round(double a, MidpointRounding mode) => Round(a, 0, mode);
        public static double Round(double value, int digits) => Round(value, digits, MidpointRounding.ToEven);

        /// <summary>Like .NET: a product, its rounding, and a division.</summary>
        public static double Round(double value, int digits, MidpointRounding mode)
        {
            if (digits < 0 || digits > 15)
                SevmRuntime.ArgumentOutOfRange("digits");
            if (!(Abs(value) < 1e16))
                return value;
            double factor = 1;
            for (int i = 0; i < digits; i++)
                factor *= 10;
            double scaled = value * factor;
            if (mode == MidpointRounding.ToEven)
                scaled = MathOps.Round(scaled);
            else
            {
                double whole = Truncate(scaled);
                scaled = Abs(scaled - whole) >= 0.5 ? whole + (scaled < 0 ? -1 : 1) : whole;
            }
            return scaled / factor;
        }

        public static long BigMul(int a, int b) => (long)a * b;

        public static int DivRem(int a, int b, out int result)
        {
            int quotient = a / b;
            result = a - quotient * b;
            return quotient;
        }

        public static long DivRem(long a, long b, out long result)
        {
            long quotient = a / b;
            result = a - quotient * b;
            return quotient;
        }

        public static float Abs(float x) => MathOps.Abs(x);

        public static int Abs(int value)
        {
            if (value == Int32.MinValue)
                throw new OverflowException("Negating the minimum value of a twos complement number is invalid.");
            return value < 0 ? -value : value;
        }

        public static long Abs(long value)
        {
            if (value == Int64.MinValue)
                throw new OverflowException("Negating the minimum value of a twos complement number is invalid.");
            return value < 0 ? -value : value;
        }

        public static int Min(int a, int b) => a <= b ? a : b;
        public static int Max(int a, int b) => a >= b ? a : b;
        public static int Clamp(int value, int min, int max) => value < min ? min : value > max ? max : value;
        public static uint Min(uint a, uint b) => a <= b ? a : b;
        public static uint Max(uint a, uint b) => a >= b ? a : b;
        public static uint Clamp(uint value, uint min, uint max) => value < min ? min : value > max ? max : value;
        public static long Min(long a, long b) => a <= b ? a : b;
        public static long Max(long a, long b) => a >= b ? a : b;
        public static long Clamp(long value, long min, long max) => value < min ? min : value > max ? max : value;
        public static ulong Min(ulong a, ulong b) => a <= b ? a : b;
        public static ulong Max(ulong a, ulong b) => a >= b ? a : b;
        public static ulong Clamp(ulong value, ulong min, ulong max) => value < min ? min : value > max ? max : value;

        /* NaN wins, and -0 is smaller than 0. */
        public static float Min(float a, float b) => a < b || Single.IsNaN(a) ? a : a == b ? (int)MathOps.BitsOf(a) < 0 ? a : b : b;
        public static float Max(float a, float b) => a > b || Single.IsNaN(a) ? a : a == b ? (int)MathOps.BitsOf(a) < 0 ? b : a : b;
        public static double Min(double a, double b) => a < b || Double.IsNaN(a) ? a : a == b ? (long)MathOps.BitsOf(a) < 0 ? a : b : b;
        public static double Max(double a, double b) => a > b || Double.IsNaN(a) ? a : a == b ? (long)MathOps.BitsOf(a) < 0 ? b : a : b;
        public static int Sign(int value) => value < 0 ? -1 : value > 0 ? 1 : 0;
        public static double Clamp(double value, double min, double max) => value < min ? min : value > max ? max : value;

        public static int Sign(double value)
        {
            if (Double.IsNaN(value))
                throw new ArithmeticException("Function does not accept floating point Not-a-Number values.");
            return value < 0 ? -1 : value > 0 ? 1 : 0;
        }

        public static int Sign(long value) => value < 0 ? -1 : value > 0 ? 1 : 0;
    }

    public static class BitConverter
    {
        public static long DoubleToInt64Bits(double value) => (long)MathOps.BitsOf(value);
        public static double Int64BitsToDouble(long value) => MathOps.DoubleOf((ulong)value);
        public static int SingleToInt32Bits(float value) => (int)MathOps.BitsOf(value);
        public static float Int32BitsToSingle(int value) => MathOps.SingleOf((uint)value);
    }
}
