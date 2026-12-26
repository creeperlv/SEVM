using System;

/* Generic types and methods, with a copy for each set of arguments. */
namespace GenericTests
{
    public class Stack<T>
    {
        private struct Slot
        {
            public T Value;
            public int Number;
        }

        public enum Mode { Empty, Filled }

        private static int created;
        public static readonly string Kind = "stack " + (default(T) == null);
        private Slot[] slots = new Slot[2];
        private int count;

        public Stack() { created++; }
        public static int Created => created;
        public int Count => count;
        public Mode State => count == 0 ? Mode.Empty : Mode.Filled;

        public void Push(T value)
        {
            if (count == slots.Length)
            {
                var larger = new Slot[count * 2];
                for (int i = 0; i < count; i++)
                    larger[i] = slots[i];
                slots = larger;
            }
            slots[count].Value = value;
            slots[count].Number = count;
            count++;
        }

        public T Pop() => slots[--count].Value;
        public ref T Top => ref slots[count - 1].Value;
        public T this[int i] { get => slots[i].Value; set => slots[i].Value = value; }

        public T[] ToArray()
        {
            var result = new T[count];
            for (int i = 0; i < count; i++)
                result[i] = this[i];
            return result;
        }

        public Pair<T, U> With<U>(U other) => new Pair<T, U>(Top, other);
    }

    public struct Pair<A, B>
    {
        public A First;
        public B Second;
        public Pair(A first, B second) { First = first; Second = second; }
        public Pair<B, A> Swap() => new Pair<B, A>(Second, First);
        public override string ToString() => "<" + First + "|" + Second + ">";
    }

    public interface ISource<out T> { T Next(); int Left { get; } }
    public interface ISink<in T> { string Put(T value); }
    public interface IBoth<T> : ISource<T>, ISink<T> { }

    public class Source<T> : ISource<T>
    {
        private readonly T[] items;
        private int at;
        public Source(params T[] items) { this.items = items; }
        public T Next() => items[at++];
        public int Left => items.Length - at;
    }

    public class Sink<T> : ISink<T>
    {
        public virtual string Put(T value) => "put " + value;
    }

    public class LoudSink<T> : Sink<T>, IBoth<T>
    {
        private T last;
        public override string Put(T value) { last = value; return base.Put(value) + "!"; }
        T ISource<T>.Next() => last;
        int ISource<T>.Left => 1;
    }

    public class Animal { public virtual string Name => "animal"; public override string ToString() => Name; }
    public class Cat : Animal, IComparable<Cat>, IEquatable<Cat>
    {
        public int Age;
        public Cat() { Age = 3; }
        public override string Name => "cat " + Age;
        public int CompareTo(Cat other) => other == null ? 1 : Age - other.Age;
        public bool Equals(Cat other) => other != null && Age == other.Age;
        public override bool Equals(object o) => Equals(o as Cat);
        public override int GetHashCode() => Age;
    }

    public struct Money : IComparable<Money>
    {
        public int Cents;
        public Money(int c) { Cents = c; }
        public int CompareTo(Money other) => Cents - other.Cents;
        public override string ToString() => Cents + "c";
    }

    public class Node<T> where T : IComparable<T>
    {
        public T Value;
        public Node<T> Left, Right;
        public Node(T v) { Value = v; }

        public void Add(T v)
        {
            if (v.CompareTo(Value) < 0)
            {
                if (Left == null) Left = new Node<T>(v); else Left.Add(v);
            }
            else
            {
                if (Right == null) Right = new Node<T>(v); else Right.Add(v);
            }
        }

        public string Text() => (Left == null ? "" : Left.Text() + " ") + Value + (Right == null ? "" : " " + Right.Text());
    }

    public abstract class Shape<TSelf> where TSelf : Shape<TSelf>, new()
    {
        public int Size;
        public static TSelf Make(int size) => new TSelf { Size = size };
        public TSelf Double() { Size *= 2; return (TSelf)this; }
    }

    public class Square : Shape<Square> { public int Area => Size * Size; }
    public class IntSink : Sink<int> { public override string Put(int v) => "int " + base.Put(v + 1); }

    public static class Code
    {
        public static T Max<T>(T a, T b) where T : IComparable<T> => a.CompareTo(b) >= 0 ? a : b;
        public static void Swap<T>(ref T a, ref T b) { T t = a; a = b; b = t; }
        public static bool IsNull<T>(T v) => v == null;
        public static string Kind<T>(T v) => v is int ? "int" : v is string s ? "string " + s.Length : v is Animal a ? a.Name : v == null ? "null" : "other " + v;
        public static T[] Fill<T>(int n) where T : new()
        {
            var r = new T[n];
            for (int i = 0; i < n; i++)
                r[i] = new T();
            return r;
        }
        public static T Same<T>(object o) => (T)o;
        public static T As<T>(object o) where T : class => o as T;
        public static string Drain<T>(ISource<T> s)
        {
            string r = "";
            while (s.Left > 0)
                r += s.Next() + ";";
            return r;
        }
        public static string Text<T>(T v) => v.ToString();
        public static bool Equal<T>(T a, T b) => a.Equals(b);
        public static int Deep<T>(int n, T v) => n == 0 ? 0 : 1 + Deep(n - 1, v);
        public static TResult Convert<T, TResult>(T value) where TResult : class, T => (TResult)value;
        public static T Try<T>(object o, T other)
        {
            try { return (T)o; }
            catch (InvalidCastException) { return other; }
            finally { count++; }
        }
        public static int count;
    }

    public static class Generic
    {
        private static void Classes()
        {
            var ints = new Stack<int>();
            for (int i = 0; i < 5; i++)
                ints.Push(i * i);
            ints.Top += 100;
            Show.Line("pop", ints.Pop());
            Show.Line("count", ints.Count);
            var texts = new Stack<string>();
            texts.Push("a");
            texts.Push(null);
            texts.Push("c");
            Show.Line("texts", string.Join(",", texts.ToArray()));
            texts[1] = "b";
            Show.Line("texts", string.Join(",", texts.ToArray()));
            Show.Line("state", texts.State.ToString() + new Stack<long>().State);
            Show.Line("created", Stack<int>.Created + " " + Stack<string>.Created + " " + Stack<Cat>.Created);
            Show.Line("static", Stack<int>.Kind + ", " + Stack<string>.Kind);
            var p = texts.With(5L);
            Show.Line("pair", p.ToString() + p.Swap() + p.Swap().Swap().First);
            var nested = new Stack<Stack<Pair<int, string>>>();
            nested.Push(new Stack<Pair<int, string>>());
            nested.Top.Push(new Pair<int, string>(1, "one"));
            nested.Top.Top.First++;
            Show.Line("nested", nested.Pop().Pop().ToString());
            Show.Line("name", nested.ToString());
            Show.Line("name", new Pair<int, Pair<string, Cat[]>>[0].Length + " " + new Source<Pair<int, string[]>>());
            var big = new Stack<Pair<Pair<long, double>, Pair<string, decimal_>>>();
            big.Push(new Pair<Pair<long, double>, Pair<string, decimal_>>(new Pair<long, double>(1L << 40, 0.5), new Pair<string, decimal_>("x", new decimal_(7))));
            big.Push(big.Top);
            big.Top.Second.Second.A++;
            Show.Line("big", big[0].Second.Second.A + " " + big[1].Second.Second.A + " " + (big.Pop().First.First >> 38));
        }

        private struct decimal_ { public int A, B, C, D; public decimal_(int d) { A = B = C = D = d; } }

        private static void Methods()
        {
            Show.Line("max", Code.Max(3, 7));
            Show.Line("max", Code.Max("apple", "banana"));
            Show.Line("max", Code.Max(new Money(5), new Money(4)).ToString());
            Show.Line("max", Code.Max(new Cat(), new Cat { Age = 9 }).ToString());
            Show.Line("max", Code.Max(1.5, -2));
        }

        private static void Rest()
        {
            string a = "x", b = "y";
            Code.Swap(ref a, ref b);
            Show.Line("swap", a + b);
            var m = new Money(1);
            var n = new Money(2);
            Code.Swap(ref m, ref n);
            Show.Line("swap", m.ToString() + n);
            Show.Line("null", Code.IsNull(1) + " " + Code.IsNull<string>(null) + " " + Code.IsNull("") + " " + Code.IsNull(new Money()) + " " + Code.IsNull<int?>(null) + " " + Code.IsNull<int?>(4));
            Show.Line("kind", Code.Kind(1) + "," + Code.Kind("abc") + "," + Code.Kind(new Cat()) + "," + Code.Kind<object>(null) + "," + Code.Kind(2L) + "," + Code.Kind<object>("de") + "," + Code.Kind<Animal>(new Cat()));
            Show.Line("fill", Code.Fill<Cat>(2)[1].Name + Code.Fill<Money>(2)[1] + Code.Fill<int>(3)[2]);
            Show.Line("same", Code.Same<int>(5) + Code.Same<string>("s") + Code.Same<Money>(new Money(8)) + Code.Same<int?>(null) + Code.Same<int?>(6) + Code.Same<int[]>(new[] { 1, 2 }).Length);
            Show.Line("as", (Code.As<string>(5) ?? "no") + Code.As<string>("yes") + (Code.As<Cat>(new Animal()) == null) + (Code.As<int[]>(new int[3]).Length));
            Show.Line("text", Code.Text(5) + Code.Text("t") + Code.Text(new Cat()) + Code.Text(new Money(3)) + Code.Text<object>("o") + Code.Text(DayOfWeek_.Tue));
            Show.Line("equal", Code.Equal(5, 5) + " " + Code.Equal("a" + a, "ay") + " " + Code.Equal(new Money(3), new Money(3)) + " " + Code.Equal<object>("q", "q") + " " + Code.Equal(new Cat(), new Cat()));
            Show.Line("deep", Code.Deep(10, new Pair<int, int>()));
            Show.Line("convert", Code.Convert<Animal, Cat>(new Cat()).Age);
            Show.Line("try", Code.Try("x", 5) + Code.Try(7, 5) + Code.Try("x", "y") + Code.Try<string>(7, "z") + Code.count);
        }

        private enum DayOfWeek_ { Mon, Tue }

        private static void Interfaces()
        {
            Show.Line("drain", Code.Drain(new Source<int>(1, 2, 3)));
            Show.Line("drain", Code.Drain(new Source<string>("p", "q")));
            /* out: more general, in: more special */
            ISource<Animal> animals = new Source<Cat>(new Cat(), new Cat { Age = 5 });
            Show.Line("covariant", animals.Next().Name + " " + Code.Drain(animals));
            ISource<object> objects = new Source<string>("r", "s");
            Show.Line("covariant", (objects.Next() is string r ? r.Length : -1) + " " + Code.Drain(objects));
            ISink<string> strings = new Sink<object>();
            Show.Line("contravariant", strings.Put("t"));
            ISink<Cat> cats = new LoudSink<Animal>();
            Show.Line("contravariant", cats.Put(new Cat()));
            object o = new LoudSink<string>();
            Show.Line("tests", (o is ISink<string>) + " " + (o is ISource<object>) + " " + (o is ISink<object>) + " " + (o is IBoth<string>) + " " + (o is IBoth<object>) + " " + (o is Sink<string>) + " " + (o is ISource<int>));
            ((ISink<string>)o).Put("last");
            Show.Line("both", ((ISource<object>)o).Next().ToString() + ((IBoth<string>)o).Left);
            Sink<int> sink = new IntSink();
            Show.Line("override", sink.Put(4) + " " + ((ISink<int>)sink).Put(5));
            try
            {
                Show.Line("cast", ((ISource<string>)(object)new Source<object>()).Left);
            }
            catch (InvalidCastException)
            {
                Show.Line("cast", "failed");
            }
        }

        private static void Constraints()
        {
            var tree = new Node<int>(5);
            foreach (int i in new[] { 8, 1, 9, 3, 7 })
                tree.Add(i);
            Show.Line("tree", tree.Text());
            var words = new Node<string>("m");
            foreach (string s in new[] { "z", "b", "q", "a" })
                words.Add(s);
            Show.Line("tree", words.Text());
            Show.Line("square", Square.Make(3).Double().Area);
        }

        private static void Nullables()
        {
            int? none = null, five = 5;
            Show.Line("nullable", none.HasValue + " " + five.HasValue + " " + five.Value + " " + none.GetValueOrDefault() + " " + none.GetValueOrDefault(9) + " " + (none ?? 3) + (five ?? 3));
            Show.Line("lifted", (five + 1).ToString() + (five + none) + (five > 4) + (none > 4) + (none == null) + (five == 5) + (five != none));
            object box = five, empty = none;
            Show.Line("boxed", (box is int) + " " + (box is int?) + " " + (empty == null) + " " + (int)box + " " + (int?)box + " " + ((int?)empty).HasValue + " " + (box is long?));
            Show.Line("text", "[" + none + "][" + five + "]" + five.Equals(5) + five.Equals(null) + none.Equals(null) + five.GetHashCode() + none.GetHashCode());
            try
            {
                Show.Line("value", none.Value);
            }
            catch (InvalidOperationException e)
            {
                Show.Line("value", e.Message);
            }
            Money? m = new Money(4);
            Show.Line("struct", m.Value.Cents + m?.ToString() + (m?.Cents ?? -1) + (((Money?)null)?.Cents ?? -1));
            Show.Line("compare", Nullable.Compare<int>(1, 2) + " " + Nullable.Compare<int>(null, 2) + " " + Nullable.Compare<int>(null, null) + " " + Nullable.Equals<int>(3, 3) + " " + Nullable.Equals<int>(3, null));
            five++;
            five += none ?? 10;
            Show.Line("change", five.Value);
            bool? yes = true, unknown = null;
            Show.Line("logic", (yes & unknown).HasValue + " " + (yes | unknown) + " " + (!unknown).HasValue);
        }

        private static (int Sum, string Text) Both(int a, int b) => (a + b, a + "+" + b);

        private static void Tuples()
        {
            var t = Both(2, 3);
            Show.Line("tuple", t.Sum + t.Text + t);
            (int x, string y) = t;
            (x, y) = (x + 1, y + "!");
            Show.Line("parts", x + y);
            Show.Line("equal", (t == (5, "2+3")) + " " + t.Equals((5, "2+3")) + " " + t.Equals((5, null)) + " " + t.Equals(5) + " " + (t != (5, "")));
            Show.Line("compare", (1, "b").CompareTo((1, "a")) > 0 ? 1 : 0);
            Show.Line("compare", ((IComparable)(1, 2)).CompareTo((2, 1)));
            var long_ = (1, 2L, "3", 4.0 > 3, 'x', new Money(6), (byte)7, 8, 9, "ten");
            Show.Line("long", long_.ToString() + long_.Item8 + long_.Item10);
            Show.Line("empty", default(ValueTuple).ToString() + ValueTuple.Create(3) + ValueTuple.Create(3, "x"));
            var c = Tuple.Create(1, "x", new Cat());
            Show.Line("class", c.ToString() + c.Equals(Tuple.Create(1, "x", new Cat())) + c.Equals(Tuple.Create(2, "x", new Cat())) + c.Item3.Age);
            Show.Line("hash", (1, "x").GetHashCode() == (1, "x").GetHashCode());
            int p = 1, q = 2;
            (p, q) = (q, p);
            Show.Line("swap", p * 10 + q);
            (string, object) mixed = ("k", "v");
            Show.Line("mixed", mixed.ToString() + (mixed.Item2 is string));
        }

        public static void Run()
        {
            Classes();
            Methods();
            Rest();
            Interfaces();
            Constraints();
            Nullables();
            Tuples();
        }
    }
}
