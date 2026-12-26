using Mono.Cecil;
using Sevm.Format;
using CecilCode = Mono.Cecil.Cil.Code;
using Ins = Sevm.Format.Instruction;

namespace Sevm.Cil;

/// <summary>Objects of any type: boxes, type tests, casts and calls of interfaces.</summary>
public sealed partial class MethodCompiler
{
    /* Places where strings or arrays meet other objects on the stack, so they must be in boxes already. The same for
     * delegates of different types. What they must be. */
    private readonly Dictionary<(Mono.Cecil.Cil.Instruction, int), TypeReference> joins = [];

    /// <summary>Allocates an object in r0. With the collector, S1 changes.</summary>
    private void Allocate(TypeReference type, IReadOnlyCollection<int> references, int size, bool keepsR1)
    {
        if (Collected)
        {
            code.Emit(Ins.LoadSym(0, (uint)module.Layout(references, size, [], 0)));
            if (keepsR1)
                code.Emit(Ins.Mov(1, S1));
            code.Emit(Ins.Set(1, (ulong)size));
            code.Emit(module.Collector("gc_alloc", 2, 0));
            if (keepsR1)
                code.Emit(Ins.Mov(S1, 1));
        }
        else
        {
            code.Emit(Ins.Set(0, (ulong)size));
            code.Emit(Ins.Alloc(0, 0));
        }
        int allocated = code.NewLabel();
        code.JumpIf(0, false, allocated);
        code.Emit(Ins.CallSym(0, S0, (uint)OutOfMemory()));
        code.Mark(allocated);
        code.Emit(Ins.LoadSym(S0, (uint)module.Create(type).Symbol));
        code.Emit(Ins.Store(DType.MemPtr, 0, S0));
    }

    /* The function that throws the exception must not call itself if there is no memory for it. */
    private int OutOfMemory() => RuntimeFunction(method == module.Runtime("OutOfMemory") ? "NoMemory" : "OutOfMemory");

    /* ---- Boxes -------------------------------------------------------------- */

    /// <summary>Strings and arrays do not tell their type, so they need a box where an object of any type is wanted.</summary>
    private static bool NeedsBox(Val v, TypeReference target) => v.Kind == Kind.Ref && Types.Changes(v.Type, target);

    private Val BoxFor(Val v, TypeReference target)
    {
        if (!NeedsBox(v, target))
            return v;
        CheckArray(v, target);
        return Types.IsBare(v.Type) ? BoxReference(v) : WrapDelegate(v, target);
    }

    /* Nothing would find the missing interface at run time. */
    private static void CheckArray(Val v, TypeReference target)
    {
        if (v.Type is ArrayType && !Types.IsAssignable(v.Type, target))
            throw new CilException(Codes.Casts, $"{v.Type.FullName} as {target.FullName} is not supported; copy the elements");
    }

    /// <summary>Puts a string or array into a box, in the home register of the value. Null stays null.</summary>
    private Val BoxReference(Val v)
    {
        TypeReference type = v.Type!;
        if (type is not ArrayType && !type.Is("System.String"))
            throw new CilException(Codes.StringAsObject, "a value of type System.Array cannot be used as object, because its element type is not known");
        Move(Use(v), v.Home);
        int done = code.NewLabel();
        code.JumpIf(v.Home, true, done);
        Allocate(type, [8], 16, false);
        code.Emit(Ins.Store(DType.MemPtr, 0, (byte)v.Home, 8));
        code.Emit(Ins.Mov(0, (byte)v.Home));
        code.Mark(done);
        return new Val { Kind = Kind.Ref, Home = v.Home, Reg = v.Home, Repr = DType.MemPtr, Type = module.Core("System.Object") };
    }

    /// <summary>Boxes arguments before the first of them goes to its call register.</summary>
    private void BoxArguments(List<Val> values, IEnumerable<ParameterDefinition> parameters, ref Val? self, bool boxSelf)
    {
        List<TypeReference> types = [.. parameters.Select(p => p.ParameterType)];
        if (!boxSelf && !values.Where((v, i) => NeedsBox(v, types[i])).Any())
            return;
        MakeIndependent(values);
        if (boxSelf)
            self = BoxReference(self!);
        for (int i = 0; i < values.Count; i++)
            values[i] = BoxFor(values[i], types[i]);
    }

    /* A copy of a lower value stays in the register of that one, which is about to change. */
    private void MakeIndependent(List<Val> values)
    {
        for (int i = values.Count - 1; i >= 0; i--)
            if (values[i].Kind is not (Kind.Local or Kind.Token))
                GoHome(values[i]);
    }

    /// <summary>`x == null` in generic code with a type that is never null. Takes the value from the stack.</summary>
    private bool IsNullCheck(Mono.Cecil.Cil.Instruction i)
    {
        bool found = i.Next is { } n && !labels.ContainsKey(n) && (n.OpCode.Code is CecilCode.Brtrue or CecilCode.Brtrue_S or CecilCode.Brfalse or CecilCode.Brfalse_S
            || (n.OpCode.Code == CecilCode.Ldnull && n.Next is { } c && !labels.ContainsKey(c) && c.OpCode.Code is CecilCode.Ceq or CecilCode.Cgt_Un))
            && i.Operand is TypeReference t && Types.IsValue(t) && !Generics.Is(t, Nullable);
        if (found)
            Pop();
        return found;
    }

    private const string Nullable = "System.Nullable`1";

    private void Box(TypeReference type)
    {
        type = type.Strip();
        if (!Types.IsValue(type))
            return;
        if (Generics.Is(type, Nullable))
        {
            Call(Types.Definition(type).Methods.First(m => m.Name == "Box"), false);
            return;
        }
        Val v = Pop();
        int home = NextHome();
        Allocate(type, [.. Types.References(type).Select(o => o + 8)], 8 + Types.SizeOf(type).Size, false);
        StoreTo(0, 8, type, v);
        code.Emit(Ins.Mov(0, (byte)home));
        PushNew(Kind.Ref, DType.MemPtr, module.Core("System.Object"));
    }

    /// <summary>Boxes the value at an address, in the home register of the address.</summary>
    private Val BoxAt(Val address, TypeReference type)
    {
        int from = Use(address), size = Types.SizeOf(type).Size;
        Allocate(type, [.. Types.References(type).Select(o => o + 8)], 8 + size, false);
        AddOffset(0, 8, S2);
        code.Emit(Ins.Set(S3, (ulong)size));
        code.Emit(Ins.MemCpy((byte)from, S2, S3));
        code.Emit(Ins.Mov(0, (byte)address.Home));
        return new Val { Kind = Kind.Ref, Home = address.Home, Reg = address.Home, Repr = DType.MemPtr, Type = module.Core("System.Object") };
    }

    private void Unbox(TypeReference type, bool load)
    {
        type = type.Strip();
        if (!Types.IsValue(type))
        {
            TypeTest(type, true);
            return;
        }
        if (Generics.Is(type, Nullable))
        {
            if (!load)
                throw new CilException(Codes.Unsupported, $"the address of {type.FullName} in a box is not supported");
            Call(Types.Definition(type).Methods.First(m => m.Name == "Unbox"), false);
            return;
        }
        Val o = Pop();
        int home = NextHome();
        CallTypeHelper("Unbox", o, module.Describe(type).Symbol, home);
        if (load)
            LoadFrom(home, 0, type);
        else
            PushNew(Kind.Ref, DType.MemPtr, new ByReferenceType(type));
    }

    /* ---- Type tests ---------------------------------------------------------- */

    private void CallTypeHelper(string name, Val o, int type, int target)
    {
        Move(Use(o), 0);
        code.Emit(Ins.LoadSym(1, (uint)type));
        code.Emit(Ins.CallSym(2, (byte)target, (uint)RuntimeFunction(name)));
    }

    /// <summary>`isinst`, or `castclass`, which ends the program if the type is wrong.</summary>
    private void TypeTest(TypeReference type, bool cast)
    {
        type = type.Strip();
        if (Generics.Is(type, Nullable))
            type = Generics.Instance(Types.Definition(type))!.GenericArguments[0];
        Val v = Pop();
        if (v.Kind != Kind.Ref)
            throw new CilException(Codes.Unsupported, $"a type test of {Describe(v)} is not supported");
        bool bare = Types.IsBare(type);
        TypeDefinition? d = type is ArrayType ? null : Types.Definition(type);
        if (Types.IsBare(v.Type))
        {
            if (v.Type!.FullName == type.FullName || (type.Is("System.Array") && v.Type is ArrayType))
            {
                Push(new Val { Kind = Kind.Ref, Reg = Use(v), Repr = DType.MemPtr, Type = type });
                return;
            }
            if (type is ArrayType && v.Type is ArrayType or { FullName: "System.Array" })
                throw new CilException(Codes.Casts, $"a type test or cast from {v.Type.FullName} to {type.FullName} is not supported, because an array does not know its type");
            v = BoxReference(v);
        }
        TypeReference result = d is { IsValueType: true } ? module.Core("System.Object") : type;
        if (type.Is("System.Object"))
        {
            Push(new Val { Kind = Kind.Ref, Reg = Use(v), Repr = DType.MemPtr, Type = result });
            return;
        }
        int home = NextHome();
        if (d is { IsInterface: true })
            CallTypeHelper(cast ? "CastInterface" : "IsInterface", v, module.Interface(d), home);
        else
            CallTypeHelper((cast ? "Cast" : "Is") + (bare ? "Content" : "Class"), v, module.Describe(type).Symbol, home);
        PushNew(Kind.Ref, DType.MemPtr, result);
    }

    /// <summary>Whether two references may be boxes of the same string or array.</summary>
    private static bool MayBeSameContent(Val a, Val b)
    {
        static bool IsNull(Val v) => v.Type is NullType || v.Const == 0;
        if (a.Kind != Kind.Ref || b.Kind != Kind.Ref || IsNull(a) || IsNull(b))
            return false;
        bool anyA = Types.HoldsAny(a.Type), anyB = Types.HoldsAny(b.Type);
        return (anyA && (anyB || b.Type == null || Types.IsBare(b.Type))) || (anyB && (a.Type == null || Types.IsBare(a.Type)));
    }

    private void CompareContent(Val a, Val b, int target)
    {
        GoHome(b);
        if (Types.IsBare(a.Type))
            a = BoxReference(a);
        if (Types.IsBare(b.Type))
            b = BoxReference(b);
        Move(a.Reg, 0);
        Move(b.Reg, 1);
        code.Emit(Ins.CallSym(2, (byte)target, (uint)RuntimeFunction("Same")));
    }

    /* ---- Joins ---------------------------------------------------------------- */

    /// <summary>The type of a value that comes from two places.</summary>
    private TypeReference? Join(TypeReference? a, TypeReference? b, Mono.Cecil.Cil.Instruction target, int index)
    {
        if (a is NullType || a?.FullName == b?.FullName)
            return b;
        if (b is NullType)
            return a;
        bool bareA = Types.IsBare(a), bareB = Types.IsBare(b);
        if (bareA && bareB && !a!.Is("System.String") && !b!.Is("System.String"))
            return module.Core("System.Array");
        if (bareA || bareB)
        {
            restart = true;
            return joins[(target, index)] = module.Core("System.Object");
        }
        bool wrapA = b != null && Types.NeedsWrapper(a, b);
        if (wrapA || (a != null && Types.NeedsWrapper(b, a)))
        {
            restart = true;
            return joins[(target, index)] = wrapA ? b! : a!;
        }
        if (Types.IsObject(a) && Types.IsObject(b) && Generics.IsSameSource(Types.Definition(a!), Types.Definition(b!)) && Types.IsDelegate(Types.Definition(a!))
            && !Types.IsAssignable(a!, b!) && !Types.IsAssignable(b!, a!))
            throw new CilException(Codes.Delegates, $"{a!.FullName} and {b!.FullName} meet here; convert them to the type that both should have first");
        return Types.IsObject(a) && Types.IsObject(b) ? module.Core("System.Object") : null;
    }

    /* ---- Interfaces ------------------------------------------------------------ */

    /// <summary>Leaves the address of the implementation in `target`. Traps for null.</summary>
    private void FindInterfaceMethod(Val self, MethodDefinition m, int target)
    {
        int next = code.NewLabel(), found = code.NewLabel();
        code.Emit(Ins.Load(DType.MemPtr, (byte)Use(self), S0));
        code.Emit(Ins.Load(DType.MemPtr, S0, S0, RuntimeType.Interfaces));
        code.Emit(Ins.LoadSym(S1, (uint)module.Interface(m.DeclaringType)));
        code.Emit(Ins.Set(S3, 16));
        code.Mark(next);
        code.Emit(Ins.Load(DType.UInt64, S0, S2));
        code.Emit(Ins.Cmp(CmpOp.Eq, DType.UInt64, S2, S1, S2));
        code.JumpIf(S2, false, found);
        code.Emit(Ins.Math2(Math2Op.Add, DType.MemPtr, S0, S3, S0));
        code.Jump(next);
        code.Mark(found);
        code.Emit(Ins.Load(DType.MemPtr, S0, S0, 8));
        code.Emit(Ins.Load(DType.MemPtr, S0, (byte)target, checked((short)(m.DeclaringType.Methods.IndexOf(m) * 8))));
    }

    /// <summary>A register above the values, which PlaceArguments does not change.</summary>
    private int Above(IEnumerable<Val> values)
    {
        int register = values.Aggregate(NextHome(), (at, v) => Math.Max(at, v.Home + Math.Max(1, v.Width)));
        return register < Limit ? register : throw TooManyRegisters();
    }
}
