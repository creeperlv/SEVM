using System;

public static class Flow
{
    private enum Color : byte { Red, Green = 5, Blue }

    [Flags]
    private enum Bits { None = 0, A = 1, B = 2, C = 4 }

    private static int Dense(int v)
    {
        switch (v)
        {
            case 0: return 10;
            case 1: return 11;
            case 2:
            case 3: return 12;
            case 4: return 14;
            case 5: return 15;
            case 6: return 16;
            case 7: goto case 0;
            case 9: return 19;
            case 10: return 20;
            case 11: return 21;
            default: return -1;
        }
    }

    private static int Sparse(long v)
    {
        switch (v)
        {
            case -5: return 1;
            case 100: return 2;
            case 5000000000: return 3;
            default: return 0;
        }
    }

    private static string Text(string s)
    {
        switch (s)
        {
            case "zero": return "0";
            case "one": return "1";
            case "two": return "2";
            case "three": return "3";
            case "four": return "4";
            case "five": return "5";
            case "six": return "6";
            case "seven": return "7";
            case "größe": return "size";
            case "日本語": return "Japanese";
            case "😀": return "smile";
            case "": return "empty";
            case null: return "null";
            default: return "?";
        }
    }

    private static int calls;
    private static bool Call(bool result)
    {
        calls++;
        return result;
    }

    private static string Name(Color c) => c switch { Color.Red => "red", Color.Green => "green", Color.Blue => "blue", _ => "other" };

    public static void Run()
    {
        for (int i = -2; i < 14; i++)
            Show.Line("dense", Dense(i));
        long[] keys = { -5, 100, 5000000000, 705032704, 0 };
        foreach (long k in keys)
            Show.Line("sparse", Sparse(k));
        string[] words = { "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "größe", "grösse", "日本語", "😀", "", null, "ONE" };
        foreach (string w in words)
            Show.Line("text", Text(w));

        int n = 0;
        for (int i = 0; i < 10; i++)
        {
            if (i == 3)
                continue;
            for (int j = 0; ; j++)
            {
                if (j > i)
                    break;
                if (i * j > 20)
                    goto next;
                n += i * j;
            }
        next:
            n++;
        }
        Show.Line("loops", n);
        int d = 0;
        do
            d += 3;
        while (d < 10);
        while (d > 0)
            d -= 2;
        Show.Line("while", d);

        calls = 0;
        bool r = Call(false) && Call(true) || Call(true) && !Call(false);
        Show.Line("short", r);
        Show.Line("short.calls", calls);
        Show.Line("eager", Call(false) & Call(true) | Call(true) ^ Call(true));
        Show.Line("eager.calls", calls);

        int x = 5, y = x++ + ++x, z;
        z = x = y - 2;
        Show.Line("order", x * 10000 + y * 100 + z);
        Show.Line("nested", x > 5 ? y > 100 ? 1 : 2 : 3);
        int[] a = { 1, 2, 3 };
        int at = 0;
        a[at++] = a[at++] + at;
        Show.Line("index", a[0] * 100 + a[1] * 10 + at);
        a[2] += a[0] *= 2;
        Show.Line("compound", a[0] * 100 + a[2]);

        for (int i = 0; i < 8; i++)
            Show.Line("color", Name((Color)i));
        Bits b = Bits.A | Bits.C;
        b &= ~Bits.A;
        Show.Line("bits", (int)(b ^ Bits.B));
        Show.Line("bits.has", (b & Bits.C) != 0);
        Show.Line("bits.none", b == Bits.None);

        string s = null;
        Show.Line("coalesce", s ?? "default");
        Show.Line("conditional", s?.Trim() ?? "none");
        s = "text";
        Show.Line("conditional2", s?.Trim() ?? "none");
        s = s.Length > 3 ? null : "x";
        Show.Line("null", s == null);

        int sum = 0;
        void Add(int v) { sum += v; n -= v; }
        static int Twice(int v) => v * 2;
        Add(Twice(4));
        Add(5);
        Show.Line("local", sum * 1000 + n);
        Show.Line("collatz", Collatz(27));
        Show.Line("fib", Fibonacci(20));
    }

    private static int Collatz(long n)
    {
        int steps = 0;
        for (; n != 1; steps++)
            n = n % 2 == 0 ? n / 2 : 3 * n + 1;
        return steps;
    }

    private static int Fibonacci(int n) => n < 2 ? n : Fibonacci(n - 1) + Fibonacci(n - 2);
}
