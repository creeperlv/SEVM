using sevmciltcore;

public static class Library
{
    private static readonly string prefix = string.Concat("from ", "C#: ");
    [SevmExport("describe")] public static string Describe(int v) => prefix + v.ToString();
    [SevmExport("join")] public static string Join(string a, string b) => prefix + a + b;
    [SevmExport("square", Direct = true)] public static int Square(int v) => v * v;
    [SevmExport("twice")] public static int Twice(int v) => v * prefix.Length / 5; /* 9 characters */
}
