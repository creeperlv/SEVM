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

        /// <summary>The type of the object, for its name. There is no other reflection.</summary>
        public Type GetType() => new SevmRuntime.ObjectType(this);

        public static bool ReferenceEquals(object a, object b) => a == b;
        public static bool Equals(object a, object b) => a == b || (a != null && b != null && a.Equals(b));
    }

    public abstract class ValueType : Object { }

    /// <summary>What `GetType` returns: names, and a comparison. The transpiler rejects `typeof` in code; it works only in the
    /// arguments of attributes.</summary>
    public abstract class Type
    {
        internal Type() { }

        /// <summary>The name without namespace, outer types and type arguments, as in .NET.</summary>
        public abstract string Name { get; }
        /// <summary>The same as `ToString`. The names of type arguments have no assembly, other than in .NET.</summary>
        public abstract string FullName { get; }
        internal abstract ulong Id { get; }

        public override string ToString() => FullName;
        public override bool Equals(object o) => Equals(o as Type);
        public virtual bool Equals(Type o) => !ReferenceEquals(o, null) && Id == o.Id;
        public override int GetHashCode() => Id.GetHashCode();
        public static bool operator ==(Type a, Type b) => ReferenceEquals(a, null) ? ReferenceEquals(b, null) : a.Equals(b);
        public static bool operator !=(Type a, Type b) => !(a == b);

        [SevmIntrinsic] public static extern Type GetTypeFromHandle(RuntimeTypeHandle handle);
    }

    /// <summary>The transpiler adds the methods to every enum.</summary>
    public abstract class Enum : ValueType, IComparable, IFormattable
    {
        /* Every enum overrides it. */
        public virtual int CompareTo(object target)
        {
            SevmRuntime.WrongEnum();
            return 0;
        }

        /// <summary>The formats G, F, D and X. F is the same as G, so an enum without [Flags] gives a number for several values.</summary>
        public string ToString(string format)
        {
            switch (String.IsNullOrEmpty(format) ? 'G' : format.Length > 1 ? ' ' : Char.ToUpperInvariant(format[0]))
            {
                case 'G':
                case 'F': return ToString();
                case 'D': return SevmRuntime.EnumNumber(Memory.AddressOf(this), false);
                case 'X': return SevmRuntime.EnumNumber(Memory.AddressOf(this), true);
                default: throw new FormatException("Format string can be only \"G\", \"g\", \"X\", \"x\", \"F\", \"f\", \"D\" or \"d\".");
            }
        }

        string IFormattable.ToString(string format, IFormatProvider provider) => ToString(format);

        public bool HasFlag(Enum flag) => SevmRuntime.HasFlag(Memory.AddressOf(this), Memory.AddressOf(flag));
    }

    public struct Void { }

    public struct IntPtr
    {
        [SevmReinterpret] private static extern long Value(IntPtr p);
        public override string ToString() => Value(this).ToString();
        public override bool Equals(object obj) => obj is IntPtr other && Value(this) == Value(other);
        public override int GetHashCode() => Value(this).GetHashCode();
    }

    public struct UIntPtr
    {
        [SevmReinterpret] private static extern ulong Value(UIntPtr p);
        public override string ToString() => Value(this).ToString();
        public override bool Equals(object obj) => obj is UIntPtr other && Value(this) == Value(other);
        public override int GetHashCode() => Value(this).GetHashCode();
    }

    public interface IDisposable
    {
        void Dispose();
    }

    public interface IComparable
    {
        int CompareTo(object obj);
    }

    public interface IComparable<in T>
    {
        int CompareTo(T other);
    }

    public interface IEquatable<T>
    {
        bool Equals(T other);
    }

    public static class Activator
    {
        /// <summary>`new T()`. The transpiler writes the code for classes.</summary>
        public static T CreateInstance<T>() => default(T);
    }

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
            ulong address = SevmRuntime.Identity(Memory.AddressOf(o));
            return (int)(address >> 32) * 31 + (int)address;
        }
    }

    /// <summary>Marks extension methods, for the C# compiler.</summary>
    [AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Class | AttributeTargets.Method)]
    public sealed class ExtensionAttribute : System.Attribute { }

    [AttributeUsage(AttributeTargets.Parameter, Inherited = false)]
    public sealed class CallerMemberNameAttribute : System.Attribute { }

    [AttributeUsage(AttributeTargets.Parameter, Inherited = false)]
    public sealed class CallerFilePathAttribute : System.Attribute { }

    [AttributeUsage(AttributeTargets.Parameter, Inherited = false)]
    public sealed class CallerLineNumberAttribute : System.Attribute { }

    /// <summary>Names of the parts of a tuple, for the C# compiler.</summary>
    [AttributeUsage(AttributeTargets.All, Inherited = false)]
    public sealed class TupleElementNamesAttribute : System.Attribute
    {
        public TupleElementNamesAttribute(string[] transformNames) { }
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
