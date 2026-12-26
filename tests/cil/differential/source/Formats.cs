using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

/* Numbers to text and back, string.Format and interpolated strings. */
namespace FormatTests
{
    [Flags] public enum Sides : byte { None, Left = 1, Right = 2 }
    public enum Level : short { Low = -1, High = 300 }

    public static class Formats
    {
        private static readonly double[] reals =
        {
            0, -0.0, 1, -1, 0.5, 1.5, 2.5, 3.5, 0.125, 0.375, 0.1, 0.2, 0.3, 1.0 / 3, 2.0 / 3, 9.99, 9.995, 99.5, 999.9999, 1234.5678, -1234.5678, 1e5, 123456.789, 1e14, 1e15,
            1e16, 1e17, 1e21, 1e22, 1.7976931348623157e308, 5e-324, 2.2250738585072014e-308, 1e-3, 1e-4, 1e-5, 1.234e-5, 0.00001234, 0.000999, 4.35, 0.045, 1.005, 123456789012345678,
            9007199254740993, 3.141592653589793, 2.718281828459045, 1e100, 1.0e-100, double.NaN, double.PositiveInfinity, double.NegativeInfinity, 0.0049, -0.0049, 0.5e-7, 1e23
        };

        private static readonly string[] formats =
        {
            "G", "g", "G1", "G3", "G15", "G17", "G20", "R", "E", "e3", "E0", "F", "F0", "F1", "f3", "F10", "N", "N0", "n4", "P", "P0", "P3", "C", "C0", "C3",
            "0", "0.00", "#", "#.##", "#,##0.00", "0,0", "#,#", "00000", "000.000", "0.0E+0", "0.###E-00", "#0.0e0", "0%", "0.0%", "0,", "0,,.000", "#,##0,.0", "(0)", "0;(0)", "0.0;-0.0;zero",
            "#;;", "'text' 0.0", "\"q\"0\\#0", "0.0 ‰", "abc", "0.0.0", "# ## 0", "##-##-##"
        };

        private static string Try(Func<string> f)
        {
            try
            {
                return f();
            }
            catch (FormatException) { return "Format"; }
            catch (OverflowException) { return "Overflow"; }
            catch (ArgumentNullException) { return "Null"; }
        }

        private static void Numbers()
        {
            foreach (string f in formats)
            {
                var b = new StringBuilder();
                foreach (double d in reals)
                    b.Append(d.ToString(f)).Append('|');
                Show.Line(f, b.ToString());
                b.Clear();
                foreach (double d in reals)
                    if (Math.Abs(d) < 1e38 || double.IsNaN(d))
                        b.Append(((float)d).ToString(f)).Append('|');
                Show.Line(f, b.ToString());
                b.Clear();
                foreach (long i in new long[] { 0, 7, -7, 42, 999, 1000, 12345, -9876543, 5000000000, long.MaxValue, long.MinValue })
                    b.Append(i.ToString(f)).Append('|').Append(((int)i).ToString(f)).Append('|').Append(((byte)i).ToString(f)).Append('|');
                Show.Line(f, b.ToString());
            }
            foreach (string f in new[] { "D", "d5", "X", "x4", "X10", "D20", "Q", "D5x", "F2" })
                Show.Line(f, Try(() => 0.ToString(f)) + "|" + Try(() => 255.ToString(f)) + "|" + Try(() => (-255).ToString(f)) + "|" + Try(() => ((sbyte)-3).ToString(f)) + "|" + Try(() => long.MinValue.ToString(f)) + "|" + Try(() => ulong.MaxValue.ToString(f)) + "|" + Try(() => ((short)-2).ToString(f)));
            Show.Line("fails", Try(() => 1.5.ToString("D")) + Try(() => 1.5.ToString("X")) + Try(() => 1.5.ToString("Z3")));
        }

        /* Every text must give the same number again. */
        private static void Random()
        {
            ulong seed = 88172645463325252, hash = 0;
            int wrong = 0;
            for (int i = 0; i < 300; i++)
            {
                seed ^= seed << 13;
                seed ^= seed >> 7;
                seed ^= seed << 17;
                double d = BitConverter.Int64BitsToDouble((long)seed);
                if (double.IsNaN(d) || double.IsInfinity(d))
                    continue;
                string text = d.ToString();
                foreach (char c in text)
                    hash = hash * 31 + c;
                if (double.Parse(text) != d)
                    wrong++;
                float s = (float)(d % 1e20);
                text = s.ToString();
                foreach (char c in text)
                    hash = hash * 31 + c;
                if (float.Parse(text) != s)
                    wrong++;
                foreach (char c in d.ToString("E12"))
                    hash = hash * 31 + c;
            }
            Show.Line("random", hash + " " + wrong);
        }

        private static void Parsing()
        {
            foreach (string s in new[] { "1", " 1.5 ", "-1e3", "+.5", "1.", "1,234.5", "1e400", "-1e400", "1e-400", "NaN", "Infinity", "-Infinity", "", " ", "x", "1x", "1e", "1e+", "--1", "1 2", ".", "0x10",
                "9007199254740993", "9007199254740993.0000000000000000000000000000000001", "2.2250738585072011e-308", "4.9406564584124654e-324", "2.4703282292062327e-324", "2.4703282292062328e-324",
                "1.7976931348623158e308", "1.7976931348623159e308", "123456789012345678901234567890", "0.000000000000000000000000000000000000001", "16777217", "16777217.0000001", "1.00000017881393421514957253748434595763683319091796875001",
                "1.00000017881393432617187499", "1.000000178813934326171875", "3.4028236e38", "1e-46" })
                Show.Line("parse", s + "=" + Try(() => double.Parse(s).ToString("R")) + "|" + Try(() => float.Parse(s).ToString("R")) + "|" + Try(() => int.Parse(s).ToString()) + "|" + (double.TryParse(s, out double d) ? 1 : 0) + d.ToString());
            Show.Line("null", Try(() => double.Parse(null).ToString()));
            Show.Line("styles", int.Parse("FF", NumberStyles.HexNumber) + " " + sbyte.Parse("FF", NumberStyles.HexNumber) + " " + int.Parse("FFFFFFFF", NumberStyles.HexNumber) + " " + int.Parse("1,234,567", NumberStyles.AllowThousands) + " "
                + int.Parse("(12)", NumberStyles.AllowParentheses) + " " + int.Parse("12-", NumberStyles.AllowTrailingSign) + " " + int.Parse("1.2e3", NumberStyles.Float) + " " + Try(() => int.Parse("1.5", NumberStyles.Float).ToString())
                + " " + Try(() => int.Parse(" 1", NumberStyles.None).ToString()) + " " + Try(() => byte.Parse("100", NumberStyles.HexNumber).ToString()) + " " + double.Parse("1.5", CultureInfo.InvariantCulture));
            Show.Line("try", int.TryParse("7f", NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int n) + " " + n);
        }

        private static void Composite()
        {
            Show.Line("format", string.Format("{0} {1} {0}", 1, "two") + string.Format("[{0,5}|{0,-5}|{1,8:F2}|{2:X4}]", 42, 3.14159, 255) + string.Format("{{{0}}}", 'c') + string.Format("{0}{1}{2}{3}", 1, null, true, 2.5));
            Show.Line("fails", Try(() => string.Format("{1}", 1)) + Try(() => string.Format("{", 1)) + Try(() => string.Format("}", 1)) + Try(() => string.Format("{0", 1)) + Try(() => string.Format("{x}", 1)) + Try(() => string.Format(null, 1)));
            double d = 1234.5;
            int i = 7;
            string s = "text", none = null;
            Show.Line("interpolated", $"{d} {d:N1} {i,4} {i,-4}| {i:D3} {s} {none} {{}} {(i > 5 ? "big" : "small")} {i + d}");
            Show.Line("enums", $"{Sides.Left | Sides.Right} {Sides.Left:D} {Sides.Right:X} {Level.Low:D} {Level.High:X} {Level.Low:G}" + Level.High.ToString("D"));
            FormattableString f = $"{d:F1} and {i}";
            Show.Line("formattable", f.Format + f.ArgumentCount + FormattableString.Invariant(f) + f.GetArgument(1));
            Show.Line("builder", new StringBuilder().AppendFormat("{0:0.0} {1}", 1.25, "x").Append(2.5).Append(1.5f).ToString());
            Show.Line("concat", "a" + 1.5 + 2.5f + 'c' + 1e20 + float.MaxValue + double.Epsilon);
            var t = new TimeSpan(1, 2, 3, 4, 567);
            Show.Line("times", $"{t} {t:c} {t:g} {t:G} {t:hh\\:mm} {t:d'd 'h'h 'm'm 's\\.ff's'} {TimeSpan.FromSeconds(-1.5):g} {TimeSpan.Zero:G}");
            var date = new DateTime(2024, 2, 29, 13, 5, 9);
            Show.Line("dates", $"{date:yyyy-MM-dd} {date,25:s}| {date:dddd, d MMMM}");
            Console.WriteLine("{0}-{1:F3}", 1, 2.0);
            Console.WriteLine(0.1 + 0.2);
            Console.WriteLine(1.1f);
            object o = 0.1f;
            Console.WriteLine(o);
            var list = new List<double> { 1, 2.5 };
            Show.Line("list", string.Join(" ", list) + (1.5, 2) + new { a = 1.5, b = "x" });
        }

        private static void Functions()
        {
            foreach (double x in new[] { 0.1, 0.5, 0.9, 1, 1.7, 2.5, 10, 100.25, -0.3, -2 })
            {
                double[] r = { Math.Exp(x), Math.Log(x), Math.Log10(x), Math.Log(x, 2), Math.Asin(x), Math.Acos(x), Math.Atan(x), Math.Sinh(x), Math.Cosh(x), Math.Tanh(x), Math.Truncate(x) };
                var b = new StringBuilder();
                foreach (double y in r)
                    b.Append(y.ToString("G13")).Append(' ');
                Show.Line("functions", b.ToString());
                Show.Line("round", Math.Round(x) + " " + Math.Round(x, 1) + " " + Math.Round(x, MidpointRounding.AwayFromZero) + " " + Math.Round(x * 1.005, 2) + " " + Math.Round(x * 0.125, 2, MidpointRounding.AwayFromZero) + " " + Math.Sign(x) + " " + Math.Clamp(x, 0.2, 2));
            }
        }

        public static void Run()
        {
            Functions();
            Numbers();
            Random();
            Parsing();
            Composite();
        }
    }
}
