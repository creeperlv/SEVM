using System.Globalization;

namespace Sevm.Js.Tests;

/// <summary>The conversions between numbers and text, compared with those of .NET, which are exact too.</summary>
public class NumberTests
{
    /* The form of JavaScript, made from the shortest digits of .NET. */
    private static string Expected(double v)
    {
        if (v == 0)
            return "0";
        if (!double.IsFinite(v))
            return v.ToString(CultureInfo.InvariantCulture);
        string round = Math.Abs(v).ToString("R", CultureInfo.InvariantCulture);
        int e = round.IndexOf('E'), exponent = e < 0 ? 0 : int.Parse(round[(e + 1)..], CultureInfo.InvariantCulture);
        string mantissa = e < 0 ? round : round[..e];
        int dot = mantissa.IndexOf('.');
        int point = (dot < 0 ? mantissa.Length : dot) + exponent;
        string digits = mantissa.Replace(".", "");
        int zeros = digits.Length - digits.TrimStart('0').Length;
        digits = digits.Trim('0');
        point -= zeros;
        string s = point is > 0 and <= 21 ? digits.Length <= point ? digits.PadRight(point, '0') : digits[..point] + "." + digits[point..]
            : point is <= 0 and > -6 ? "0." + new string('0', -point) + digits
            : digits[..1] + (digits.Length > 1 ? "." + digits[1..] : "") + "e" + (point > 0 ? "+" : "-") + Math.Abs(point - 1);
        return v < 0 ? "-" + s : s;
    }

    private static void Check(Runtime js, double v)
    {
        string text = js.Text(js.Call("js_to_string", Runtime.Number(v)));
        Assert.Equal(Expected(v), text);
        Assert.Equal(v, Runtime.Number(js.Call("js_to_number", js.Text(text))));
    }

    /* From the papers by Steele and White, Gay, and Paxson, and from known errors in other libraries. */
    private static readonly double[] difficult =
    [
        0, 1, 0.1, 0.3, 0.1 + 0.2, 1.0 / 3, 2.0 / 3, 100, 1e21, 1e20, 123456789012345680000.0, 1e-6, 1e-7, 1.5e-7, 0.000001234,
        5e-324, 1e-323, 2.2250738585072014e-308, 2.225073858507201e-308, 2.2250738585072011e-308, 1.7976931348623157e308,
        9007199254740991, 9007199254740992, 9007199254740993, 9007199254740994, 4503599627370496.5, 4503599627370497.5, 1.3e+23, 1e23, 9.5e-3, 8.41e21, 2.0919495182368195e19,
        5e-10, 9.109e-31, 6.62607015e-34, 1.7800590868057611e-307, 2.8480945388892175e-306, 2.446494580089078e-296,
        4.8929891601781557e-296, 1.8014398509481984e16, 3.6028797018963964e16, 7.2057594037927933e16, 5.764607523034235e39, 1.152921504606847e40,
        2.305843009213694e40, 9223372036854775807, 1.8446744073709552e19, 4.4501477170144023e-308, 6.5e-20, 299792458, 0.5, 0.25, 0.7, 123.456, 1e100, 1.2345678901234567e-100
    ];

    [Fact]
    public void DifficultNumbers()
    {
        using var js = new Runtime();
        foreach (double v in difficult)
        {
            Check(js, v);
            Check(js, -v);
        }
        Assert.Equal("NaN", js.Text(Runtime.Number(double.NaN)));
        Assert.Equal("-Infinity", js.Text(Runtime.Number(double.NegativeInfinity)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void RandomNumbers(int seed)
    {
        using var js = new Runtime();
        var random = new Random(seed);
        for (int i = 0; i < 1500; i++)
        {
            double v = BitConverter.Int64BitsToDouble(random.NextInt64(long.MinValue, long.MaxValue));
            if (double.IsFinite(v))
                Check(js, v);
            Check(js, random.NextDouble() * Math.Pow(10, random.Next(-10, 22)));
            Check(js, Math.Round(random.NextDouble() * 1e6) / Math.Pow(10, random.Next(0, 9)));
            Check(js, Math.ScaleB(1, random.Next(-1074, 1023)));
        }
    }

    [Fact]
    public void TextWithManyDigits()
    {
        using var js = new Runtime();
        var random = new Random(3);
        var texts = new List<string>
        {
            /* Exactly between two numbers, and a little above */
            "9007199254740993", "9007199254740993.0000000000000000000000000000000000000001", "2.4703282292062327208e-324", "2.4703282292062328e-324",
            "2.2250738585072011360574097967091319759348195463516456480234261097248222220210769455165295239081350879141491589130396211068700864386945946455276572074078206217433799881410632673292535522868813721490129811224514518898490572223072852551331557550159143974763979834118019993239625482890171070818506906306666559949382757725720157630626906633326475653000092458883164330377797918696120494973903778297049050510806099407302629371289589500035837999672072543043602840788957717961509455167482434710307026091446215722898802581825451803257070188608721131280795122334262883686223215037756666225039825343359745688844239002654981983854879482922068947216898310996983658468140228542433306603398508864458040010349339704275671864433837704860378616227717385456230658746790140867233276367187499",
            "1.7976931348623157e308", "1.7976931348623158e308", "1.7976931348623159e308", "1e309", "1e-400", "0." + new string('0', 400) + "1e401",
            "123456789012345678901234567890", new string('9', 900), "0x1fffffffffffff8", "0x20000000000001", "0x20000000000003", "0b11", "0o17", "0xg", "",
            "  12  ", "1 2", ".5", "5.", ".", "+.5e+1", "-0", "1e", "1e+", "Infinity", "-Infinity", "infinity", "+Infinityx", "1_000", "\u00a07\ufeff\n"
        };
        for (int i = 0; i < 300; i++)
        {
            string digits = string.Concat(Enumerable.Range(0, random.Next(17, 40)).Select(_ => (char)('0' + random.Next(10))));
            texts.Add($"{digits[..1]}.{digits[1..]}e{random.Next(-330, 310)}");
            /* The exact middle between two numbers */
            texts.Add(((decimal)random.NextInt64(1L << 53, 1L << 54) + 0.5m).ToString(CultureInfo.InvariantCulture));
        }
        foreach (string text in texts)
        {
            string s = text.Trim(' ', '\u00a0', '\ufeff', '\n');
            double expected = s == "" ? 0 : s.StartsWith("0x") && s != "0xg" ? (double)UInt128.Parse(s[2..], NumberStyles.HexNumber)
                : s == "0b11" ? 3 : s == "0o17" ? 15 : s.TrimStart('-', '+') == "Infinity" ? s[0] == '-' ? double.NegativeInfinity : double.PositiveInfinity
                : s.Contains("nf") ? double.NaN
                : double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : double.NaN;
            Assert.Equal((text, expected), (text, Runtime.Number(js.Call("js_to_number", js.Text(text)))));
        }
    }

    [Fact]
    public void Texts()
    {
        using var js = new Runtime(true);
        foreach (string text in new[] { "", "a", "text", "Grüße", "日本語", "a😀b", "ÿ", "Ā", new string('x', 300), new string('é', 300) })
            Assert.Equal(text, js.Text(js.Text(text)));
        /* Ropes, and what becomes of them */
        ulong sum = js.Text("");
        string expected = "";
        for (int i = 0; i < 60; i++)
        {
            string part = i % 7 == 3 ? "日本" : "part" + i;
            sum = js.Keep(i % 3 == 0 ? js.Call("js_add", js.Text(part), sum) : js.Call("js_add", sum, js.Text(part)));
            expected = i % 3 == 0 ? part + expected : expected + part;
            if (i % 20 == 5)
                Assert.Equal(expected, js.Text(sum));
        }
        Assert.Equal(expected, js.Text(sum));
        Assert.Equal(1ul, js.Call("js_strict_equals", sum, js.Text(expected)));
        Assert.Equal(0ul, js.Call("js_strict_equals", sum, js.Text(expected[..^1] + "!")));
    }
}
