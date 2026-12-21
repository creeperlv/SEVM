// Every "//! code" comment expects this error on this line. No other errors may appear.
#pragma warning disable CS0626, CS0465, CS0649, CS0219, CS0414, CS0168
using System;
using System.Runtime.InteropServices;
using System.Threading;
using sevmciltcore;

public interface IThing { int Do(); }
public class Thing : IThing, IDisposable { public int Do() => 1; public void Dispose() { } }
public class Other : Thing { }
public class Box<T> { public T Value; }
public class WithFinalizer { protected virtual void Finalize() { } }
public struct Plain { public int A; }
public struct Four { public int A, B, C, D; }
[StructLayout(LayoutKind.Explicit)] public struct Union { [FieldOffset(0)] public int A; [FieldOffset(0)] public float B; }
public delegate int Function(int v);

public static class Rejected
{
    private static int x;
    private static volatile int shared;
    [SevmTagged] private static double badlyTagged;
    [SevmReinterpret] private static extern ulong Reinterpret(int v);
    private static object something;
    [SevmReadOnly] private static readonly int computed = Once(); //! SCIL015
    private static int Once() => x + 1;

    [SevmExport] public static void TryCatch() { try { x++; } catch (Exception) { x--; } } //! SCIL002
    [SevmExport] public static void TryFinally() { try { x++; } finally { x--; } } //! SCIL002
    [SevmExport] public static void Throw() { throw new Exception(); } //! SCIL002

    [SevmExport]
    public static void Using()
    {
        using (var t = new Thing())
        { //! SCIL003
            x += t.Do();
        }
    }

    [SevmExport]
    public static void Lock()
    {
        lock (something) //! SCIL003
        {
            x++;
        }
    }

    private static T Identity<T>(T v) => v;
    [SevmExport] public static void GenericMethod() { x = Identity(5); } //! SCIL004
    [SevmExport] public static int GenericType(Box<int> b) => 1; //! SCIL004

    [SevmExport]
    public static int Lambda()
    {
        int n = x;
        Use(v => v + n); //! SCIL005
        return 0;
    }

    private static int Use(Function f) => 0; //! SCIL005

    [SevmExport] public static void Boxing() { something = x; } //! SCIL006
    [SevmExport] public static string NoOverride(Plain p) => p.ToString(); //! SCIL006

    [SevmExport] public static bool Is(Thing t) => t is Other; //! SCIL007
    [SevmExport] public static Other Cast(Thing t) => (Other)t; //! SCIL007

    [SevmExport] public static int Checked(int a) => checked(a + 1); //! SCIL008
    [SevmExport] public static byte CheckedCast(int a) => checked((byte)a); //! SCIL008

    [SevmExport] public static void Finalizer() { new WithFinalizer(); } //! SCIL009

    [SevmExport] public static unsafe void Stackalloc() { int* p = stackalloc int[3]; } //! SCIL010

    [SevmExport] public static int Interface(IThing t) => t.Do(); //! SCIL011

    [SevmExport] public static void TypeOf() { something = typeof(int); } //! SCIL012

    [SevmExport]
    public static int MultiDimensional()
    {
        return new int[2, 2].Length; //! SCIL013
    }

    [SevmExport] public static int Unresolved() => Missing.Call(); //! SCIL014

    private static extern int NoAttribute();
    [SevmSyscall(0, 1)] private static extern int BadNamespace();
    [SevmSyscall(0x100, 1)] private static extern int StructArgument(Plain p);
    [SevmDllImport("x")] private static extern string ReturnsString();
    [SevmExport] public static int Extern() => NoAttribute(); //! SCIL015
    [SevmExport] public static int Namespace0() => BadNamespace(); //! SCIL015
    [SevmExport] public static int ByValue() => StructArgument(default); //! SCIL015
    [SevmExport] public static int NativeResult() => ReturnsString().Length; //! SCIL015
    [SevmExport] public static MemPtr NoLiteral(string s) => Memory.FunctionAddress(s); //! SCIL015
    [SevmExport] public static MemPtr NoExport() => Memory.FunctionAddress("nothing"); //! SCIL015

    [SevmExport] public static ulong WrongTag() => (ulong)badlyTagged; //! SCIL015
    [SevmExport] public static ulong WrongReinterpret() => Reinterpret(1); //! SCIL015
    [SevmExport] public static ulong NoBody() { unsafe { return (ulong)(delegate*<int, ulong>)&Reinterpret; } } //! SCIL015
    [SevmExport] public static unsafe void Unmanaged(ulong f) { ((delegate* unmanaged[Cdecl]<void>)f)(); } //! SCIL005

    [SevmExport] public static void Volatile() { shared = 1; } //! SCIL016

    [SevmExport] public static void TooMany() { Four f0 = default, f1 = default, f2 = default, f3 = default, f4 = default, f5 = default, f6 = default, f7 = default, f8 = default, f9 = default, f10 = default, f11 = default, f12 = default, f13 = default, f14 = default, f15 = default, f16 = default, f17 = default, f18 = default, f19 = default, f20 = default, f21 = default, f22 = default, f23 = default, f24 = default, f25 = default, f26 = default, f27 = default, f28 = default, f29 = default, f30 = default, f31 = default, f32 = default, f33 = default, f34 = default, f35 = default, f36 = default, f37 = default, f38 = default, f39 = default, f40 = default, f41 = default, f42 = default, f43 = default, f44 = default, f45 = default, f46 = default, f47 = default, f48 = default, f49 = default, f50 = default, f51 = default, f52 = default, f53 = default, f54 = default, f55 = default, f56 = default, f57 = default, f58 = default, f59 = default; } //! SCIL017

    [SevmExport] public static float Explicit() { var u = new Union(); return u.B; } //! SCIL018

    [SevmExport] public static void StringObject() { something = "text"; } //! SCIL019
    [SevmExport] public static void ArrayObject() { something = new int[1]; } //! SCIL019

    /* An error in a method that another method with errors calls */
    [SevmExport] public static void Outer() { Inner(); throw new Exception(); } //! SCIL002
    private static int Inner() => checked(x * 2); //! SCIL008
}

/* What SevmCore does not have, so that the C# compiler accepts the code above. */
namespace System
{
    public class Exception { }
    public abstract class Type { public static extern Type GetTypeFromHandle(RuntimeTypeHandle handle); }
}

namespace System.Runtime.InteropServices
{
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class FieldOffsetAttribute : Attribute { public FieldOffsetAttribute(int offset) { } }
    public static class UnmanagedType { }
}

namespace System.Threading
{
    public static class Monitor
    {
        public static void Enter(object o, ref bool taken) { taken = true; }
        public static void Exit(object o) { }
    }
}
