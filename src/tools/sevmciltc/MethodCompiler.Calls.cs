using Mono.Cecil;
using Sevm.Format;
using Ins = Sevm.Format.Instruction;

namespace Sevm.Cil;

public sealed partial class MethodCompiler
{
    /// <summary>What goes into a call register: a value, the address of frame memory, or nothing yet.</summary>
    private readonly record struct Operand(Val? Value, TypeReference? Type, int FrameOffset, int Field = -1)
    {
        public static readonly Operand Later = new(null, null, -1);
        public static Operand Address(int frameOffset) => new(null, null, frameOffset);
    }

    private int RuntimeFunction(string name)
    {
        MethodDefinition m = module.Runtime(name);
        uses.Calls.Add(m);
        return module.Function(m);
    }

    /// <summary>Fills r0 to r15. References in the block for more arguments also stay in their registers during the call,
    /// because the collector does not look into the block. Returns the argument count of the instruction.</summary>
    private int PlaceArguments(List<Operand> operands)
    {
        int direct = operands.Count > 16 ? 15 : operands.Count;
        if (operands.Count > 16)
            AllocateOverflow((ulong)(operands.Count - 15) * 8);
        for (int i = 0; i < direct; i++)
            Place(operands[i], i, i);
        if (operands.Count <= 16)
            return operands.Count;
        for (int i = 15; i < operands.Count; i++)
        {
            int from = Place(operands[i], -1, S1);
            code.Emit(Ins.Store(DType.UInt64, 15, (byte)from, checked((short)((i - 15) * 8))));
        }
        return 16;
    }

    /* With the collector, the block goes away even if an exception leaves the call. */
    private void AllocateOverflow(ulong size)
    {
        if (Collected)
        {
            code.Emit(Ins.LoadSym(0, (uint)module.Layout([], 0, [], 0)));
            code.Emit(Ins.Set(1, size));
            code.Emit(module.Collector("gc_alloc", 2, 15));
        }
        else
        {
            code.Emit(Ins.Set(15, size));
            code.Emit(Ins.Alloc(15, 15));
        }
        int allocated = code.NewLabel();
        code.JumpIf(15, false, allocated);
        code.Emit(Ins.CallSym(0, S0, (uint)OutOfMemory()));
        code.Mark(allocated);
    }

    /* Target -1: the value may stay where it is. */
    private int Place(Operand o, int target, int scratch)
    {
        if (o.Value is not { } v)
        {
            if (o.FrameOffset >= 0)
                AddOffset(Frame, o.FrameOffset, scratch);
            return scratch;
        }
        int from;
        if (o.Field >= 0)
        {
            code.Emit(Ins.Load(DType.MemPtr, (byte)Use(v), (byte)(target < 0 ? scratch : target), checked((short)o.Field)));
            return target < 0 ? scratch : target;
        }
        if (v.Kind == Kind.Struct)
        {
            StructLayout s = StructOf(v, o.Type!);
            if (v.InMemory)
                from = v.Reg;
            else
            {
                int copy = Temp(o.Type!);
                StoreTo(Frame, copy, o.Type!, v);
                AddOffset(Frame, copy, scratch);
                return scratch;
            }
        }
        else
            from = Convert(v, o.Type!, scratch);
        if (target < 0)
            return from;
        Move(from, target);
        return target;
    }

    private void FreeOverflow(int operandCount)
    {
        if (operandCount <= 16)
            return;
        if (Collected)
        {
            code.Emit(Ins.Mov(15, 0));
            code.Emit(module.Collector("gc_free", 1, S0));
        }
        else
            code.Emit(Ins.Free(15));
    }

    private List<Val> PopArguments(MethodDefinition m)
    {
        var values = new Val[m.Parameters.Count];
        for (int i = values.Length - 1; i >= 0; i--)
            values[i] = Pop();
        return [.. values];
    }

    private void Call(MethodDefinition m, bool isVirtual)
    {
        TypeReference? constraint = constrained;
        constrained = null;
        if (m.DeclaringType.FullName == "<PrivateImplementationDetails>" && m.Name == "ComputeStringHash")
            m = module.Runtime("ComputeStringHash"); /* the same for UTF-8 */
        else if (m.DeclaringType.FullName == "System.UrtRuntime" && m.Name == "Identity")
            m = module.Runtime("Identity");
        List<Val> values = PopArguments(m);
        Val? self = m.HasThis ? Pop() : null;
        if (constraint != null)
            (m, isVirtual, self) = Constrain(m, constraint, self!, values);
        if (m is { Name: "ToString", DeclaringType.FullName: "System.Single" or "System.Double" })
            throw new CilException(Codes.Unresolved, "formatting floating-point numbers is not available yet");

        if (Types.IsDelegate(m.DeclaringType) && m.Name == "Invoke")
        {
            Invoke(m, self!, values);
            return;
        }
        if (m.Attribute("Reinterpret") != null)
        {
            Reinterpret(m, values);
            return;
        }
        if (m.Attribute("Intrinsic") != null && m.FullName != "System.String System.Object::ToString()")
        {
            Intrinsic(m, self, values);
            return;
        }
        if (m.FullName == "System.Void System.Object::.ctor()")
            return;

        bool direct = !isVirtual || !Types.HasSlot(m);
        MethodDefinition? root = null;
        if (!direct)
        {
            if (Generics.IsMethodInstance(m))
                throw new CilException(Codes.Generics, $"{Names.Method(m)} is virtual and has type parameters, which is not supported");
            root = Types.Root(m);
            /* Sealed classes do not need their table. */
            if (Types.IsObject(self!.Type) || self.Type?.FullName == "System.String")
                if (Types.Definition(self.Type!) is { IsSealed: true } type)
                {
                    m = root.DeclaringType.IsInterface ? Types.InterfaceMethod(type, root) : Types.Virtuals(type).Slots.First(s => s.Root == root).Implementation;
                    direct = true;
                }
        }
        if (self != null && m.DeclaringType.IsInterface)
            CheckArray(self, m.DeclaringType);
        BoxArguments(values, m.Parameters, ref self, self != null && Types.IsBare(self.Type) && !Types.IsBare(m.DeclaringType));

        var operands = new List<Operand>();
        if (self != null)
        {
            TypeReference type = m.DeclaringType.IsValueType ? new ByReferenceType(m.DeclaringType) : m.DeclaringType;
            if (self.Kind != Kind.Local && self.Kind != Kind.Ref)
                throw new CilException(Codes.Unsupported, $"{Names.Method(m)} is called on {Describe(self)}");
            if (isVirtual && direct && !self.IsThis && !m.DeclaringType.IsValueType)
                code.Emit(Ins.Load(DType.UInt8, (byte)Use(self), S0)); /* traps for null */
            operands.Add(new Operand(self, type, -1));
        }
        int returned = AddResult(m, operands);
        for (int i = 0; i < values.Count; i++)
            operands.Add(new Operand(values[i], m.Parameters[i].ParameterType, -1));

        if (m.Attribute("Syscall") is { } syscall)
        {
            Syscall(m, syscall, operands);
            return;
        }
        if (m.Attribute("SyscallExists") is { } wanted)
        {
            bool isFixed = wanted.HasConstructorArguments;
            if (!m.IsStatic || m.HasCode() || m.Parameters.Count != (isFixed ? 0 : 2) || !m.ReturnType.Is("System.Boolean"))
                throw new CilException(Codes.Interop, $"{Names.Method(m)} must be static extern bool {(isFixed ? "without" : "with the two numbers as")} parameters, because it has [SevmSyscallExists]");
            if (!isFixed)
            {
                var (nsRegister, fnRegister) = SyscallIds(m, operands);
                code.Emit(Ins.SyscallRT((byte)NextHome(), nsRegister, fnRegister));
                PushNew(m.ReturnType);
                return;
            }
            code.Emit(Ins.SyscallT((byte)NextHome(), (ushort)wanted.ConstructorArguments[0].Value, (ushort)wanted.ConstructorArguments[1].Value));
            PushNew(m.ReturnType);
            return;
        }
        if (direct)
            CallDirect(m, operands);
        else
        {
            module.CallsVirtual(root!, self!.Type);
            uses.Virtuals.Add(root!);
            if (root!.DeclaringType.IsInterface)
            {
                int function = Above([.. values, self!]);
                FindInterfaceMethod(self!, root, function);
                int count = PlaceArguments(operands);
                code.Emit(Ins.CallPtr((byte)count, (byte)ResultRegister(m), (byte)function));
                FreeOverflow(operands.Count);
                PushResult(m, returned);
                return;
            }
            int slot = Types.Virtuals(m.DeclaringType).IndexOf(root!);
            int argc = PlaceArguments(operands);
            code.Emit(Ins.Load(DType.MemPtr, 0, S0));
            code.Emit(Ins.Load(DType.MemPtr, S0, S0, checked((short)(slot * 8))));
            code.Emit(Ins.CallPtr((byte)argc, (byte)ResultRegister(m), S0));
            FreeOverflow(operands.Count);
        }
        PushResult(m, returned);
    }

    /// <summary>The address of a static method, for `delegate*`.</summary>
    private void LoadFunction(MethodDefinition m)
    {
        if (!m.HasCode())
            throw new CilException(Codes.Interop, $"{Names.Method(m)} is extern, so it has no address");
        TriggersCall(m.DeclaringType);
        uses.Calls.Add(m);
        code.Emit(Ins.LoadSym((byte)NextHome(), (uint)module.Function(m)));
        PushNew(Kind.Ref, DType.MemPtr, new FunctionPointerType { ReturnType = m.ReturnType });
    }

    /// <summary>A call through a function pointer.</summary>
    private void CallPointer(CallSite site)
    {
        Val pointer = Pop();
        var values = new Val[site.Parameters.Count];
        for (int i = values.Length - 1; i >= 0; i--)
            values[i] = Pop();
        List<Val> arguments = [.. values];
        if (arguments.Where((v, i) => NeedsBox(v, site.Parameters[i].ParameterType)).Any())
        {
            Val? none = null;
            GoHome(pointer);
            BoxArguments(arguments, site.Parameters, ref none, false);
            values = [.. arguments];
        }
        var operands = new List<Operand>();
        bool isStruct = Types.Primitive(site.ReturnType) == null;
        int returned = -1;
        if (isStruct)
            operands.Add(Operand.Address(returned = Temp(site.ReturnType)));
        for (int i = 0; i < values.Length; i++)
            operands.Add(new Operand(values[i], site.Parameters[i].ParameterType, -1));
        int argc = PlaceArguments(operands);
        code.Emit(Ins.CallPtr((byte)argc, (byte)(isStruct || site.ReturnType.IsVoid() ? S0 : NextHome()), (byte)Use(pointer)));
        FreeOverflow(operands.Count);
        if (isStruct)
            LoadFrom(Frame, returned, site.ReturnType);
        else if (!site.ReturnType.IsVoid())
            PushNew(site.ReturnType);
    }

    private void Reinterpret(MethodDefinition m, List<Val> values)
    {
        if (!m.IsStatic || m.HasCode() || values.Count != 1 || Types.Primitive(m.ReturnType) is not { } to || to.Size() != 8
            || Types.Primitive(m.Parameters[0].ParameterType) is not { } from || from.Size() != 8)
            throw new CilException(Codes.Interop, $"{Names.Method(m)} must be static extern with one argument and a result of 8 bytes each, because it has [SevmReinterpret]");
        Push(new Val { Kind = KindOf(to), Reg = Use(values[0]), Repr = to, Type = m.ReturnType.Strip() });
    }

    /// <summary>A call through `constrained.`: the receiver is the address of a T.</summary>
    private (MethodDefinition, bool, Val) Constrain(MethodDefinition m, TypeReference constraint, Val self, List<Val> values)
    {
        if (!Types.IsValue(constraint))
        {
            /* The address of a reference */
            MakeIndependent(values);
            if (self.Kind == Kind.Local)
                return (m, true, new Val { Kind = Kind.Ref, Home = self.Home, Reg = self.Var!.Reg + (self.Var.Struct == null ? 0 : self.Var.Struct.Leaves.FindIndex(l => l.Offset == self.Offset)), Repr = DType.MemPtr, Type = constraint.Strip() });
            code.Emit(Ins.Load(DType.MemPtr, (byte)Use(self), (byte)self.Home));
            return (m, true, new Val { Kind = Kind.Ref, Home = self.Home, Reg = self.Home, Repr = DType.MemPtr, Type = constraint.Strip() });
        }
        if (constraint.Is(Types.MemPtr))
            throw new CilException(Codes.Unsupported, $"a constrained call on {constraint.FullName} is not supported");
        TypeDefinition type = Types.Definition(constraint);
        module.Synthesizer.Complete(type);
        MethodDefinition? found = type.Methods.FirstOrDefault(x => x.Overrides.Any(o => Generics.Method(o) == m))
            ?? type.Methods.FirstOrDefault(x => x.IsVirtual && Types.SameSignature(x, m));
        if (found != null)
            return (found, false, self);
        /* A method of Object that the type does not override */
        MakeIndependent(values);
        return (m, true, BoxAt(self, constraint));
    }

    /// <summary>Adds the hidden argument for a struct result. Returns where the result will be, or -1.</summary>
    private int AddResult(MethodDefinition m, List<Operand> operands)
    {
        if (Types.Primitive(m.ReturnType) != null)
            return -1;
        int at = Temp(m.ReturnType);
        operands.Add(Operand.Address(at));
        return at;
    }

    private int ResultRegister(MethodDefinition m) =>
        m.ReturnType.IsVoid() || Types.Primitive(m.ReturnType) == null ? S0 : NextHome();

    private void PushResult(MethodDefinition m, int returned)
    {
        if (returned >= 0)
            LoadFrom(Frame, returned, m.ReturnType);
        else if (!m.ReturnType.IsVoid())
            PushNew(m.ReturnType);
    }

    private void CallDirect(MethodDefinition m, List<Operand> operands)
    {
        int symbol;
        if (m.Attribute("Import") is { } import)
            symbol = m.IsStatic ? module.Import(import, m.Name, SymbolType.Function)
                : throw new CilException(Codes.Interop, $"{Names.Method(m)} must be static, because it has [SevmImport]");
        else if (m.Attribute("DllImport") != null || m.HasPInvokeInfo)
            symbol = PInvoke.Wrapper(module, m, name =>
            {
                MethodDefinition binder = module.UrtRuntime(name, "native functions");
                uses.Calls.Add(binder);
                return module.Function(binder);
            });
        else
        {
            if (!m.HasCode() && m.FullName != "System.String System.Object::ToString()")
                throw new CilException(Codes.Interop, m.IsAbstract ? $"{Names.Method(m)} is abstract"
                    : $"{Names.Method(m)} is extern and needs [SevmSyscall], [SevmImport] or [SevmDllImport]");
            if (m.IsStatic || m.IsConstructor)
                TriggersCall(m.DeclaringType);
            uses.Calls.Add(m);
            symbol = module.Function(m);
        }
        int argc = PlaceArguments(operands);
        code.Emit(Ins.CallSym((byte)argc, (byte)ResultRegister(m), (uint)symbol));
        FreeOverflow(operands.Count);
    }

    /* Without an explicit static constructor, only the access to a field needs it. */
    private void TriggersCall(TypeDefinition t)
    {
        if (!t.IsBeforeFieldInit)
            Triggers(t);
    }

    /* The namespace and number of a syscall in registers. They are the first operands, which this removes. */
    private (byte Namespace, byte Function) SyscallIds(MethodDefinition m, List<Operand> operands)
    {
        if (operands.Count < 2 || m.Parameters.Take(2).Any(p => Types.Primitive(p.ParameterType) is not { } t || !t.IsInteger()))
            throw new CilException(Codes.Interop, $"the first two parameters of {Names.Method(m)} must be integers for the namespace and number of the syscall");
        byte ns = (byte)Place(operands[0], -1, S0), fn = (byte)Place(operands[1], -1, S1);
        operands.RemoveRange(0, 2);
        return (ns, fn);
    }

    private void Syscall(MethodDefinition m, CustomAttribute a, List<Operand> operands)
    {
        bool isFixed = a.HasConstructorArguments;
        ushort ns = isFixed ? (ushort)a.ConstructorArguments[0].Value : (ushort)1, fn = isFixed ? (ushort)a.ConstructorArguments[1].Value : (ushort)0;
        if (!m.IsStatic || m.HasCode())
            throw new CilException(Codes.Interop, $"{Names.Method(m)} must be static extern, because it has [SevmSyscall]");
        if (ns == 0)
            throw new CilException(Codes.Interop, $"{Names.Method(m)} uses the syscall namespace 0, which is invalid");
        CheckPrimitives(m);
        var ids = isFixed ? default : SyscallIds(m, operands);
        if (!isFixed && operands.Count > 16)
            throw new CilException(Codes.Interop, $"{Names.Method(m)} has more than 16 parameters after the number of the syscall");
        int argc = PlaceArguments(operands);
        DType type = Types.Primitive(m.ReturnType)!.Value;
        int target = type == DType.Void ? S0 : NextHome();
        code.Emit(isFixed ? Ins.Syscall((byte)argc, (byte)target, ns, fn) : Ins.SyscallR((byte)argc, (byte)target, ids.Namespace, ids.Function));
        FreeOverflow(operands.Count);
        if (type == DType.Void)
            return;
        if (type.IsInteger() && type.Size() < 8)
            code.Emit(Ins.Cvt(DType.Int64, type, (byte)target, (byte)target));
        PushNew(m.ReturnType);
    }

    /// <summary>Hosts and native code take no structs.</summary>
    public static void CheckPrimitives(MethodDefinition m)
    {
        foreach (TypeReference t in m.Parameters.Select(p => p.ParameterType).Append(m.ReturnType))
            if (Types.Primitive(t) == null)
                throw new CilException(Codes.Interop, $"{Names.Method(m)} cannot use the struct {t.FullName} by value");
    }

    /* `function` is the instruction before, which says what a delegate calls. */
    private void New(MethodDefinition constructor, Mono.Cecil.Cil.Instruction? function)
    {
        TypeDefinition type = constructor.DeclaringType;
        if (Types.IsDelegate(type))
        {
            NewDelegate(type, function!);
            return;
        }
        List<Val> values = PopArguments(constructor);
        if (type.FullName == "System.String")
        {
            MethodDefinition create = type.Methods.First(m => m.Name == "Create" && m.Parameters.Count == values.Count
                && m.Parameters[0].ParameterType.FullName == constructor.Parameters[0].ParameterType.FullName);
            CallDirect(create, values.Select((v, i) => new Operand(v, create.Parameters[i].ParameterType, -1)).ToList());
            PushResult(create, -1);
            return;
        }
        TriggersCall(type);
        Val? none = null;
        BoxArguments(values, constructor.Parameters, ref none, false);
        bool isStruct = type.IsValueType;
        int temp = -1;
        var operands = new List<Operand>();
        if (isStruct)
        {
            temp = Temp(type);
            Zero(Frame, temp, type);
            operands.Add(Operand.Address(temp));
        }
        else
            operands.Add(Operand.Later);
        for (int i = 0; i < values.Count; i++)
            operands.Add(new Operand(values[i], constructor.Parameters[i].ParameterType, -1));
        bool empty = constructor.FullName == "System.Void System.Object::.ctor()";
        int argc = PlaceArguments(operands);
        if (!isStruct)
        {
            int home = NextHome();
            /* The arguments are in r1 to r15 already. The rest of the registers is free for the allocation. */
            Allocate(type, Types.ObjectReferences(type), Types.Class(type).Size, argc > 1);
            code.Emit(Ins.Mov(0, (byte)home));
        }
        if (!empty)
        {
            uses.Calls.Add(constructor);
            code.Emit(Ins.CallSym((byte)argc, S0, (uint)module.Function(constructor)));
        }
        FreeOverflow(operands.Count);
        if (isStruct)
            LoadFrom(Frame, temp, type);
        else
            PushNew(Kind.Ref, DType.MemPtr, type);
    }

    /* ---- Intrinsics -------------------------------------------------------- */

    private void Intrinsic(MethodDefinition m, Val? self, List<Val> values)
    {
        byte Arg(int i) => (byte)Convert(values[i], m.Parameters[i].ParameterType, i == 0 ? S0 : S1);
        /* Objects of any type are fine when only the address counts. */
        byte Object(int i) => (byte)Use(values[i]);
        byte home = (byte)(m.ReturnType.IsVoid() ? S0 : NextHome());
        string type = m.DeclaringType.Name;

        void Offset(int pointer, int offset)
        {
            AddOffset(pointer, offset, home);
            PushNew(m.ReturnType);
        }
        void Same(Val v, Kind kind) =>
            Push(new Val { Kind = kind, Reg = Use(v), Repr = Types.Primitive(m.ReturnType)!.Value, Type = m.ReturnType.Strip() });

        switch (type, Generics.Source(m).Name)
        {
            case ("Array", "SizeOf"):
                code.Emit(Ins.Set(home, (ulong)Types.SizeOf(Generics.Arguments(m)![0]).Size));
                break;
            case ("MemPtr", "op_Explicit"):
                if (m.ReturnType.Is(Types.MemPtr))
                    Same(values[0], Kind.Ref);
                else
                    Same(values[0], Kind.I8);
                return;
            case ("MemPtr", "op_Addition" or "op_Subtraction"):
                code.Emit(Ins.Math2(m.Name == "op_Addition" ? Math2Op.Add : Math2Op.Sub, DType.MemPtr, Arg(0), Arg(1), home));
                break;

            case ("Memory", "Alloc"):
                code.Emit(Ins.Alloc(Arg(0), home));
                break;
            case ("Memory", "AllocData") when Collected:
            {
                byte size = Arg(0);
                Move(size, 1);
                code.Emit(Ins.LoadSym(0, (uint)module.Layout([], 0, [], 0)));
                code.Emit(module.Collector("gc_alloc", 2, (byte)home));
                break;
            }
            case ("Memory", "AllocData"):
                code.Emit(Ins.Alloc(Arg(0), home));
                break;
            case ("Memory", "AllocArray"):
            {
                if (!Collected)
                    throw new CilException(Codes.Interop, "AllocArray needs the garbage collector");
                byte size = Arg(0), layout = Arg(1);
                Move(layout, 0);
                Move(size, 1);
                code.Emit(module.Collector("gc_alloc", 2, (byte)home));
                break;
            }
            case ("Memory", "Realloc") when Collected:
            {
                byte block = Arg(0), size = Arg(1);
                Move(block, 0);
                Move(size, 1);
                code.Emit(module.Collector("gc_realloc", 2, (byte)home));
                break;
            }
            case ("Memory", "Free") when Collected:
                Move(Object(0), 0);
                code.Emit(module.Collector("gc_free", 1, S0));
                return;
            case ("GC", "Collect"):
                if (Collected)
                    code.Emit(module.Collector("gc_collect", 0, S0));
                return;
            case ("GC", "Info"):
                if (Collected)
                {
                    Move(Arg(0), 0);
                    code.Emit(module.Collector("gc_info", 1, (byte)home));
                }
                else
                    code.Emit(Ins.Set(home, 0));
                break;
            case ("Memory", "Realloc"):
                code.Emit(Ins.Realloc(Arg(0), Arg(1), home));
                break;
            case ("Memory", "Free"):
                code.Emit(Ins.Free(Object(0)));
                return;
            case ("Memory", "Copy"):
            {
                byte from = Arg(0), to = Arg(1);
                code.Emit(Ins.MemCpy(from, to, (byte)Convert(values[2], m.Parameters[2].ParameterType, S2)));
                return;
            }
            case ("Memory", "IsNull"):
                code.Emit(Ins.Set(S1, 0));
                code.Emit(Ins.Cmp(CmpOp.Eq, DType.UInt64, Arg(0), S1, home));
                break;
            case ("Memory", "AddressOf" or "AsString"):
                Same(values[0], Kind.Ref);
                return;
            case ("Memory", "DataOf"):
                Offset(Object(0), 4);
                return;
            case ("Memory", "FunctionAddress"):
            {
                string name = values[0].Literal ?? throw new CilException(Codes.Interop, "FunctionAddress needs a literal");
                code.DropConstant(values[0].Reg);
                code.Emit(Ins.LoadSym(home, (uint)module.ExportedFunction(name)));
                break;
            }
            case ("Memory", "Store"):
            {
                DType t = Types.Primitive(m.Parameters[1].ParameterType)!.Value;
                code.Emit(Ins.Store(t, Arg(0), Arg(1)));
                return;
            }
            case ("Memory", _) when m.Name.StartsWith("Load"):
                code.Emit(Ins.Load(Types.Primitive(m.ReturnType)!.Value, Arg(0), home));
                break;

            case ("Monitor", "IgnoredWithoutThreads"):
                code.Emit(Ins.Set(home, module.LockWithoutThreads ? 1ul : 0));
                break;

            case ("MathOps", "BitsOf"):
                Same(values[0], KindOf(Types.Primitive(m.ReturnType)!.Value));
                return;
            case ("MathOps", "DoubleOf"):
                Same(values[0], Kind.R8);
                return;
            case ("MathOps", "SingleOf"):
                code.Emit(Ins.Mov(Arg(0), home)); /* Arg gives the canonical uint: the upper half is 0 */
                break;
            case ("MathOps", "Pow" or "Atan2"):
                code.Emit(Ins.Math2(m.Name == "Pow" ? Math2Op.Pow : Math2Op.Atan2, Types.Primitive(m.ReturnType)!.Value, Arg(0), Arg(1), home));
                break;
            case ("MathOps", _):
                code.Emit(Ins.Math1(m.Name == "Ceiling" ? Math1Op.Ceil : Enum.Parse<Math1Op>(m.Name), Types.Primitive(m.ReturnType)!.Value, Arg(0), home));
                break;

            case ("Array" or "String", "get_Length"):
                code.Emit(Ins.Load(DType.Int32, (byte)Use(self!), home));
                break;
            case ("String", "get_Chars"):
                Address(self!, values[0], 1);
                code.Emit(Ins.Load(DType.UInt8, S2, home, 4));
                PushNew(Kind.I4, DType.UInt8, m.ReturnType);
                return;
            case ("RuntimeHelpers", "InitializeArray"):
            {
                if (values[1].Token is not { } field)
                    throw new CilException(Codes.Reflection, "InitializeArray needs a field with data");
                byte[] content = field.InitialValue;
                code.Emit(Ins.LoadSym(S1, (uint)module.Constant($"$data_{field.Name}", content)));
                AddOffset(Object(0), 4, S2);
                code.Emit(Ins.Set(S3, (ulong)content.Length));
                code.Emit(Ins.MemCpy(S1, S2, S3));
                return;
            }
            default:
                throw new CilException(Codes.Interop, $"{Names.Method(m)} has no body and is not known to the transpiler");
        }
        if (!m.ReturnType.IsVoid())
            PushNew(m.ReturnType);
    }
}
