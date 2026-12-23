using System.Buffers.Binary;
using System.Text;

namespace Sevm.Format;

/// <summary>
/// Turns a module back into assembly. Assembling the result of a file written by the
/// SEVM tools gives the same bytes again.
/// </summary>
public sealed class Disassembler
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly SefFile file;
    private readonly StringBuilder text = new();
    private readonly string[] names;
    private readonly HashSet<string> used = [];

    private Disassembler(SefFile file)
    {
        this.file = file;
        names = new string[file.Symbols.Count];
    }

    public static string Run(SefFile input)
    {
        SefFile copy = SefFile.Read(input.ToBytes());
        bool known = copy.RemoveNames();
        var d = new Disassembler(copy);
        if (!known)
            d.text.AppendLine("; The symbol names are not where the SEVM tools put them. They stay in the data section.");
        d.Symbols();
        d.Data();
        d.Code();
        return d.text.Replace("\r\n", "\n").ToString();
    }

    private void Line(string line) => text.Append(line).Append('\n');

    /* ---- Symbols ---------------------------------------------------------------- */

    private string Unique(SefSymbol s, int index)
    {
        bool function = s.Type is SymbolType.Function or SymbolType.Native;
        string prefix = s.Type == SymbolType.Library ? "library " : "";
        string Text(string n) => function ? AsmText.Label(n) : AsmText.Name(n);
        string name = s.Name;
        /* Without an entry, the assembler would make `.main` the entry. */
        bool implicitEntry = function && name == "main" && !file.Symbols.Any(x => (x.Flags & SymbolFlags.Entry) != 0);
        if (name.Length == 0 || implicitEntry || !used.Add(prefix + Text(name)))
        {
            string stem = name.Length == 0 ? (function ? "f" : "g") : name;
            int n = index;
            do
                name = $"{stem}_{n++}";
            while (file.Symbols.Any(x => x.Name == name) || !used.Add(prefix + Text(name)));
        }
        return Text(name);
    }

    private void Symbols()
    {
        Line("symbols:");
        foreach (var (key, value) in ((string, string)[])[("name", file.Name), ("author", file.Author), ("version", file.Version), ("license", file.License), ("url", file.Url)])
            if (value.Length > 0)
                Line($"module {key} {AsmText.String(value)}");
        for (int i = 0; i < names.Length; i++)
        {
            SefSymbol s = file.Symbols[i];
            names[i] = Unique(s, i);
            string kind = s.Type == SymbolType.Global ? "global" : "func";
            string plain = kind == "func" ? AsmText.Label(s.Name) : AsmText.Name(s.Name);
            string alias = names[i] == plain ? "" : " " + AsmText.String(s.Name);
            string library = s.ModuleIndex == SefFile.NoIndex ? "" : file.Symbols[(int)s.ModuleIndex].Name;
            Line(s.Type switch
            {
                SymbolType.Library => $"library {names[i]} {AsmText.String(s.Name)}",
                SymbolType.Native => $"native func {AsmText.String(library)} {names[i]}{alias}",
                SymbolType.Function or SymbolType.Global when s.IsUnbound => $"extern {kind} {names[i]}{alias}",
                SymbolType.Function or SymbolType.Global when (s.Flags & SymbolFlags.Import) != 0 =>
                    $"import {kind} {names[(int)s.ModuleIndex] ?? throw new SefException($"the library of '{s.Name}' follows it")} {names[i]}{alias}",
                SymbolType.Function or SymbolType.Global => $"{kind} {names[i]}{alias}",
                _ => throw new SefException($"symbol {i} has no type")
            });
        }
        foreach (var (flag, word) in ((SymbolFlags, string)[])[(SymbolFlags.Export, "export"), (SymbolFlags.Entry, "entry"), (SymbolFlags.ReadOnly, "readonly")])
            for (int i = 0; i < names.Length; i++)
                if ((file.Symbols[i].Flags & flag) != 0)
                    Line($"{word} {names[i]}");
    }

    /* ---- Data ------------------------------------------------------------------------ */

    private void Data()
    {
        if (file.Data.Length == 0 && !file.Symbols.Any(s => s.IsDefined && s.Type == SymbolType.Global))
            return;
        Line("");
        Line("data:");
        var relocations = new SortedDictionary<int, SefRelocation>();
        foreach (SefRelocation r in file.Relocations)
            if (!relocations.TryAdd((int)r.DataOffset, r))
                throw new SefException($"two relocations at 0x{r.DataOffset:X}");
        int at = 0;
        foreach (int i in Enumerable.Range(0, names.Length)
            .Where(i => file.Symbols[i].IsDefined && file.Symbols[i].Type == SymbolType.Global)
            .OrderBy(i => file.Symbols[i].Offset).ThenBy(i => file.Symbols[i].Size).ThenBy(i => i))
        {
            SefSymbol s = file.Symbols[i];
            int start = (int)s.Offset, end = start + (int)s.Size;
            if (start < at)
                throw new SefException($"global '{s.Name}' overlaps another one");
            Region("_", at, start, relocations);
            if (start == end)
                Line($"{names[i]} zero 0");
            else
                Region(names[i], start, end, relocations);
            at = end;
        }
        Region("_", at, file.Data.Length, relocations);
        if (relocations.Count > 0)
            throw new SefException($"the relocation at 0x{relocations.First().Key:X} crosses the end of a global");
    }

    private void Region(string name, int start, int end, SortedDictionary<int, SefRelocation> relocations)
    {
        if (start == end)
            return;
        var items = new List<string>();
        int at = start;
        while (at < end)
        {
            int next = end;
            SefRelocation? relocation = null;
            if (relocations.Count > 0 && relocations.First() is var (offset, r) && offset + 8 <= end)
            {
                next = offset;
                relocation = r;
                relocations.Remove(offset);
            }
            if (next < at)
                throw new SefException($"overlapping relocations at 0x{next:X}");
            if (at < next)
                items.Add(Plain(at, file.Data.AsSpan(at, next - at)));
            if (relocation is { } p)
            {
                if (items.Count == 0 && next % 8 != 0)
                    items.Add("x\"\""); /* a pointer as the first item would be aligned */
                uint placeholder = BinaryPrimitives.ReadUInt32LittleEndian(file.Data.AsSpan(next));
                items.Add(p.SymbolIndex == SefFile.NoIndex ? $"@+0x{placeholder + p.Addend:X}"
                    : $"@{names[(int)p.SymbolIndex]}" + (p.Addend != 0 ? $"+{p.Addend}" : ""));
                next += 8;
            }
            at = next;
        }
        Line($"{name} {string.Join(' ', items)}");
    }

    private static string? Printable(ReadOnlySpan<byte> bytes)
    {
        try
        {
            string s = Utf8.GetString(bytes);
            return s.Any(c => c == '\0' || (char.IsControl(c) && c is not ('\n' or '\r' or '\t'))) ? null : AsmText.String(s);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    private static string Plain(int at, ReadOnlySpan<byte> b)
    {
        if (b.Length > 4 && b.IndexOfAnyExcept((byte)0) < 0)
            return $"zero {b.Length}";
        if (at % 4 == 0 && b.Length >= 5 && b[^1] == 0 && BinaryPrimitives.ReadUInt32LittleEndian(b) == b.Length - 5
            && Printable(b[4..^1]) is { } counted)
            return "lstr " + counted;
        if (b.Length > 1 && b[^1] == 0 && Printable(b[..^1]) is { } s)
            return s;
        return AsmText.Bytes(b);
    }

    /* ---- Code --------------------------------------------------------------------------- */

    private void Code()
    {
        if (file.Code.Length == 0)
            return;
        Line("");
        Line("code:");
        var starts = new HashSet<int>();
        for (int at = 0; Instruction.TryRead(file.Code, at, out Instruction i); at += i.Size)
            starts.Add(at);
        starts.Add(file.Code.Length);
        var labels = new SortedDictionary<int, string>();
        var functions = new Dictionary<int, List<string>>();
        for (int i = 0; i < names.Length; i++)
        {
            SefSymbol s = file.Symbols[i];
            if (s.Type != SymbolType.Function || !s.IsDefined)
                continue;
            if (!starts.Contains((int)s.Offset))
                throw new SefException($"function '{s.Name}' starts inside of an instruction");
            if (!functions.TryGetValue((int)s.Offset, out List<string>? list))
                functions[(int)s.Offset] = list = [];
            list.Add(names[i]);
            labels.TryAdd((int)s.Offset, names[i]);
        }
        for (int at = 0; Instruction.TryRead(file.Code, at, out Instruction i); at += i.Size)
        {
            long target = (long)at + i.Imm32;
            if (i.HasTarget && target >= 0 && target <= file.Code.Length
                && starts.Contains((int)target) && !labels.ContainsKey((int)target))
            {
                string label = $".L{target:X}";
                while (!used.Add(label))
                    label += "_";
                labels[(int)target] = label;
            }
        }
        int position = 0;
        while (position <= file.Code.Length)
        {
            if (functions.TryGetValue(position, out List<string>? list))
                foreach (string name in list)
                    Line($"{name}:");
            else if (labels.TryGetValue(position, out string? label))
                Line($"{label}:");
            if (!Instruction.TryRead(file.Code, position, out Instruction i))
                break;
            string? problem = i.Problem();
            Line(Text(i, position, labels) is { } line && (problem == null)
                ? line
                : $"bytes {AsmText.Bytes(file.Code.AsSpan(position, i.Size))} ; {problem ?? "invalid operand"}");
            position += i.Size;
        }
        if (position < file.Code.Length) /* a SET without its payload */
            Line($"bytes {AsmText.Bytes(file.Code.AsSpan(position))} ; truncated instruction");
    }

    private string? SymbolName(uint index, params ReadOnlySpan<SymbolType> types) =>
        index < (uint)names.Length && types.Contains(file.Symbols[(int)index].Type) ? names[(int)index] : null;

    /// <summary>Null if the instruction has no exact text form.</summary>
    private string? Text(Instruction i, int at, SortedDictionary<int, string> labels)
    {
        string R(int n) => $"${i[n]}";
        string T(int n) => Isa.Name((DType)i[n]);
        string Offset() => i.Offset16 == 0 ? "" : $" {i.Offset16}";
        string? Target() => at + (long)i.Imm32 is var t and >= 0 && t <= int.MaxValue && labels.TryGetValue((int)t, out string? l) ? l : null;
        switch (i.Op)
        {
            case Opcode.Nop: return "nop";
            case Opcode.Halt: return "halt";
            case Opcode.Math2: return $"math2 {Isa.Name((Math2Op)i[1])} {T(2)} {R(3)} {R(4)} {R(5)}";
            case Opcode.Math1: return $"math1 {Isa.Name((Math1Op)i[1])} {T(2)} {R(3)} {R(4)}";
            case Opcode.Cvt: return $"cvt {T(1)} {T(2)} {R(3)} {R(4)}";
            case Opcode.Cmp: return $"cmp {Isa.Name((CmpOp)i[1])} {T(2)} {R(3)} {R(4)} {R(5)}";
            case Opcode.Mov: return $"mov {R(1)} {R(2)}";
            case Opcode.Set: return i[2] == 8 ? AsmText.SetOperands(i[1], i.Payload) : null;
            case Opcode.LoadSym: return SymbolName(i.SymbolIndex, SymbolType.Function, SymbolType.Global) is { } s ? $"sym {R(1)} {s}" : null;
            case Opcode.Load: return $"load {T(1)} {R(2)} {R(3)}{Offset()}";
            case Opcode.Store: return $"store {T(1)} {R(2)} {R(3)}{Offset()}";
            case Opcode.Alloc: return $"alloc {R(1)} {R(2)}";
            case Opcode.Free: return $"free {R(1)}";
            case Opcode.MemCpy: return $"memcpy {R(1)} {R(2)} {R(3)}";
            case Opcode.Realloc: return $"realloc {R(1)} {R(2)} {R(3)}";
            case Opcode.Jmp: return Target() is { } j ? $"jmp {j}" : null;
            case Opcode.JmpIf: return Target() is { } c ? $"{(i[2] == 0 ? "jnz" : "jz")} {R(1)} {c}" : null;
            case Opcode.CallSym: return SymbolName(i.SymbolIndex, SymbolType.Function, SymbolType.Native) is { } f ? $"call {i[1]} {R(2)} {f}" : null;
            case Opcode.CallPtr: return $"callptr {i[1]} {R(2)} {R(3)}";
            case Opcode.Ret: return $"ret {R(1)}";
            case Opcode.Syscall: return $"syscall {i[1]} {R(2)} 0x{i.Namespace:X4} 0x{i.Function:X4}";
            case Opcode.SyscallT: return $"syscallt {R(1)} 0x{i.Namespace:X4} 0x{i.Function:X4}";
            case Opcode.SyscallR: return $"syscallr {i[1]} {R(2)} {R(3)} {R(4)}";
            case Opcode.SyscallRT: return $"syscallrt {R(1)} {R(2)} {R(3)}";
            case Opcode.Exc when i[1] == (byte)ExcOp.Throw: return $"exc throw {R(2)}";
            case Opcode.Exc when !i.HasTarget: return "exc handler none";
            case Opcode.Exc: return Target() is { } h ? $"exc handler {R(2)} {h}" : null;
            default: return null;
        }
    }
}
