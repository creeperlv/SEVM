using Mono.Cecil;
using Sevm.Format;
using CecilCode = Mono.Cecil.Cil.Code;
using Ins = Sevm.Format.Instruction;

namespace Sevm.Cil;

/// <summary>
/// Delegates: objects with a target and the address of a function that takes the target first, see section 5.7 of the
/// specification.
/// </summary>
public sealed partial class MethodCompiler
{
    private int DelegateField(string name) => Types.FieldOffset(module.Core("System.Delegate").Fields.First(f => f.Name == name));

    /// <summary>The target is on the stack. `load` is `ldftn` or `ldvirtftn`.</summary>
    private void NewDelegate(TypeDefinition type, Mono.Cecil.Cil.Instruction load)
    {
        MethodDefinition m = MethodScanner.Method((MethodReference)load.Operand);
        Val target = Pop();
        if (m.DeclaringType.IsInterface)
            CheckArray(target, m.DeclaringType);
        if (Types.IsBare(target.Type))
            target = BoxReference(target);
        if (!m.IsStatic && !target.IsThis)
            code.Emit(Ins.Load(DType.UInt8, (byte)Use(target), S0)); /* traps for null */
        if (m.IsStatic)
            TriggersCall(m.DeclaringType);
        int home = NextHome();
        MakeDelegate(type, Use(target), module.Synthesizer.DelegateFunction(type, m, load.OpCode.Code == CecilCode.Ldvirtftn));
        code.Emit(Ins.Mov(0, (byte)home));
        PushNew(Kind.Ref, DType.MemPtr, type);
    }

    /// <summary>Leaves a new delegate in r0.</summary>
    private void MakeDelegate(TypeDefinition type, int target, MethodDefinition function)
    {
        uses.Calls.Add(function);
        Allocate(type, Types.ObjectReferences(type), Types.Class(type).Size, false);
        code.Emit(Ins.Store(DType.MemPtr, 0, (byte)target, (short)DelegateField("target")));
        code.Emit(Ins.LoadSym(S0, (uint)module.Function(function)));
        code.Emit(Ins.Store(DType.UInt64, 0, S0, (short)DelegateField("method")));
    }

    /// <summary>A delegate that calls another one and changes the form of its arguments or result. Null stays null.</summary>
    private Val WrapDelegate(Val v, TypeReference target)
    {
        TypeDefinition from = Types.Definition(v.Type!), to = Types.Definition(target.Strip());
        Move(Use(v), v.Home);
        int done = code.NewLabel();
        code.JumpIf(v.Home, true, done);
        MakeDelegate(to, v.Home, module.Synthesizer.DelegateFunction(to, Types.Invoke(from), false));
        code.Emit(Ins.Mov(0, (byte)v.Home));
        code.Mark(done);
        return new Val { Kind = Kind.Ref, Home = v.Home, Reg = v.Home, Repr = DType.MemPtr, Type = to };
    }

    private void Invoke(MethodDefinition m, Val self, List<Val> values)
    {
        /* The C# compiler does not say where it uses a delegate as one of another type. What counts is what the object is. */
        if (Types.NeedsWrapper(self.Type, m.DeclaringType))
            m = Types.Invoke(Types.Definition(self.Type!));
        Val? receiver = self;
        BoxArguments(values, m.Parameters, ref receiver, false);
        var operands = new List<Operand> { new(self, m.DeclaringType, -1, DelegateField("target")) };
        int returned = AddResult(m, operands);
        for (int i = 0; i < values.Count; i++)
            operands.Add(new Operand(values[i], m.Parameters[i].ParameterType, -1));
        int function = Above([.. values, self]);
        code.Emit(Ins.Load(DType.UInt64, (byte)Use(self), (byte)function, (short)DelegateField("method"))); /* traps for null */
        int count = PlaceArguments(operands);
        code.Emit(Ins.CallPtr((byte)count, (byte)ResultRegister(m), (byte)function));
        FreeOverflow(operands.Count);
        PushResult(m, returned);
    }
}
