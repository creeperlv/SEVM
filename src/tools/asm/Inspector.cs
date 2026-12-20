using System.Text;
using Sevm.Format;

namespace Sevm.Asm;

/// <summary>Text for `sevmasm inspect`: header, symbols, relocations and warnings.</summary>
public static class Inspector
{
    public static string Run(SefFile f)
    {
        var sb = new StringBuilder();
        void Line(string s) => sb.Append(s).Append('\n');
        Line($"name        {f.Name}");
        Line($"author      {f.Author}");
        Line($"version     {f.Version}");
        Line($"license     {f.License}");
        Line($"url         {f.Url}");
        Line($"code        {f.Code.Length} bytes");
        Line($"data        {f.Data.Length} bytes");
        Line($"signature   {(f.Signature == null ? "none" : $"{f.Signature.Length} bytes")}");
        Line($"\nsymbols     {f.Symbols.Count}");
        for (int i = 0; i < f.Symbols.Count; i++)
        {
            SefSymbol s = f.Symbols[i];
            string place = s.IsDefined ? $"0x{s.Offset:X6} size {s.Size}"
                : s.ModuleIndex != SefFile.NoIndex ? $"from '{f.Symbols[(int)s.ModuleIndex].Name}'"
                : s.IsUnbound ? "not bound" : "";
            Line($"  {i,4}  {Isa.Name(s.Type),-8}  {s.Flags.ToString().ToLowerInvariant(),-16}  {s.Name}  {place}".TrimEnd());
        }
        Line($"\nrelocations {f.Relocations.Count}");
        foreach (SefRelocation r in f.Relocations)
        {
            string target = r.SymbolIndex == SefFile.NoIndex ? "data section" : $"'{f.Symbols[(int)r.SymbolIndex].Name}'";
            Line($"  data 0x{r.DataOffset:X6} -> {target} + {r.Addend}");
        }
        List<string> warnings = [.. Warnings(f)];
        Line($"\nwarnings    {warnings.Count}");
        foreach (string w in warnings)
            Line("  " + w);
        return sb.ToString();
    }

    public static IEnumerable<string> Warnings(SefFile f)
    {
        int at = 0;
        while (Instruction.TryRead(f.Code, at, out Instruction i))
        {
            if ((i.Problem() ?? OperandProblem(f, i, at)) is { } problem)
                yield return $"code 0x{at:X6}: {problem}";
            at += i.Size;
        }
        if (at != f.Code.Length)
            yield return $"code 0x{at:X6}: truncated instruction";
        foreach (SefSymbol s in f.Symbols)
            if (s.IsUnbound)
                yield return $"'{s.Name}' is not bound: this is an object file";
    }

    private static string? OperandProblem(SefFile f, Instruction i, int at)
    {
        if (i.HasSymbol)
        {
            SymbolType type = i.SymbolIndex < (uint)f.Symbols.Count ? f.Symbols[(int)i.SymbolIndex].Type : SymbolType.None;
            bool ok = type == SymbolType.Function || type == (i.Op == Opcode.CallSym ? SymbolType.Native : SymbolType.Global);
            return ok ? null : "invalid symbol index";
        }
        if (i.Op is not (Opcode.Jmp or Opcode.JmpIf))
            return null;
        long target = (long)at + i.Imm32;
        return target < 0 || target >= f.Code.Length || target % 8 != 0 ? "jump target outside of the code section" : null;
    }
}
