using sevmciltcore;

public static class Library
{
    private static readonly string prefix = string.Concat("from ", "C#: ");
    [SevmExport("describe")] public static string Describe(int v) => prefix + v.ToString();
    [SevmExport("twice")] public static int Twice(int v) => v * prefix.Length / 5; /* 9 characters */
}
