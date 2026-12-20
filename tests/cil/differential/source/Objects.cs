using System;

public abstract class Shape
{
    public static int Count;
    protected string name;
    public byte Tag;
    public double Scale = 2;

    protected Shape(string name)
    {
        this.name = name;
        Count++;
        Describe(); /* calls the override before its constructor has finished */
    }

    public abstract int Area();
    public virtual string Describe() => "shape " + name;
    public virtual int Corners => 0;
    public string Name => name;
    public override string ToString() => "[" + name + "]";
}

public class Rectangle : Shape
{
    protected int width, height;
    public Rectangle(int w, int h) : this("rectangle", w, h) { }
    protected Rectangle(string name, int w, int h) : base(name) { width = w; height = h; }
    public override int Area() => width * height;
    public override string Describe() => "rectangle of " + width.ToString() + ", " + base.Describe();
    public override int Corners => 4;
    public virtual void Grow() => width++;
}

public sealed class Square : Rectangle, IDisposable
{
    public Square(int size) : base("square", size, size) { }
    public override string Describe() => "square, " + base.Describe();
    public override void Grow() { base.Grow(); height++; }
    public new string Name => "hidden " + base.Name;
    public void Dispose() => height = 0;
}

public class Circle : Shape
{
    public Circle() : base("circle") { }
    public override int Area() => 3;
}

public class Plain
{
    public Plain Next;
    public int Value;
    public long Wide;
    public override bool Equals(object other) => false;
    public override int GetHashCode() => Value;
}

public class Covariant
{
    public virtual Plain Make() => new Plain { Value = 1 };
}

public static class Order
{
    public static int Steps = 100;
    public static readonly int First = Second.Value + 1;
}

public static class Second
{
    public static readonly int Value;
    static Second() { Value = Third.Value * 2; }
}

public static class Third
{
    public static int Value = Compute();
    private static int Compute() => 21;
}

public class Node
{
    public int Key;
    public Node Left, Right;

    public Node(int key) { Key = key; }

    public void Insert(int key)
    {
        ref Node next = ref key < Key ? ref Left : ref Right;
        if (next == null)
            next = new Node(key);
        else
            next.Insert(key);
    }

    public int Sum() => Key + (Left == null ? 0 : Left.Sum()) + (Right == null ? 0 : Right.Sum());
    public int Depth() => 1 + Math.Max(Left == null ? 0 : Left.Depth(), Right == null ? 0 : Right.Depth());
}

public static class Objects
{
    public static void Run()
    {
        Shape[] shapes = { new Rectangle(3, 4), new Square(5), new Circle() };
        foreach (Shape s in shapes)
        {
            Show.Line("describe", s.Describe());
            Show.Line("area", s.Area());
            Show.Line("corners", s.Corners);
            Show.Line("name", s.Name);
            Show.Line("string", s.ToString());
            Show.Line("scale", s.Scale);
        }
        var square = new Square(7);
        Rectangle asRectangle = square;
        asRectangle.Grow();
        Show.Line("grow", square.Area());
        Show.Line("new", square.Name + "/" + asRectangle.Name);
        square.Dispose();
        Show.Line("dispose", asRectangle.Area());
        Show.Line("count", Shape.Count);
        square.Tag += 255;
        square.Tag += 2;
        Show.Line("tag", square.Tag);
        Console.WriteLine(square);

        var a = new Plain { Value = 5, Wide = -1 };
        var b = new Plain { Value = 5 };
        a.Next = b;
        b.Next = a;
        a.Next.Next.Value++;
        Show.Line("plain", a.Value * 10 + a.Next.Value);
        Show.Line("same", a == b.Next);
        Show.Line("different", a == b);
        Show.Line("reference", ReferenceEquals(a, a.Next.Next));
        Show.Line("equals", a.Equals(a));
        Show.Line("equals2", Equals(a, b));
        Show.Line("equals3", Equals(a, a));
        Show.Line("hash", a.GetHashCode());
        Show.Line("typename", a.ToString());
        Show.Line("basename", new Covariant().ToString());
        Show.Line("make", new Covariant().Make().Value);
        Show.Line("notnull", a.Next != null);

        Show.Line("order", Order.First);
        Order.Steps += 5;
        Show.Line("steps", Order.Steps);

        var root = new Node(50);
        int key = 17;
        for (int i = 0; i < 60; i++)
        {
            key = (key * 37 + 11) % 101;
            root.Insert(key);
        }
        Show.Line("tree", root.Sum());
        Show.Line("depth", root.Depth());
    }
}
