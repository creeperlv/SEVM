using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Sevm.Format;

namespace Sevm.Asm;

public sealed record LinkOptions
{
    public string? Name { get; init; }
    public string? Author { get; init; }
    public string? Version { get; init; }
    public string? License { get; init; }
    public string? Url { get; init; }
    public string? Entry { get; init; }
    public bool StripLocals { get; init; }
}

public sealed class LinkException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>Joins object files into one module.</summary>
public static class Linker
{
    private sealed class Input
    {
        public required string Path;
        public required SefFile File;
        public int CodeBase, DataBase;
        public int[] Map = []; /* symbol index in this file -> index in the result, -1: unknown yet */
    }

    public static SefFile Link(IReadOnlyList<(string Path, SefFile File)> objects, string defaultName, LinkOptions options)
    {
        var inputs = new List<Input>();
        var code = new List<byte>();
        var data = new List<byte>();
        foreach (var (path, file) in objects)
        {
            SefFile copy = SefFile.Read(file.ToBytes());
            copy.RemoveNames();
            while (data.Count % 8 != 0)
                data.Add(0);
            var map = new int[copy.Symbols.Count];
            Array.Fill(map, -1);
            inputs.Add(new Input { Path = path, File = copy, CodeBase = code.Count, DataBase = data.Count, Map = map });
            code.AddRange(copy.Code);
            data.AddRange(copy.Data);
        }
        string First(Func<SefFile, string> get) => inputs.Select(i => get(i.File)).FirstOrDefault(s => s.Length > 0) ?? "";
        var result = new SefFile
        {
            Name = options.Name ?? (First(f => f.Name) is { Length: > 0 } n ? n : defaultName),
            Author = options.Author ?? First(f => f.Author),
            Version = options.Version ?? First(f => f.Version),
            License = options.License ?? First(f => f.License),
            Url = options.Url ?? First(f => f.Url),
            Code = [.. code],
            Data = [.. data]
        };
        Merge(inputs, result);
        Bind(inputs, result);
        SetEntry(result, options.Entry);
        foreach (Input input in inputs)
        {
            RemapCode(result.Code.AsSpan(input.CodeBase, input.File.Code.Length), input.Map);
            Relocate(input, result);
        }
        if (options.StripLocals)
            StripLocals(result);
        result.AppendNames();
        return result;
    }

    private static void RemapCode(Span<byte> code, int[] map)
    {
        for (int at = 0; Instruction.TryRead(code, at, out Instruction i); at += i.Size)
            if (i.HasSymbol && i.SymbolIndex < (uint)map.Length)
                BinaryPrimitives.WriteInt32LittleEndian(code[(at + 4)..], map[(int)i.SymbolIndex]);
    }

    private static void Relocate(Input input, SefFile result)
    {
        foreach (SefRelocation r in input.File.Relocations)
        {
            uint at = r.DataOffset + (uint)input.DataBase;
            if (r.SymbolIndex != SefFile.NoIndex)
            {
                result.Relocations.Add(new SefRelocation(at, (uint)input.Map[(int)r.SymbolIndex], r.Addend));
                continue;
            }
            Span<byte> placeholder = result.Data.AsSpan((int)at);
            uint offset = BinaryPrimitives.ReadUInt32LittleEndian(placeholder);
            BinaryPrimitives.WriteUInt32LittleEndian(placeholder, offset + (uint)input.DataBase);
            result.Relocations.Add(r with { DataOffset = at });
        }
    }

    /// <summary>Copies all symbols except unbound ones. Equal libraries, imports and natives become one.</summary>
    private static void Merge(List<Input> inputs, SefFile result)
    {
        var shared = new Dictionary<(SymbolType, string, uint), int>();
        var exports = new Dictionary<(SymbolType, string), string>();

        int Library(Input input, uint index)
        {
            ref int mapped = ref input.Map[index];
            if (mapped >= 0)
                return mapped;
            string name = input.File.Symbols[(int)index].Name;
            ref int known = ref CollectionsMarshal.GetValueRefOrAddDefault(shared, (SymbolType.Library, name, 0u), out bool exists);
            if (!exists)
            {
                known = result.Symbols.Count;
                result.Symbols.Add(new SefSymbol { Name = name, Type = SymbolType.Library });
            }
            return mapped = known;
        }

        foreach (Input input in inputs)
        {
            for (int i = 0; i < input.Map.Length; i++)
            {
                SefSymbol s = input.File.Symbols[i];
                if (s.Type == SymbolType.Library)
                    Library(input, (uint)i);
                if (s.Type == SymbolType.Library || s.IsUnbound)
                    continue;
                uint library = s.ModuleIndex == SefFile.NoIndex ? SefFile.NoIndex : (uint)Library(input, s.ModuleIndex);
                if (!s.IsDefined && shared.TryGetValue((s.Type, s.Name, library), out int known))
                {
                    input.Map[i] = known;
                    continue;
                }
                if (!s.IsDefined)
                    shared[(s.Type, s.Name, library)] = result.Symbols.Count;
                else if ((s.Flags & SymbolFlags.Export) != 0 && !exports.TryAdd((s.Type, s.Name), input.Path))
                    throw new LinkException("LNK002", $"'{s.Name}' is exported by {exports[(s.Type, s.Name)]} and {input.Path}");
                input.Map[i] = result.Symbols.Count;
                result.Symbols.Add(new SefSymbol
                {
                    Name = s.Name,
                    Type = s.Type,
                    Flags = s.Flags,
                    ModuleIndex = library,
                    Offset = !s.IsDefined ? 0 : s.Offset + (ulong)(s.Type == SymbolType.Function ? input.CodeBase : input.DataBase),
                    Size = s.Size
                });
            }
        }
    }

    private static void Bind(List<Input> inputs, SefFile result)
    {
        var missing = new List<string>();
        var definitions = result.Symbols.Select((s, i) => (Symbol: s, Index: i)).Where(x => x.Symbol.IsDefined)
            .ToLookup(x => (x.Symbol.Type, x.Symbol.Name));
        foreach (Input input in inputs)
        {
            for (int i = 0; i < input.Map.Length; i++)
            {
                SefSymbol s = input.File.Symbols[i];
                if (!s.IsUnbound)
                    continue;
                var candidates = definitions[(s.Type, s.Name)].ToList();
                int exported = candidates.FindIndex(c => (c.Symbol.Flags & SymbolFlags.Export) != 0);
                if (exported >= 0)
                    input.Map[i] = candidates[exported].Index;
                else if (candidates.Count == 1)
                    input.Map[i] = candidates[0].Index;
                else if (candidates.Count > 1)
                    throw new LinkException("LNK003", $"'{s.Name}', needed by {input.Path}, has several local definitions and no exported one");
                else
                    missing.Add($"'{s.Name}', needed by {input.Path}");
            }
        }
        if (missing.Count > 0)
            throw new LinkException("LNK001", $"undefined: {string.Join("; ", missing)}");
    }

    private static void SetEntry(SefFile result, string? name)
    {
        if (name != null)
        {
            foreach (SefSymbol s in result.Symbols)
                s.Flags &= ~SymbolFlags.Entry;
            SefSymbol found = result.Symbols.Where(s => s.IsDefined && s.Type == SymbolType.Function && s.Name == name)
                .MaxBy(s => s.Flags & SymbolFlags.Export)
                ?? throw new LinkException("LNK004", $"the entry function '{name}' does not exist");
            found.Flags |= SymbolFlags.Entry;
        }
        if (result.Symbols.Count(s => (s.Flags & SymbolFlags.Entry) != 0) > 1)
            throw new LinkException("LNK005", "more than one object has an entry point; choose one with --entry");
    }

    /// <summary>Removes local symbols. Those still needed lose only their name.</summary>
    public static void StripLocals(SefFile f)
    {
        var needed = new HashSet<uint>(f.Relocations.Select(r => r.SymbolIndex));
        for (int at = 0; Instruction.TryRead(f.Code, at, out Instruction i); at += i.Size)
            if (i.HasSymbol)
                needed.Add(i.SymbolIndex);
        var map = new int[f.Symbols.Count];
        var kept = new List<SefSymbol>();
        for (int i = 0; i < map.Length; i++)
        {
            SefSymbol s = f.Symbols[i];
            bool local = s.IsDefined && (s.Flags & SymbolFlags.Local) != 0;
            map[i] = -1;
            if (local && !needed.Contains((uint)i) && (s.Flags & (SymbolFlags.Entry | SymbolFlags.ReadOnly)) == 0)
                continue;
            if (local)
                s.Name = "";
            map[i] = kept.Count;
            kept.Add(s);
        }
        foreach (SefSymbol s in kept)
            if (s.ModuleIndex != SefFile.NoIndex)
                s.ModuleIndex = (uint)map[(int)s.ModuleIndex];
        RemapCode(f.Code, map);
        for (int i = 0; i < f.Relocations.Count; i++)
            if (f.Relocations[i].SymbolIndex != SefFile.NoIndex)
                f.Relocations[i] = f.Relocations[i] with { SymbolIndex = (uint)map[(int)f.Relocations[i].SymbolIndex] };
        f.Symbols.Clear();
        f.Symbols.AddRange(kept);
    }
}
