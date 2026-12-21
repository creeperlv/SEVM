// The garbage collector: what is in use stays, everything else goes.
//; out: ok
//; expect: exit 0
using System;
using sevmciltcore;

public class Node
{
    public Node Left, Right;
    public string Name;
    public int Value;

    public Node(Node left, Node right, string name, int value)
    {
        Program.Churn(3); /* the arguments are only in the caller's code */
        Left = left;
        Right = right;
        Name = name;
        Value = value;
    }

    public virtual int Extra() => 0;
    public virtual Node Clone() => new Node(Left, Right, Name + "", Value);
}

public class Special : Node
{
    public long[] Data = new long[5];
    public Pair Pair;
    public Special(Node left, int value) : base(left, null, "special" + value.ToString(), value) { Pair.B = new int[] { value }; }
    public override int Extra() => Pair.B[0] + Data.Length;
    public override Node Clone() => new Special(Left, Value + 1);
}

public class Wide
{
    public string All;
    public Wide(string a, string b, string c, string d, string e, string f, string g, string h, string i, string j,
        string k, string l, string m, string n, string o, string p, string q) =>
        All = a + b + c + d + e + f + g + h + i + j + k + l + m + n + o + p + q;
}

public struct Pair { public string A; public int[] B; }
public struct Big { public int X; public Pair First; public double D; public Pair Second; public Node Node; }

public static class Program
{
    private static int failures;
    private static Node first;
    private static Big big;
    private static readonly string[] names = { "a" + 1.ToString(), "b" };
    private static long before, last;
    private static Pair pair;

    private static void Check(bool ok, string what)
    {
        if (ok)
            return;
        failures++;
        Console.WriteLine("failed: " + what);
    }

    /* Garbage of the same sizes as the objects, so that released memory is used again. */
    public static void Churn(int count)
    {
        for (int i = 0; i < count; i++)
        {
            string s = "garbage" + i.ToString();
            int[] a = new int[4];
            a[0] = s.Length;
        }
        GC.Collect();
    }

    private static Node Tree(int depth, int value) =>
        depth == 0 ? null : new Node(Tree(depth - 1, value * 2), Tree(depth - 1, value * 2 + 1), value.ToString(), value);

    private static long Sum(Node n) => n == null ? 0 : n.Value + int.Parse(n.Name) + Sum(n.Left) + Sum(n.Right);

    private static void Statics()
    {
        first = Tree(6, 1);
        big.Second.A = "x" + 5.ToString();
        big.First.B = new int[] { 1, 2, 3 };
        big.Node = new Special(null, 9);
        pair.A = "y" + 6.ToString();
        Churn(100);
        Check(Sum(first) == 2 * 2016, "tree");
        Check(big.Second.A == "x5" && big.First.B[2] == 3 && big.Node.Name == "special9" && pair.A == "y6", "static structs");
        Check(names[0] == "a1", "static array");
        first.Left.Left = first; /* a cycle */
        first = first.Left;
        Churn(10);
        Check(first.Left.Name == "1" && first.Left.Left == first, "cycle");
        first = null;
    }

    private static Big MakeBig(int x)
    {
        Big b = default;
        b.X = x;
        b.First.A = "first" + x.ToString();
        b.Second.B = new int[] { x, x + 1 };
        Churn(2);
        b.Node = new Special(new Node(null, null, "n" + x.ToString(), x), x);
        return b;
    }

    private static int Use(Big b, Pair p, string s)
    {
        Churn(2);
        b.First.A += s;
        return b.First.A.Length + b.Second.B[1] + b.Node.Left.Value + p.B.Length;
    }

    private static void Structs()
    {
        Big b = MakeBig(7);
        Pair p;
        p.A = "p" + 1.ToString();
        p.B = new int[3];
        Pair[] pairs = new Pair[10];
        for (int i = 0; i < pairs.Length; i++)
        {
            pairs[i].A = i.ToString();
            pairs[i].B = new int[] { i };
        }
        Churn(5);
        Check(Use(b, p, "+" + 1.ToString()) == 8 + 8 + 7 + 3, "struct arguments");
        Check(Use(MakeBig(3), pairs[4], "") == 6 + 4 + 3 + 1, "struct results");
        int sum = 0;
        foreach (Pair q in pairs)
            sum += int.Parse(q.A) + q.B[0];
        Check(sum == 90 && b.First.A == "first7" && p.A == "p1", "struct array");
        Big[] bigs = new Big[3];
        for (int i = 0; i < 3; i++)
            bigs[i] = MakeBig(i);
        Churn(5);
        Check(bigs[2].Second.B[1] == 3 && bigs[1].Node.Left.Name == "n1", "large struct array");
    }

    private static void SetLater(ref int element, ref string text, out Pair result)
    {
        Churn(10);
        element = 42;
        text = "new" + element.ToString();
        result.A = text + "!";
        Churn(10);
        result.B = new int[] { element };
        Churn(10);
    }

    /* Nothing but an address inside of the object is left. */
    private static ref int Inside() => ref new int[] { 5, 6, 7 }[1];

    private static void Addresses()
    {
        ref int inside = ref Inside();
        string text = "old" + 1.ToString();
        Churn(10);
        Check(inside == 6, "address inside of an array");
        SetLater(ref inside, ref text, out Pair p);
        Check(inside == 42 && text == "new42" && p.A == "new42!" && p.B[0] == 42, "ref and out");
        MemPtr raw = Memory.DataOf("data" + 1.ToString());
        MemPtr own = Memory.Alloc(16);
        Churn(10);
        Check(Memory.LoadByte(raw + 4) == '1', "MemPtr");
        Memory.Store(own, 5L);
        Churn(10);
        Check(Memory.LoadInt64(own) == 5, "own memory");
        Memory.Free(own);
        MemPtr more = Memory.AddressOf(new int[2]);
        more = Memory.Realloc(more, 100);
        Churn(10);
        Check(Memory.LoadInt32(more) == 2 && Memory.LoadInt64(more + 92) == 0, "Realloc");
    }

    private static string Many(string a, string b, string c, string d, string e, string f, string g, string h, string i, string j,
        string k, string l, string m, string n, string o, string p, string q, int[] r)
    {
        Churn(10);
        string all = a + b + c + d + e + f + g + h + i + j + k + l + m + n + o + p + q;
        return all + r.Length.ToString();
    }

    private static string S(int i) => i.ToString();

    private static void Calls()
    {
        Check(Many(S(1), S(2), S(3), S(4), S(5), S(6), S(7), S(8), S(9), S(10), S(11), S(12), S(13), S(14), S(15), S(16), S(17), new int[9])
            == "12345678910111213141516179", "many arguments");
        Check(new Wide(S(1), S(2), S(3), S(4), S(5), S(6), S(7), S(8), S(9), S(10), S(11), S(12), S(13), S(14), S(15), S(16), S(17)).All
            == "1234567891011121314151617", "many arguments of a constructor");
        Node n = new Special(new Node(null, null, S(5), 5), 1);
        for (int i = 0; i < 50; i++)
            n = n.Clone();
        Check(n.Value == 51 && n.Left.Name == "5" && n.Extra() == 56, "virtual calls");
        string s = n.Value > 5 ? S(1) + S(2) : S(3);
        Churn(3);
        Check((s == null ? "" : s) + S(4) == "124", "conditions");
        string x = S(1), y = S(2);
        for (int i = 0; i < 10; i++)
        {
            string t = x;
            x = y;
            y = t + i.ToString();
        }
        Check(x == "102468" && y == "213579", "loop");
    }

    private static int Deep(int depth, string s)
    {
        string mine = s + (depth % 10).ToString();
        int result = depth == 0 ? 0 : Deep(depth - 1, mine);
        return result + (mine.Length == s.Length + 1 ? 1 : 0);
    }

    /* Methods of their own, because the registers of a method can keep objects until it returns. */
    private static long Garbage()
    {
        long total = 0;
        for (int i = 0; i < 2000; i++)
        {
            byte[] block = new byte[50000]; /* 100 MB */
            total += block.Length;
        }
        return total;
    }

    private static void OneArray()
    {
        int[] kept = new int[1000];
        Check(GC.GetTotalMemory(true) == before + 4004, "one array");
        Memory.Free(kept);
    }

    private static void Amounts()
    {
        GC.Collect();
        before = GC.GetTotalMemory(true);
        int collections = GC.CollectionCount(0);
        long total = Garbage();
        last = GC.GetTotalMemory(true);
        Check(total == 100000000 && last == before, "everything is released");
        Check(GC.CollectionCount(0) > collections, "collections");
        OneArray();
        Check(GC.GetTotalMemory(false) == before, "Free");
        Node list = null;
        for (int i = 0; i < 200; i++)
            list = new Special(list, i);
        Check(list.Left.Left.Value == 197, "list");
    }

    public static int Main()
    {
        Statics();
        Structs();
        Addresses();
        Calls();
        Check(Deep(200, "") == 201, "recursion");
        Amounts();
        Console.WriteLine(failures == 0 ? "ok" : "not ok");
        return failures;
    }
}
