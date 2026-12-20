using System.Runtime.CompilerServices;
using sevmciltcore;

namespace System
{
    public class Object
    {
        public Object() { }

        /// <summary>Overridden by the transpiler: the full name of the type.</summary>
        [SevmIntrinsic] public virtual extern string ToString();
        public virtual bool Equals(object obj) => this == obj;
        public virtual int GetHashCode() => RuntimeHelpers.GetHashCode(this);

        public static bool ReferenceEquals(object a, object b) => a == b;
        public static bool Equals(object a, object b) => a == b || (a != null && b != null && a.Equals(b));
    }

    public abstract class ValueType : Object { }
    public abstract class Enum : ValueType { }
    public struct Void { }
    public struct IntPtr { }
    public struct UIntPtr { }

    public abstract class Array
    {
        public extern int Length { [SevmIntrinsic] get; }
    }

    public interface IDisposable
    {
        void Dispose();
    }

    public delegate void Action();
    public delegate TResult Func<out TResult>();
    public abstract class Delegate { }
    public abstract class MulticastDelegate : Delegate { }

    public struct RuntimeTypeHandle { }
    public struct RuntimeFieldHandle { }
    public struct RuntimeMethodHandle { }

    [AttributeUsage(AttributeTargets.All, Inherited = true, AllowMultiple = false)]
    public abstract class Attribute { }

    [Flags]
    public enum AttributeTargets
    {
        Assembly = 0x0001,
        Module = 0x0002,
        Class = 0x0004,
        Struct = 0x0008,
        Enum = 0x0010,
        Constructor = 0x0020,
        Method = 0x0040,
        Property = 0x0080,
        Field = 0x0100,
        Event = 0x0200,
        Interface = 0x0400,
        Parameter = 0x0800,
        Delegate = 0x1000,
        ReturnValue = 0x2000,
        GenericParameter = 0x4000,
        All = 0x7FFF
    }

    [AttributeUsage(AttributeTargets.Class, Inherited = true)]
    public sealed class AttributeUsageAttribute : Attribute
    {
        public AttributeTargets ValidOn { get; }
        public bool AllowMultiple { get; set; }
        public bool Inherited { get; set; }

        public AttributeUsageAttribute(AttributeTargets validOn)
        {
            ValidOn = validOn;
            Inherited = true;
        }
    }

    [AttributeUsage(AttributeTargets.Enum, Inherited = false)]
    public sealed class FlagsAttribute : Attribute { }

    [AttributeUsage(AttributeTargets.Parameter, Inherited = false)]
    public sealed class ParamArrayAttribute : Attribute { }
}

namespace System.Runtime.CompilerServices
{
    public static class RuntimeHelpers
    {
        // Used by Roslyn when initializing constant arrays (e.g., new int[] { 1, 2, 3 })
        [SevmIntrinsic]
        public static extern void InitializeArray(System.Array array, System.RuntimeFieldHandle fldHandle);

        /// <summary>Of the address, so it does not change.</summary>
        public static int GetHashCode(object o)
        {
            ulong address = (ulong)Memory.AddressOf(o);
            return (int)(address >> 32) * 31 + (int)address;
        }
    }

    /// <summary>Lets `volatile` fields compile, so that the transpiler can explain the alternative.</summary>
    public static class IsVolatile { }

    public enum MethodImplOptions
    {
        NoInlining = 0x0008,
        AggressiveInlining = 0x0100,
        InternalCall = 0x1000
    }

    [AttributeUsage(AttributeTargets.Method | AttributeTargets.Constructor, Inherited = false)]
    public sealed class MethodImplAttribute : System.Attribute
    {
        public MethodImplOptions Value { get; }
        public MethodImplAttribute(MethodImplOptions methodImplOptions) { Value = methodImplOptions; }
    }

    [AttributeUsage(AttributeTargets.All, Inherited = false)]
    public sealed class CompilerGeneratedAttribute : System.Attribute { }

    [AttributeUsage(AttributeTargets.Property, Inherited = true)]
    public sealed class IndexerNameAttribute : System.Attribute
    {
        public IndexerNameAttribute(string indexerName) { }
    }
}

namespace System.Runtime.InteropServices
{
    /// <summary>The transpiler treats this like SevmDllImport.</summary>
    [AttributeUsage(AttributeTargets.Method, Inherited = false)]
    public sealed class DllImportAttribute : System.Attribute
    {
        public string EntryPoint;
        public CallingConvention CallingConvention;
        public DllImportAttribute(string dllName) { }
    }

    /// <summary>All are the same on the 64-bit platforms.</summary>
    public enum CallingConvention { Winapi = 1, Cdecl = 2, StdCall = 3 }

    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
    public sealed class StructLayoutAttribute : System.Attribute
    {
        public int Pack;
        public int Size;
        public StructLayoutAttribute(LayoutKind layoutKind) { }
    }

    /// <summary>The transpiler rejects Explicit and treats Auto like Sequential.</summary>
    public enum LayoutKind { Sequential = 0, Explicit = 2, Auto = 3 }

    [AttributeUsage(AttributeTargets.Parameter, Inherited = false)]
    public sealed class InAttribute : System.Attribute { }

    [AttributeUsage(AttributeTargets.Parameter, Inherited = false)]
    public sealed class OutAttribute : System.Attribute { }
}

namespace System.Reflection
{
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Interface)]
    public sealed class DefaultMemberAttribute : Attribute
    {
        public string MemberName { get; }
        public DefaultMemberAttribute(string memberName) { MemberName = memberName; }
    }
}

/* foreach over an array or a string becomes a loop, but the C# compiler wants these to exist. */
namespace System.Collections
{
    public interface IEnumerator
    {
        object Current { get; }
        bool MoveNext();
        void Reset();
    }

    public interface IEnumerable
    {
        IEnumerator GetEnumerator();
    }
}
