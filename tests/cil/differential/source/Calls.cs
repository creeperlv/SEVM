public class Many
{
    private readonly int seed;
    public Many(int seed) { this.seed = seed; }
    public Many(int a, int b, int c, int d, int e, int f, int g, int h, int i, int j, int k, int l, int m, int n, int o, int p, int q)
    {
        seed = a + b * 2 + c * 3 + d * 4 + e * 5 + f * 6 + g * 7 + h * 8 + i * 9 + j * 10 + k * 11 + l * 12 + m * 13 + n * 14 + o * 15 + p * 16 + q * 17;
    }

    public virtual long Sixteen(int a, int b, int c, int d, int e, int f, int g, int h, int i, int j, int k, int l, int m, int n, long o) =>
        seed + a + b * 2 + c * 3 + d * 4 + e * 5 + f * 6 + g * 7 + h * 8 + i * 9 + j * 10 + k * 11 + l * 12 + m * 13 + n * 14 + o * 15;

    public virtual long Seventeen(int a, int b, int c, int d, int e, int f, int g, int h, int i, int j, int k, int l, int m, int n, sbyte o, long p) =>
        seed + a + b * 2 + c * 3 + d * 4 + e * 5 + f * 6 + g * 7 + h * 8 + i * 9 + j * 10 + k * 11 + l * 12 + m * 13 + n * 14 + o * 15 + p * 16;
}

public class More : Many
{
    public More() : base(1000) { }
    public override long Seventeen(int a, int b, int c, int d, int e, int f, int g, int h, int i, int j, int k, int l, int m, int n, sbyte o, long p) =>
        -base.Seventeen(a, b, c, d, e, f, g, h, i, j, k, l, m, n, o, p);
}

public static class Calls
{
    private static double Thirty(byte a, sbyte b, short c, ushort d, int e, uint f, long g, ulong h, float i, double j,
        bool k, char l, string m, Point n, Big o, byte p, sbyte q, short r, ushort s, int t,
        uint u, long v, ulong w, float x, double y, bool z, char aa, string bb, Point cc, Big dd)
    {
        p += 250;
        cc.X += 1;
        return a + b * 2.0 + c * 3.0 + d * 4.0 + e * 5.0 + f * 6.0 + g * 7.0 + h * 8.0 + i * 9.0 + j * 10.0
            + (k ? 11 : 0) + l * 12.0 + m.Length * 13.0 + n.X * 14.0 + o.Sum() * 15.0 + p * 16.0 + q * 17.0 + r * 18.0 + s * 19.0 + t * 20.0
            + u * 21.0 + v * 22.0 + w * 23.0 + x * 24.0 + y * 25.0 + (z ? 26 : 0) + aa * 27.0 + bb.Length * 28.0 + cc.X * 29.0 + dd.Sum() * 30.0;
    }

    private static int Seventeen(int a, int b, int c, int d, int e, int f, int g, int h, int i, int j, int k, int l, int m, int n, int o, int p, int q) =>
        a - b + c - d + e - f + g - h + i - j + k - l + m - n + o * 3 - p * 5 + q * 7;

    private static int One(int v, ref int counter)
    {
        counter++;
        return v * 2;
    }

    public static void Run()
    {
        Show.Line("17", Seventeen(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17));
        int n = 0;
        Show.Line("17 nested", Seventeen(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, One(3, ref n),
            Seventeen(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, One(n, ref n), -17), One(-4, ref n)));
        Show.Line("calls", n);
        Many a = new Many(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17), b = new More();
        Show.Line("method 16", a.Sixteen(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 1L << 40));
        Show.Line("method 17", a.Seventeen(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, -15, 1L << 40));
        Show.Line("override 17", b.Seventeen(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, -15, 1L << 40));
        Big big = default;
        big.C = 3;
        big.Inner.Weight = -2;
        Show.Line("30", Thirty(200, -100, -30000, 60000, -5, 4000000000, -7, 8, 0.5f, 0.25,
            true, 'x', "thirteen", new Point(14, 0), big, 16, -17, -18, 19, -20,
            3000000000, -22, 23, 1.5f, -2.5, true, 'y', "hello", new Point(29, 29), big));
    }
}
