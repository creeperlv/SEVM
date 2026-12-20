using System;
using System.IO;

public static class Library
{
    private static void Parse(string s)
    {
        Show.Line("tryint", int.TryParse(s, out int i));
        Show.Line("int", i);
        Show.Line("trylong", long.TryParse(s, out long l));
        Show.Line("long", l);
        Show.Line("trybyte", byte.TryParse(s, out byte b));
        Show.Line("byte", b);
        Show.Line("trysbyte", sbyte.TryParse(s, out sbyte sb));
        Show.Line("sbyte", sb);
        Show.Line("tryushort", ushort.TryParse(s, out ushort u));
        Show.Line("ushort", u);
        Show.Line("tryulong", ulong.TryParse(s, out ulong ul));
        Show.Line("ulong", ul);
        Show.Line("trybool", bool.TryParse(s, out bool flag));
        Show.Line("bool", flag);
    }

    public static void Run(string[] args)
    {
        string[] texts =
        {
            "0", "-0", "+5", " 42 ", "-128", "-129", "127", "128", "255", "256", "65535", "65536", "2147483647", "2147483648", "-2147483648",
            "9223372036854775807", "9223372036854775808", "-9223372036854775808", "-9223372036854775809", "18446744073709551615",
            "18446744073709551616", "99999999999999999999999", "000000000000000000000000000012", "", " ", "-", "1 2", "1x", "x1", "--1", null,
            "true", "FALSE", " True ", "tru"
        };
        foreach (string t in texts)
            Parse(t);
        Show.Line("parse", int.Parse("-77") + long.Parse("1000") + byte.Parse("9"));
        Show.Line("parsebool", bool.Parse("true"));

        Show.Line("abs", Math.Abs(-5) + Math.Abs(5) + Math.Abs(-5000000000L));
        Show.Line("absd", Math.Abs(-2.5) + Math.Abs(-1.5f));
        Show.Line("min", Math.Min(-1, 2) + Math.Min(1u, 2u) + Math.Min(-1L, -2L));
        Show.Line("max", Math.Max(-1, 2) + Math.Max(1u, 2u) + Math.Max(-1L, -2L));
        Show.Line("maxul", Math.Max(1ul, ulong.MaxValue));
        Show.Line("mind", Math.Min(double.NaN, 1));
        Show.Line("mind2", Math.Min(1, double.NaN));
        Show.Line("mind3", Math.Min(0.0, -0.0));
        Show.Line("maxd", Math.Max(-0.0, 0.0));
        Show.Line("maxf", Math.Max(1.5f, -2f));
        Show.Line("maxnan", Math.Max(float.NaN, float.PositiveInfinity));
        Show.Line("clamp", Math.Clamp(15, 0, 10) + Math.Clamp(-3, 0, 10));
        Show.Line("sign", Math.Sign(-5) + Math.Sign(0) * 10 + Math.Sign(7L) * 100);
        Show.Line("sqrt", Math.Sqrt(2));
        Show.Line("floor", Math.Floor(-1.5));
        Show.Line("ceiling", Math.Ceiling(-1.5));
        Show.Line("round", Math.Round(2.5) + Math.Round(3.5) * 10);
        Show.Line("pow", Math.Pow(2, 10));

        Show.Line("args", args.Length);
        foreach (string a in args)
            Show.Line("arg", a);
        Show.Line("noenv", Environment.GetEnvironmentVariable("SEVM_NOT_SET"));
        Show.Line("env", Environment.GetEnvironmentVariable("SEVM_TEST"));

        const string path = "differential.txt";
        File.Delete(path);
        Show.Line("exists", File.Exists(path));
        File.WriteAllText(path, "line 1\nline 2 äö\n");
        Show.Line("exists2", File.Exists(path) && !File.Exists("."));
        Show.Line("text", File.ReadAllText(path));
        Show.Line("bytes", File.ReadAllBytes(path).Length);
        byte[] data = new byte[10000];
        for (int i = 0; i < data.Length; i++)
            data[i] = (byte)(i * i >> 3);
        File.WriteAllBytes(path, data);
        byte[] back = File.ReadAllBytes(path);
        bool same = back.Length == data.Length;
        for (int i = 0; i < data.Length && same; i++)
            same = back[i] == data[i];
        Show.Line("roundtrip", same);
        File.WriteAllBytes(path, new byte[0]);
        Show.Line("emptyfile", File.ReadAllText(path).Length);
        File.Delete(path);
        File.Delete(path);
        Show.Line("deleted", File.Exists(path));

        Show.Line("in", Console.ReadLine());
        Show.Line("in", Console.ReadLine());
        Show.Line("in", Console.Read());
        Show.Line("in", Console.ReadLine());
        Show.Line("in", Console.ReadLine());
        Show.Line("in", Console.ReadLine());
        Show.Line("in", Console.ReadLine());
        Environment.Exit(7);
    }
}
