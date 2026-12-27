using System;
using System.Collections;
using System.Collections.Generic;

/* Type tests, casts, interfaces and boxes */
namespace TypeTests
{
    public interface IShape { int Area(); string Name { get; } }
    public interface INamed { string Name { get; } }
    public interface IGrowing : IShape { void Grow(int by); }
    public interface IUnused { }
    public interface IMany { long Sum(int a, long b, int c, int d, int e, int f, int g, int h, int i, int j, int k, int l, int m, int n, int o, int p, int q); Pair Both(int a, Large l); }

    public abstract class Shape : IShape
    {
        public abstract int Area();
        public virtual string Name => "shape";
        public override string ToString() => Name + ":" + Area();
    }

    public class Square : Shape, IGrowing
    {
        protected int side;
        public Square(int side) { this.side = side; }
        public override int Area() => side * side;
        public override string Name => "square";
        public void Grow(int by) { side += by; }
    }

    public class Tile : Square, INamed, IUnused
    {
        public Tile(int side) : base(side) { }
        string INamed.Name => "a tile named explicitly";
        public override string Name => "tile";
    }

    public class Again : Square, IShape
    {
        public Again() : base(3) { }
        int IShape.Area() => -1;
    }

    public sealed class Circle : Shape
    {
        public int R = 2;
        public override int Area() => 3 * R * R;
        public override bool Equals(object o) => o is Circle c && c.R == R;
        public override int GetHashCode() => R;
    }

    public struct Pair { public int A; public long B; public override string ToString() => "(" + A + "," + B + ")"; }
    public struct Large { public long A, B, C, D, E; public string Text; }
    public struct Bare { public int A; public string S; public double D; public Pair P; public Kind K; }
    public struct Empty { }
    public struct Counter : IGrowing, IComparable
    {
        public int Count;
        public int Area() => Count;
        public string Name => "counter";
        public void Grow(int by) { Count += by; }
        public int CompareTo(object o) => Count.CompareTo(((Counter)o).Count);
    }
    public enum Kind { None, First, Second, Tenth = 10 }
    public enum Small : byte { A = 1, B = 200 }
    public enum Negative : long { Min = long.MinValue, MinusOne = -1, Zero = 0 }
    [Flags] public enum Options { None = 0, Read = 1, Write = 2, Both = 3, Execute = 4, All = 7, Hidden = 16 }
    [Flags] public enum NoZero : ushort { A = 1, B = 2 }

    public class Many : IMany
    {
        public long Sum(int a, long b, int c, int d, int e, int f, int g, int h, int i, int j, int k, int l, int m, int n, int o, int p, int q) =>
            a + 2 * b + 3 * c + 4 * d + 5 * e + 6 * f + 7 * g + 8 * h + 9 * i + 10 * j + 11 * k + 12 * l + 13 * m + 14 * n + 15 * o + 16 * p + 17 * q;
        public Pair Both(int a, Large l) => new Pair { A = a, B = l.A + l.E };
    }

    public struct ManyStruct : IMany
    {
        public int Base;
        public long Sum(int a, long b, int c, int d, int e, int f, int g, int h, int i, int j, int k, int l, int m, int n, int o, int p, int q) => Base + a + b + p * 100 + q * 1000;
        public Pair Both(int a, Large l) => new Pair { A = Base + a, B = l.B };
    }

    public class Holder
    {
        public object Value;
        public static object Shared;
        public IComparable Order;
    }

    public class Range : IEnumerable
    {
        private readonly int from, to;
        public Range(int from, int to) { this.from = from; this.to = to; }
        public IEnumerator GetEnumerator() => new Walker(from, to);
        private class Walker : IEnumerator
        {
            private int at;
            private readonly int from, to;
            public Walker(int from, int to) { this.from = from; this.to = to; at = from - 1; }
            public object Current => at;
            public bool MoveNext() => ++at < to;
            public void Reset() { at = from - 1; }
        }
    }

    public static class ObjectTypes
    {
        private static void Line(string name, object v) => Console.WriteLine(name + "=" + (v ?? "<null>"));

        private static string Describe(object o)
        {
            switch (o)
            {
                case null: return "null";
                case int i when i < 0: return "negative " + i;
                case int i: return "int " + i;
                case long l: return "long " + l;
                case bool b: return b ? "yes" : "no";
                case char c: return "char " + c;
                case string s: return "string of " + s.Length;
                case int[] a: return "int[] of " + a.Length;
                case string[] a: return "string[] with " + string.Concat(a[0], a[1]);
                case Kind k: return "kind " + k;
                case Pair p: return "pair " + p.A + " " + p.B;
                case Circle c: return "circle " + c.R;
                case INamed n: return n.Name;
                case IShape s: return s.Name + " " + s.Area();
                case Array a: return "array of " + a.Length;
                default: return o.ToString();
            }
        }

        private static object Id(object o) => o;
        private static int side;
        private static int Next() => ++side;

        private static void Tests()
        {
            object[] all = { null, 5, -5, 7L, true, 'x', "text", new int[3], new[] { "a", "b" }, Kind.Second, new Pair { A = 1, B = 2 }, new Circle(),
                new Tile(2), new Square(4), new Again(), new long[2], new Counter { Count = 8 }, (byte)3, Small.B, new int[2][], new Square[1], new Empty(), new object[4], 3u, (short)-2 };
            for (int i = 0; i < all.Length; i++)
                Line("describe " + i, Describe(all[i]));
            for (int i = 0; i < all.Length; i++)
            {
                object o = all[i];
                string s = "";
                s += o is Shape ? "S" : "-";
                s += o is Square ? "q" : "-";
                s += o is IShape ? "I" : "-";
                s += o is IGrowing ? "G" : "-";
                s += o is IUnused ? "U" : "-";
                s += o is IComparable ? "C" : "-";
                s += o is IEnumerable && !(o is Array) ? "E" : "-";
                s += o is ValueType ? "v" : "-";
                s += o is Enum ? "e" : "-";
                s += o is Array ? "a" : "-";
                if (!(o is string[] || o is int[][])) /* their elements are no objects on SEVM */
                    s += o is object[] ? "o" : "-";
                s += o is Shape[] ? "h" : "-";
                s += o is object ? "O" : "-";
                if (!(o is string)) /* .NET has more interfaces than SevmCore */
                    Line("is " + i, s);
            }
            Shape shape = new Tile(3);
            Line("as", (shape as Square).Area());
            Line("as null", shape as Circle);
            Line("cast", ((Tile)shape).Name);
            Line("explicit", ((INamed)shape).Name);
            Shape none = null;
            Line("null cast", (Square)none);
            Line("null is", none is Square);
            Line("null unboxed as", Id(null) as string);
            string text = (string)Id("abc");
            Line("string back", text + text.Length);
            int[] numbers = (int[])Id(new[] { 1, 2, 3 });
            numbers[1] = 9;
            Line("array back", numbers[1]);
        }

        private static void Interfaces()
        {
            IShape[] shapes = { new Square(2), new Tile(3), new Again(), new Circle(), new Counter { Count = 5 } };
            int sum = 0;
            foreach (IShape s in shapes)
            {
                sum += s.Area();
                Line("name", s.Name + " " + (s is IGrowing));
                if (s is IGrowing g)
                {
                    g.Grow(1);
                    Line("grown", s.Area());
                }
            }
            Line("sum", sum);
            Shape again = shapes[2] as Shape;
            Line("reimplemented", again.Area() + " " + shapes[2].Area());

            IMany many = new Many();
            Line("many", many.Sum(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17));
            var large = new Large { A = 100, B = 20, E = 11 };
            Line("both", many.Both(3, large));
            many = new ManyStruct { Base = 5 };
            Line("many", many.Sum(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17));
            Line("both", many.Both(3, large));

            var counter = new Counter { Count = 1 };
            IGrowing boxed = counter;
            boxed.Grow(10);
            counter.Grow(1);
            Line("copies", boxed.Area() + " " + counter.Area() + " " + ((Counter)boxed).Count);
            Line("compare", ((IComparable)counter).CompareTo(boxed) + " " + ((IComparable)5).CompareTo(3) + " " + ((IComparable)'a').CompareTo('a'));
            Line("interface as object", boxed.Equals(boxed) + " " + shapes[0].ToString());

            int total = 0;
            IEnumerable range = new Range(3, 7);
            for (IEnumerator e = range.GetEnumerator(); e.MoveNext();)
                total = total * 10 + (int)e.Current;
            Line("enumerable", total);
            string letters = "";
            IEnumerable chars = "hello";
            for (IEnumerator e = chars.GetEnumerator(); e.MoveNext();)
                letters = (char)e.Current + letters;
            Line("characters", letters);
        }

        private static void Boxes()
        {
            object a = 5, b = 5, c = 5L;
            Line("equal", a.Equals(b) + " " + (a == b) + " " + a.Equals(c) + " " + a.Equals(null) + " " + object.Equals(a, b) + " " + (a == Id(a)));
            Line("hash", a.GetHashCode() == b.GetHashCode());
            Line("text", a + " " + c + " " + true + " " + 'x' + " " + (byte)200 + " " + (sbyte)-3 + " " + ulong.MaxValue);
            Kind kind = (Kind)1;
            object k = kind;
            Line("enum", k + " " + (int)k + " " + (Kind)(object)10 + " " + kind.ToString() + " " + (Kind)77 + " " + k.Equals(Kind.First) + " " + k.Equals(1) + " " + kind.Equals(Kind.First));
            Line("enum order", Math.Sign(kind.CompareTo(Kind.Second)) + " " + Math.Sign(((IComparable)Small.B).CompareTo(Small.A)) + " " + Negative.Min.CompareTo(Negative.Min) + " " + kind.CompareTo(null));
            var options = Options.Both;
            Line("has flag", options.HasFlag(Options.Read) + " " + options.HasFlag(Options.Hidden) + " " + options.HasFlag(Options.None) + " " + Small.B.HasFlag(Small.A));
            Line("enum hash", kind.GetHashCode());
            Line("small", Small.A + " " + (Small)5 + " " + (object)Small.B);
            Line("negative", Negative.Min + " " + Negative.MinusOne + " " + (Negative)(-2) + " " + Negative.Zero);
            for (int i = 0; i < 25; i++)
                Line("flags " + i, (Options)i);
            Line("no zero", (NoZero)0 + " " + (NoZero)3 + " " + (NoZero)5);

            var x = new Bare { A = 1, S = "s" + side, D = 1.5, P = new Pair { A = 2, B = 3 }, K = Kind.First };
            Bare y = x;
            y.S = "s" + side;
            Line("struct", x.Equals(y) + " " + (x.GetHashCode() == y.GetHashCode()) + " " + ((object)x).Equals(y));
            y.P.B = 4;
            Line("struct", x.Equals(y) + " " + x.Equals(x.P) + " " + x.Equals(null));
            y = x;
            y.D = double.NaN;
            Bare z = y;
            Line("struct", x.Equals(y) + " " + y.Equals(z));
            Line("no override", x.ToString() + " " + new Empty() + " " + new Empty().Equals(new Empty()));
            Line("floats", 1.5.Equals(1.5) + " " + double.NaN.Equals(double.NaN) + " " + ((object)1f).Equals(1f) + " " + ((object)1f).Equals(1.0) + " " + 0.0.Equals(-0.0)
                + " " + (0.0.GetHashCode() == (-0.0).GetHashCode()) + " " + 1.5.CompareTo(double.NaN) + " " + ((float)(object)2.5f).CompareTo(2.5f));
            double d = (double)Id(2.25);
            Line("double", (int)(d * 100));

            Large large = new Large { A = 1, E = 5, Text = "inside" };
            object box = large;
            large.Text = "changed";
            Line("large", ((Large)box).Text + ((Large)box).E);
            object mutable = new Counter { Count = 3 };
            ((IGrowing)mutable).Grow(4);
            Line("in place", ((Counter)mutable).Count);
            Line("side effects", (object)Next() + " " + Next() + " " + side);
            nint p = side + 5;
            Line("pointer", p + " " + p.Equals((object)(nint)(side + 5)));
            Line("time", ((object)TimeSpan.FromSeconds(1)).Equals(TimeSpan.FromSeconds(1)) + " " + (object)TimeSpan.FromSeconds(90));
        }

        private static void References()
        {
            string s = "one" + side;
            object a = s, b = s;
            Line("same string", (a == b) + " " + ReferenceEquals(a, b) + " " + ReferenceEquals(s, a) + " " + ReferenceEquals(s, s) + " " + (a != b));
            object copy = "one" + side;
            Line("equal strings", ReferenceEquals(a, copy) + " " + a.Equals(copy) + " " + copy.Equals("one") + " " + (a.GetHashCode() == s.GetHashCode()));
            int[] array = { 1 };
            object c = array, d = array;
            Line("same array", (c == d) + " " + c.Equals(d) + " " + (c.GetHashCode() == d.GetHashCode()) + " " + array.Equals(c) + " " + c.Equals(new[] { 1 }) + " " + (array.GetHashCode() == c.GetHashCode()));
            Line("array text", array + " " + new string[1] + " " + new Kind[1] + " " + new int[1][] + " " + c);
            Line("null", (a == null) + " " + (null != a) + " " + ReferenceEquals(null, null));
            object unset = null;
            Line("unset", (unset == a) + " " + (unset == null) + " " + (unset ?? "default"));

            var h = new Holder { Value = "field" };
            Holder.Shared = new[] { 4, 5 };
            h.Order = 6;
            Line("fields", h.Value + " " + ((int[])Holder.Shared)[1] + " " + h.Order.CompareTo(6));
            h.Value = side > 0 ? (object)"left" : 1;
            Line("choice", h.Value);
            object other = 12;
            Line("coalesce", (h.Value as string ?? other) + " " + (h.Value as int[] ?? other));
            Line("mixed", (side > 100 ? new int[1] : h.Value) + " " + (side < 100 ? s : other));
            ref object r = ref h.Value;
            r = "by reference";
            Line("ref", h.Value);
            Assign(out object o, "out");
            Line("out", o);
            Line("concat", string.Concat(1, "b", null, 'c', new Pair()) + string.Concat((object)1, 2) + string.Concat((object)null));
            var builder = new System.Text.StringBuilder();
            builder.Append((object)"text").Append((object)3).Append((object)null);
            Line("builder", builder);
            Console.WriteLine((object)"console");
            Console.WriteLine((object)42);
            Line("ternary null", (side > 100 ? "x" : null) ?? "y");
        }

        private static void Assign(out object o, string s) { o = s; }

        private static void Loop()
        {
            object[] values = new object[50];
            for (int i = 0; i < 2000; i++)
            {
                object old = values[i % 50];
                values[i % 50] = i % 3 == 0 ? (object)i : i % 3 == 1 ? i.ToString() : new Large { A = i, Text = i.ToString() };
                if (old is Large l && l.Text != l.A.ToString())
                    Line("lost", l.Text);
            }
            long sum = 0;
            foreach (object v in values)
                sum += v is int i ? i : v is string s ? int.Parse(s) : int.Parse(((Large)v).Text) * 2;
            Line("loop", sum);
        }

        private class Of<T>
        {
            public class Inside { }
            public string Name(T v) => v.GetType().Name;
        }

        /* The names of types, which are the only reflection */
        private static void Names()
        {
            object[] all =
            {
                new Tile(1), new Pair(), new Large(), new object(), 5, 'c', 2.5, true, 7L, "text", Kind.Second, new int[2], new string[1][], new int[0][][],
                new Of<int>(), new Of<Of<string>>(), new Of<Pair>.Inside(), new Of<int>[1], new List<string>(), new Dictionary<int, List<Pair>>(),
                new Dictionary<string, int>[3][], new Exception("x"), new FormatException(), (Action)Names, (Func<int, string>)(x => ""), new { A = 1, B = "b" }
            };
            foreach (object o in all)
                Line("GetType", o.GetType().Name);
            foreach (object o in new object[] { new Tile(1), 5, "text", new int[2], new string[1][], new Exception() })
            {
                Line("FullName", o.GetType().FullName);
                Line("ToString", o.GetType().ToString() + " " + o.GetType());
            }
            Line("value", 5.GetType().Name + "s".GetType().Name + new Pair().GetType().Name + new int[1].GetType().Name + new Of<long>().Name(1) + new Of<string>().Name("s"));
            int? some = 3, none = null;
            Line("nullable", some.GetType().Name);
            try { Line("none", none.GetType().Name); } catch (NullReferenceException e) { Line("none", e.GetType().Name); }
            object nothing = null;
            try { Line("null", nothing.GetType().Name); } catch (NullReferenceException e) { Line("null", e.GetType().Name); }
            Square a = new Tile(1), b = new Tile(2), c = new Square(1);
            Type t = a.GetType(), missing = null;
            Line("same", t == b.GetType() ? 1 : 0);
            Line("other", t != c.GetType() && !(t == c.GetType()) ? 1 : 0);
            Line("Equals", t.Equals(b.GetType()) && t.Equals((object)b.GetType()) && !t.Equals(c.GetType()) && !t.Equals("Tile") && t != null && missing == null ? 1 : 0);
            Line("hash", t.GetHashCode() == b.GetType().GetHashCode() ? 1 : 0);
            Line("interpolated", $"{a.GetType()} {c.GetType().Name}");
        }

        public static void Run()
        {
            Names();
            Tests();
            Interfaces();
            Boxes();
            References();
            Loop();
        }
    }
}
