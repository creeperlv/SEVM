// Calls functions of the C library. Run it with: sevm-urt --allow-ffi native.sevm
//; options: --allow-ffi
//; out: strlen: 11
//; out: abs: 5
//; out: pow: 1024
//; expect: exit 0
using System;
using System.Runtime.InteropServices;
using sevmciltcore;
using Sevm.Net.Standard.Posix;

public static class Windows
{
    private const string C = "msvcrt";
    [DllImport(C)] public static extern ulong strlen(string s);
    [DllImport(C)] public static extern int abs(int v);
    [DllImport(C)] public static extern double pow(double x, double y);
}

public static class Linux
{
    private const string C = "libc.so.6", M = "libm.so.6";
    [DllImport(C)] public static extern ulong strlen(string s);
    [DllImport(C)] public static extern int abs(int v);
    [DllImport(M)] public static extern double pow(double x, double y);
}

public static class Program
{
    public static void Main()
    {
        // A library is loaded at the first call, so the other one need not exist.
        bool windows = Info.Os() == OsId.WINDOWS;
        Console.WriteLine("strlen: " + (windows ? Windows.strlen("hello there") : Linux.strlen("hello there")).ToString());
        Console.WriteLine("abs: " + (windows ? Windows.abs(-5) : Linux.abs(-5)).ToString());
        Console.WriteLine("pow: " + ((int)(windows ? Windows.pow(2, 10) : Linux.pow(2, 10))).ToString());
    }
}
