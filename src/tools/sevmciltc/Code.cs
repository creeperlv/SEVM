using Sevm.Format;

namespace Sevm.Cil;

/// <summary>Instructions of one function, with labels instead of distances.</summary>
public sealed class Code
{
    internal sealed record Item(Instruction Instruction, int Label)
    {
        public Instruction Instruction { get; set; } = Instruction;
        public bool Skip { get; set; }

        /* The rest is only for the garbage collector. */
        /// <summary>The result of this call is not a reference.</summary>
        public bool IsNumber { get; init; }
        /// <summary>This return has no value.</summary>
        public bool NoValue { get; init; }
        /// <summary>Registers with references that must survive this call, even if nothing uses them later.</summary>
        public IReadOnlyList<int> Keep { get; init; } = [];
        /// <summary>From here on, this register has a reference. No instruction.</summary>
        public int Pointer { get; init; } = -1;
    }

    private List<Item> items = [];
    private readonly List<int> labels = [];
    private int barrier;

    public int Count => items.Count;

    internal List<Item> Items => items;
    internal int Target(int index) => labels[items[index].Label];

    /// <summary>Bytes of the frame on the shadow stack with its header, 0 if the code needs none.</summary>
    internal int FrameSize { get; set; }
    /// <summary>Offsets of the references in it.</summary>
    internal SortedSet<int> References { get; } = [];
    /// <summary>The host calls this function. The CPU may have no shadow stack yet.</summary>
    internal bool IsEntry { get; init; }
    internal bool[] PointerArguments { get; } = new bool[16];

    internal void Rebuild(List<Item> changed, int[] moved)
    {
        items = changed;
        for (int i = 0; i < labels.Count; i++)
            if (labels[i] >= 0)
                labels[i] = moved[labels[i]];
    }

    internal int EmitCall(Instruction i, bool isNumber, IReadOnlyList<int>? keep = null)
    {
        items.Add(new Item(i, -1) { IsNumber = isNumber, Keep = keep ?? [] });
        return items.Count - 1;
    }

    internal void MarkPointer(int register) => items.Add(new Item(Instruction.Nop(), -1) { Pointer = register, Skip = true });
    internal void ReturnNothing() => items.Add(new Item(Instruction.Ret(0), -1) { NoValue = true });

    public int Emit(Instruction i)
    {
        items.Add(new Item(i, -1));
        return items.Count - 1;
    }

    public void Replace(int index, Instruction i) => items[index].Instruction = i;
    public void Remove(int index) => items[index].Skip = true;

    public int NewLabel()
    {
        labels.Add(-1);
        return labels.Count - 1;
    }

    public void Mark(int label)
    {
        labels[label] = items.Count;
        barrier = items.Count;
    }

    public void Jump(int label) => items.Add(new Item(Instruction.Jmp(0), label));
    public void JumpIf(int register, bool ifZero, int label) => items.Add(new Item(Instruction.JmpIf((byte)register, ifZero, 0), label));

    /// <summary>Lets the last instruction write to another register, if it writes to `from`.</summary>
    public bool TryRetarget(int from, int to)
    {
        if (items.Count <= barrier || items[^1].Skip)
            return false;
        Instruction i = items[^1].Instruction;
        int at = i.Op switch
        {
            Opcode.Math2 or Opcode.Cmp => 5,
            Opcode.Math1 or Opcode.Cvt => 4,
            Opcode.Load => 3,
            Opcode.Mov or Opcode.Alloc or Opcode.CallSym or Opcode.CallPtr or Opcode.Syscall => 2,
            Opcode.Set or Opcode.LoadSym => 1,
            _ => 0
        };
        if (at == 0 || i[at] != from)
            return false;
        items[^1].Instruction = i with { Word = i.Word & ~(0xFFul << (8 * at)) | (ulong)to << (8 * at) };
        return true;
    }

    /// <summary>Removes the last instruction if it only loads `register` with a constant.</summary>
    public void DropConstant(int register)
    {
        while (items.Count > barrier && items[^1].Instruction is { Op: Opcode.Set or Opcode.LoadSym or Opcode.Cvt } i
               && i[i.Op == Opcode.Cvt ? 4 : 1] == register)
            items.RemoveAt(items.Count - 1);
    }

    public void AppendTo(List<byte> code)
    {
        var offsets = new int[items.Count + 1];
        for (int i = 0; i < items.Count; i++)
            offsets[i + 1] = offsets[i] + (items[i].Skip ? 0 : items[i].Instruction.Size);
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i].Skip)
                continue;
            Instruction n = items[i].Instruction;
            if (items[i].Label >= 0)
                n = n.WithImm32(offsets[labels[items[i].Label]] - offsets[i]);
            n.AppendTo(code);
        }
    }
}
