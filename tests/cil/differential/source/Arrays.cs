using System;

public static class Arrays
{
    private static readonly int[] table = { 1, 2, 3, 5, 8, 13, 21, 34 };
    private static readonly string[] names = { "a", "bb", "ccc" };
    private static readonly double[] reals = { 0.5, 1.5, -2.5, 1e10 };

    private static int Sum(params int[] values)
    {
        int sum = 0;
        foreach (int v in values)
            sum += v;
        return sum;
    }

    private static void Fill(int[] a, int v)
    {
        for (int i = 0; i < a.Length; i++)
            a[i] = v;
    }

    public static void Run()
    {
        Show.Line("table", Sum(table));
        Show.Line("params", Sum(1, 2, 3) + Sum());
        double total = 0;
        foreach (double r in reals)
            total += r;
        Show.Line("reals", total);
        foreach (string n in names)
            Show.Line("names", n);

        sbyte[] i8 = { -1, 2, -3, 4, 5 };
        short[] i16 = { -1, 2000, -3, 4, 5 };
        ushort[] u16 = { 65535, 2, 3, 4 };
        uint[] u32 = { 4294967295, 2, 3 };
        long[] i64 = { -1, 2, long.MinValue };
        ulong[] u64 = { ulong.MaxValue, 1, 2 };
        float[] f32 = { 1.5f, -2.5f, 3 };
        bool[] flags = { true, false, true };
        char[] chars = { 'a', 'b', '\u1234' };
        Show.Line("i8", i8[0] + i8[2]);
        Show.Line("i16", i16[0] + i16[1]);
        Show.Line("u16", u16[0] + u16[3]);
        Show.Line("u32", u32[0] + (long)u32[1]);
        Show.Line("i64", i64[0] + i64[2] % 1000);
        Show.Line("u64", u64[0] / u64[2]);
        Show.Line("f32", f32[0] * f32[1]);
        Show.Line("flags", flags[0] && !flags[1] && flags[2]);
        Show.Line("chars", chars[2] + chars[0]);
        flags[1] = !flags[1];
        Show.Line("flags2", flags[1]);

        int[][] jagged = new int[4][];
        for (int i = 0; i < jagged.Length; i++)
        {
            jagged[i] = new int[i + 1];
            Fill(jagged[i], i);
        }
        int sum = 0;
        foreach (int[] row in jagged)
            foreach (int v in row)
                sum = sum * 3 + v;
        Show.Line("jagged", sum);
        Show.Line("null", jagged[0] == null || new string[2]{ null, "x" }[0] == null);
        Show.Line("length", new long[1000].Length);
        Show.Line("empty", new byte[0].Length);

        byte[] bytes = new byte[300];
        for (int i = 0; i < bytes.Length; i++)
            bytes[i] = (byte)(i * 7);
        uint hash = 17;
        for (long i = bytes.Length - 1; i >= 0; i--)
            hash = hash * 31 + bytes[i];
        uint at = 5;
        Show.Line("hash", hash + bytes[at]);
        ref int third = ref table[2];
        third += 10;
        Show.Line("ref", table[2]);
        table[2] -= 10;

        int[] primes = new int[25];
        int count = 0;
        for (int i = 2; count < primes.Length; i++)
        {
            bool prime = true;
            for (int j = 0; j < count && prime; j++)
                prime = i % primes[j] != 0;
            if (prime)
                primes[count++] = i;
        }
        Show.Line("primes", Sum(primes));

        int[] sort = { 5, -1, 9, 3, 3, 0, 22, -7, 8 };
        Sort(sort, 0, sort.Length - 1);
        string text = "";
        foreach (int v in sort)
            text += v.ToString() + " ";
        Show.Line("sort", text);
    }

    private static void Sort(int[] a, int low, int high)
    {
        if (low >= high)
            return;
        int pivot = a[(low + high) / 2], i = low, j = high;
        while (i <= j)
        {
            while (a[i] < pivot)
                i++;
            while (a[j] > pivot)
                j--;
            if (i <= j)
            {
                int t = a[i];
                a[i++] = a[j];
                a[j--] = t;
            }
        }
        Sort(a, low, j);
        Sort(a, i, high);
    }
}
