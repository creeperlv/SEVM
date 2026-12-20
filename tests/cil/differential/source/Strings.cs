using System;

public static class Strings
{
    private const string Constant = "const" + "ant";

    public static void Run()
    {
        string s = "Hello, World";
        Show.Line("length", s.Length);
        Show.Line("char", s[7] == 'W');
        Show.Line("concat2", s + "!");
        Show.Line("concat3", s + null + "!");
        Show.Line("concat4", "a" + s + "b" + Constant);
        Show.Line("concat5", "a" + s + "b" + Constant + 'c'.ToString() + 5.ToString());
        Show.Line("append", s + 'c' + 1 + -2L + true);
        Show.Line("eq", s == "Hello, " + "World");
        Show.Line("eq2", s == "Hello, ".ToString() + string.Concat("Wor", "ld"));
        Show.Line("ne", s != "hello, world");
        Show.Line("equals", s.Equals("Hello, World"));
        Show.Line("static", string.Equals(null, s));
        Show.Line("hash", s.GetHashCode() == string.Concat("Hello,", " World").GetHashCode());
        Show.Line("tostring", s.ToString());
        Show.Line("null", string.Equals(null, null));
        Show.Line("substring", s.Substring(7) + s.Substring(0, 5) + s.Substring(3, 0) + s.Substring(12));
        Show.Line("index", s.IndexOf('o') * 100 + s.IndexOf('o', 5) * 10 + s.IndexOf('x'));
        Show.Line("indexof", s.IndexOf("World"));
        Show.Line("contains", s.Contains("lo, W"));
        Show.Line("starts", s.StartsWith("Hell") && !s.StartsWith("World"));
        Show.Line("ends", s.EndsWith("World") && !s.EndsWith("Hello") && s.EndsWith(""));
        Show.Line("empty", string.IsNullOrEmpty("") && string.IsNullOrEmpty(null) && !string.IsNullOrEmpty(s));
        Show.Line("empty2", string.Empty.Length + "".Length);
        Show.Line("trim", "[" + "  a b\t\n".Trim() + "]");
        Show.Line("join", string.Join(", ", "a", "b", null, "c"));
        Show.Line("joinarray", string.Join("", new string[0]) + string.Join("-", new[] { "x", "y" }));
        Show.Line("repeat", new string('=', 10));
        Show.Line("chars", new string(new[] { 'a', 'b', 'c' }));
        Show.Line("compare", Sign(string.CompareOrdinal("abc", "abd")) * 100 + Sign(string.CompareOrdinal("b", "abc")) * 10 + string.CompareOrdinal("x", "x"));
        string reversed = "";
        foreach (char c in s)
            reversed = c + reversed;
        Show.Line("reverse", reversed);
        int upper = 0, letters = 0, space = 0;
        for (int i = 0; i < s.Length; i++)
        {
            if (char.IsUpper(s[i])) upper++;
            if (char.IsLetter(s[i])) letters++;
            if (char.IsWhiteSpace(s[i])) space++;
        }
        Show.Line("classes", upper * 100 + letters * 10 + space);
        Show.Line("case", char.ToUpperInvariant('q').ToString() + char.ToLowerInvariant('Q') + char.ToUpperInvariant('1'));
        Show.Line("digit", char.IsDigit('7') && !char.IsDigit('a') && char.IsLetterOrDigit('a'));

        Console.Write("write ");
        Console.Write('c');
        Console.Write(1);
        Console.Write(2u);
        Console.Write(-3L);
        Console.Write(4ul);
        Console.Write(true);
        Console.WriteLine();
        Console.WriteLine('c');
        Console.WriteLine('\u20AC');
        Console.WriteLine(int.MinValue);
        Console.WriteLine(uint.MaxValue);
        Console.WriteLine(long.MinValue);
        Console.WriteLine(ulong.MaxValue);
        Console.WriteLine(false);
        Console.WriteLine("äöü €");
        Console.WriteLine((string)null);
        Console.Out.WriteLine("out");
        Console.Error.WriteLine("error");
    }

    private static int Sign(int v) => v < 0 ? -1 : v > 0 ? 1 : 0;
}
