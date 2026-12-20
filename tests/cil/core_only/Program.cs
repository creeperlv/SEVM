using sevmciltcore;

public static class Program
{
    [SevmDllImport("library")] private static extern int native();
    public static int Main(string[] args) => native();
}
