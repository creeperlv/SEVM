using Mono.Cecil;
using Mono.Cecil.Cil;
using Sevm.Format;
using CecilCode = Mono.Cecil.Cil.Code;
using Ins = Sevm.Format.Instruction;

namespace Sevm.Cil;

public sealed partial class MethodCompiler
{
    private static Var At(List<Var> list, int index) => list[index];
    private Var Argument(object operand) =>
        args[((ParameterDefinition)operand) == method.Body.ThisParameter ? 0 : ((ParameterDefinition)operand).Index + (method.HasThis ? 1 : 0)];
    private Var Local(object operand) => locals[((VariableDefinition)operand).Index];

    /// <summary>Returns whether the next instruction can be reached from this one.</summary>
    private bool Translate(Mono.Cecil.Cil.Instruction i)
    {
        CecilCode op = i.OpCode.Code;
        switch (op)
        {
            case CecilCode.Nop or CecilCode.Break or CecilCode.Tail or CecilCode.Readonly or CecilCode.Unaligned:
                break;

            /* Constants */
            case CecilCode.Ldnull:
                code.Emit(Ins.Set((byte)NextHome(), 0));
                PushNew(Kind.Ref, DType.MemPtr, new NullType(), constant: 0);
                break;
            case >= CecilCode.Ldc_I4_M1 and <= CecilCode.Ldc_I4_8:
                PushConstant(Kind.I4, DType.Int32, (ulong)(long)(op - CecilCode.Ldc_I4_0));
                break;
            case CecilCode.Ldc_I4_S:
                PushConstant(Kind.I4, DType.Int32, (ulong)(long)(sbyte)i.Operand);
                break;
            case CecilCode.Ldc_I4:
                PushConstant(Kind.I4, DType.Int32, (ulong)(long)(int)i.Operand);
                break;
            case CecilCode.Ldc_I8:
                PushConstant(Kind.I8, DType.Int64, (ulong)(long)i.Operand);
                break;
            case CecilCode.Ldc_R4:
                PushConstant(Kind.R4, DType.Single, BitConverter.SingleToUInt32Bits((float)i.Operand));
                break;
            case CecilCode.Ldc_R8:
                PushConstant(Kind.R8, DType.Double, BitConverter.DoubleToUInt64Bits((double)i.Operand));
                break;
            case CecilCode.Ldstr:
                code.Emit(Ins.LoadSym((byte)NextHome(), (uint)module.Literal((string)i.Operand)));
                PushNew(Kind.Ref, DType.MemPtr, module.Core("System.String"), literal: (string)i.Operand);
                break;
            case CecilCode.Sizeof:
                PushConstant(Kind.I4, DType.Int32, (ulong)Types.SizeOf((TypeReference)i.Operand).Size);
                break;
            case CecilCode.Ldtoken:
                Push(new Val { Kind = Kind.Token, Token = MethodScanner.Field((FieldReference)i.Operand) });
                break;

            /* Variables */
            case >= CecilCode.Ldarg_0 and <= CecilCode.Ldarg_3:
                LoadVar(At(args, op - CecilCode.Ldarg_0));
                break;
            case CecilCode.Ldarg or CecilCode.Ldarg_S:
                LoadVar(Argument(i.Operand));
                break;
            case CecilCode.Ldarga or CecilCode.Ldarga_S:
                PushAddress(Argument(i.Operand));
                break;
            case CecilCode.Starg or CecilCode.Starg_S:
                StoreVar(Argument(i.Operand), Pop());
                break;
            case >= CecilCode.Ldloc_0 and <= CecilCode.Ldloc_3:
                LoadVar(At(locals, op - CecilCode.Ldloc_0));
                break;
            case CecilCode.Ldloc or CecilCode.Ldloc_S:
                LoadVar(Local(i.Operand));
                break;
            case CecilCode.Ldloca or CecilCode.Ldloca_S:
                PushAddress(Local(i.Operand));
                break;
            case >= CecilCode.Stloc_0 and <= CecilCode.Stloc_3:
                StoreVar(At(locals, op - CecilCode.Stloc_0), Pop());
                break;
            case CecilCode.Stloc or CecilCode.Stloc_S:
                StoreVar(Local(i.Operand), Pop());
                break;
            case CecilCode.Dup:
                Duplicate();
                break;
            case CecilCode.Pop:
                Pop();
                break;

            /* Arithmetic */
            case CecilCode.Add: Binary(Math2Op.Add); break;
            case CecilCode.Sub: Binary(Math2Op.Sub); break;
            case CecilCode.Mul: Binary(Math2Op.Mul); break;
            case CecilCode.Div: Binary(Math2Op.Div); break;
            case CecilCode.Div_Un: Binary(Math2Op.Div, true); break;
            case CecilCode.Rem: Binary(Math2Op.Mod); break;
            case CecilCode.Rem_Un: Binary(Math2Op.Mod, true); break;
            case CecilCode.And: Binary(Math2Op.And); break;
            case CecilCode.Or: Binary(Math2Op.Or); break;
            case CecilCode.Xor: Binary(Math2Op.Xor); break;
            case CecilCode.Shl: Shift(Math2Op.Shl, false); break;
            case CecilCode.Shr: Shift(Math2Op.Shr, false); break;
            case CecilCode.Shr_Un: Shift(Math2Op.Shr, true); break;
            case CecilCode.Neg: Unary(Math1Op.Neg); break;
            case CecilCode.Not: Unary(Math1Op.Not); break;

            case CecilCode.Conv_I1: ConvertTop(DType.Int8); break;
            case CecilCode.Conv_I2: ConvertTop(DType.Int16); break;
            case CecilCode.Conv_I4: ConvertTop(DType.Int32); break;
            case CecilCode.Conv_I8 or CecilCode.Conv_I or CecilCode.Conv_Ovf_I or CecilCode.Conv_Ovf_U: ConvertTop(DType.Int64); break;
            case CecilCode.Conv_U1: ConvertTop(DType.UInt8); break;
            case CecilCode.Conv_U2: ConvertTop(DType.UInt16); break;
            case CecilCode.Conv_U4: ConvertTop(DType.UInt32); break;
            case CecilCode.Conv_U8 or CecilCode.Conv_U or CecilCode.Conv_Ovf_I_Un or CecilCode.Conv_Ovf_U_Un: ConvertTop(DType.UInt64); break;
            case CecilCode.Conv_R4: ConvertTop(DType.Single); break;
            case CecilCode.Conv_R8: ConvertTop(DType.Double); break;
            case CecilCode.Conv_R_Un: ConvertUnsignedToDouble(); break;

            /* Comparison and branches */
            case CecilCode.Ceq: Compare(CmpOp.Eq, false); break;
            case CecilCode.Cgt: Compare(CmpOp.Gt, false); break;
            case CecilCode.Cgt_Un: Compare(CmpOp.Gt, true); break;
            case CecilCode.Clt: Compare(CmpOp.Lt, false); break;
            case CecilCode.Clt_Un: Compare(CmpOp.Lt, true); break;
            case CecilCode.Beq or CecilCode.Beq_S: Branch(i, CmpOp.Eq, false); break;
            case CecilCode.Bne_Un or CecilCode.Bne_Un_S: Branch(i, CmpOp.Neq, false); break;
            case CecilCode.Bge or CecilCode.Bge_S: Branch(i, CmpOp.Gte, false); break;
            case CecilCode.Bge_Un or CecilCode.Bge_Un_S: Branch(i, CmpOp.Gte, true); break;
            case CecilCode.Bgt or CecilCode.Bgt_S: Branch(i, CmpOp.Gt, false); break;
            case CecilCode.Bgt_Un or CecilCode.Bgt_Un_S: Branch(i, CmpOp.Gt, true); break;
            case CecilCode.Ble or CecilCode.Ble_S: Branch(i, CmpOp.Lte, false); break;
            case CecilCode.Ble_Un or CecilCode.Ble_Un_S: Branch(i, CmpOp.Lte, true); break;
            case CecilCode.Blt or CecilCode.Blt_S: Branch(i, CmpOp.Lt, false); break;
            case CecilCode.Blt_Un or CecilCode.Blt_Un_S: Branch(i, CmpOp.Lt, true); break;
            case CecilCode.Brtrue or CecilCode.Brtrue_S: BranchIf(i, false); break;
            case CecilCode.Brfalse or CecilCode.Brfalse_S: BranchIf(i, true); break;
            case CecilCode.Br or CecilCode.Br_S:
                JumpTo((Mono.Cecil.Cil.Instruction)i.Operand);
                return false;
            case CecilCode.Switch:
                Switch((Mono.Cecil.Cil.Instruction[])i.Operand);
                break;
            case CecilCode.Ret:
                Return();
                return false;

            /* Exceptions */
            case CecilCode.Throw:
                Throw();
                return false;
            case CecilCode.Rethrow:
                Rethrow(i);
                return false;
            case CecilCode.Leave or CecilCode.Leave_S:
                Leave(i);
                return false;
            case CecilCode.Endfinally:
                EndFinally(i);
                return false;
            case CecilCode.Endfilter:
                EndFilter(i);
                return false;

            /* Fields */
            case CecilCode.Ldfld: LoadField(MethodScanner.Field((FieldReference)i.Operand)); break;
            case CecilCode.Ldflda: LoadFieldAddress(MethodScanner.Field((FieldReference)i.Operand)); break;
            case CecilCode.Stfld: StoreField(MethodScanner.Field((FieldReference)i.Operand)); break;
            case CecilCode.Ldsfld:
                code.Emit(Ins.LoadSym(S1, (uint)Static((FieldReference)i.Operand)));
                LoadFrom(S1, 0, MethodScanner.Field((FieldReference)i.Operand).FieldType);
                break;
            case CecilCode.Ldsflda:
                code.Emit(Ins.LoadSym((byte)NextHome(), (uint)Static((FieldReference)i.Operand)));
                PushNew(Kind.Ref, DType.MemPtr, new ByReferenceType(((FieldReference)i.Operand).FieldType));
                break;
            case CecilCode.Stsfld: StoreStatic(MethodScanner.Field((FieldReference)i.Operand)); break;

            /* Values at an address */
            case CecilCode.Ldobj: LoadIndirect((TypeReference)i.Operand); break;
            case CecilCode.Stobj: StoreIndirect((TypeReference)i.Operand); break;
            case CecilCode.Cpobj:
                LoadIndirect((TypeReference)i.Operand);
                StoreIndirect((TypeReference)i.Operand);
                break;
            case CecilCode.Initobj: Initialize((TypeReference)i.Operand); break;
            case >= CecilCode.Ldind_I1 and <= CecilCode.Ldind_Ref: LoadIndirect(Element(op - CecilCode.Ldind_I1)); break;
            case CecilCode.Stind_Ref: StoreIndirect(null); break;
            case CecilCode.Stind_I1: StoreIndirect(Element(0)); break;
            case CecilCode.Stind_I2: StoreIndirect(Element(2)); break;
            case CecilCode.Stind_I4: StoreIndirect(Element(4)); break;
            case CecilCode.Stind_I8: StoreIndirect(Element(6)); break;
            case CecilCode.Stind_I: StoreIndirect(Element(7)); break;
            case CecilCode.Stind_R4: StoreIndirect(Element(8)); break;
            case CecilCode.Stind_R8: StoreIndirect(Element(9)); break;

            /* Arrays */
            case CecilCode.Newarr: NewArray((TypeReference)i.Operand); break;
            case CecilCode.Ldlen: LoadLength(); break;
            case CecilCode.Ldelema: LoadElementAddress((TypeReference)i.Operand); break;
            case CecilCode.Ldelem_Any: LoadElement((TypeReference)i.Operand); break;
            case >= CecilCode.Ldelem_I1 and <= CecilCode.Ldelem_Ref: LoadElement(Element(op - CecilCode.Ldelem_I1)); break;
            case CecilCode.Stelem_Any: StoreElement((TypeReference)i.Operand); break;
            case CecilCode.Stelem_I: StoreElement(Element(7)); break;
            case CecilCode.Stelem_I1: StoreElement(Element(0)); break;
            case CecilCode.Stelem_I2: StoreElement(Element(2)); break;
            case CecilCode.Stelem_I4: StoreElement(Element(4)); break;
            case CecilCode.Stelem_I8: StoreElement(Element(6)); break;
            case CecilCode.Stelem_R4: StoreElement(Element(8)); break;
            case CecilCode.Stelem_R8: StoreElement(Element(9)); break;
            case CecilCode.Stelem_Ref: StoreElement(null); break;

            /* Calls */
            case CecilCode.Constrained: constrained = (TypeReference)i.Operand; break;
            case CecilCode.Call: Call(MethodScanner.Method((MethodReference)i.Operand), false); break;
            case CecilCode.Callvirt: Call(MethodScanner.Method((MethodReference)i.Operand), true); break;
            case CecilCode.Calli: CallPointer((CallSite)i.Operand); break;
            case CecilCode.Ldvirtftn: Pop(); break; /* NewDelegate looks at the instruction before it */
            case CecilCode.Ldftn when MethodScanner.IsDelegateNext(i): break;
            case CecilCode.Ldftn: LoadFunction(MethodScanner.Method((MethodReference)i.Operand)); break;
            case CecilCode.Newobj: New(MethodScanner.Method((MethodReference)i.Operand), i.Previous); break;

            /* Types */
            case CecilCode.Box when IsNullCheck(i): PushConstant(Kind.I8, DType.Int64, 1); break;
            case CecilCode.Box: Box((TypeReference)i.Operand); break;
            case CecilCode.Unbox: Unbox((TypeReference)i.Operand, false); break;
            case CecilCode.Unbox_Any: Unbox((TypeReference)i.Operand, true); break;
            case CecilCode.Isinst: TypeTest((TypeReference)i.Operand, false); break;
            case CecilCode.Castclass: TypeTest((TypeReference)i.Operand, true); break;

            default:
                throw new CilException(Codes.Unsupported, $"the CIL instruction {i.OpCode.Name} is not supported");
        }
        return true;
    }

    /* The order of ldind.*, ldelem.*: i1 u1 i2 u2 i4 u4 i8 i r4 r8 ref. */
    private TypeReference Element(int index)
    {
        string[] names = ["SByte", "Byte", "Int16", "UInt16", "Int32", "UInt32", "Int64", "Int64", "Single", "Double"];
        return index < names.Length ? module.Core("System." + names[index]) : anyReference;
    }

    private void PushConstant(Kind kind, DType repr, ulong value)
    {
        code.Emit(Ins.Set((byte)NextHome(), value));
        PushNew(kind, repr, constant: value);
    }

    private void Duplicate()
    {
        Val v = stack[^1];
        if (v.InMemory)
        {
            LoadFrom(v.Reg, 0, v.Type!);
            return;
        }
        Push(Copy(v));
    }

    /* ---- Arithmetic -------------------------------------------------------- */

    /// <summary>Makes two numbers the same kind, as .NET does.</summary>
    private Kind Balance(ref Val a, ref Val b)
    {
        Kind kind = (a.Kind, b.Kind) switch
        {
            (Kind.I4, Kind.I4) => Kind.I4,
            (Kind.I4 or Kind.I8, Kind.I4 or Kind.I8) => Kind.I8,
            (Kind.R4, Kind.R4) => Kind.R4,
            (Kind.R4 or Kind.R8, Kind.R4 or Kind.R8) => Kind.R8,
            _ => throw new CilException(Codes.Pointers, $"arithmetic with {Describe(a)} and {Describe(b)} is not supported")
        };
        a = Extend(a, kind, S0);
        b = Extend(b, kind, S1);
        return kind;
    }

    private static string Describe(Val v) => v.Type?.FullName ?? v.Kind switch
    {
        Kind.I4 => "int", Kind.I8 => "long", Kind.R4 => "float", Kind.R8 => "double", _ => "a reference"
    };

    private Val Extend(Val v, Kind kind, int scratch)
    {
        if (v.Kind == kind)
            return v;
        (DType from, DType to) = kind == Kind.I8 ? (DType.Int32, DType.Int64) : (DType.Single, DType.Double);
        code.Emit(Ins.Cvt(from, to, (byte)v.Reg, (byte)scratch));
        return new Val { Kind = kind, Home = v.Home, Reg = scratch, Repr = to };
    }

    private static DType TypeOf(Kind kind, bool unsigned) => kind switch
    {
        Kind.I4 => unsigned ? DType.UInt32 : DType.Int32,
        Kind.I8 => unsigned ? DType.UInt64 : DType.Int64,
        Kind.R4 => DType.Single,
        Kind.R8 => DType.Double,
        _ => DType.UInt64
    };

    private void Binary(Math2Op op, bool unsigned = false)
    {
        Val b = Pop(), a = Pop();
        Kind kind = Balance(ref a, ref b);
        DType type = TypeOf(kind, unsigned);
        if (!Isa.IsLegal(op, type))
            throw new CilException(Codes.Unsupported, $"{op} with {type} is not supported");
        code.Emit(Ins.Math2(op, type, (byte)a.Reg, (byte)b.Reg, (byte)NextHome()));
        PushNew(kind, type);
    }

    private void Shift(Math2Op op, bool unsigned)
    {
        Val b = Pop(), a = Pop();
        if (a.Kind is not (Kind.I4 or Kind.I8) || b.Kind is not (Kind.I4 or Kind.I8))
            throw new CilException(Codes.Unsupported, $"a shift of {Describe(a)} is not supported");
        DType type = TypeOf(a.Kind, unsigned);
        code.Emit(Ins.Math2(op, type, (byte)a.Reg, (byte)b.Reg, (byte)NextHome()));
        PushNew(a.Kind, type);
    }

    private void Unary(Math1Op op)
    {
        Val a = Pop();
        DType type = TypeOf(a.Kind, false);
        if (a.Kind > Kind.R8 || !Isa.IsLegal(op, type))
            throw new CilException(Codes.Unsupported, $"{op} of {Describe(a)} is not supported");
        code.Emit(Ins.Math1(op, type, (byte)a.Reg, (byte)NextHome()));
        PushNew(a.Kind, type);
    }

    /* ---- Comparison and branches ------------------------------------------- */

    /// <summary>
    /// Compares into `target`. Returns true if the result is inverted: "unsigned" comparisons of
    /// floats are true for NaN, so they are the opposite of the opposite comparison.
    /// </summary>
    private bool EmitCompare(CmpOp op, bool unsigned, Val a, Val b, int target)
    {
        DType type;
        if (a.Kind is Kind.Ref or Kind.Local || b.Kind is Kind.Ref or Kind.Local)
        {
            if (a.Kind is not (Kind.Ref or Kind.Local or Kind.I8) || b.Kind is not (Kind.Ref or Kind.Local or Kind.I8))
                throw new CilException(Codes.Unsupported, $"the comparison of {Describe(a)} with {Describe(b)} is not supported");
            Use(a);
            Use(b);
            if (op is CmpOp.Eq or CmpOp.Neq && MayBeSameContent(a, b))
            {
                CompareContent(a, b, target);
                return op == CmpOp.Neq;
            }
            type = DType.UInt64;
        }
        else
            type = TypeOf(Balance(ref a, ref b), unsigned);
        bool invert = unsigned && type.IsFloat();
        if (invert)
        {
            op = op switch { CmpOp.Lt => CmpOp.Gte, CmpOp.Lte => CmpOp.Gt, CmpOp.Gt => CmpOp.Lte, CmpOp.Gte => CmpOp.Lt, _ => op };
        }
        code.Emit(Ins.Cmp(op, type, (byte)a.Reg, (byte)b.Reg, (byte)target));
        return invert;
    }

    private void Compare(CmpOp op, bool unsigned)
    {
        Val b = Pop(), a = Pop();
        int home = NextHome();
        if (EmitCompare(op, unsigned, a, b, home))
        {
            code.Emit(Ins.Set(S1, 0));
            code.Emit(Ins.Cmp(CmpOp.Eq, DType.UInt8, (byte)home, S1, (byte)home));
        }
        PushNew(Kind.I4, DType.UInt8);
    }

    private void Branch(Mono.Cecil.Cil.Instruction i, CmpOp op, bool unsigned)
    {
        var target = (Mono.Cecil.Cil.Instruction)i.Operand;
        Val b = Pop(), a = Pop();
        Flush();
        if (joins.Keys.Any(j => j.Item1 == target))
        {
            /* Record puts values into boxes. These may be copies of them. */
            GoHome(b);
            GoHome(a);
        }
        Record(target);
        bool invert = EmitCompare(op, unsigned, a, b, S0);
        code.JumpIf(S0, invert, labels[target]);
    }

    private void BranchIf(Mono.Cecil.Cil.Instruction i, bool ifZero)
    {
        var target = (Mono.Cecil.Cil.Instruction)i.Operand;
        Val v = Pop();
        if (v.Kind is not (Kind.I4 or Kind.I8 or Kind.Ref or Kind.Local))
            throw new CilException(Codes.Unsupported, $"a branch on {Describe(v)} is not supported");
        int register = Use(v);
        Flush();
        Record(target);
        code.JumpIf(register, ifZero, labels[target]);
    }

    private void JumpTo(Mono.Cecil.Cil.Instruction target)
    {
        Flush();
        Record(target);
        code.Jump(labels[target]);
    }

    private void Switch(Mono.Cecil.Cil.Instruction[] targets)
    {
        Val v = Pop();
        if (v.Kind != Kind.I4)
            throw new CilException(Codes.Unsupported, $"a switch on {Describe(v)} is not supported");
        Flush();
        foreach (var t in targets)
            Record(t);
        int done = code.NewLabel();

        /* Binary search over [low, high). */
        void Search(int low, int high)
        {
            if (high - low <= 3)
            {
                for (int k = low; k < high; k++)
                {
                    code.Emit(Ins.Set(S1, (ulong)k));
                    code.Emit(Ins.Cmp(CmpOp.Eq, DType.UInt32, (byte)v.Reg, S1, S0));
                    code.JumpIf(S0, false, labels[targets[k]]);
                }
                code.Jump(done);
                return;
            }
            int middle = (low + high) / 2, left = code.NewLabel();
            code.Emit(Ins.Set(S1, (ulong)middle));
            code.Emit(Ins.Cmp(CmpOp.Lt, DType.UInt32, (byte)v.Reg, S1, S0));
            code.JumpIf(S0, false, left);
            Search(middle, high);
            code.Mark(left);
            Search(low, middle);
        }

        Search(0, targets.Length);
        code.Mark(done);
    }

    private void Return()
    {
        int register = 0;
        if (!method.ReturnType.IsVoid())
        {
            Val v = BoxFor(Pop(), method.ReturnType);
            if (result != null)
                StoreTo(result.Reg, 0, method.ReturnType, v);
            else
                register = Convert(v, method.ReturnType, S0);
        }
        if (!Collected)
            frees.Add(code.Emit(Ins.Free(Frame)));
        if (method.ReturnType.IsVoid() || result != null)
            code.Emit(Ins.Ret(0));
        else
            code.Emit(Ins.Ret((byte)register));
    }

    /* ---- Fields ------------------------------------------------------------ */

    private void LoadField(FieldDefinition f)
    {
        if (f.IsStatic)
            throw new CilException(Codes.Unsupported, $"the instance access to the static field {f.FullName} is not supported");
        Val o = Pop();
        int offset = Types.FieldOffset(f);
        if (o.Kind == Kind.Local)
            PushLeaves(o.Var!.Reg, o.Offset + offset, o.Var.Struct, o.Var.Type, f.FieldType);
        else if (o.Kind == Kind.Struct && !o.InMemory)
        {
            PushLeaves(o.Reg, offset, StructOf(o, f.DeclaringType), o.Type!, f.FieldType);
            if (o.Reg == o.Home)
                GoHome(stack[^1]);
        }
        else if (o.Kind is Kind.Ref or Kind.Struct)
            LoadFrom(o.Reg, offset, f.FieldType);
        else
            throw new CilException(Codes.Unsupported, $"{f.FullName} is read from {Describe(o)}");
    }

    private void LoadFieldAddress(FieldDefinition f)
    {
        Val o = Pop();
        int offset = Types.FieldOffset(f);
        if (o.Kind == Kind.Local)
        {
            Push(new Val { Kind = Kind.Local, Var = o.Var, Offset = o.Offset + offset, Type = f.FieldType.Strip() });
            return;
        }
        if (o.Kind != Kind.Ref)
            throw new CilException(Codes.Unsupported, $"the address of {f.FullName} is taken from {Describe(o)}");
        AddOffset(o.Reg, offset, NextHome());
        PushNew(Kind.Ref, DType.MemPtr, new ByReferenceType(f.FieldType));
    }

    private void StoreField(FieldDefinition f)
    {
        Val v = BoxFor(Pop(), f.FieldType), o = Pop();
        int offset = Types.FieldOffset(f);
        if (o.Kind == Kind.Local)
            StoreLeaves(o.Var!, o.Offset + offset, f.FieldType, v);
        else if (o.Kind == Kind.Ref)
            StoreTo(o.Reg, offset, f.FieldType, v);
        else
            throw new CilException(Codes.Unsupported, $"{f.FullName} is written to {Describe(o)}");
    }

    private int Static(FieldReference r)
    {
        FieldDefinition f = MethodScanner.Field(r);
        if (!f.IsStatic)
            throw new CilException(Codes.Unsupported, $"the static access to the field {f.FullName} is not supported");
        if (f.Attribute("Import") is { } import)
            return module.Import(import, f.Name, SymbolType.Global);
        Triggers(f.DeclaringType);
        return module.Field(f);
    }

    /// <summary>The static constructor of this type must run before this method.</summary>
    private void Triggers(TypeDefinition t)
    {
        if (ModuleCompiler.StaticConstructor(t) is not { } c || c == method)
            return;
        uses.Types.Add(t);
        module.Function(c);
    }

    private void StoreStatic(FieldDefinition f)
    {
        Val v = BoxFor(Pop(), f.FieldType);
        if (f.Attribute("ReadOnly") == null || f.Attribute("Import") != null)
        {
            int symbol = Static(f);
            code.Emit(Ins.LoadSym(S1, (uint)symbol));
            StoreTo(S1, 0, f.FieldType, v);
            return;
        }
        if (method != ModuleCompiler.StaticConstructor(f.DeclaringType) || (v.Const == null && v.Literal == null) || Types.Primitive(f.FieldType) == null)
            throw new CilException(Codes.Interop, $"the [SevmReadOnly] field {Names.Field(f)} needs a constant as its only value");
        if (v.Literal != null)
            module.Initialize(f, v.Literal);
        else
            module.Initialize(f, v.Const!.Value);
        code.DropConstant(v.Reg);
    }

    /* ---- Values at an address ---------------------------------------------- */

    /// <summary>Whether an access to a variable in registers matches its content. If not, the variable moves to memory.</summary>
    private bool Matches(Val address, TypeReference type)
    {
        if (Types.Primitive(type) is { } p)
        {
            if (Types.Primitive(address.Type!) is { } q && q.Size() == p.Size() && KindOf(p) == KindOf(q))
                return true;
        }
        else if (address.Type!.FullName == type.Strip().FullName)
            return true;
        Escape(address.Var!);
        return false;
    }

    private void LoadIndirect(TypeReference type)
    {
        Val a = Pop();
        if (a.Kind == Kind.Local)
        {
            bool known = Matches(a, type);
            PushLeaves(a.Var!.Reg, a.Offset, a.Var.Struct, a.Var.Type, known ? a.Type! : type);
            /* ldind.u1 of an sbyte and similar */
            Val v = stack[^1];
            if (known && v.Kind == Kind.I4 && Types.Primitive(type) is { } p && p.Size() < 4)
                ConvertTop(p);
            return;
        }
        if (a.Kind != Kind.Ref)
            throw new CilException(Codes.Unsupported, $"{Describe(a)} is used as an address");
        LoadFrom(a.Reg, 0, Any(type, a.Type));
    }

    /* ldind.ref does not name the type of the reference. */
    private TypeReference Any(TypeReference type, TypeReference? address) =>
        ReferenceEquals(type, anyReference) && address is ByReferenceType r && Types.Primitive(r.ElementType) == DType.MemPtr ? r.ElementType : type;

    /// <summary>A null type stands for any reference.</summary>
    private void StoreIndirect(TypeReference? type)
    {
        Val v = Pop(), a = Pop();
        type ??= a.Kind == Kind.Local ? a.Type! : a.Type is ByReferenceType r ? r.ElementType : Element(10);
        v = BoxFor(v, type);
        if (a.Kind == Kind.Local)
        {
            bool known = Matches(a, type);
            if (known)
                StoreLeaves(a.Var!, a.Offset, a.Type!, v);
            return;
        }
        if (a.Kind != Kind.Ref)
            throw new CilException(Codes.Unsupported, $"{Describe(a)} is used as an address");
        StoreTo(a.Reg, 0, type, v);
    }

    private void Initialize(TypeReference type)
    {
        Val a = Pop();
        if (a.Kind != Kind.Local)
        {
            Zero(Use(a), 0, type);
            return;
        }
        if (!Matches(a, type))
            return;
        Var v = a.Var!;
        Detach(v);
        int first = v.Struct == null ? 0 : Math.Max(0, v.Struct.Leaves.FindIndex(l => l.Offset == a.Offset));
        int count = Types.Primitive(type) == null ? Types.Struct(type).Leaves.Count : 1;
        for (int k = 0; k < count; k++)
            code.Emit(Ins.Set((byte)(v.Reg + first + k), 0));
    }

    /* ---- Arrays ------------------------------------------------------------ */

    private void NewArray(TypeReference element)
    {
        Val length = Pop();
        int from = Convert(length, module.Core("System.Int32"), 0);
        Move(from, 0);
        code.Emit(Ins.Set(1, (ulong)Types.SizeOf(element).Size));
        int home = NextHome();
        if (Collected)
        {
            code.Emit(Ins.LoadSym(2, (uint)module.Layout([], 4, Types.References(element), Types.SizeOf(element).Size)));
            code.Emit(Ins.CallSym(3, (byte)home, (uint)RuntimeFunction("NewCollectedArray")));
        }
        else
            code.Emit(Ins.CallSym(2, (byte)home, (uint)RuntimeFunction("NewArray")));
        PushNew(Kind.Ref, DType.MemPtr, new ArrayType(element));
    }

    private void LoadLength()
    {
        Val a = Pop();
        code.Emit(Ins.Load(DType.Int32, (byte)Use(a), (byte)NextHome()));
        PushNew(Kind.I4, DType.Int32);
    }

    /// <summary>Checks the index and leaves the address of the element, minus 4, in S2.</summary>
    private void Address(Val array, Val index, int size)
    {
        int a = Use(array), at = Use(index);
        if (index.Kind is not (Kind.I4 or Kind.I8))
            throw new CilException(Codes.Unsupported, $"{Describe(index)} is used as an index");
        int inside = code.NewLabel();
        code.Emit(Ins.Load(DType.UInt32, (byte)a, S0));
        code.Emit(Ins.Cmp(CmpOp.Lt, index.Kind == Kind.I4 ? DType.UInt32 : DType.UInt64, (byte)at, S0, S0));
        code.JumpIf(S0, false, inside);
        code.Emit(Ins.CallSym(0, S0, (uint)RuntimeFunction("IndexOutOfRange")));
        code.Mark(inside);
        if (size != 1)
        {
            code.Emit(Ins.Set(S1, (ulong)size));
            code.Emit(Ins.Math2(Math2Op.Mul, DType.Int64, (byte)at, S1, S1));
            at = S1;
        }
        code.Emit(Ins.Math2(Math2Op.Add, DType.MemPtr, (byte)a, (byte)at, S2));
    }

    private TypeReference ElementOf(Val array, TypeReference? type) =>
        type != null && !ReferenceEquals(type, anyReference) ? type : array.Type is ArrayType a ? a.ElementType : anyReference;

    private void LoadElement(TypeReference type)
    {
        Val index = Pop(), array = Pop();
        type = ElementOf(array, type);
        Address(array, index, Types.SizeOf(type).Size);
        LoadFrom(S2, 4, type);
    }

    private void LoadElementAddress(TypeReference type)
    {
        Val index = Pop(), array = Pop();
        Address(array, index, Types.SizeOf(type).Size);
        AddOffset(S2, 4, NextHome());
        PushNew(Kind.Ref, DType.MemPtr, new ByReferenceType(type));
    }

    private void StoreElement(TypeReference? type)
    {
        Val v = Pop(), index = Pop(), array = Pop();
        type = ElementOf(array, type);
        v = BoxFor(v, type);
        Address(array, index, Types.SizeOf(type).Size);
        if (v.InMemory)
        {
            /* StoreTo needs S2 for itself. */
            AddOffset(S2, 4, S2);
            code.Emit(Ins.Set(S3, (ulong)StructOf(v, type).Size));
            code.Emit(Ins.MemCpy((byte)v.Reg, S2, S3));
        }
        else
            StoreTo(S2, 4, type, v);
    }
}
