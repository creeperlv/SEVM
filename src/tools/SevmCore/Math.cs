using sevmciltcore;

namespace System
{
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
        public static float Abs(float x) => MathOps.Abs(x);

        public static int Abs(int value)
        {
            if (value == Int32.MinValue)
                SevmRuntime.FailFast("System.OverflowException: Negating the minimum value of a twos complement number is invalid.");
            return value < 0 ? -value : value;
        }

        public static long Abs(long value)
        {
            if (value == Int64.MinValue)
                SevmRuntime.FailFast("System.OverflowException: Negating the minimum value of a twos complement number is invalid.");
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
