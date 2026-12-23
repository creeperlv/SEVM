// Calls through addresses of functions, and words that are references only if their high bits say so.
//; out: ok
//; expect: exit 0
using System;
using sevmciltcore;

public class Item
{
    public int Number;
    [SevmTagged] public ulong Next;
    public Item(int number) { Number = number; }
}

/* A value of a dynamic language: a number, or a reference. */
public struct Value { [SevmTagged] public ulong Bits; }
public struct Wide { public int A; public Value First; public double B; public Value Second; public string Text; public long C; }

public static class Program
{
    private const ulong Reference = 0xFFFD000000000000;
    private static int failures;
    [SevmTagged] private static ulong kept;
    private static Wide wide;
    private static MemPtr[] table = new MemPtr[4];

    [SevmReinterpret] private static extern Item AsItem(MemPtr p);

    private static void Check(bool ok, string what)
    {
        if (ok)
            return;
        failures++;
        Console.WriteLine("failed: " + what);
    }

    private static ulong Tag(Item o) => Reference | (ulong)Memory.AddressOf(o) >> 32;
    private static Item Untag(ulong value) => AsItem((MemPtr)(value << 32));
    private static ulong New(int number) => Tag(new Item(number));

    private static void Churn(int count)
    {
        for (int i = 0; i < count; i++)
        {
            Item o = new Item(-1);
            string s = "garbage" + i.ToString();
            o.Number = s.Length - 100;
        }
        GC.Collect();
    }

    /* ---- Boxes ------------------------------------------------------------- */

    private struct Boxed { public string Text; [SevmTagged] public ulong Next; public long A, C; }
    private static object Swap(object a, string s, object b) => a.ToString() + s + b.ToString();
    private static object Same(object o) => o;

    /* Boxes for the arguments of a call through a pointer, and references inside of boxes */
    private static unsafe void TestBoxes()
    {
        delegate*<object, string, object, object> swap = &Swap;
        string text = "t" + failures.ToString();
        object result = swap(text, text, new int[3]);
        Check(result.ToString() == "t0t0System.Int32[]", "boxes for a call through a pointer");
        delegate*<object, object> same = &Same;
        object box = same(new Boxed { Text = "in" + text, Next = New(41), A = 6, C = 7 });
        object array = same(new object[] { "a" + text, 5, new[] { "b" + text } });
        Churn(20);
        Boxed value = (Boxed)box;
        Check(value.Text == "int0" && Untag(value.Next).Number == 41 && value.A + value.C == 13, "references in a box");
        object[] items = (object[])array;
        Check((string)items[0] == "at0" && (int)items[1] == 5 && ((string[])items[2])[0] == "bt0", "boxes in an array");
    }

    /* ---- Functions --------------------------------------------------------- */

    private static long Sixteen(long a, int b, short c, byte d, double e, float f, ulong g, bool h, long i, long j, long k, long l, long m, long n, string o, long p)
    {
        Churn(2);
        return a + b * 2 + c * 3 + d * 4 + (long)(e * 5) + (long)(f * 6) + (long)g * 7 + (h ? 8 : 0) + i * 9 + j * 10 + k * 11 + l * 12 + m * 13 + n * 14 + o.Length * 15 + p * 16;
    }
    private static long Eighteen(long a, long b, long c, long d, long e, long f, long g, long h, long i, long j, long k, long l, long m, long n, long o, long p, ulong q, ulong r)
    {
        Churn(2);
        return a + b + c + d + e + f + g + h + i + j + k + l + m + n + o + p * 1000 + Untag(q).Number * 10000 + Untag(r).Number * 100000;
    }
    private static int Add(int a, int b) => a + b;
    private static int Multiply(int a, int b) => a * b;
    private static byte Narrow(int a) => (byte)a;
    private static void Nothing(int a) => failures += a;
    private static Wide Make(int a, ulong first, string text)
    {
        Wide w = default(Wide);
        w.A = a;
        w.First.Bits = first;
        w.Second.Bits = New(a + 1);
        w.Text = text;
        Churn(2);
        return w;
    }
    private static long WideSum(Wide w) => w.A + Untag(w.First.Bits).Number + Untag(w.Second.Bits).Number + w.Text.Length;

    private static unsafe void Pointers()
    {
        delegate*<long, int, short, byte, double, float, ulong, bool, long, long, long, long, long, long, string, long, long> sixteen = &Sixteen;
        table[0] = (MemPtr)(ulong)sixteen;
        table[1] = (MemPtr)(ulong)(delegate*<int, int, int>)&Add;
        table[2] = (MemPtr)(ulong)(delegate*<int, int, int>)&Multiply;
        table[3] = (MemPtr)(ulong)(delegate*<long, long, long, long, long, long, long, long, long, long, long, long, long, long, long, long, ulong, ulong, long>)&Eighteen;
        Churn(3);

        sixteen = (delegate*<long, int, short, byte, double, float, ulong, bool, long, long, long, long, long, long, string, long, long>)(ulong)table[0];
        long expected = Sixteen(1, -2, 3, 4, 5.5, 6.5f, 7, true, 9, 10, 11, 12, 13, 14, "fifteen", 16);
        Check(sixteen(1, -2, 3, 4, 5.5, 6.5f, 7, true, 9, 10, 11, 12, 13, 14, "fif" + "teen".ToString(), 16) == expected, "16 arguments");
        Check(((delegate*<long, long, long, long, long, long, long, long, long, long, long, long, long, long, long, long, ulong, ulong, long>)(ulong)table[3])
            (1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, New(17), New(18)) == 120 + 16000 + 170000 + 1800000, "18 arguments");

        int result = 1;
        for (int i = 0; i < 6; i++)
            result = ((delegate*<int, int, int>)(ulong)table[1 + i % 2])(result, i + 1);
        Check(result == ((((1 + 1) * 2 + 3) * 4 + 5) * 6), "table");
        delegate*<int, byte> narrow = &Narrow;
        Check(narrow(0x1234) == 0x34, "narrow");
        delegate*<int, void> nothing = &Nothing;
        nothing(0);
        delegate*<int, ulong, string, Wide> make = &Make;
        delegate*<Wide, long> sum = &WideSum;
        Check(sum(make(1, New(20), "four")) == 1 + 20 + 2 + 4, "structs");
        delegate*<int, int, int> none = null;
        Check(none == null && narrow != null, "null");
    }

    /* ---- Tagged words ------------------------------------------------------ */

    private static void Swap(ref ulong a, ref ulong b)
    {
        ulong t = a;
        a = b;
        b = t;
        Churn(1);
    }

    private static void Fill(out Value v, int number)
    {
        v.Bits = New(number);
        Churn(1);
    }

    private static void Tagged()
    {
        kept = New(1);
        for (int i = 2; i <= 20; i++)
        {
            ulong o = New(i);
            Untag(o).Next = kept;
            kept = o;
        }
        Churn(5);
        int sum = 0;
        for (ulong v = kept; v != 0; v = Untag(v).Next)
            sum += Untag(v).Number;
        Check(sum == 210, "fields and statics");

        Value[] array = new Value[50];
        for (int i = 0; i < array.Length; i++)
            array[i].Bits = i % 3 == 0 ? MathOps.BitsOf(i * 0.5) : New(i);
        Churn(5);
        double total = 0;
        for (int i = 0; i < array.Length; i++)
            total += array[i].Bits < Reference ? MathOps.DoubleOf(array[i].Bits) : Untag(array[i].Bits).Number;
        double wanted = 0;
        for (int i = 0; i < array.Length; i++)
            wanted += i % 3 == 0 ? i * 0.5 : i;
        Check(total == wanted, "array");

        Value a, b;
        Fill(out a, 7);
        Fill(out b, 8);
        Swap(ref a.Bits, ref b.Bits);
        Churn(3);
        Check(Untag(a.Bits).Number == 8 && Untag(b.Bits).Number == 7, "locals in memory");

        wide = Make(5, New(6), "text");
        Wide copy = wide;
        Churn(3);
        wide = default(Wide);
        Churn(3);
        Check(WideSum(copy) == 5 + 6 + 6 + 4, "struct");
        Wide[] many = new Wide[3];
        many[1] = Make(1, New(2), "x");
        many[2] = many[1];
        many[1] = default(Wide);
        Churn(3);
        Check(WideSum(many[2]) == 1 + 2 + 2 + 1, "array of structs");
    }

    private static void Released()
    {
        long before = GC.GetTotalMemory(true);
        kept = 0;
        wide = default(Wide);
        Check(GC.GetTotalMemory(true) < before, "released");
    }

    public static int Main()
    {
        Pointers();
        Tagged();
        Released();
        TestBoxes();
        Console.WriteLine(failures == 0 ? "ok" : "failed");
        return failures;
    }
}
