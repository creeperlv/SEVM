using Ins = Sevm.Format.Instruction;

namespace Sevm.Js;

/// <summary>Instructions of a function, with labels.</summary>
public sealed class Emitter
{
    private readonly List<(Ins Instruction, int Label)> items = [];
    private readonly List<int> labels = [];

    /// <summary>Instructions that run before all others.</summary>
    public List<Ins> Prologue { get; } = [];
    public int Count => items.Count;

    public int NewLabel()
    {
        labels.Add(-1);
        return labels.Count - 1;
    }

    public void Mark(int label) => labels[label] = items.Count;
    public bool IsMarked(int label) => labels[label] >= 0;
    public void Emit(Ins i) => items.Add((i, -1));
    public void Replace(int index, Ins i) => items[index] = (i, -1);
    public void Jump(int label) => items.Add((Ins.Jmp(0), label));
    public void JumpIf(int register, int label) => items.Add((Ins.JmpIf((byte)register, false, 0), label));
    public void JumpIfNot(int register, int label) => items.Add((Ins.JmpIf((byte)register, true, 0), label));

    /// <summary>Whether code can come here from the instruction before.</summary>
    public bool Falls => items.Count == 0 || labels.Contains(items.Count) || items[^1].Instruction.Op is not (Format.Opcode.Jmp or Format.Opcode.Ret);

    /// <summary>Appends the code. Returns where each label is, in bytes from the start of the section.</summary>
    public int[] AppendTo(List<byte> code)
    {
        foreach (Ins i in Prologue)
            i.AppendTo(code);
        var offsets = new int[items.Count + 1];
        int at = code.Count;
        for (int i = 0; i < items.Count; i++)
        {
            offsets[i] = at;
            at += items[i].Instruction.Size;
        }
        offsets[items.Count] = at;
        for (int i = 0; i < items.Count; i++)
        {
            Ins ins = items[i].Instruction;
            if (items[i].Label >= 0)
                ins = ins.WithImm32(offsets[labels[items[i].Label]] - offsets[i]);
            ins.AppendTo(code);
        }
        return [.. labels.Select(l => l < 0 ? -1 : offsets[l])];
    }
}
