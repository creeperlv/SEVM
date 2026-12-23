using System;
using System.Collections;
using System.IO;

public static class Finally
{
    public static int zero;
    private static string log = "";

    private static int Fail(int code) => code == 0 ? 0 : throw new AppException(code);
    private static int Say(string text, int result = 0)
    {
        log += text;
        return result;
    }

    private class Resource : IDisposable
    {
        private readonly string name;
        private readonly int fail;
        public Resource(string name, int fail = 0)
        {
            this.name = name;
            this.fail = fail;
            Say("+" + name);
        }
        public string Name => name;
        public void Dispose()
        {
            Say("-" + name);
            Fail(fail);
        }
    }

    private struct Handle : IDisposable
    {
        public int Id;
        public void Dispose() => Say("h" + Id.ToString());
    }

    private struct Large : IDisposable
    {
        public long A, B, C, D, E;
        public void Dispose() => Say("l" + (A + E).ToString());
    }

    private sealed class Numbers : IEnumerable
    {
        private readonly int count, fail;
        private readonly bool disposable;
        public Numbers(int count, bool disposable, int fail = -1) { this.count = count; this.disposable = disposable; this.fail = fail; }
        public IEnumerator GetEnumerator() => disposable ? new Closing(count, fail) : new Walker(count, fail);

        private class Walker : IEnumerator
        {
            private readonly int count, fail;
            private int at = -1;
            public Walker(int count, int fail) { this.count = count; this.fail = fail; }
            public object Current => at;
            public bool MoveNext()
            {
                at++;
                if (at == fail)
                    throw new AppException(at);
                return at < count;
            }
            public void Reset() => at = -1;
        }

        private class Closing : Walker, IDisposable
        {
            public Closing(int count, int fail) : base(count, fail) { }
            public void Dispose() => Say("d");
        }
    }

    /* The compiler uses the methods of this type without an interface. */
    private struct Countdown
    {
        private int at;
        public Countdown(int from) { at = from + 1; }
        public Countdown GetEnumerator() => this;
        public int Current => at;
        public bool MoveNext() => --at > 0;
    }

    /* Every way out of a try */
    private static int Ways(int how)
    {
        int result = 0;
        for (int i = 0; i < 4; i++)
        {
            try
            {
                result += 1;
                if (how == 1 && i == 1) return result;
                if (how == 2 && i == 1) break;
                if (how == 3 && i == 1) continue;
                if (how == 4 && i == 1) goto end;
                if (how == 5 && i == 1) Fail(5);
                result += 10;
            }
            finally
            {
                result += 100;
                Say("f" + i.ToString());
            }
            result += 1000;
        }
        result += 10000;
    end:
        Say("e" + result.ToString());
        return result;
    }

    /* Out of three levels, with the handlers of the levels around in between */
    private static int Levels(int how)
    {
        int n = 0;
        try
        {
            for (int i = 0; i < 3; i++)
            {
                try
                {
                    n++;
                    try
                    {
                        try
                        {
                            if (how == 1) return n * 100;
                            if (how == 2) break;
                            if (how == 3) goto inside;
                            if (how == 4 && i == 1) goto end;
                            if (how == 5) Fail(1);
                            if (how == 6) Fail(2);
                            if (how == 7) continue;
                            Say(".");
                        }
                        finally
                        {
                            Say("a");
                            if (how == 8) Fail(8);
                        }
                        Say(",");
                    }
                    catch (AppException e) when (e.Code != 2)
                    {
                        Say("c" + e.Code.ToString());
                        if (how == 5 && i == 1) return -1;
                        if (how == 5) continue;
                    }
                    finally
                    {
                        Say("b");
                        if (how == 9) Fail(9);
                    }
                inside:
                    Say("i");
                }
                finally
                {
                    Say("o");
                }
            }
            Say("n");
        end:
            Say("t");
        }
        catch (AppException e)
        {
            Say("C" + e.Code.ToString());
        }
        finally
        {
            Say("z ");
        }
        return n;
    }

    /* The last exception wins. */
    private static string Replaced(int how)
    {
        try
        {
            try
            {
                Fail(1);
            }
            finally
            {
                Say("1");
                if (how == 1) Fail(2);
                try { if (how == 2) Fail(3); }
                catch (AppException e) { Say("caught" + e.Code.ToString()); }
                finally { Say("2"); }
                for (int i = 0; i < 3; i++)
                    try { if (i == 1) continue; Say(i.ToString()); }
                    finally { Say("n"); }
            }
        }
        catch (AppException e)
        {
            return "app " + e.Code.ToString();
        }
        return "none";
    }

    private static int Deep(int n)
    {
        try
        {
            return n == 0 ? 5 / zero : Deep(n - 1) + 1;
        }
        finally
        {
            Say(n.ToString());
        }
    }

    private static string InCatch(int how)
    {
        string text = "";
        try
        {
            try
            {
                Fail(how);
                text += "a";
            }
            catch (AppException e)
            {
                text += "b" + e.Code.ToString();
                try
                {
                    if (how == 1) return text + "r";
                    if (how == 2) Fail(20);
                    if (how == 3) throw;
                }
                finally
                {
                    Say("i" + text);
                }
                text += "c";
            }
            finally
            {
                Say("o" + text);
            }
        }
        catch (Exception e)
        {
            text += "!" + e.Message;
        }
        return text;
    }

    /* The result is taken before the block runs. */
    private static int Order()
    {
        int x = 1;
        try { return x; }
        finally { x = 50; Say("x" + x.ToString()); }
    }

    private static long Structs(int fail)
    {
        Large l = new Large { A = 1, E = 2 };
        long sum = 0;
        try
        {
            l.B = 10;
            Change(ref l, fail);
            l.C = 100;
        }
        catch (AppException)
        {
            sum += 1000;
        }
        finally
        {
            sum += l.A + l.B + l.C + l.D + l.E;
        }
        return sum;
    }

    private static void Change(ref Large l, int fail)
    {
        l.D = 5;
        Fail(fail);
        l.A = 7;
    }

    private static string Using(int how)
    {
        try
        {
            using (var a = new Resource("a"))
            using (var b = new Resource("b", how == 3 ? 33 : 0))
            using (Resource none = null)
            {
                Say(a.Name + b.Name);
                if (how == 1) return "returned";
                if (how == 2) Fail(2);
            }
            using Handle h = new Handle { Id = 4 };
            using Large l = new Large { A = 20, E = 3 };
            using IDisposable boxed = new Handle { Id = 5 };
            if (how == 4) Fail(4);
            Say("|");
        }
        catch (AppException e)
        {
            return "app " + e.Code.ToString();
        }
        return "done";
    }

    private static int Each(IEnumerable all, int stop)
    {
        int sum = 0;
        foreach (object o in all)
        {
            if (o is int i && i == stop)
                break;
            if (o is byte b && b == stop)
                return -sum;
            sum += o is int n ? n : 1;
        }
        return sum;
    }

    private static int Loops()
    {
        int sum = 0;
        foreach (int i in new Numbers(5, true))
            foreach (int j in new Numbers(3, i % 2 == 0))
            {
                if (j > i) break;
                if (i == 3) continue;
                sum = sum * 3 + j;
            }
        foreach (int i in new Countdown(4))
            sum += i;
        return sum;
    }

    private static string Files()
    {
        using (var w = new StreamWriter("finally.txt"))
        {
            w.WriteLine("one");
            w.WriteLine("two");
        }
        string text = "";
        try
        {
            using (var r = new StreamReader("finally.txt"))
            {
                for (string line; (line = r.ReadLine()) != null;)
                {
                    text += line + ";";
                    if (line == "two") Fail(1);
                }
            }
        }
        catch (AppException) { text += "closed"; }
        File.Delete("finally.txt"); /* on Windows only if it is closed */
        return text + File.Exists("finally.txt").ToString();
    }

    private static long Often()
    {
        long sum = 0;
        for (int i = 0; i < 500; i++)
        {
            try
            {
                string text = "t" + i.ToString();
                try
                {
                    if (i % 3 == 0) continue;
                    if (i % 7 == 0) Fail(i);
                    sum += text.Length;
                }
                finally
                {
                    sum += (text + "x").Length;
                }
            }
            catch (AppException e)
            {
                sum += e.Code;
            }
        }
        return sum;
    }

    private static void Log(string name)
    {
        Show.Line(name + " log", log);
        log = "";
    }

    public static void Run()
    {
        for (int i = 0; i <= 5; i++)
        {
            try { Show.Line("ways", Ways(i)); }
            catch (AppException e) { Show.Line("ways", e.Message); }
            Log("ways");
        }
        for (int i = 0; i <= 9; i++)
        {
            Show.Line("levels", Levels(i));
            Log("levels");
        }
        for (int i = 0; i <= 2; i++)
        {
            Show.Line("replaced", Replaced(i));
            Log("replaced");
        }
        try { Deep(20); } catch (DivideByZeroException) { Log("deep"); }
        for (int i = 0; i <= 4; i++)
        {
            Show.Line("in catch", InCatch(i));
            Log("in catch");
        }
        Show.Line("order", Order());
        Show.Line("structs", Structs(0));
        Show.Line("structs", Structs(1));
        for (int i = 0; i <= 4; i++)
        {
            Show.Line("using", Using(i));
            Log("using");
        }
        Show.Line("each", Each(new Numbers(6, true), -1));
        Show.Line("each", Each(new Numbers(6, true), 4));
        Show.Line("each", Each(new Numbers(6, false), 3));
        Show.Line("each", Each(new Numbers(0, true), 3));
        try { Each(new Numbers(6, true, 2), -1); } catch (AppException e) { Show.Line("each", e.Code); }
        Log("each");
        Show.Line("loops", Loops());
        Log("loops");
        Show.Line("files", Files());
        Show.Line("often", Often());
    }
}
