using System;

/* Runs on .NET and on SEVM. Both must print the same. */
public static class Program
{
    public static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "network")
        {
            /* A test of its own, also for hosts that have no threads or files */
            NetworkTests.Addresses.Run();
            NetworkTests.Connections.Run();
            NetworkTests.Web.Run();
            Console.Error.WriteLine("error");
            return 7;
        }
        if (args.Length > 0 && args[0] == "secure")
        {
            NetworkTests.Secure.Run(args[1], args[2]);
            Console.Error.WriteLine("error");
            return 7;
        }
        Numbers.Run();
        Flow.Run();
        Objects.Run();
        Arrays.Run();
        Structs.Run();
        Calls.Run();
        Strings.Run();
        Io.Run();
        TypeTests.ObjectTypes.Run();
        Exceptions.Run();
        Finally.Run();
        Failures.Run();
        GenericTests.Generic.Run();
        DelegateTests.Delegates.Run();
        CollectionTests.Collections.Run();
        LinqTests.Queries.Run();
        FormatTests.Formats.Run();
        TaskTests.Tasks.Run();
        TextTests.Texts.Run();
        Library.Run(args);
        return 42;
    }
}

public static class Show
{
    private static bool IsNaN(double v) => double.IsNaN(v);
    public static void Line(string name, int v) => Console.WriteLine(name + "=" + v.ToString());
    public static void Line(string name, uint v) => Console.WriteLine(name + "=" + v.ToString());
    public static void Line(string name, long v) => Console.WriteLine(name + "=" + v.ToString());
    public static void Line(string name, ulong v) => Console.WriteLine(name + "=" + v.ToString());
    public static void Line(string name, bool v) => Console.WriteLine(name + "=" + v.ToString());
    public static void Line(string name, string v) => Console.WriteLine(name + "=" + (v ?? "<null>"));
    public static void Line(string name, double v) =>
        Console.WriteLine(name + "=" + (IsNaN(v) ? "NaN" : BitConverter.DoubleToInt64Bits(v).ToString()));
    public static void Line(string name, float v) =>
        Console.WriteLine(name + "=" + (IsNaN(v) ? "NaN" : BitConverter.SingleToInt32Bits(v).ToString()));
}
