using Sevm.Format;
using Ins = Sevm.Format.Instruction;

namespace Sevm.Cil;

/// <summary>A set of registers.</summary>
internal readonly record struct Registers(ulong A, ulong B, ulong C, ulong D)
{
    private static Registers Of(int r) => (r >> 6) switch
    {
        0 => new(1ul << r, 0, 0, 0),
        1 => new(0, 1ul << r, 0, 0),
        2 => new(0, 0, 1ul << r, 0),
        _ => new(0, 0, 0, 1ul << r)
    };

    public bool Has(int r) => ((r >> 6) switch { 0 => A, 1 => B, 2 => C, _ => D } >> r & 1) != 0;
    public static Registers operator +(Registers x, int r) => x | Of(r);

    public static Registers operator -(Registers x, int r)
    {
        Registers y = Of(r);
        return new(x.A & ~y.A, x.B & ~y.B, x.C & ~y.C, x.D & ~y.D);
    }

    public static Registers operator |(Registers x, Registers y) => new(x.A | y.A, x.B | y.B, x.C | y.C, x.D | y.D);
}

/// <summary>
/// Protects references for the collector, after the code of all functions exists. See the rules for
/// compilers in docs/Tools/SEVMGC.md. This is the only part that knows how a frame looks.
/// Native code needs frames only for variables in memory, because the VM looks into the registers.
/// </summary>
internal sealed class ShadowStack(ModuleCompiler module, IReadOnlyList<(int Symbol, Code Code)> functions)
{
    /// <summary>Reserved registers: the block of the shadow stack, and the frame in it.</summary>
    public const int Stack = 250, Frame = 251;
    public const int HeaderSize = 8;
    public const ulong Cell = 1ul << 32;
    private const int S0 = 252, S1 = 253, S2 = 254;

    private readonly HashSet<int> own = [.. functions.Select(f => f.Symbol)];
    private readonly HashSet<int> collecting = [];

    public void Protect()
    {
        if (!module.Native)
            FindCollecting();
        foreach (var (_, code) in functions)
            Protect(code);
    }

    /* ---- Which calls may collect -------------------------------------------- */

    private void FindCollecting()
    {
        var callers = new Dictionary<int, List<int>>();
        var work = new Stack<int>();
        foreach (var (symbol, code) in functions)
        {
            foreach (Code.Item i in code.Items.Where(i => !i.Skip))
            {
                Ins n = i.Instruction;
                if (IsOwn(n))
                {
                    if (!callers.TryGetValue((int)n.SymbolIndex, out var list))
                        callers[(int)n.SymbolIndex] = list = [];
                    list.Add(symbol);
                }
                else if (LeavesAndCollects(n) && collecting.Add(symbol))
                    work.Push(symbol);
            }
        }
        while (work.TryPop(out int called))
            foreach (int caller in callers.GetValueOrDefault(called) ?? [])
                if (collecting.Add(caller))
                    work.Push(caller);
    }

    private bool IsOwn(Ins n) => n.Op == Opcode.CallSym && own.Contains((int)n.SymbolIndex);

    private bool LeavesAndCollects(Ins n) => n.Op switch
    {
        Opcode.CallSym => !module.NeverCollects((int)n.SymbolIndex),
        Opcode.CallPtr => true,
        /* Of the functions of sevm-urt, only the call of native code can come back to the guest. */
        Opcode.Syscall => n.Namespace >= 0x100 || n is { Namespace: 0x10, Function: 3 },
        _ => false
    };

    private bool MayCollect(Ins n) => IsOwn(n) ? collecting.Contains((int)n.SymbolIndex) : LeavesAndCollects(n);

    /* ---- One function ------------------------------------------------------- */

    /// <summary>The registers that an instruction reads, and the one that it writes, or -1.</summary>
    private static (Registers Used, int Defined) Effects(Code.Item item)
    {
        Ins i = item.Instruction;
        (Registers, int) Uses(int defined, params int[] at)
        {
            Registers used = default;
            foreach (int n in at)
                used += i[n];
            return (used, defined);
        }
        if (item.Skip)
            return (default, -1);
        switch (i.Op)
        {
            case Opcode.Math2 or Opcode.Cmp: return Uses(i[5], 3, 4);
            case Opcode.Math1 or Opcode.Cvt: return Uses(i[4], 3);
            case Opcode.Mov or Opcode.Alloc: return Uses(i[2], 1);
            case Opcode.Set or Opcode.LoadSym or Opcode.SyscallT: return Uses(i[1]);
            case Opcode.Load: return Uses(i[3], 2);
            case Opcode.Store: return Uses(-1, 2, 3);
            case Opcode.Realloc: return Uses(i[3], 1, 2);
            case Opcode.MemCpy: return Uses(-1, 1, 2, 3);
            case Opcode.Free or Opcode.JmpIf: return Uses(-1, 1);
            case Opcode.Ret: return item.NoValue ? (default, -1) : Uses(-1, 1);
            case Opcode.CallSym or Opcode.Syscall or Opcode.CallPtr:
                Registers used = default;
                for (int r = 0; r < i[1]; r++)
                    used += r;
                return (i.Op == Opcode.CallPtr ? used + i[3] : used, i[2]);
            case Opcode.Nop or Opcode.Halt or Opcode.Jmp: return (default, -1);
            default: throw new InvalidOperationException($"unexpected {i.Op}");
        }
    }

    /// <summary>Whether the result may be the address of an object. `pointers` are the registers that have one before.</summary>
    private static bool IsPointer(Code.Item item, Registers pointers)
    {
        Ins i = item.Instruction;
        return i.Op switch
        {
            Opcode.Load => (DType)i[1] == DType.MemPtr,
            Opcode.Mov => pointers.Has(i[1]),
            Opcode.Math2 => (DType)i[2] == DType.MemPtr && pointers.Has(i[3]),
            Opcode.CallSym or Opcode.CallPtr or Opcode.Syscall => !item.IsNumber,
            _ => false
        };
    }

    private void Protect(Code code)
    {
        List<Code.Item> items = code.Items;
        int n = items.Count;
        var slots = new SortedDictionary<int, int>();
        /* Registers to store after an instruction, at n: at the start. */
        var saves = new List<int>?[n + 1];
        if (!module.Native && items.Any(i => !i.Skip && MayCollect(i.Instruction)))
            FindSaves(code, slots, saves);
        bool frame = slots.Count > 0 || code.FrameSize > 0;
        if (!frame && !code.IsEntry)
            return;

        int size = Types.Align(Math.Max(code.FrameSize, HeaderSize), 8);
        int data = size;
        foreach (int r in slots.Keys.ToList())
        {
            slots[r] = size;
            size += 8;
        }
        if (size > short.MaxValue && slots.Count > 0)
            throw new CilException(Codes.Layout, "the variables of a method are too large for the garbage collector");
        var result = new List<Code.Item>();
        void Emit(Ins i) => result.Add(new Code.Item(i, -1));
        void Store(int register) => Emit(Ins.Store(DType.MemPtr, Frame, (byte)register, (short)slots[register]));
        if (code.IsEntry)
        {
            Emit(Ins.Set(S0, Cell));
            Emit(Ins.Load(DType.UInt64, S0, S0));
            Emit(Ins.JmpIf(S0, false, module.Native ? 40 : 16));
            if (module.Native)
            {
                Emit(Ins.SyscallT(S0, ModuleCompiler.NativeCollector, 1));
                Emit(Ins.JmpIf(S0, false, 16));
                Emit(Ins.CallSym(0, S0, (uint)module.Function(module.Runtime("NoCollector"))));
            }
            Emit(module.Collector("gc_attach", 0, S0));
        }
        if (frame)
            Enter(module.Layout([.. code.References, .. slots.Values], size, [], 0), size, data, Emit);
        foreach (int r in saves[n] ?? [])
            Store(r);
        var moved = new int[n + 1];
        for (int i = 0; i < n; i++)
        {
            moved[i] = result.Count;
            if (frame && !items[i].Skip && items[i].Instruction.Op == Opcode.Ret)
                Emit(Ins.Store(DType.MemPtr, Stack, Frame));
            result.Add(items[i]);
            foreach (int r in saves[i] ?? [])
                Store(r);
        }
        moved[n] = result.Count;
        code.Rebuild(result, moved);
    }

    private void Enter(int layout, int size, int data, Action<Ins> emit)
    {
        emit(Ins.Set(Stack, Cell));
        emit(Ins.Load(DType.MemPtr, Stack, Stack));
        emit(Ins.Load(DType.MemPtr, Stack, Frame));
        emit(Ins.LoadSym(S0, (uint)layout));
        emit(Ins.Store(DType.MemPtr, Frame, S0));
        emit(Ins.Set(S0, (ulong)size));
        emit(Ins.Math2(Math2Op.Add, DType.MemPtr, Frame, S0, S0));
        emit(Ins.Store(DType.MemPtr, Stack, S0));
        if (data > HeaderSize)
            Clear(data - HeaderSize, emit);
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

    /// <summary>
    /// A reference is stored where it is created, if a call that may collect follows while it is still used.
    /// Objects do not move, so nothing is loaded again.
    /// </summary>
    private void FindSaves(Code code, SortedDictionary<int, int> slots, List<int>?[] saves)
    {
        List<Code.Item> items = code.Items;
        int n = items.Count;
        var target = new int[n];
        var next = new bool[n];
        var effects = new (Registers Used, int Defined)[n];
        var collects = new bool[n];
        for (int i = 0; i < n; i++)
        {
            Ins ins = items[i].Instruction;
            bool skip = items[i].Skip;
            effects[i] = Effects(items[i]);
            target[i] = !skip && ins.Op is Opcode.Jmp or Opcode.JmpIf ? code.Target(i) : -1;
            next[i] = skip || ins.Op is not (Opcode.Jmp or Opcode.Ret or Opcode.Halt);
            collects[i] = !skip && MayCollect(ins);
        }

        /* Before each instruction: registers that are used later, and those of them that a collection must see. */
        var live = new Registers[n + 1];
        var needed = new Registers[n + 1];
        Registers After(Registers[] set, int i)
        {
            Registers r = next[i] ? set[i + 1] : default;
            return target[i] >= 0 ? r | set[target[i]] : r;
        }
        for (bool changed = true; changed;)
        {
            changed = false;
            for (int i = n - 1; i >= 0; i--)
            {
                Registers alive = After(live, i), need = After(needed, i);
                if (effects[i].Defined >= 0)
                {
                    alive -= effects[i].Defined;
                    need -= effects[i].Defined;
                }
                if (collects[i])
                {
                    need |= alive;
                    foreach (int r in items[i].Keep)
                        need += r;
                    if (items[i].Instruction.Op == Opcode.Syscall)
                        need |= effects[i].Used; /* nobody else protects them */
                }
                alive |= effects[i].Used;
                if (alive != live[i] || need != needed[i])
                    (live[i], needed[i], changed) = (alive, need, true);
            }
        }

        /* Before each instruction: registers that may have the address of an object. */
        var pointers = new Registers[n + 1];
        var reached = new bool[n + 1];
        var work = new Stack<int>([0]);
        reached[0] = true;
        for (int r = 0; r < 16; r++)
            if (code.PointerArguments[r])
                pointers[0] += r;
        Registers Result(int i)
        {
            Registers p = pointers[i];
            if (items[i].Pointer >= 0)
                return p + items[i].Pointer;
            int defined = effects[i].Defined;
            if (defined < 0)
                return p;
            return IsPointer(items[i], p) ? p + defined : p - defined;
        }
        while (work.TryPop(out int i))
        {
            if (i == n)
                continue;
            Registers p = Result(i);
            foreach (int s in new[] { next[i] ? i + 1 : -1, target[i] })
            {
                if (s < 0 || (reached[s] && (pointers[s] | p) == pointers[s]))
                    continue;
                pointers[s] |= p;
                reached[s] = true;
                work.Push(s);
            }
        }

        void Save(int at, int register)
        {
            slots[register] = 0;
            (saves[at] ??= []).Add(register);
        }
        for (int r = 0; r < 16; r++)
            if (code.PointerArguments[r] && needed[0].Has(r))
                Save(n, r);
        for (int i = 0; i < n; i++)
        {
            int changes = items[i].Pointer >= 0 ? items[i].Pointer : effects[i].Defined;
            if (reached[i] && changes >= 0 && After(needed, i).Has(changes) && Result(i).Has(changes))
                Save(i, changes);
        }
    }
}
