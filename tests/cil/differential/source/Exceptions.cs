using System;
using System.Runtime.CompilerServices;

public class AppException : Exception
{
    public int Code;
    public AppException(int code) : base("app " + code.ToString()) { Code = code; }
}

public class DeepException : AppException
{
    private readonly string text;
    public DeepException(string text) : base(7) { this.text = text; }
    public override string Message => "deep " + text;
}

public class SilentException : Exception { }

public static class Exceptions
{
    public static int zero;
    private static string log = "";

    private class Node
    {
        public int Value;

        public virtual int Get() => Value;
        public int Direct() => 5;
    }

    private interface IShape { int Area(); }
    private class Square : Node, IShape { public int Area() => 9; }
    private struct Pair { public int A; public string B; }
    public struct Large { public long A, B, C, D, E; public string F; }

    private static object Any(object o) => o;
    private static int Fail(int code) => code == 0 ? 0 : throw new AppException(code);
    private static int Depth(int n, int code) => n == 0 ? Fail(code) : Depth(n - 1, code) + 1;

    private static int Many(int a, string b, int c, int d, int e, int f, int g, int h, int i, int j, int k, int l, int m, int n, int o, int p, string q, int r)
    {
        if (r > 0)
            throw new ArgumentException(b + q, "r");
        return a + c + d + e + f + g + h + i + j + k + l + m + n + o + p + q.Length;
    }

    /* Which exceptions the generated code throws */
    private static int Provoke(int what)
    {
        int[] a = new int[3];
        string s = null;
        Node none = null;
        switch (what)
        {
            case 0: return a[3 + zero];
            case 1: a[zero - 1] = 4; return 0;
            case 2: return s.Length;
            case 3: return none.Value;
            case 4: none.Value = 3; return 0;
            case 5: return none.Get();
            case 6: return none.Direct();
            case 7: return 5 / zero;
            case 8: return (int)(5L % zero);
            case 9: return ((Square)Any(new Node())).Value;
            case 10: return ((IShape)Any(new Node())).Area();
            case 11: return (int)Any("text");
            case 12: return (int)Any(null);
            case 13: return new int[zero - 1].Length;
            case 14: return "abc"[3 + zero];
            case 15: { a = null; return a[0]; }
            case 16: return ((IShape)Any(null)).Area();
            case 17: return (int)(5u / (uint)zero);
            case 18: throw null;
            case 19: return ((string)Any(5)).Length;
            case 20: { ref int r = ref a[zero + 7]; return r; }
            case 21: { Large[] l = null; Large x = l[0]; return (int)x.A; }
            case 22: return Many(1, "b", 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, "q", 1);
            default: return Many(1, "b", 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, "q", 0);
        }
    }

    private static string Kind(int what)
    {
        try
        {
            return "result " + Provoke(what).ToString();
        }
        catch (IndexOutOfRangeException e) { return "index: " + e.Message; }
        catch (NullReferenceException e) { return "null: " + e.Message; }
        catch (DivideByZeroException e) { return "zero: " + e.Message; }
        catch (ArithmeticException e) { return "arithmetic: " + e.Message; }
        catch (InvalidCastException) { return "cast"; }
        catch (Exception e) { return "other: " + e.Message; }
    }

    private static string First(int code)
    {
        try
        {
            if (code == 1)
                throw new DeepException("one");
            if (code == 2)
                throw new AppException(2);
            if (code == 3)
                throw new InvalidOperationException();
            return "none";
        }
        catch (DeepException e) { return "deep " + e.Code.ToString() + e.Message; }
        catch (AppException e) { return "app " + e.Code.ToString(); }
    }

    private static int Nested(int what)
    {
        int result = 0;
        try
        {
            result += 1;
            try
            {
                result += 10;
                if (what == 1) throw new AppException(1);
                if (what == 2) throw new FormatException("two");
                if (what == 3) throw new AppException(3);
                result += 100;
            }
            catch (AppException e)
            {
                result += 1000;
                if (e.Code == 3)
                    throw new FormatException("three", e);
            }
            result += 10000;
            if (what == 4) throw new FormatException("four");
        }
        catch (FormatException e)
        {
            result += 100000;
            log += e.Message;
            if (e.InnerException != null)
                log += "<" + e.InnerException.Message;
            try
            {
                Fail(what);
                result += 1000000;
            }
            catch (AppException inner)
            {
                result += 10000000 * inner.Code;
            }
            log += e.Message;
        }
        return result;
    }

    private static bool Say(string text, bool result)
    {
        log += text;
        return result;
    }

    private static bool Throws(string text)
    {
        log += text;
        throw new InvalidOperationException("in a filter");
    }

    private static string Filters(int code)
    {
        try
        {
            Fail(code);
            return "none";
        }
        catch (AppException e) when (e.Code == 1) { return "one"; }
        catch (AppException e) when (Say("a", e.Code == 2) || Say("b", e.Code == 3)) { return "two or three " + e.Message; }
        catch (AppException) when (code == 4 && Throws("c")) { return "never"; }
        catch (Exception e) when (e is AppException a && a.Code == 5) { return "five"; }
        catch (AppException e) { return "rest " + e.Message; }
    }

    private static string FilterOutside(int code)
    {
        try
        {
            try
            {
                Fail(code);
            }
            catch (Exception e) when (e.Message == "app 1")
            {
                return "inner";
            }
            return "none";
        }
        catch (AppException e)
        {
            return "outer " + e.Code.ToString();
        }
    }

    private static Exception kept;

    private static string Again(int how)
    {
        try
        {
            try
            {
                throw new AppException(how);
            }
            catch (AppException e)
            {
                kept = e;
                e.Code += 100;
                try { Fail(9); } catch (AppException) { log += "x"; }
                if (how == 1)
                    throw;
                if (how == 2)
                    throw kept;
                return "handled";
            }
        }
        catch (Exception e)
        {
            return ReferenceEquals(e, kept).ToString() + ((AppException)e).Code.ToString();
        }
    }

    /* A null reference is the same object everywhere on its way. */
    private static bool SameNull()
    {
        Exception first = null;
        try
        {
            try { Provoke(2); }
            catch (Exception e) when (Keep(e, ref first)) { }
            catch (NullReferenceException) { throw; }
        }
        catch (Exception e)
        {
            return ReferenceEquals(first, e);
        }
        return false;
    }

    private static bool Keep(Exception e, ref Exception to)
    {
        to = e;
        return false;
    }

    /* A failed assignment leaves its variable as it was. */
    private static string Variables()
    {
        int a = 1;
        long b = 2;
        string c = "c";
        Pair p = new Pair { A = 3, B = "p" };
        Large l = new Large { A = 4, E = 5, F = "l" };
        Node n = new Node { Value = 6 };
        int[] list = { 7, 8 };
        int i = 0;
        string text = "";
        for (int round = 0; round < 9; round++)
        {
            try
            {
                a++;
                switch (round)
                {
                    case 0: a = Fail(1); break;
                    case 1: b = b * 10 + Fail(1); break;
                    case 2: c = c + Fail(1).ToString(); break;
                    case 3: p = MakePair(1); break;
                    case 4: l = MakeLarge(1); break;
                    case 5: n = new Node { Value = Fail(1) }; break;
                    case 6: list[i++] = Fail(1); break;
                    case 7: a = 5 / zero; break;
                    case 8: list[i++] += Provoke(2) + (a = 50); break;
                }
                text += "?";
            }
            catch (Exception)
            {
                text += round.ToString();
            }
            text += a.ToString();
        }
        return text + " " + b.ToString() + c + p.A.ToString() + p.B + l.A.ToString() + l.E.ToString() + l.F + n.Value.ToString()
            + list[0].ToString() + list[1].ToString() + i.ToString();
    }

    private static Pair MakePair(int fail) { Pair p; p.A = 1; p.B = "new"; Fail(fail); return p; }
    private static Large MakeLarge(int fail) { Large l = default; l.A = 1; Fail(fail); return l; }

    private static string Loops()
    {
        string text = "";
        for (int i = 0; i < 6; i++)
        {
            try
            {
                if (i == 1) continue;
                if (i == 5) break;
                Fail(i & 2);
                text += "a";
            }
            catch (AppException)
            {
                if (i == 3) continue;
                text += "b";
            }
            text += i.ToString();
        }
        int tries = 0;
    again:
        try
        {
            tries++;
            Fail(tries < 4 ? 1 : 0);
        }
        catch (AppException)
        {
            goto again;
        }
        return text + tries.ToString();
    }

    private class Thrower
    {
        public readonly int Value;
        public Thrower(int fail) { Value = 1; Fail(fail); Value = 2; }
        public int Get(int fail) { try { return Value + Fail(fail); } catch (AppException e) { return Value * 100 + e.Code; } }
    }

    private static string Objects()
    {
        Thrower t = new Thrower(0), old = t;
        try { t = new Thrower(3); } catch (AppException e) { log += e.Message; }
        return ReferenceEquals(t, old).ToString() + t.Get(0).ToString() + t.Get(4).ToString();
    }

    private static void Texts()
    {
        Exception[] all =
        {
            new Exception(), new Exception("text"), new Exception(""), new Exception(null), new Exception("outer", new AppException(1)), new SilentException(),
            new SystemException(), new ApplicationException(), new ArgumentException(), new ArgumentException("m"), new ArgumentException("m", "p"),
            new ArgumentNullException(), new ArgumentNullException("p"), new ArgumentNullException("p", "m"),
            new ArgumentOutOfRangeException(), new ArgumentOutOfRangeException("p"), new ArgumentOutOfRangeException("p", "m"),
            new ArgumentOutOfRangeException("p", 5, "m"), new ArithmeticException(), new DivideByZeroException(), new OverflowException(),
            new FormatException(), new IndexOutOfRangeException(), new InvalidCastException(), new InvalidOperationException(),
            new NotImplementedException(), new NotSupportedException(), new NullReferenceException(), new OutOfMemoryException(), new TimeoutException(),
            new DeepException("text"), new Exception("a", new Exception("b", new Exception("c")))
        };
        foreach (Exception e in all)
        {
            Show.Line("message", e.Message);
            Show.Line("text", e.ToString());
            Show.Line("base", e.GetBaseException().Message);
        }
        Show.Line("name", ((ArgumentException)all[10]).ParamName);
        Show.Line("name", ((ArgumentException)all[9]).ParamName);
        Show.Line("actual", (int)((ArgumentOutOfRangeException)all[17]).ActualValue);
    }

    /* Many exceptions, with objects and temporary structs in the frames that they leave */
    private static int Often()
    {
        int sum = 0;
        for (int i = 0; i < 300; i++)
        {
            Large l = new Large { F = i.ToString() };
            try
            {
                sum += Collect(i % 7, ref l, "text " + i.ToString());
            }
            catch (AppException e)
            {
                sum += e.Message.Length + l.F.Length + (int)l.A;
            }
        }
        return sum;
    }

    private static int Collect(int depth, ref Large l, string text)
    {
        Large mine = l;
        mine.F = text;
        l.A = depth;
        if (depth == 0)
            throw new DeepException(mine.F);
        return Collect(depth - 1, ref mine, text) + 1;
    }

    private static int Switch(int v) => v switch { 1 => 10, 2 => 20, _ => throw new ArgumentOutOfRangeException(nameof(v)) };

    /* ---- Stack traces: the names of the methods, up to the one that catches ---- */

    [MethodImpl(MethodImplOptions.NoInlining)] private static int One(int how) => Two(how) + 1;
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Two(int how)
    {
        if (how == 1)
        {
            try { return Three(how) + 1; }
            catch (AppException) { zero = 0; throw; }
        }
        if (how == 2)
        {
            try { return Three(how) + 1; }
            finally { zero = 0; }
        }
        if (how == 3)
        {
            try { return Three(how) + 1; }
            catch (AppException e) { throw new AppException(e.StackTrace == null ? 1 : 2); }
        }
        if (how == 4)
        {
            try { return Three(how) + 1; }
            catch (FormatException) { return 1; }
        }
        return Three(how) + 1;
    }
    [MethodImpl(MethodImplOptions.NoInlining)] private static int Three(int how) => how == 5 ? new Tracer(how).Code : throw new AppException(how);

    private class Tracer
    {
        public int Code;
        [MethodImpl(MethodImplOptions.NoInlining)] public Tracer(int code) { Code = code; Throw(); }
        [MethodImpl(MethodImplOptions.NoInlining)] private void Throw() => throw new AppException(Code);
    }

    private static string Methods(string trace, string last)
    {
        string names = "", before = "";
        for (int at = 0; at < trace.Length;)
        {
            int end = trace.IndexOf('\n', at);
            if (end < 0)
                end = trace.Length;
            string line = trace.Substring(at, end - at);
            at = end + 1;
            if (line.IndexOf('(') < 0)
                continue;
            string name = line.Substring(0, line.IndexOf('('));
            name = name.Substring(Math.Max(name.LastIndexOf('.'), name.LastIndexOf(':')) + 1);
            if (name != before) /* .NET has the method of a `throw;` twice */
                names += name + " ";
            before = name;
            if (name == last)
                break;
        }
        return names;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Traces()
    {
        Show.Line("untraced", new AppException(1).StackTrace);
        for (int how = 0; how <= 5; how++)
        {
            try { One(how); }
            catch (AppException e)
            {
                Show.Line("trace" + how.ToString(), Methods(e.StackTrace, "Traces"));
                string text = e.ToString();
                Show.Line("text", text.StartsWith("AppException: app ") && text.EndsWith(e.StackTrace));
            }
        }
        AppException kept = new AppException(1);
        for (int i = 0; i < 2; i++)
            try { if (i == 0) Passed(kept); else throw kept; }
            catch (AppException e) { Show.Line("again", Methods(e.StackTrace, "Traces")); }
    }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void Passed(Exception e) => throw e;

    public static void Run()
    {
        Traces();
        for (int i = 0; i <= 23; i++)
            Show.Line("kind " + i.ToString(), Kind(i));
        for (int i = 0; i < 4; i++)
        {
            try { Show.Line("first", First(i)); }
            catch (InvalidOperationException e) { Show.Line("outside", e.Message); }
        }
        for (int i = 0; i <= 4; i++)
            Show.Line("nested", Nested(i));
        for (int i = 0; i <= 6; i++)
            Show.Line("filters", Filters(i));
        for (int i = 0; i <= 2; i++)
            Show.Line("filter outside", FilterOutside(i));
        for (int i = 0; i <= 2; i++)
            Show.Line("again", Again(i));
        Show.Line("same", SameNull());
        Show.Line("variables", Variables());
        Show.Line("loops", Loops());
        Show.Line("objects", Objects());
        try { Depth(50, 8); } catch (AppException e) { Show.Line("depth", e.Message); }
        Show.Line("depth", Depth(50, 0));
        Show.Line("often", Often());
        try { Switch(3); } catch (ArgumentException e) { Show.Line("switch", e.Message); }
        try { string s = Any(5) as string; s = s ?? throw new AppException(12); } catch { Show.Line("bare", "catch"); }
        Show.Line("log", log);
        Texts();
    }
}
