using Mono.Cecil;
using Sevm.Format;

namespace Sevm.Cil;

public static class Names
{
    public static string Type(TypeReference t)
    {
        t = t.Strip();
        return t switch
        {
            ArrayType a => Type(a.ElementType) + "[]",
            ByReferenceType r => Type(r.ElementType) + "&",
            _ => t.FullName switch
            {
                "System.SByte" => "int8", "System.Int16" => "int16", "System.Int32" => "int32", "System.Int64" => "int64",
                "System.Byte" => "uint8", "System.UInt16" => "uint16", "System.UInt32" => "uint32", "System.UInt64" => "uint64",
                "System.Single" => "single", "System.Double" => "double", "System.Boolean" => "bool", "System.Char" => "char",
                "System.String" => "string", "System.Object" => "object", Types.MemPtr => "memptr",
                _ => t.FullName.Replace('/', '.')
            }
        };
    }

    public static string Method(MethodReference m)
    {
        string name = $"{m.DeclaringType.FullName.Replace('/', '.')}::{m.Name}({string.Join(",", m.Parameters.Select(p => Type(p.ParameterType)))})";
        return m.Name is "op_Explicit" or "op_Implicit" ? $"{name}:{Type(m.ReturnType)}" : name;
    }

    public static string Field(FieldReference f) => $"{f.DeclaringType.FullName.Replace('/', '.')}::{f.Name}";
}

/// <summary>A primitive inside of a struct. A tagged one may be a reference, see [SevmTagged].</summary>
public readonly record struct Leaf(int Offset, DType Type, bool Tagged = false);

public sealed class StructLayout
{
    public int Size, Align = 1;
    public List<Leaf> Leaves { get; } = [];
    public Dictionary<string, int> Offsets { get; } = [];

    /// <summary>Small structs are kept in registers, one for each primitive.</summary>
    public bool IsSmall => Leaves.Count <= 4;
}

public sealed class ClassLayout
{
    public int Size = 8;
    public Dictionary<string, int> Offsets { get; } = [];
}

/// <summary>Virtual methods of a class: who introduced each slot, and who implements it.</summary>
public sealed class VTable
{
    public List<(MethodDefinition Root, MethodDefinition Implementation)> Slots { get; } = [];
    public int IndexOf(MethodDefinition root) => Slots.FindIndex(s => s.Root == root);
}

/// <summary>Sizes, offsets and virtual slots, as in section 4.2 of the specification.</summary>
public static class Types
{
    public const string MemPtr = "sevmciltcore.MemPtr";

    private static readonly Dictionary<TypeDefinition, StructLayout?> structs = [];
    private static readonly Dictionary<TypeDefinition, ClassLayout> classes = [];
    private static readonly Dictionary<TypeDefinition, VTable> vtables = [];
    private static readonly Dictionary<TypeDefinition, HashSet<TypeDefinition>> interfaces = [];

    /// <summary>Removes modifiers such as that of an `in` parameter.</summary>
    public static TypeReference Strip(this TypeReference t)
    {
        while (t is IModifierType or PinnedType)
            t = ((TypeSpecification)t).ElementType;
        return t;
    }

    public static bool Is(this TypeReference t, string fullName) => t.Strip().FullName == fullName;
    public static bool IsVoid(this TypeReference t) => t.Is("System.Void");

    public static TypeDefinition Definition(TypeReference t)
    {
        if (t is GenericInstanceType g)
            return Generics.Type(g);
        TypeDefinition? d = null;
        try
        {
            d = t.Resolve();
        }
        catch (AssemblyResolutionException)
        {
        }
        return d ?? throw new CilException(Codes.Unresolved, $"the type {t.FullName} is not available; SevmCore has only a small part of .NET");
    }

    /// <summary>The data type of a value, or null for a struct.</summary>
    public static DType? Primitive(TypeReference type)
    {
        TypeReference t = type.Strip();
        switch (t)
        {
            case ByReferenceType r:
                Check(r.ElementType);
                return DType.MemPtr;
            case ArrayType a:
                if (!a.IsVector)
                    throw new CilException(Codes.MultiDimensional, $"the multi-dimensional array {t.FullName} is not supported; use an array of arrays");
                Check(a.ElementType);
                return DType.MemPtr;
            case PointerType:
                throw new CilException(Codes.Pointers, $"the native pointer {t.FullName} is not supported; use MemPtr and ref");
            case FunctionPointerType f:
                if (f.CallingConvention != MethodCallingConvention.Default)
                    throw new CilException(Codes.Delegates, "only managed function pointers are supported");
                return DType.MemPtr;
            case GenericParameter:
                throw new CilException(Codes.Generics, $"the type parameter {t.FullName} has no value");
        }
        switch (t.FullName)
        {
            case "System.Boolean" or "System.Byte": return DType.UInt8;
            case "System.Char" or "System.UInt16": return DType.UInt16;
            case "System.SByte": return DType.Int8;
            case "System.Int16": return DType.Int16;
            case "System.Int32": return DType.Int32;
            case "System.UInt32": return DType.UInt32;
            case "System.Int64" or "System.IntPtr": return DType.Int64;
            case "System.UInt64" or "System.UIntPtr": return DType.UInt64;
            case "System.Single": return DType.Single;
            case "System.Double": return DType.Double;
            case "System.String" or "System.Object" or MemPtr: return DType.MemPtr;
            case "System.Void": return DType.Void;
            case "System.RuntimeTypeHandle" or "System.RuntimeFieldHandle" or "System.RuntimeMethodHandle" or "System.Type":
                throw new CilException(Codes.Reflection, $"reflection with {t.FullName} is not supported");
        }
        TypeDefinition d = Definition(t);
        if (d.HasGenericParameters)
            throw new CilException(Codes.Generics, $"{t.FullName} is used without arguments for its type parameters");
        if (d.IsEnum)
            return Primitive(d.Fields.First(f => !f.IsStatic).FieldType);
        return d.IsValueType ? null : DType.MemPtr;
    }

    /// <summary>Throws if the type is not supported. Does not look at the fields of classes.</summary>
    public static void Check(TypeReference t)
    {
        if (Primitive(t) == null)
            Struct(t);
    }

    public static bool IsDelegate(TypeDefinition d) => d.BaseType?.FullName == "System.MulticastDelegate";

    /// <summary>The method of a delegate type that has its signature. It has no code.</summary>
    public static MethodDefinition Invoke(TypeDefinition d) => d.Methods.First(m => m.Name == "Invoke");

    /// <summary>Whether a value changes its form when `in` or `out` makes it a more general type.</summary>
    public static bool Changes(TypeReference? from, TypeReference to) => from != null && ((IsBare(from.Strip()) && HoldsAny(to)) || NeedsWrapper(from, to));

    /// <summary>Whether a delegate can be used as one of another type only through a third one, which changes the arguments or the result.</summary>
    public static bool NeedsWrapper(TypeReference? from, TypeReference to)
    {
        from = from?.Strip();
        to = to.Strip();
        if (from == null || from.FullName == to.FullName || !IsObject(from) || !IsObject(to) || Definition(from) is var a && Definition(to) is var b
                && (!IsDelegate(a) || !IsDelegate(b) || !Generics.IsVariant(a, b)))
            return false;
        MethodDefinition x = Invoke(Definition(from)), y = Invoke(Definition(to));
        return Changes(x.ReturnType, y.ReturnType) || x.Parameters.Where((p, i) => Changes(y.Parameters[i].ParameterType, p.ParameterType)).Any();
    }

    public static StructLayout Struct(TypeReference type)
    {
        TypeDefinition d = Definition(type.Strip());
        if (structs.TryGetValue(d, out StructLayout? known))
            return known ?? throw new CilException(Codes.Layout, $"the struct {d.FullName} contains itself");
        if (d.IsExplicitLayout)
            throw new CilException(Codes.Layout, $"the explicit layout of {d.FullName} is not supported");
        structs[d] = null;
        try
        {
            var layout = new StructLayout();
            foreach (FieldDefinition f in d.Fields.Where(f => !f.IsStatic))
            {
                (int size, int align) = SizeOf(f.FieldType);
                if (d.PackingSize > 0)
                    align = Math.Min(align, d.PackingSize);
                int at = Align(layout.Size, align);
                layout.Offsets[f.Name] = at;
                if (Primitive(f.FieldType) is { } p)
                    layout.Leaves.Add(new Leaf(at, p, IsTagged(f)));
                else
                    layout.Leaves.AddRange(Struct(f.FieldType).Leaves.Select(l => l with { Offset = l.Offset + at }));
                layout.Size = checked(at + size);
                layout.Align = Math.Max(layout.Align, align);
            }
            layout.Size = Math.Max(Align(layout.Size, layout.Align), Math.Max(d.ClassSize, 1));
            structs[d] = layout;
            return layout;
        }
        finally
        {
            if (structs[d] == null)
                structs.Remove(d);
        }
    }

    public static (int Size, int Align) SizeOf(TypeReference t)
    {
        if (Primitive(t) is { } p)
            return (p.Size(), p.Size());
        StructLayout s = Struct(t);
        return (s.Size, s.Align);
    }

    /// <summary>In the layouts of the collector: a word that is a reference only if its high bits say so.</summary>
    private const int TaggedEntry = int.MinValue;

    private static bool IsTagged(FieldDefinition f)
    {
        if (f.Attribute("Tagged") == null)
            return false;
        return Primitive(f.FieldType) is DType.UInt64 or DType.Int64 ? true
            : throw new CilException(Codes.Interop, $"{Names.Field(f)} must be a ulong or long, because it has [SevmTagged]");
    }

    /// <summary>Offsets of the references in a field, relative to its start.</summary>
    public static List<int> References(FieldDefinition f) => IsTagged(f) ? [TaggedEntry] : References(f.FieldType);

    /// <summary>Offsets of the references in a value.</summary>
    public static List<int> References(TypeReference t)
    {
        if (Primitive(t) is { } p)
            return p == DType.MemPtr ? [0] : [];
        return [.. Struct(t).Leaves.Where(l => l.Type == DType.MemPtr || l.Tagged).Select(l => l.Tagged ? l.Offset + TaggedEntry : l.Offset)];
    }

    /// <summary>Offsets of the references in an object of a class.</summary>
    public static List<int> ObjectReferences(TypeDefinition d)
    {
        List<int> result = d.BaseType == null ? [] : ObjectReferences(Definition(d.BaseType));
        foreach (FieldDefinition f in d.Fields.Where(f => !f.IsStatic))
            result.AddRange(References(f).Select(o => o + FieldOffset(f)));
        return result;
    }

    public static int Align(int value, int align) => (value + align - 1) / align * align;

    public static ClassLayout Class(TypeDefinition d)
    {
        if (classes.TryGetValue(d, out ClassLayout? layout))
            return layout;
        layout = new ClassLayout();
        if (d.BaseType != null)
            layout.Size = Class(Definition(d.BaseType)).Size;
        foreach (FieldDefinition f in d.Fields.Where(f => !f.IsStatic))
        {
            (int size, int align) = SizeOf(f.FieldType);
            int at = Align(layout.Size, align);
            layout.Offsets[f.Name] = at;
            layout.Size = checked(at + size);
        }
        return classes[d] = layout;
    }

    public static int FieldOffset(FieldDefinition f) =>
        f.DeclaringType.IsValueType ? Struct(f.DeclaringType).Offsets[f.Name] : Class(f.DeclaringType).Offsets[f.Name];

    /// <summary>Methods that implement an interface only, and cannot be overridden, need no slot.</summary>
    public static bool HasSlot(MethodDefinition m) => m.IsVirtual && !(m.IsNewSlot && m.IsFinal) && !m.IsRuntime;

    public static bool SameSignature(MethodReference a, MethodReference b)
    {
        if (a.Name != b.Name || a.HasGenericParameters != b.HasGenericParameters || a.Parameters.Count != b.Parameters.Count)
            return false;
        for (int i = 0; i < a.Parameters.Count; i++)
            if (a.Parameters[i].ParameterType.FullName != b.Parameters[i].ParameterType.FullName)
                return false;
        return true;
    }

    public static VTable Virtuals(TypeDefinition d)
    {
        if (vtables.TryGetValue(d, out VTable? table))
            return table;
        table = new VTable();
        if (d.BaseType != null)
            table.Slots.AddRange(Virtuals(Definition(d.BaseType)).Slots);
        foreach (MethodDefinition m in d.Methods.Where(m => HasSlot(m) && !m.HasGenericParameters))
        {
            int slot = m.IsNewSlot ? -1 : table.Slots.FindLastIndex(s => SameSignature(s.Implementation, m));
            if (slot >= 0)
                table.Slots[slot] = (table.Slots[slot].Root, m);
            else
                table.Slots.Add((m, m));
            /* An override with another return type has a slot of its own and replaces the old one. */
            foreach (MethodDefinition o in m.Overrides.Select(Generics.Method).OfType<MethodDefinition>().Where(o => !o.DeclaringType.IsInterface))
                for (int i = 0; i < table.Slots.Count; i++)
                    if (table.Slots[i].Root == Root(o))
                        table.Slots[i] = (table.Slots[i].Root, m);
        }
        return vtables[d] = table;
    }

    /// <summary>The method that introduced the slot of a virtual method.</summary>
    public static MethodDefinition Root(MethodDefinition m)
    {
        for (TypeDefinition? d = m.DeclaringType; !m.IsNewSlot && d?.BaseType != null;)
        {
            d = Definition(d.BaseType);
            if (d.Methods.FirstOrDefault(b => HasSlot(b) && SameSignature(b, m)) is { } found)
                m = found;
        }
        return m;
    }

    public static bool DerivesFrom(TypeDefinition? d, TypeDefinition ancestor)
    {
        for (; d != null; d = d.BaseType == null ? null : Definition(d.BaseType))
            if (d == ancestor)
                return true;
        return false;
    }

    /// <summary>Strings and arrays: hosts read them, so they have no virtual table. As an object of any type, they are in a box.</summary>
    public static bool IsBare(TypeReference? t) => t is ArrayType || t?.FullName is "System.String" or "System.Array";

    /// <summary>The type in SevmCore that has the interfaces of an array.</summary>
    public static TypeDefinition ArrayClass(ArrayType a) =>
        Definition(new GenericInstanceType(arrayClass ?? throw new InvalidOperationException()) { GenericArguments = { a.ElementType.Strip() } });

    private static TypeDefinition? arrayClass;

    /// <summary>The types of SevmCore that this class needs.</summary>
    public static void Use(ModuleDefinition core) => arrayClass = core.GetType("System.ArrayOf`1");

    /// <summary>References to objects with a virtual table.</summary>
    public static bool IsObject(TypeReference? t) =>
        t is not (null or GenericParameter) && t is not TypeSpecification or GenericInstanceType && t.Scope != null && t.FullName != MemPtr && !IsBare(t) && Definition(t) is { IsValueType: false };

    /// <summary>Structs, enums and numbers.</summary>
    public static bool IsValue(TypeReference t) => t.Strip() is var s && s is not TypeSpecification or GenericInstanceType && Definition(s).IsValueType;

    /// <summary>Whether a reference of one type can stand for one of another.</summary>
    public static bool IsAssignable(TypeReference from, TypeReference to)
    {
        (from, to) = (from.Strip(), to.Strip());
        if (from.FullName == to.FullName)
            return true;
        if (IsValue(from) || IsValue(to))
            return false;
        if (to.Is("System.Object"))
            return true;
        if (from is ArrayType a)
            return to.Is("System.Array") || (to is not TypeSpecification or GenericInstanceType && Definition(to) is { IsInterface: true } i && Implements(ArrayClass(a), i)) || (to is ArrayType b && IsAssignable(a.ElementType, b.ElementType) && IsBare(a.ElementType) == IsBare(b.ElementType));
        if (from is FunctionPointerType || to is ArrayType or FunctionPointerType)
            return false;
        TypeDefinition f = Definition(from), t = Definition(to);
        return DerivesFrom(f, t) || (IsDelegate(t) && Generics.IsVariant(f, t)) || (t.IsInterface && Implements(f, t));
    }

    private static bool Implements(TypeDefinition d, TypeDefinition i) => Interfaces(d).Contains(i) || Interfaces(d).Append(d).Any(x => Generics.IsVariant(x, i));

    /// <summary>Object and interfaces, which may refer to boxes.</summary>
    public static bool HoldsAny(TypeReference? t) => t?.Strip() is { } s && IsObject(s) && (s.FullName == "System.Object" || Definition(s).IsInterface);

    /// <summary>All interfaces of a class or struct, also those of its base classes and of other interfaces.</summary>
    public static HashSet<TypeDefinition> Interfaces(TypeDefinition d)
    {
        if (interfaces.TryGetValue(d, out var known))
            return known;
        HashSet<TypeDefinition> all = [];
        foreach (InterfaceImplementation i in d.Interfaces)
        {
            TypeDefinition t = Definition(i.InterfaceType);
            all.Add(t);
            all.UnionWith(Interfaces(t));
        }
        if (d.BaseType != null)
            all.UnionWith(Interfaces(Definition(d.BaseType)));
        return interfaces[d] = all;
    }

    /// <summary>The method that a class or struct has for a method of an interface.</summary>
    public static MethodDefinition InterfaceMethod(TypeDefinition d, MethodDefinition wanted)
    {
        TypeDefinition? c = d;
        /* The class that names the interface decides, and not one that is derived from it. */
        while (c != null && !c.Interfaces.Any(i => Definition(i.InterfaceType) is var t
                   && (t == wanted.DeclaringType || Interfaces(t).Contains(wanted.DeclaringType))))
            c = c.BaseType == null ? null : Definition(c.BaseType);
        for (; c != null; c = c.BaseType == null ? null : Definition(c.BaseType))
        {
            MethodDefinition? m = c.Methods.FirstOrDefault(m => m.Overrides.Any(o => Generics.Method(o) == wanted))
                ?? c.Methods.FirstOrDefault(m => m is { IsVirtual: true, IsPublic: true } && SameSignature(m, wanted) && m.ReturnType.FullName == wanted.ReturnType.FullName);
            if (m != null)
                return HasSlot(m) ? Virtuals(d).Slots.First(s => s.Root == Root(m)).Implementation : m;
        }
        throw new CilException(Codes.Unresolved, $"{d.FullName} has no method for {Names.Method(wanted)}");
    }

    public static CustomAttribute? Attribute(this ICustomAttributeProvider p, string name) =>
        p.HasCustomAttributes ? p.CustomAttributes.FirstOrDefault(a => a.AttributeType.FullName == $"sevmciltcore.Sevm{name}Attribute") : null;
}
