using Sevm.Format;
using Ins = Sevm.Format.Instruction;

namespace Sevm.Cil;

/// <summary>
/// Adds the frames on the shadow stack, after the code of all functions exists. Only variables in memory need them,
/// because the VM looks into the registers. See the rules for compilers in docs/Tools/GarbageCollector.md. This is
/// the only part that knows how a frame looks.
/// </summary>
internal sealed class ShadowStack(ModuleCompiler module)
{
    /// <summary>Reserved registers: the block of the shadow stack, and the frame in it.</summary>
    public const int Stack = 250, Frame = 251;
    public const int HeaderSize = 8;
    public const ulong Cell = 1ul << 32;
    private const int S0 = 252, S1 = 253, S2 = 254;

    public void Protect(Code code)
    {
        bool frame = code.FrameSize > 0;
        int size = Types.Align(Math.Max(code.FrameSize, HeaderSize), 8);
        if (!frame && !code.IsEntry)
            return;
        List<Code.Item> items = code.Items;
        int n = items.Count;
        var result = new List<Code.Item>();
        void Emit(Ins i) => result.Add(new Code.Item(i, -1));
        if (code.IsEntry)
        {
            Emit(Ins.Set(S0, Cell));
            Emit(Ins.Load(DType.UInt64, S0, S0));
            Emit(Ins.JmpIf(S0, false, 40));
            Emit(Ins.SyscallT(S0, ModuleCompiler.CollectorNamespace, 1));
            Emit(Ins.JmpIf(S0, false, 16));
            Emit(Ins.CallSym(0, S0, (uint)module.Function(module.Runtime("NoCollector"))));
            Emit(module.Collector("gc_attach", 0, S0));
        }
        if (frame)
            Enter(module.Layout(code.References, size, [], 0), size, Emit);
        var moved = new int[n + 1];
        for (int i = 0; i < n; i++)
        {
            moved[i] = result.Count;
            if (items[i].ResetsFrame)
            {
                SetTop(size, Emit);
                continue;
            }
            if (frame && !items[i].Skip && items[i].Instruction.Op == Opcode.Ret)
                Emit(Ins.Store(DType.MemPtr, Stack, Frame));
            result.Add(items[i]);
        }
        moved[n] = result.Count;
        code.Rebuild(result, moved);
    }

    private void Enter(int layout, int size, Action<Ins> emit)
    {
        emit(Ins.Set(Stack, Cell));
        emit(Ins.Load(DType.MemPtr, Stack, Stack));
        emit(Ins.Load(DType.MemPtr, Stack, Frame));
        emit(Ins.LoadSym(S0, (uint)layout));
        emit(Ins.Store(DType.MemPtr, Frame, S0));
        SetTop(size, emit);
        if (size > HeaderSize)
            Clear(size - HeaderSize, emit);
    }

    /// <summary>The frame of this function is the last one.</summary>
    private static void SetTop(int size, Action<Ins> emit)
    {
        emit(Ins.Set(S0, (ulong)size));
        emit(Ins.Math2(Math2Op.Add, DType.MemPtr, Frame, S0, S0));
        emit(Ins.Store(DType.MemPtr, Stack, S0));
    }

    /// <summary>Variables start as zero.</summary>
    private void Clear(int size, Action<Ins> emit)
    {
        if (size <= 64)
        {
            emit(Ins.Set(S0, 0));
            for (int at = 0; at < size; at += 8)
                emit(Ins.Store(DType.UInt64, Frame, S0, (short)(HeaderSize + at)));
            return;
        }
        emit(Ins.LoadSym(S0, (uint)module.Constant($"$zero_{size}", new byte[size])));
        emit(Ins.Set(S1, HeaderSize));
        emit(Ins.Math2(Math2Op.Add, DType.MemPtr, Frame, S1, S1));
        emit(Ins.Set(S2, (ulong)size));
        emit(Ins.MemCpy(S0, S1, S2));
    }
}
