using System;
using sevmciltcore;

public class LibraryException : Exception
{
    public LibraryException(string message) : base(message) { }
}

public static class Library
{
    private static readonly string prefix = string.Concat("from ", "C#: ");
    [SevmExport("describe")] public static string Describe(int v) => prefix + v.ToString();
    [SevmExport("join")] public static string Join(string a, string b) => prefix + a + b;
    [SevmExport("square", Direct = true)] public static int Square(int v) => v * v;
    [SevmExport("twice")] public static int Twice(int v) => v * prefix.Length / 5; /* 9 characters */
    [SevmExport("fail")] public static int Fail(int v) => v == 0 ? 0 : throw new LibraryException("library " + v.ToString());

    /// <summary>Calls code of another module, and catches what this one has thrown.</summary>
    [SevmExport("attempt")]
    public static unsafe string Attempt(ulong function, int v)
    {
        try { return "returned " + ((delegate*<int, int>)function)(v).ToString(); }
        catch (LibraryException e) { return "caught " + e.Message; }
        catch (InvalidOperationException) { return "wrong type"; }
        catch (Exception e) { return "foreign: " + e.Message; }
    }
}
