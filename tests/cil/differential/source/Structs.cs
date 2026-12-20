using System;

public struct Point
{
    public int X, Y;
    public Point(int x, int y) { X = x; Y = y; }
    public int Length2 => X * X + Y * Y;
    public void Move(int dx) { X += dx; }
    public Point Moved(int dx) { Move(dx); return this; }
    public static Point operator +(Point a, Point b) => new Point(a.X + b.X, a.Y + b.Y);
    public static bool operator ==(Point a, Point b) => a.X == b.X && a.Y == b.Y;
    public static bool operator !=(Point a, Point b) => !(a == b);
    public override bool Equals(object other) => false;
    public override int GetHashCode() => X * 31 + Y;
    public override string ToString() => "(" + X.ToString() + "," + Y.ToString() + ")";
}

public struct Segment
{
    public byte Kind;
    public Point From, To;
    public short Weight;
}

public struct Big
{
    public long A, B, C, D, E;
    public Segment Inner;
    public string Name;
    public long Sum() => A + B + C + D + E + Inner.From.X + Inner.To.Y + Inner.Weight;
}

public readonly struct Complex
{
    public readonly double Re, Im;
    public Complex(double re, double im) { Re = re; Im = im; }
    public static Complex operator *(in Complex a, in Complex b) => new Complex(a.Re * b.Re - a.Im * b.Im, a.Re * b.Im + a.Im * b.Re);
    public static Complex operator +(Complex a, Complex b) => new Complex(a.Re + b.Re, a.Im + b.Im);
    public double Norm() => Re * Re + Im * Im;
}

public struct Mixed
{
    public sbyte A;
    public float B;
    public bool C;
    public ushort D;
}

public struct Nothing { }

public class Holder
{
    public byte Before;
    public Segment Segment;
    public Point Point;
    public Big Big;
    public static Point Shared;
    public static Big SharedBig;
}

public static class Structs
{
    private static Point Swap(Point p) { int t = p.X; p.X = p.Y; p.Y = t; return p; }
    private static void Change(Point p) { p.X = 1000; }
    private static void Change(ref Point p) { p.X = 1000; }
    private static void Make(out Point p, int v) { p = new Point(v, v + 1); }
    private static void Exchange(ref Point a, ref Point b) { Point t = a; a = b; b = t; }
    private static int Read(in Point p) => p.X - p.Y;
    private static Big MakeBig(long a) { Big b = default; b.A = a; b.E = a * 2; b.Name = "big"; b.Inner.To.Y = 7; return b; }
    private static Big Pass(Big b) { b.B += 100; b.Inner.Weight--; return b; }
    private static long Two(Big a, Big b) { a.A = 0; return a.Sum() * 1000 + b.Sum(); }
    private static Nothing Empty(Nothing n, ref int x) { x++; return n; }
    private static void Increment(ref int v) => v++;
    private static bool Divide(int a, int b, out int q, out int r)
    {
        q = r = 0;
        if (b == 0)
            return false;
        q = a / b;
        r = a % b;
        return true;
    }
    private static void SwapText(ref string a, ref string b) { string t = a; a = b; b = t; }
    private static void Small(ref byte b, ref sbyte s, ref char c) { b += 200; s -= 100; c++; }

    public static void Run()
    {
        var p = new Point(3, 4);
        Point q = p;
        q.X = 10;
        Show.Line("copy", p.ToString() + q.ToString());
        p.Move(2);
        Show.Line("move", p.ToString());
        Show.Line("moved", p.Moved(5).ToString() + p.ToString());
        Show.Line("swap", Swap(p).ToString() + p.ToString());
        Change(p);
        Show.Line("value", p.X);
        Change(ref p);
        Show.Line("ref", p.X);
        Make(out p, 8);
        Show.Line("out", p.ToString());
        Show.Line("in", Read(p) + Read(new Point(9, 1)));
        Show.Line("add", (p + q + new Point(1, 1)).ToString());
        Show.Line("eq", p == q);
        Show.Line("ne", p != q);
        Show.Line("property", p.Length2);
        Show.Line("hash", p.GetHashCode());
        p = default;
        Show.Line("default", p.ToString());
        Exchange(ref p, ref q);
        Show.Line("exchange", p.ToString());

        Segment s = default;
        s.Kind = 255;
        s.Kind++;
        s.From = new Point(1, 2);
        s.To.X = 3;
        s.To.Y = s.From.Y * 2;
        s.Weight = -5;
        Segment t = s;
        t.From.X = 50;
        t.To = t.From;
        Show.Line("segment", s.Kind + s.From.X + s.To.X * 10 + s.To.Y * 100 + s.Weight);
        Show.Line("segment2", t.From.X + t.To.X + t.To.Y);

        Big big = MakeBig(11);
        Big other = Pass(big);
        other.Inner.From.X = 5;
        Show.Line("big", big.Sum());
        Show.Line("other", other.Sum());
        Show.Line("bigname", other.Name);
        Show.Line("two", Two(big, big));
        Show.Line("nested", Pass(Pass(Pass(big))).Sum());
        big = big.A > 5 ? other : big;
        Show.Line("choose", big.B);

        var h = new Holder();
        h.Segment = s;
        h.Segment.To.X = 77;
        h.Point.Move(3);
        h.Point.Y = h.Segment.To.X;
        h.Big = other;
        h.Big.Inner.To = h.Point;
        Show.Line("holder", h.Segment.To.X + h.Point.X + h.Point.Y);
        Show.Line("holder.big", h.Big.Sum());
        Holder.Shared = h.Point;
        Holder.Shared.X++;
        Holder.SharedBig = h.Big;
        Holder.SharedBig.D = 9;
        Show.Line("shared", Holder.Shared.ToString());
        Show.Line("sharedbig", Holder.SharedBig.Sum() - h.Big.Sum());

        Point[] points = new Point[5];
        for (int i = 0; i < points.Length; i++)
        {
            points[i].X = i;
            points[i].Y = i * i;
            points[i].Move(1);
        }
        Point sum = default;
        foreach (Point v in points)
            sum += v;
        Show.Line("points", sum.ToString());
        points[2] = points[4];
        points[4].X = 0;
        Show.Line("element", points[2].ToString());
        Big[] bigs = { big, other, default };
        bigs[2] = bigs[0];
        bigs[2].A++;
        bigs[0] = MakeBig(1);
        Show.Line("bigs", bigs[0].Sum() * 100000 + bigs[1].Sum() * 1000 + bigs[2].Sum());

        Complex z = new Complex(0, 0), c = new Complex(-0.4, 0.6);
        int n = 0;
        while (n < 100 && z.Norm() < 4)
        {
            z = z * z + c;
            n++;
        }
        Show.Line("complex", z.Re);
        Show.Line("complex.n", n);

        Mixed m = default;
        m.A = -1;
        m.B = 0.5f;
        m.C = m.A < 0;
        m.D = 65535;
        m.D++;
        Mixed m2 = m;
        m2.A -= 127;
        m2.A--;
        Show.Line("mixed", (m.C ? 1 : 0) + m.D + m.A + m2.A);
        Show.Line("mixed.b", m2.B);

        int x = 1;
        Empty(Empty(new Nothing(), ref x), ref x);
        Increment(ref x);
        Show.Line("refint", x);
        Show.Line("divide", Divide(17, 5, out int quotient, out int remainder));
        Show.Line("divide.q", quotient * 10 + remainder);
        Show.Line("divide0", Divide(1, 0, out quotient, out _));
        string a = "a", b = "b";
        SwapText(ref a, ref b);
        Show.Line("swaptext", a + b);
        byte sb = 100;
        sbyte ss = -100;
        char ch = 'a';
        Small(ref sb, ref ss, ref ch);
        Show.Line("smallref", sb * 1000 + ss + ch);
        int[] array = { 1, 2 };
        Increment(ref array[1]);
        Show.Line("refelement", array[1]);
        Increment(ref h.Point.X);
        Show.Line("reffield", h.Point.X);
        ref int alias = ref x;
        alias = 99;
        Show.Line("alias", x);
    }
}
