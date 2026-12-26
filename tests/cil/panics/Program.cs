using System;
using System.IO;
using sevmciltcore;
using Sevm.Net.Standard.Posix;

public abstract class Animal { public int Legs; public virtual int Run() => Legs; public int Walk() => 1; }
public class Dog : Animal { }
public class Cat : Animal, ICat { public string Meow() => "meow"; }
public interface ICat { string Meow(); }

public class OwnException : Exception
{
    private readonly int code;
    public OwnException(int code) { this.code = code; }
    public override string Message => "own " + code.ToString();
}

/* Each argument ends the program in another way, or its exception is caught if `caught` stands before it. */
public static class Program
{
    public static int zero;
    public static Animal none;

    public static int Main(string[] args)
    {
        if (args[0] != "caught")
            return Run(args[0]);
        try
        {
            return Run(args[1]);
        }
        catch (Exception e)
        {
            Console.WriteLine("caught " + e.ToString());
            return 0;
        }
    }

    private static int Run(string what)
    {
        int[] a = new int[3];
        string s = "abc";
        switch (what)
        {
            case "ok": return a.Length + s.Length;
            case "index": return a[3 + zero];
            case "negative": return a[zero - 1];
            case "store": a[zero - 1] = 5; break;
            case "long": return a[(long)zero + 4294967296];
            case "char": return s[3 + zero];
            case "address": { ref int r = ref a[zero + 3]; return r; }
            case "nullfield": return none.Legs;
            case "nullcall": return none.Walk();
            case "nullvirtual": return none.Run();
            case "nullstring": { string n = null; return n.Length; }
            case "nullarray": { int[] n = null; return n.Length; }
            case "cast": return ((Dog)Any(new Cat())).Legs;
            case "castinterface": return ((ICat)Any(new Dog())).Meow().Length;
            case "caststring": return ((string)Any(new[] { 1 })).Length;
            case "castarray": return ((int[])Any("text")).Length;
            case "unbox": return (int)(long)Any(5);
            case "unboxnull": return (int)Any(null);
            case "nullinterface": return ((ICat)Any(null)).Meow().Length;
            case "compare": return ((IComparable)5).CompareTo("5");
            case "float": return Any(1.5).ToString().Length;
            case "divide": return 5 / zero;
            case "parse": return int.Parse("5x");
            case "overflow": return int.Parse("2147483648");
            case "parsenull": return int.Parse(null);
            case "substring": return s.Substring(2, 5).Length;
            case "missing": return File.ReadAllText("does-not-exist").Length;
            case "size": return new int[zero - 1].Length;
            case "memory": return new long[int.MaxValue].Length;
            case "abs": return Math.Abs(int.MinValue + zero);
            case "thrown": throw new OwnException(1);
            case "notcaught": try { throw new OwnException(2); } catch (FormatException) { return 0; }
            case "again": try { throw new OwnException(3); } catch (OwnException) { throw; }
            case "finally": try { throw new OwnException(5); } finally { Console.WriteLine("the block runs"); }
            case "replaced": try { return none.Legs; } catch (NullReferenceException e) { throw new InvalidOperationException("outer", e); }
            case "thread": return (int)Threads.Join((int)Threads.Create(Memory.FunctionAddress("worker"), 4, 0), Memory.Alloc(8));
            case "failfast": Environment.FailFast("own message"); break;
            case "exit": Environment.Exit(5); break;
            case "recursion": return Recurse(1);
        }
        return 0;
    }

    [SevmExport("worker")] public static long Worker(ulong argument) => throw new OwnException((int)argument);

    private static object Any(object o) => zero == 0 ? o : null;
    private static int Recurse(int n) => Recurse(n + 1) + 1;
}
