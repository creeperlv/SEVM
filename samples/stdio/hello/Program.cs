//; out: Hello, World!
//; expect: exit 0
using libc;

public static class Program
{
    public static int Main() => stdio.puts("Hello, World!") == stdio.EOF ? 1 : 0;
}
