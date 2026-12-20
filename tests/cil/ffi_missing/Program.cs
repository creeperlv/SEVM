using sevmciltcore;

public static class Program
{
    [SevmDllImport("no-such-library")] private static extern void nothing();
    [SevmDllImport("urt_testlib")] private static extern void no_such_function();
    public static void Main(string[] args)
    {
        if (args[0] == "library")
            nothing();
        no_such_function();
    }
}
