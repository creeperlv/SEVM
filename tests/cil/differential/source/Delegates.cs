using System;

/* Delegates, lambdas and events. */
namespace DelegateTests
{
    public delegate int Binary(int a, int b);
    public delegate bool TryParse<T>(string s, out T value);
    public delegate void ByRef(ref int x);
    public delegate Triple Structs(Triple t, int x);

    public struct Triple
    {
        public long A;
        public string B;
        public double C;
        public byte D, E;
        public Triple(long a, string b) { A = a; B = b; C = 0.5; D = 1; E = 2; }
        public int Sum(int x) => (int)A + x + D + E;
        public Triple Change(Triple other, int x) { other.A += A + x; other.B += B; return other; }
        public override string ToString() => A + B + D + E;
    }

    public class Base
    {
        public int N;
        public Base(int n) { N = n; }
        public virtual string Name(string s) => "base " + N + s;
        public string Plain(string s) => "plain " + N + s;
        public Triple Make(Triple t, int x) => new Triple(t.A + x + N, t.B + "m");
    }

    public class Derived : Base
    {
        public Derived(int n) : base(n) { }
        public override string Name(string s) => "derived " + N + s;
        public Func<string, string> OfBase() => base.Name;
        public Func<string, string> OfThis() => Name;
    }

    public interface INamed { string Hello(int n); }
    public class Named : INamed { string INamed.Hello(int n) => "hello " + n; }
    public struct NamedValue : INamed { public int V; public string Hello(int n) => "value " + (n + V++); }

    public static class Extensions
    {
        public static string Twice(this string s, int n) => s + s + n;
        public static int Plus(this Base b, int n) => b.N + n;
        public static Triple Plus(this Base b, Triple t, int n) => new Triple(t.A + n + b.N, "p");
        public static int Size<T>(this T[] a) => a.Length;
    }

    public class ChangeArgs : EventArgs { public string What; }

    public class Source
    {
        private EventHandler<ChangeArgs> custom;
        public event EventHandler<ChangeArgs> Changed;
        public event Action Simple;
        public static event Action<int> Static;
        public event EventHandler<ChangeArgs> Custom
        {
            add { Show.Line("add", 1); custom += value; }
            remove { Show.Line("remove", 1); custom -= value; }
        }
        public void Raise(string s)
        {
            Changed?.Invoke(this, new ChangeArgs { What = s });
            custom?.Invoke(this, new ChangeArgs { What = "custom " + s });
            Simple?.Invoke();
        }
        public static void RaiseStatic(int n) => Static?.Invoke(n);
        public bool HasHandlers => Changed != null;
    }

    public class Counter<T>
    {
        private readonly Func<T, int> weight;
        public Counter(Func<T, int> weight) { this.weight = weight; }
        public int Sum(params T[] items)
        {
            int sum = 0;
            foreach (T t in items)
                sum += weight(t);
            return sum;
        }
        public Func<T, T> Tail(T add) => x => sizeof_(add) > 0 ? x : add;
        private int sizeof_(T t) => weight(t);
    }

    public static class Delegates
    {
        private static int calls;
        private static int Add(int a, int b) => a + b;
        private static Triple Join(Triple t, int x) => new Triple(t.A * x, t.B + x);
        private static void Count() => calls++;
        private static string Text(object o) => o is string s ? "string " + s : o == null ? "null" : "object " + o;
        private static int Apply(Binary f, int a, int b) => f(a, b);
        private static TResult Map<T, TResult>(T v, Func<T, TResult> f) => f(v);

        private static void Simple()
        {
            Binary f = Add;
            Show.Line("static", f(2, 3) + f.Invoke(4, 5));
            Show.Line("lambda", Apply((a, b) => a * b, 6, 7));
            int k = 10;
            Binary g = (a, b) => a + b + k++;
            Show.Line("closure", g(1, 2) + " " + g(1, 2) + " " + k);
            Structs s = Join;
            Show.Line("struct", s(new Triple(3, "x"), 5).ToString());
            s = new Base(100).Make;
            Show.Line("struct", s(new Triple(3, "x"), 5).ToString());
            s = new Triple(7, "seven").Change;
            Show.Line("struct", s(new Triple(3, "x"), 5).ToString());
            s = new Base(1).Plus;
            Show.Line("struct", s(new Triple(3, "x"), 5).ToString());
            ByRef r = (ref int x) => x *= 2;
            r(ref k);
            Show.Line("ref", k);
            TryParse<int> parse = int.TryParse;
            Show.Line("out", parse("55", out int v) + " " + v + " " + parse("5x", out v) + " " + v);
            Func<long, double, float, byte, string> mixed = (a, b, c, d) => (a + (long)b + (long)c + d).ToString();
            Show.Line("mixed", mixed(1L << 40, 2.5, 3.5f, 4));
            Action nothing = () => { };
            nothing();
            Func<int, int, int, int, int, int, int, int, int, int, int, int, int, int, int, int, int> many =
                (a, b, c, d, e, f1, g1, h, i, j, k1, l, m, n, o, p) => a + b * 2 + c * 3 + d + e + f1 + g1 + h + i + j + k1 + l + m + n + o * 15 + p * 16;
            Show.Line("many", many(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16));
        }

        private static void Targets()
        {
            Base b = new Derived(5);
            Func<string, string> f = b.Name;
            Show.Line("virtual", f("!") + ((Derived)b).OfBase()("?") + ((Derived)b).OfThis()(".") + new Func<string, string>(b.Plain)("-"));
            INamed named = new Named();
            Func<int, string> h = named.Hello;
            Show.Line("interface", h(1));
            NamedValue value = new NamedValue { V = 10 };
            h = value.Hello;
            Show.Line("boxed", h(1) + h(1) + value.V);
            h = ((INamed)value).Hello;
            Show.Line("boxed", h(1) + h(1) + value.V);
            Func<string> text = 42.ToString;
            Show.Line("number", text());
            text = "abc".Trim;
            Show.Line("string", text());
            Func<string, bool> starts = "abc".StartsWith;
            Show.Line("string", starts("ab") + " " + starts("b"));
            object o = "boxed";
            text = o.ToString;
            Show.Line("object", text());
            Func<int, string> twice = "xy".Twice;
            Show.Line("extension", twice(3) + new Func<int, int>(new Base(5).Plus)(6));
            Func<int> length = new[] { 1, 2, 3 }.Size;
            Show.Line("array", length());
            Func<int, string> again = new Func<int, string>(twice.Invoke);
            Show.Line("invoke", again(4));
            Show.Line("target", (new Func<string, string>(b.Name).Target == b) + " " + (new Binary(Add).Target == null) + " " + (twice.Target is string));
        }

        private static void Several()
        {
            string log = "";
            Action a = () => log += "a", b = () => log += "b", c = () => log += "c";
            Action all = a + b + c;
            all();
            Show.Line("all", log + all.GetInvocationList().Length);
            log = "";
            all -= b;
            all();
            all += all;
            all();
            Show.Line("removed", log);
            log = "";
            all -= a + c;
            all();
            Show.Line("part", log);
            all -= a;
            all();
            all -= a;
            all -= c;
            Show.Line("empty", (all == null) + " " + ((Action)null + a == a) + " " + ((a - a) == null) + " " + (a - b == a));
            Func<int, int> f = x => x + 1;
            f += x => x * 10;
            Show.Line("last", f(5));
            Structs s = Join;
            s += new Base(3).Make;
            Show.Line("last", s(new Triple(1, "s"), 2).ToString());
            calls = 0;
            Action count = Count;
            count += Count;
            Action same = Count;
            same += Count;
            count();
            Show.Line("equal", (count == same) + " " + count.Equals(same) + " " + (new Action(Count) == new Action(Count)) + " " + (count != new Action(Count)) + " " + calls + " " + (count.GetHashCode() == same.GetHashCode()));
            Base x1 = new Base(1), x2 = new Base(1);
            Show.Line("targets", (new Func<string, string>(x1.Plain) == x1.Plain) + " " + (new Func<string, string>(x1.Plain) == x2.Plain) + " " + (new Func<string, string>(x1.Name) == x1.Name));
            object o = count;
            Show.Line("type", (o is Action) + " " + (o is Delegate) + " " + (o is Func<int>) + " " + o);
            Show.Line("name", new Func<int, string[]>(i => null).ToString());
            Show.Line("combine", ((Func<int, int>)Delegate.Combine(f, new Func<int, int>(y => -y)))(3));
            try
            {
                Delegate.Combine(a, f);
            }
            catch (ArgumentException)
            {
                Show.Line("combine", "failed");
            }
            var list = f.GetInvocationList();
            Show.Line("parts", ((Func<int, int>)list[0])(1) + ((Func<int, int>)list[1])(1));
        }

        private static void OnChange(object sender, ChangeArgs e) => Show.Line("change", e.What + (sender is Source));

        private static void Events()
        {
            var s = new Source();
            s.Raise("nobody");
            Show.Line("handlers", s.HasHandlers);
            s.Changed += OnChange;
            s.Custom += OnChange;
            int n = 0;
            Action add = () => n++;
            s.Simple += add;
            s.Simple += add;
            s.Raise("one");
            s.Changed -= OnChange;
            s.Custom -= OnChange;
            s.Simple -= add;
            s.Raise("two");
            Show.Line("simple", n + " " + s.HasHandlers);
            Source.RaiseStatic(1);
            Source.Static += i => Show.Line("static", i);
            Source.RaiseStatic(2);
            EventHandler h = (o, e) => Show.Line("plain", (o == null) + " " + (e == EventArgs.Empty));
            h(null, EventArgs.Empty);
        }

        private static void Variance()
        {
            Func<string> text = () => "text";
            Func<object> any = text;
            object o = any();
            Show.Line("out", o is string t ? t : "wrong");
            Action<object> show = x => Show.Line("in", Text(x));
            Action<string> showText = show;
            showText("s");
            showText(null);
            Action<int[]> showArray = show;
            showArray(new int[2]);
            Func<Derived> derived = () => new Derived(1);
            Func<Base> based = derived;
            Show.Line("class", based().Name(""));
            Func<object, string> f = Text;
            Func<string, object> g = f;
            Show.Line("both", g("q") is string u ? u : "wrong");
            /* Method groups, with other parameters */
            Func<string, object> h = Text;
            Show.Line("group", h("r").ToString());
            Func<object> trimmed = " x ".Trim;
            Show.Line("group", trimmed().ToString());
            Func<Func<string>, object> deep = p => p();
            Func<Func<object>> nested = () => text;
            Show.Line("nested", deep(text) + " " + nested()());
            Func<string> missing = null;
            any = missing;
            Show.Line("null", any == null);
            show += x => Show.Line("second", Text(x));
            showText = show;
            showText("two");
            Show.Line("argument", Call(text));
            Func<object> number = () => 5;
            for (int i = 0; i < 2; i++)
            {
                Func<object> chosen = i == 0 ? text : number;
                Show.Line("chosen", Text(chosen()) + Text((i == 1 ? text : number)()) + Call(i == 1 ? number : text));
            }
        }

        private static string Call(Func<object> f) => Text(f());

        private static void Generic()
        {
            Show.Line("map", Map(5, x => x + 0.5));
            Show.Line("map", Map("abc", x => x.Length) + Map(new Triple(1, "t"), x => x.B) + Map<string, object>("o", x => x));
            Show.Line("counter", new Counter<string>(s => s.Length).Sum("a", "bcd") + new Counter<Triple>(t => (int)t.A).Sum(new Triple(4, ""), new Triple(5, "")));
            Show.Line("tail", new Counter<string>(s => s.Length).Tail("")("x") + new Counter<string>(s => s.Length).Tail("y")("x"));
            Func<int, int> fact = null;
            fact = n => n < 2 ? 1 : n * fact(n - 1);
            Show.Line("fact", fact(10));
            Func<int, Func<int, Func<int, int>>> curry = a => b => c => a * 100 + b * 10 + c;
            Show.Line("curry", curry(1)(2)(3));
            var fs = new Func<int>[3];
            for (int i = 0; i < 3; i++)
            {
                int j = i;
                fs[i] = () => i * 10 + j;
            }
            Show.Line("loop", fs[0]() + " " + fs[1]() + " " + fs[2]());
            int Local(int n) => n == 0 ? 0 : fs.Length + Local(n - 1);
            Show.Line("local", Local(4));
        }

        private static void Errors()
        {
            Action nothing = null;
            try
            {
                nothing();
            }
            catch (NullReferenceException)
            {
                Show.Line("null", "failed");
            }
            string log = "";
            Action a = () => log += "1";
            a += () => throw new InvalidOperationException("two");
            a += () => log += "3";
            try
            {
                a();
            }
            catch (InvalidOperationException e)
            {
                Show.Line("thrown", log + e.Message);
            }
            Func<int> f = () =>
            {
                try { return int.Parse("x"); }
                catch (FormatException) { return log.Length; }
                finally { log += "f"; }
            };
            Show.Line("try", f() + log);
        }

        public static void Run()
        {
            Simple();
            Targets();
            Several();
            Events();
            Variance();
            Generic();
            Errors();
        }
    }
}
