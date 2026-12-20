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

public static class MacOS
{
    private const string C = "libSystem.dylib";
    [DllImport(C)] public static extern ulong strlen(string s);
    [DllImport(C)] public static extern int abs(int v);
    [DllImport(C)] public static extern double pow(double x, double y);
}

public static class Program
{
    public static void Main()
    {
        // A library is loaded at the first call, so the others need not exist.
        ulong length;
        int positive;
        double power;
        switch (Info.Os())
        {
            case OsId.WINDOWS:
                length = Windows.strlen("hello there");
                positive = Windows.abs(-5);
                power = Windows.pow(2, 10);
                break;
            case OsId.MACOS:
                length = MacOS.strlen("hello there");
                positive = MacOS.abs(-5);
                power = MacOS.pow(2, 10);
                break;
            default:
                length = Linux.strlen("hello there");
                positive = Linux.abs(-5);
                power = Linux.pow(2, 10);
                break;
        }
        Console.WriteLine("strlen: " + length.ToString());
        Console.WriteLine("abs: " + positive.ToString());
        Console.WriteLine("pow: " + ((int)power).ToString());
    }
}
