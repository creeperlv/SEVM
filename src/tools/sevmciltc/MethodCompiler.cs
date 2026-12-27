using Mono.Cecil;
using Mono.Cecil.Cil;
using Sevm.Format;
using CecilCode = Mono.Cecil.Cil.Code;
using Ins = Sevm.Format.Instruction;

namespace Sevm.Cil;

/// <summary>
/// Translates one method. The evaluation stack becomes registers by depth. A value that is a
/// copy of a variable stays in the register of the variable until that changes or control flow
/// joins. Variables whose address is used live in a block that the method allocates; a
/// translation that finds such a use starts over with the new knowledge.
/// </summary>
public sealed partial class MethodCompiler
{
    private const int First = 16, Frame = 251, S0 = 252, S1 = 253, S2 = 254, S3 = 255;

    private enum Kind { I4, I8, R4, R8, Ref, Struct, Local, Token }

    /// <summary>A value on the evaluation stack.</summary>
    private sealed class Val
    {
        public required Kind Kind { get; init; }
        /// <summary>The registers that belong to this depth.</summary>
        public int Home { get; set; }
        /// <summary>Where the value is now: at home, or in a variable.</summary>
        public int Reg { get; set; }
        public int Width { get; init; } = 1;
        /// <summary>The type for which the register is canonical. Void: not known.</summary>
        public DType Repr { get; init; }
        /// <summary>Static type of a reference or struct. For Local: the type that it points to.</summary>
        public TypeReference? Type { get; set; }
        /// <summary>The register holds the address of a large struct.</summary>
        public bool InMemory { get; init; }
        public bool IsThis { get; init; }
        /* Local: address of a variable that is in registers */
        public Var? Var { get; init; }
        public int Offset { get; init; }
        /* Values known now */
        public ulong? Const { get; init; }
        public string? Literal { get; init; }
        public FieldDefinition? Token { get; init; }
    }

    /// <summary>An argument or local variable.</summary>
    private sealed class Var
    {
        public required int Id { get; init; }
        public required TypeReference Type { get; init; }
        public DType? Primitive { get; init; }
        public StructLayout? Struct { get; init; }
        public int Reg { get; set; }
        /// <summary>Memory: at this offset in the frame, or, if Pointer, where Reg points to.</summary>
        public bool InMemory { get; init; }
        public bool Pointer { get; init; }
        public int FrameOffset { get; set; }
        public IReadOnlyList<Leaf> Leaves => Struct?.Leaves ?? (IReadOnlyList<Leaf>)[new Leaf(0, Primitive!.Value)];
    }

    private readonly ModuleCompiler module;
    private readonly MethodDefinition method;
    private readonly Uses uses;
    private readonly Diagnostics diagnostics;
    private readonly HashSet<int> escaped = [];
    private bool restart;

    private Code code = new();
    private readonly List<Var> args = [], locals = [];
    private Var? result;
    private readonly List<Val> stack = [];
    private readonly Dictionary<Mono.Cecil.Cil.Instruction, int> labels = [];
    private readonly Dictionary<Mono.Cecil.Cil.Instruction, List<Val>> states = [];
    private readonly Dictionary<(int, string), int> buffers = [];
    private readonly List<(int Offset, int Size)> temps = [];
    private readonly List<int> frees = [];
    private int tempsUsed, frameSize, stackBase;
    private bool thisIsFixed;
    private TypeReference? constrained;
    /* The collector uses one more register, and keeps variables on the shadow stack. */
    private bool Collected => module.Collected;
    private int Limit => Collected ? ShadowStack.Stack : Frame;
    /* Stands for a reference whose type an instruction does not tell. */
    private readonly TypeReference anyReference;

    public MethodCompiler(ModuleCompiler module, MethodDefinition method, Uses uses, Diagnostics diagnostics)
    {
        this.module = module;
        this.method = method;
        this.uses = uses;
        this.diagnostics = diagnostics;
        anyReference = new ByReferenceType(module.Core("System.Byte"));
    }

    /// <summary>Returns null after an error.</summary>
    public Code? Compile()
    {
        if (!method.HasCode())
        {
            if (method.FullName == "System.String System.Object::ToString()")
                return ObjectToString();
            diagnostics.Add(Codes.Interop, $"{Names.Method(method)} has no body");
            return null;
        }
        module.Prepare(method);
        module.Inliner.Run(method);
        if (!MethodScanner.Scan(method, diagnostics))
        {
            /* Look for errors in what this method calls, too. */
            foreach (var i in method.Body.Instructions)
            {
                try
                {
                    if (i.Operand is MethodReference r && MethodScanner.Method(r) is { } d && d.HasCode() && !d.HasGenericParameters && !d.DeclaringType.HasGenericParameters)
                        module.Function(d);
                }
                catch (CilException)
                {
                }
            }
            return null;
        }
        SequencePoint[] points = module.Lines == null ? [] : SourceLines.Points(method);
        Mono.Cecil.Cil.Instruction? at = null;
        try
        {
            do
            {
                restart = false;
                at = null;
                Reset();
                code.Point = SourceLines.At(points, 0);
                int prologue = Prologue();
                PrepareHandlers();
                bool reachable = true;
                foreach (var i in method.Body.Instructions)
                {
                    at = i;
                    code.Point = SourceLines.At(points, i.Offset);
                    if (labels.TryGetValue(i, out int label))
                    {
                        if (reachable)
                        {
                            Flush();
                            Record(i);
                        }
                        stack.Clear();
                        if (states.TryGetValue(i, out var state))
                            stack.AddRange(state.Select(v => Copy(v)));
                        code.Mark(label);
                        reachable = true;
                    }
                    else if (!reachable)
                        continue;
                    tempsUsed = 0;
                    EnterTry(i);
                    reachable = Translate(i);
                }
                EmitLandings(points);
                Epilogue(prologue);
            } while (restart);
            return code;
        }
        catch (CilException e)
        {
            diagnostics.Add(e.Code, e.Message, method, at);
        }
        catch (OverflowException)
        {
            diagnostics.Add(Codes.Layout, "a type is too large", method, at);
        }
        return null;
    }

    /* Returns the name in front of the virtual table. */
    private static Code ObjectToString()
    {
        var c = new Code();
        c.Emit(Ins.Load(DType.MemPtr, 0, 16));
        c.Emit(Ins.Load(DType.MemPtr, 16, 0, -8));
        c.Emit(Ins.Ret(0));
        return c;
    }

    /* ---- Frame ------------------------------------------------------------- */

    private void Reset()
    {
        code = new Code();
        args.Clear();
        locals.Clear();
        stack.Clear();
        labels.Clear();
        states.Clear();
        buffers.Clear();
        temps.Clear();
        frees.Clear();
        frameSize = Collected ? ShadowStack.HeaderSize : 0;
        uses.Calls.Clear();
        uses.Virtuals.Clear();
        uses.Types.Clear();
        thisIsFixed = method.HasThis && !method.DeclaringType.IsValueType;
        foreach (var i in method.Body.Instructions)
        {
            if (i.Operand is Mono.Cecil.Cil.Instruction target)
                Label(target);
            else if (i.Operand is Mono.Cecil.Cil.Instruction[] targets)
                foreach (var t in targets)
                    Label(t);
            else if (i.Operand is ParameterDefinition p && p == method.Body.ThisParameter
                     && i.OpCode.Code is CecilCode.Starg or CecilCode.Starg_S or CecilCode.Ldarga or CecilCode.Ldarga_S)
                thisIsFixed = false;
        }
        FindTries();
    }

    private void Label(Mono.Cecil.Cil.Instruction target)
    {
        if (!labels.ContainsKey(target))
            labels[target] = code.NewLabel();
    }

    private int AllocateFrame(TypeReference type, int minimum = 0)
    {
        int at = Types.Align(frameSize, 8);
        frameSize = checked(at + Math.Max(minimum, Types.SizeOf(type).Size));
        AddReferences(at, type);
        return at;
    }

    private void AddReferences(int at, TypeReference type)
    {
        if (Collected)
            foreach (int offset in Types.References(type))
                code.References.Add(at + offset);
    }

    /* Space for one instruction, shared with the next ones. */
    private int Temp(TypeReference type)
    {
        int size = Types.SizeOf(type).Size;
        if (tempsUsed == temps.Count)
            temps.Add((0, -1));
        if (temps[tempsUsed].Size < size)
            temps[tempsUsed] = (AllocateFrame(type), size);
        else
            AddReferences(temps[tempsUsed].Offset, type);
        return temps[tempsUsed++].Offset;
    }

    private Var MakeVar(int id, TypeReference type, bool pointer)
    {
        DType? p = Types.Primitive(type);
        StructLayout? s = p == null ? Types.Struct(type) : null;
        bool memory = escaped.Contains(id) || s is { IsSmall: false };
        return new Var { Id = id, Type = type.Strip(), Primitive = p, Struct = s, InMemory = memory, Pointer = memory && pointer && s != null };
    }

    private int Prologue()
    {
        int start = code.Count;
        for (int i = 0; i < 4 && !Collected; i++)
            code.Emit(Ins.Nop()); /* allocation of the frame, see Epilogue */
        int next = First, incoming = 0, id = 0;
        bool hidden = Types.Primitive(method.ReturnType) == null;
        int count = method.Parameters.Count + (method.HasThis ? 1 : 0) + (hidden ? 1 : 0);

        int Place(int width)
        {
            int at = next;
            next += width;
            if (next > Limit)
                throw TooManyRegisters();
            return at;
        }

        void Receive(Var v, DType type)
        {
            int index = incoming++, from = index;
            if (count > 16 && index >= 15)
            {
                code.Emit(Ins.Load(type, 15, S0, checked((short)((index - 15) * 8))));
                from = S0;
            }
            if (v.Struct != null && !v.Pointer)
            {
                /* A small struct comes as a pointer to a copy. */
                v.Reg = Place(v.Struct.Leaves.Count);
                for (int i = 0; i < v.Struct.Leaves.Count; i++)
                {
                    (int p, short offset) = Near(from, v.Struct.Leaves[i].Offset);
                    code.Emit(Ins.Load(v.Struct.Leaves[i].Type, (byte)p, (byte)(v.Reg + i), offset));
                }
            }
            else if (v.InMemory && !v.Pointer)
            {
                v.FrameOffset = AllocateFrame(v.Type, 8);
                (int p, short offset) = Near(Frame, v.FrameOffset);
                code.Emit(Ins.Store(type, (byte)p, (byte)from, offset));
            }
            else
            {
                v.Reg = Place(1);
                code.Emit(Ins.Mov((byte)from, (byte)v.Reg));
            }
        }

        if (method.HasThis)
        {
            TypeReference type = method.DeclaringType.IsValueType ? new ByReferenceType(method.DeclaringType) : method.DeclaringType;
            args.Add(MakeVar(id++, type, true));
            Receive(args[0], DType.MemPtr);
        }
        if (hidden)
        {
            result = MakeVar(-1, new ByReferenceType(method.ReturnType), true);
            Receive(result, DType.MemPtr);
        }
        foreach (ParameterDefinition p in method.Parameters)
        {
            Var v = MakeVar(id++, p.ParameterType, true);
            args.Add(v);
            Receive(v, v.Primitive ?? DType.MemPtr);
        }
        foreach (VariableDefinition l in method.Body.Variables)
        {
            Var v = MakeVar(id++, l.VariableType, false);
            locals.Add(v);
            if (v.InMemory)
                v.FrameOffset = AllocateFrame(v.Type);
            else
                v.Reg = Place(v.Leaves.Count);
        }
        PrepareTries(Place);
        stackBase = next;
        return start;
    }

    private void Epilogue(int prologue)
    {
        if (Collected)
        {
            /* A handler needs its frame, to find the end of the shadow stack again. */
            code.FrameSize = frameSize > ShadowStack.HeaderSize || tries.Count > 0 ? frameSize : 0;
            return;
        }
        if (frameSize == 0)
        {
            for (int i = 0; i < 4; i++)
                code.Remove(prologue + i);
            foreach (int i in frees)
                code.Remove(i);
            return;
        }
        code.Replace(prologue, Ins.Set(Frame, (ulong)frameSize));
        code.Replace(prologue + 1, Ins.Alloc(Frame, Frame));
        code.Replace(prologue + 2, Ins.JmpIf(Frame, false, 16));
        code.Replace(prologue + 3, Ins.CallSym(0, S0, (uint)OutOfMemory()));
    }

    private CilException TooManyRegisters() =>
        new(Codes.Registers, $"the method needs more than {Limit - First} registers for arguments, variables and temporaries; split it");

    /* ---- Evaluation stack -------------------------------------------------- */

    private static Val Copy(Val v, int? reg = null, int? home = null) => new()
    {
        Kind = v.Kind, Home = home ?? v.Home, Reg = reg ?? v.Reg, Width = v.Width, Repr = v.Repr, Type = v.Type, InMemory = v.InMemory,
        IsThis = v.IsThis, Var = v.Var, Offset = v.Offset, Const = v.Const, Literal = v.Literal, Token = v.Token
    };

    private int NextHome(int width = 1)
    {
        int home = stack.Count == 0 ? stackBase : stack[^1].Home + Math.Max(1, stack[^1].Width);
        return home + Math.Max(1, width) <= Limit ? home : throw TooManyRegisters();
    }

    private void Push(Val v)
    {
        v.Home = NextHome(v.Width);
        stack.Add(v);
    }

    /// <summary>Pushes a value that is in its home registers already.</summary>
    private Val PushNew(Kind kind, DType repr, TypeReference? type = null, ulong? constant = null, string? literal = null)
    {
        int home = NextHome();
        var v = new Val { Kind = kind, Reg = home, Repr = repr, Type = type, Const = constant, Literal = literal };
        Push(v);
        return v;
    }

    private static Kind KindOf(DType t) => t switch
    {
        DType.Int64 or DType.UInt64 => Kind.I8,
        DType.Single => Kind.R4,
        DType.Double => Kind.R8,
        DType.MemPtr => Kind.Ref,
        _ => Kind.I4
    };

    private void PushNew(TypeReference type) => PushNew(KindOf(Types.Primitive(type)!.Value), Types.Primitive(type)!.Value, ReferenceEquals(type, anyReference) ? null : type.Strip());

    private Val Pop()
    {
        if (stack.Count == 0)
            throw new CilException(Codes.Unsupported, "the CIL uses more values than there are on the stack");
        Val v = stack[^1];
        stack.RemoveAt(stack.Count - 1);
        return v;
    }

    private void Escape(Var v)
    {
        escaped.Add(v.Id);
        restart = true;
    }

    /// <summary>The register with a value that is not a struct. Addresses need memory from here on.</summary>
    private int Use(Val v)
    {
        if (v.Kind == Kind.Local)
            Escape(v.Var!);
        else if (v.Kind == Kind.Token)
            throw new CilException(Codes.Reflection, "ldtoken is only supported for array initialisers");
        return v.Reg;
    }

    private void Move(int from, int to, int count = 1)
    {
        for (int i = 0; i < count && from != to; i++)
            code.Emit(Ins.Mov((byte)(from + i), (byte)(to + i)));
    }

    private void GoHome(Val v)
    {
        Move(Use(v), v.Home, v.Width);
        v.Reg = v.Home;
    }

    private void Flush()
    {
        foreach (Val v in stack)
            GoHome(v);
    }

    /* Before a variable changes, its copies on the stack become independent. */
    private void Detach(Var variable)
    {
        if (variable.InMemory)
            return;
        foreach (Val v in stack)
            if (v.Kind != Kind.Local && v.Reg >= variable.Reg && v.Reg < variable.Reg + variable.Leaves.Count)
                GoHome(v);
    }

    /// <summary>Remembers the types on the stack for a branch target. All values are at home.</summary>
    private void Record(Mono.Cecil.Cil.Instruction target)
    {
        for (int i = 0; i < stack.Count; i++)
            if (joins.TryGetValue((target, i), out TypeReference? wanted))
                stack[i] = BoxFor(stack[i], wanted);
        if (!states.TryGetValue(target, out var known))
        {
            states[target] = stack.Select(v => new Val
            {
                Kind = v.Kind == Kind.Local ? Kind.Ref : v.Kind, Home = v.Home, Reg = v.Home, Width = v.Width, Type = v.Type, InMemory = v.InMemory
            }).ToList();
            return;
        }
        if (known.Count != stack.Count)
            throw new CilException(Codes.Unsupported, "branches join with different stacks");
        for (int i = 0; i < known.Count; i++)
        {
            Val a = known[i], b = stack[i];
            if (a.Home != b.Home || a.Width != b.Width || a.Kind != (b.Kind == Kind.Local ? Kind.Ref : b.Kind)
                || (a.Kind == Kind.Struct && a.Type!.FullName != b.Type!.FullName))
                throw new CilException(Codes.Unsupported, "branches join with different types on the stack");
            a.Type = Join(a.Type, b.Type, target, i);
        }
    }

    /// <summary>Type of the null literal.</summary>
    private sealed class NullType() : TypeReference("", "null", null, null);

    /* ---- Memory ------------------------------------------------------------ */

    /* Offsets in instructions have 16 bits. Uses S3 for larger ones. */
    private (int Register, short Offset) Near(int pointer, int offset)
    {
        if (offset is >= short.MinValue and <= short.MaxValue)
            return (pointer, (short)offset);
        AddOffset(pointer, offset, S3);
        return (S3, 0);
    }

    private void AddOffset(int pointer, int offset, int target)
    {
        if (offset == 0)
        {
            Move(pointer, target);
            return;
        }
        int scratch = target == pointer ? S3 : target;
        code.Emit(Ins.Set((byte)scratch, (ulong)offset));
        code.Emit(Ins.Math2(Math2Op.Add, DType.MemPtr, (byte)pointer, (byte)scratch, (byte)target));
    }

    /// <summary>Pushes the value of a type at pointer + offset.</summary>
    private void LoadFrom(int pointer, int offset, TypeReference type)
    {
        type = type.Strip();
        if (Types.Primitive(type) is { } p)
        {
            (int near, short rest) = Near(pointer, offset);
            code.Emit(Ins.Load(p, (byte)near, (byte)NextHome(), rest));
            PushNew(type);
            return;
        }
        StructLayout s = Types.Struct(type);
        if (s.IsSmall)
        {
            int home = NextHome(s.Leaves.Count);
            if (pointer >= home && pointer < home + s.Leaves.Count && s.Leaves.Count > 1)
            {
                code.Emit(Ins.Mov((byte)pointer, S2));
                pointer = S2;
            }
            for (int i = 0; i < s.Leaves.Count; i++)
            {
                (int near, short rest) = Near(pointer, offset + s.Leaves[i].Offset);
                code.Emit(Ins.Load(s.Leaves[i].Type, (byte)near, (byte)(home + i), rest));
            }
            Push(new Val { Kind = Kind.Struct, Reg = home, Width = s.Leaves.Count, Type = type });
        }
        else
        {
            int home = NextHome();
            AddOffset(pointer, offset, S2);
            if (!buffers.TryGetValue((home, type.FullName), out int buffer))
                buffers[(home, type.FullName)] = buffer = AllocateFrame(type);
            AddOffset(Frame, buffer, home);
            code.Emit(Ins.Set(S3, (ulong)s.Size));
            code.Emit(Ins.MemCpy(S2, (byte)home, S3));
            Push(new Val { Kind = Kind.Struct, Reg = home, Type = type, InMemory = true });
        }
    }

    /// <summary>Writes a value to pointer + offset. Keeps the pointer, unless it is S3.</summary>
    private void StoreTo(int pointer, int offset, TypeReference type, Val v)
    {
        if (Types.Primitive(type) is { } p)
        {
            int from = Convert(v, type, S0);
            (int near, short rest) = Near(pointer, offset);
            code.Emit(Ins.Store(p, (byte)near, (byte)from, rest));
            return;
        }
        StructLayout s = StructOf(v, type);
        if (v.InMemory)
        {
            AddOffset(pointer, offset, S2);
            code.Emit(Ins.Set(S3, (ulong)s.Size));
            code.Emit(Ins.MemCpy((byte)v.Reg, S2, S3));
            return;
        }
        for (int i = 0; i < s.Leaves.Count; i++)
        {
            (int near, short rest) = Near(pointer, offset + s.Leaves[i].Offset);
            code.Emit(Ins.Store(s.Leaves[i].Type, (byte)near, (byte)(v.Reg + i), rest));
        }
    }

    private static StructLayout StructOf(Val v, TypeReference type)
    {
        if (v.Kind != Kind.Struct || v.Type!.FullName != type.Strip().FullName)
            throw new CilException(Codes.Unsupported, $"a value of type {v.Type?.FullName ?? v.Kind.ToString()} is used as {type.FullName}");
        return Types.Struct(type);
    }

    private void Zero(int pointer, int offset, TypeReference type)
    {
        code.Emit(Ins.Set(S0, 0));
        var leaves = Types.Primitive(type) is { } p ? [new Leaf(0, p)] : Types.Struct(type).Leaves;
        foreach (Leaf l in leaves)
        {
            (int near, short rest) = Near(pointer, offset + l.Offset);
            code.Emit(Ins.Store(l.Type, (byte)near, S0, rest));
        }
    }

    /* ---- Variables --------------------------------------------------------- */

    private void LoadVar(Var v)
    {
        if (v.InMemory)
            LoadFrom(v.Pointer ? v.Reg : Frame, v.Pointer ? 0 : v.FrameOffset, v.Type);
        else
            PushLeaves(v.Reg, 0, v.Struct, v.Type, v.Type, thisIsFixed && args.Count > 0 && v == args[0]);
    }

    /// <summary>Pushes a part of a struct in registers, without a copy.</summary>
    private void PushLeaves(int register, int offset, StructLayout? layout, TypeReference type, TypeReference part, bool isThis = false)
    {
        int index = layout == null ? 0 : Math.Max(0, layout.Leaves.FindIndex(l => l.Offset == offset));
        if (Types.Primitive(part) is { } p)
            Push(new Val { Kind = KindOf(p), Reg = register + index, Repr = layout?.Leaves[index].Type ?? Types.Primitive(type)!.Value, Type = part.Strip(), IsThis = isThis });
        else
            Push(new Val { Kind = Kind.Struct, Reg = register + index, Width = Types.Struct(part).Leaves.Count, Type = part.Strip() });
    }

    private void StoreVar(Var v, Val value)
    {
        value = BoxFor(value, v.Type);
        if (v.InMemory)
            StoreTo(v.Pointer ? v.Reg : Frame, v.Pointer ? 0 : v.FrameOffset, v.Type, value);
        else
            StoreLeaves(v, 0, v.Type, value);
    }

    private void StoreLeaves(Var v, int offset, TypeReference type, Val value)
    {
        Detach(v);
        int target = v.Reg + (v.Struct == null ? 0 : Math.Max(0, v.Struct.Leaves.FindIndex(l => l.Offset == offset)));
        if (Types.Primitive(type) is null)
        {
            StructOf(value, type);
            Move(value.Reg, target, value.Width);
            return;
        }
        int from = Convert(value, type, target);
        if (from == target || (value.Reg == value.Home && from == value.Reg && code.TryRetarget(from, target)))
            return;
        Move(from, target);
    }

    private void PushAddress(Var v)
    {
        var type = new ByReferenceType(v.Type);
        if (!v.InMemory)
            Push(new Val { Kind = Kind.Local, Var = v, Type = v.Type });
        else if (v.Pointer)
            Push(new Val { Kind = Kind.Ref, Reg = v.Reg, Repr = DType.MemPtr, Type = type });
        else
        {
            AddOffset(Frame, v.FrameOffset, NextHome());
            PushNew(Kind.Ref, DType.MemPtr, type);
        }
    }

    /* ---- Conversions ------------------------------------------------------- */

    private static bool Fits(DType from, DType to) => from == to || (from, to) switch
    {
        (DType.UInt8, DType.Int16 or DType.UInt16 or DType.Int32 or DType.UInt32) => true,
        (DType.Int8, DType.Int16 or DType.Int32) => true,
        (DType.UInt16, DType.Int32 or DType.UInt32) => true,
        (DType.Int16, DType.Int32) => true,
        (DType.Int64, DType.UInt64) or (DType.UInt64, DType.Int64) => true,
        _ => false
    };

    /// <summary>
    /// Makes a value canonical for a variable, argument or field of a primitive type. Returns its
    /// register, or `scratch`, if a conversion was necessary.
    /// </summary>
    private int Convert(Val v, TypeReference type, int scratch)
    {
        DType to = Types.Primitive(type) ?? throw new CilException(Codes.Unsupported, $"a primitive value is used as {type.FullName}");
        int from = Use(v);
        Kind target = KindOf(to);
        if (NeedsBox(v, type))
            throw new CilException(Codes.StringAsObject, $"{v.Type!.FullName} cannot be used as {type.FullName} here");
        if (v.Type is ArrayType { ElementType: var e } && Types.IsBare(e) && type.Strip() is ArrayType { ElementType: var x } && Types.HoldsAny(x))
            throw new CilException(Codes.StringAsObject, $"{v.Type.FullName} cannot be used as {type.FullName}, because its elements are not in boxes; copy them");
        if (v.Kind == Kind.I8 && type.Strip() is FunctionPointerType)
            return from; /* made from a number */
        if (v.Kind is Kind.Ref or Kind.Local ? target is Kind.Ref : v.Kind == target && target is Kind.R4 or Kind.R8 or Kind.I8)
            return from;
        if (v.Kind == Kind.I4 && target == Kind.I4 && (Fits(v.Repr, to) || (v.Const is { } c && Isa.Canonical(to, c) == c)))
            return from;
        DType? source = v.Kind switch { Kind.I4 => DType.Int32, Kind.I8 => DType.Int64, Kind.R4 => DType.Single, Kind.R8 => DType.Double, _ => null };
        if (source == null || (v.Kind is Kind.R4 or Kind.R8) != (target is Kind.R4 or Kind.R8) || target == Kind.Ref)
            throw new CilException(Codes.Unsupported, $"a value of type {v.Type?.FullName ?? v.Kind.ToString()} is used as {type.FullName}");
        code.Emit(Ins.Cvt(source.Value, to, (byte)from, (byte)scratch));
        return scratch;
    }

    private void ConvertTop(DType to)
    {
        Val v = Pop();
        int from = Use(v), home = NextHome();
        Kind kind = KindOf(to);
        bool wide = kind == Kind.I8;
        if (wide && v is { Kind: Kind.Ref, Type: FunctionPointerType })
        {
            Push(new Val { Kind = kind, Reg = from, Repr = to });
            return;
        }
        if (v.Kind is not (Kind.I4 or Kind.I8 or Kind.R4 or Kind.R8))
            throw new CilException(Codes.Pointers, "the conversion of a reference to a number is not supported; use MemPtr");
        bool same = v.Kind switch
        {
            Kind.I4 when wide && to == DType.Int64 => v.Repr is not (DType.Void or DType.UInt32),
            Kind.I4 when wide => v.Repr is DType.UInt8 or DType.UInt16 or DType.UInt32,
            Kind.I4 when kind == Kind.I4 => to is DType.Int32 or DType.UInt32 || Fits(v.Repr, to),
            Kind.I8 => wide,
            Kind.R4 => to == DType.Single,
            Kind.R8 => to == DType.Double,
            _ => false
        };
        ulong? constant = v.Const is { } c && kind is Kind.I4 or Kind.I8
            ? v.Kind == Kind.I4 && to == DType.UInt64 ? (uint)c : v.Kind is Kind.R4 or Kind.R8 ? null : Isa.Canonical(to, c)
            : null;
        if (same)
        {
            Push(new Val { Kind = kind, Reg = from, Repr = wide ? to : v.Repr, Const = constant });
            return;
        }
        DType source = v.Kind switch
        {
            Kind.I4 => to == DType.UInt64 ? DType.UInt32 : DType.Int32,
            Kind.I8 => DType.Int64,
            Kind.R4 => DType.Single,
            _ => DType.Double
        };
        if (source.IsFloat() && kind == Kind.I4 && to.Size() < 4)
        {
            code.Emit(Ins.Cvt(source, DType.Int32, (byte)from, (byte)home));
            (source, from) = (DType.Int32, home);
        }
        code.Emit(Ins.Cvt(source, to, (byte)from, (byte)home));
        PushNew(kind, to, constant: constant);
    }

    private void ConvertUnsignedToDouble()
    {
        Val v = Pop();
        DType source = v.Kind switch
        {
            Kind.I4 => DType.UInt32,
            Kind.I8 => DType.UInt64,
            Kind.R4 => DType.Single,
            _ => DType.Double
        };
        code.Emit(Ins.Cvt(source, DType.Double, (byte)Use(v), (byte)NextHome()));
        PushNew(Kind.R8, DType.Double);
    }
}
