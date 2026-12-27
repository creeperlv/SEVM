using Mono.Cecil.Cil;
using Sevm.Format;
using Instruction = Sevm.Format.Instruction;

namespace Sevm.Cil;

/// <summary>Instructions of one function, with labels instead of distances.</summary>
public sealed class Code
{
    internal sealed record Item(Instruction Instruction, int Label)
    {
        public Instruction Instruction { get; set; } = Instruction;
        public bool Skip { get; set; }
        /// <summary>ShadowStack puts the code here that drops the frames of calls that did not return.</summary>
        public bool ResetsFrame { get; init; }
        /// <summary>Where it is in the source. Null: the same as the instruction before.</summary>
        public SequencePoint? Point { get; init; }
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
    /// <summary>The place in the source of the next instructions.</summary>
    internal SequencePoint? Point { get; set; }

    private void Add(Instruction i, int label, bool resetsFrame = false) => items.Add(new Item(i, label) { ResetsFrame = resetsFrame, Point = Point });

    internal void Rebuild(List<Item> changed, int[] moved)
    {
        items = changed;
        for (int i = 0; i < labels.Count; i++)
            if (labels[i] >= 0)
                labels[i] = moved[labels[i]];
    }

    public int Emit(Instruction i)
    {
        Add(i, -1);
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

    /// <summary>Exceptions continue at a label from here on, with the exception in `register`.</summary>
    public void Handler(int register, int label) => Add(Instruction.Handler((byte)register, 0), label);
    public void ResetFrame() => Add(Instruction.Nop(), -1, true);

    public void Jump(int label) => Add(Instruction.Jmp(0), label);
    public void JumpIf(int register, bool ifZero, int label) => Add(Instruction.JmpIf((byte)register, ifZero, 0), label);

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

    private int[] Offsets()
    {
        var offsets = new int[items.Count + 1];
        for (int i = 0; i < items.Count; i++)
            offsets[i + 1] = offsets[i] + (items[i].Skip ? 0 : items[i].Instruction.Size);
        return offsets;
    }

    /// <summary>The offsets where another place in the source begins. The first is 0.</summary>
    internal IEnumerable<(int Offset, SequencePoint? Point)> Points()
    {
        int[] offsets = Offsets();
        SequencePoint? last = items.FirstOrDefault(i => i is { Skip: false, Point: not null })?.Point;
        yield return (0, last);
        for (int i = 0; i < items.Count; i++)
            if (items[i] is { Skip: false, Point: { } p } && p != last)
                yield return (offsets[i], last = p);
    }

    public void AppendTo(List<byte> code)
    {
        int[] offsets = Offsets();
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
