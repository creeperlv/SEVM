using System.Buffers.Binary;
using Mono.Cecil;
using Sevm.Format;

namespace Sevm.Cil;

/// <summary>A type as the running program knows it, see section 5.2 of the specification.</summary>
public sealed class RuntimeType
{
    /* Offsets from the virtual table, which objects point to. */
    public const int Size = 32, Info = -32, Interfaces = -24, Base = -16, Name = -8;

    /// <summary>A class, struct or array type.</summary>
    public required TypeReference Type { get; init; }
    /// <summary>System.ArrayOf&lt;T&gt; for arrays.</summary>
    public required TypeDefinition Definition { get; init; }
    /// <summary>The virtual table.</summary>
    public required int Symbol { get; init; }
    /// <summary>The program makes objects of this type, not only tests for it.</summary>
    public bool IsCreated { get; set; }
    public string Prefix => Type.FullName.Replace('/', '.');
}

public sealed partial class ModuleCompiler
{
    private readonly Dictionary<object, RuntimeType> types = [];
    private readonly List<RuntimeType> created = [];
    private readonly Dictionary<TypeDefinition, int> interfaces = [];
    /* Virtual methods that the program calls, and the types on which it does. */
    private readonly Dictionary<MethodDefinition, HashSet<TypeDefinition>> calledRoots = [];
    private Synthesizer? synthesizer;

    public Synthesizer Synthesizer => synthesizer ??= new Synthesizer(this);

    private void SetWord(int symbol, int offset, ulong value)
    {
        var bytes = new byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes, value);
        for (int i = 0; i < 8; i++)
            data[(int)file.Symbols[symbol].Offset + offset + i] = bytes[i];
    }

    private void SetAddress(int symbol, int offset, int target) => AddRelocation((int)file.Symbols[symbol].Offset + offset, target);

    /// <summary>For type tests.</summary>
    public RuntimeType Describe(TypeReference t)
    {
        t = t.Strip();
        TypeDefinition d = t is ArrayType a ? Types.ArrayClass(a) : Types.Definition(t);
        object key = t is ArrayType ? t.FullName : d;
        if (types.TryGetValue(key, out RuntimeType? known))
            return known;
        Synthesizer.Complete(d);
        string prefix = t.FullName.Replace('/', '.');
        AddData($"{prefix}::$type", RuntimeType.Size, 8, SymbolFlags.Local);
        int symbol = AddData($"{prefix}::$vtable", Types.Virtuals(d).Slots.Count * 8, 8, SymbolFlags.Local);
        var type = new RuntimeType { Type = t, Definition = d, Symbol = symbol };
        types[key] = type;
        SetWord(symbol, RuntimeType.Info, d.IsValueType ? 1 | (ulong)PrimitiveCode(d) << 8 | (ulong)Types.SizeOf(d).Size << 16 : Types.IsBare(t) ? 2u : 0u);
        SetAddress(symbol, RuntimeType.Name, Literal(Generics.Name(t)));
        if (BaseOf(t, d) is { } b)
            SetAddress(symbol, RuntimeType.Base, Describe(b).Symbol);
        return type;
    }

    /* An array of a class is also an array of its base classes. */
    private TypeReference? BaseOf(TypeReference t, TypeDefinition d) =>
        t is not ArrayType a ? d.BaseType
        : a.ElementType.Strip() is not ArrayType && Types.Definition(a.ElementType) is { IsValueType: false, BaseType: { } b } && !Types.IsBare(a.ElementType)
            ? new ArrayType(b) : Core("System.Array");

    /* A boxed enum can be unboxed as a number and the other way round. 0: only as the same type. */
    private static int PrimitiveCode(TypeDefinition d)
    {
        if (d.IsEnum)
            d = Types.Definition(d.Fields.First(f => !f.IsStatic).FieldType);
        return d.FullName switch
        {
            "System.Boolean" => 0x20, "System.Char" => 0x21, "System.IntPtr" => 0x22, "System.UIntPtr" => 0x23, Types.MemPtr => 0,
            _ => Types.Primitive(d) is { } p ? (int)p : 0
        };
    }

    /// <summary>For objects and boxes of this type.</summary>
    public RuntimeType Create(TypeReference t)
    {
        RuntimeType type = Describe(t);
        if (type.IsCreated)
            return type;
        type.IsCreated = true;
        created.Add(type);
        foreach (MethodDefinition root in calledRoots.Keys.Where(r => IsCalled(type, r)).ToList())
            foreach (MethodDefinition m in Implementations(type, root))
                Function(m);
        return type;
    }

    /// <summary>The symbol that stands for an interface: a pointer to its name.</summary>
    public int Interface(TypeDefinition i)
    {
        if (interfaces.TryGetValue(i, out int symbol))
            return symbol;
        interfaces[i] = symbol = AddData($"{i.FullName.Replace('/', '.')}::$interface", 8, 8, SymbolFlags.Local);
        SetAddress(symbol, 0, Literal(Generics.Name(i)));
        return symbol;
    }

    /// <summary>`receiver` is the type of the object as the code knows it. Only it and the types derived from it need the method.</summary>
    public void CallsVirtual(MethodDefinition root, TypeReference? receiver)
    {
        TypeDefinition from = !root.DeclaringType.IsInterface && Types.IsObject(receiver) && Types.Definition(receiver!) is { IsInterface: false } d
            && Types.DerivesFrom(d, root.DeclaringType) ? d : root.DeclaringType;
        if (!calledRoots.TryGetValue(root, out var receivers))
            calledRoots[root] = receivers = [];
        if (receivers.Contains(root.DeclaringType) || !receivers.Add(from))
            return;
        if (root.DeclaringType.IsInterface)
            Interface(root.DeclaringType);
        foreach (RuntimeType t in created.Where(t => IsCalled(t, root)).ToList())
            foreach (MethodDefinition m in Implementations(t, root))
                Function(m);
    }

    private bool IsCalled(RuntimeType t, MethodDefinition root) =>
        calledRoots.TryGetValue(root, out var receivers) && (root.DeclaringType.IsInterface || receivers.Any(r => Types.DerivesFrom(t.Definition, r)));

    /// <summary>The interface of a type that has the methods of `wanted`: the same one, or one that `in` or `out` allows. Or null.</summary>
    private static TypeDefinition? Find(TypeDefinition d, TypeDefinition wanted)
    {
        HashSet<TypeDefinition> all = Types.Interfaces(d);
        return all.Contains(wanted) ? wanted : all.FirstOrDefault(i => Generics.IsVariant(i, wanted));
    }

    private MethodDefinition Implementation(TypeDefinition d, TypeDefinition found, MethodDefinition wanted) => found == wanted.DeclaringType
        ? Types.InterfaceMethod(d, wanted) : Synthesizer.Bridge(d, Generics.Same(wanted, found), wanted);

    /// <summary>What a virtual call can reach in objects of a type.</summary>
    private IEnumerable<MethodDefinition> Implementations(RuntimeType t, MethodDefinition root)
    {
        if (!root.DeclaringType.IsInterface)
            return Types.Virtuals(t.Definition).Slots.Where(s => s.Root == root).Select(s => s.Implementation);
        return Find(t.Definition, root.DeclaringType) is { } i ? [Implementation(t.Definition, i, root)] : [];
    }

    /// <summary>Tables of all types that exist at run time. Slots that nothing calls stay 0.</summary>
    private void FillTypes()
    {
        foreach (RuntimeType t in created)
        {
            int at = 0;
            foreach (var slot in Types.Virtuals(t.Definition).Slots)
            {
                if (IsCalled(t, slot.Root))
                    SetAddress(t.Symbol, at, Entry(t, slot.Implementation));
                at += 8;
            }
            List<TypeDefinition> used = [.. interfaces.Keys.Where(i => Find(t.Definition, i) != null)];
            if (used.Count == 0)
                continue;
            var tables = used.Select(i => i.Methods.Any(calledRoots.ContainsKey) ? InterfaceTable(t, i) : -1).ToList();
            /* Pairs of interface and table, and a 0 at the end. */
            int list = AddData($"{t.Prefix}::$interfaces", used.Count * 16 + 8, 8, SymbolFlags.Local);
            for (int i = 0; i < used.Count; i++)
            {
                SetAddress(list, i * 16, interfaces[used[i]]);
                if (tables[i] >= 0)
                    SetAddress(list, i * 16 + 8, tables[i]);
            }
            SetAddress(t.Symbol, RuntimeType.Interfaces, list);
        }
    }

    private int InterfaceTable(RuntimeType t, TypeDefinition i)
    {
        int table = AddData($"{t.Prefix}::$as_{i.FullName.Replace('/', '.')}", i.Methods.Count * 8, 8, SymbolFlags.Local);
        for (int k = 0; k < i.Methods.Count; k++)
            if (calledRoots.ContainsKey(i.Methods[k]))
                SetAddress(table, k * 8, Entry(t, Implementation(t.Definition, Find(t.Definition, i)!, i.Methods[k])));
        return table;
    }

    /* Methods of structs and strings take the content of the box, those of their base classes the box. */
    private int Entry(RuntimeType t, MethodDefinition m)
    {
        int symbol = Function(m);
        bool bare = Types.IsBare(t.Type);
        bool own = m.DeclaringType == t.Definition || (bare && m.DeclaringType.FullName == "System.Array");
        if (!own || !(bare || t.Definition.IsValueType))
            return symbol;
        return AddFunctionOnce(Names.Method(m) + "$boxed", () =>
        {
            int count = 1 + m.Parameters.Count + (Types.Primitive(m.ReturnType) == null ? 1 : 0);
            var code = new Code();
            if (bare)
                code.Emit(Instruction.Load(DType.MemPtr, 0, 0, 8));
            else
            {
                code.Emit(Instruction.Set(16, 8));
                code.Emit(Instruction.Math2(Math2Op.Add, DType.MemPtr, 0, 16, 0));
            }
            /* The other arguments are still in their registers. */
            code.Emit(Instruction.CallSym((byte)Math.Min(count, 16), 0, (uint)symbol));
            code.Emit(Instruction.Ret(0));
            return code;
        });
    }
}
