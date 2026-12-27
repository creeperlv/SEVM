using System.Buffers.Binary;
using System.Text;

namespace Sevm.Format;

public enum SymbolType : ushort { None, Library, Function, Global, Native }

[Flags]
public enum SymbolFlags : ushort { None = 0, Local = 1, Export = 2, Import = 4, Entry = 8, ReadOnly = 16 }

public sealed class SefSymbol
{
    public required string Name { get; set; }
    /// <summary>Position of the name in the data section. Set by <see cref="SefFile.AppendNames"/>.</summary>
    public ulong NameOffset { get; set; }
    public SymbolType Type { get; set; }
    public SymbolFlags Flags { get; set; }
    public uint ModuleIndex { get; set; } = SefFile.NoIndex;
    public ulong Offset { get; set; }
    public ulong Size { get; set; }

    /// <summary>Has to be defined by another object file.</summary>
    public bool IsUnbound => (Flags & SymbolFlags.Import) != 0 && ModuleIndex == SefFile.NoIndex;
    public bool IsDefined => Type is SymbolType.Function or SymbolType.Global && (Flags & SymbolFlags.Import) == 0;
}

public readonly record struct SefRelocation(uint DataOffset, uint SymbolIndex, uint Addend);

public sealed class SefException(string message) : Exception(message);

/// <summary>A `.sevm` or `.sevo` file.</summary>
public sealed class SefFile
{
    public const uint NoIndex = uint.MaxValue;
    public const uint FormatVersion = 1;
    private const int SymbolSize = 32, RelocationSize = 12;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    public string Name { get; set; } = "";
    public string Author { get; set; } = "";
    public string Version { get; set; } = "";
    public string License { get; set; } = "";
    public string Url { get; set; } = "";
    public byte[] Code { get; set; } = [];
    public byte[] Data { get; set; } = [];
    public List<SefSymbol> Symbols { get; } = [];
    public List<SefRelocation> Relocations { get; } = [];
    /// <summary>Detached CMS SignedData, null if the module is not signed.</summary>
    public byte[]? Signature { get; set; }

    /* ---- Symbol names ------------------------------------------------------ */

    /// <summary>
    /// Appends the symbol names to the data section, each distinct name once, in symbol order.
    /// All tools write names this way, which lets <see cref="RemoveNames"/> find them again.
    /// </summary>
    public void AppendNames()
    {
        var (pool, offsets) = BuildNames();
        for (int i = 0; i < Symbols.Count; i++)
            Symbols[i].NameOffset = (ulong)(Data.Length + offsets[i]);
        Data = [.. Data, .. pool];
    }

    /// <summary>Removes the names written by <see cref="AppendNames"/>. False if the file has another layout.</summary>
    public bool RemoveNames()
    {
        var (pool, offsets) = BuildNames();
        int start = Data.Length - pool.Length;
        if (start < 0 || !Data.AsSpan(start).SequenceEqual(pool))
            return false;
        for (int i = 0; i < Symbols.Count; i++)
            if (Symbols[i].NameOffset != (ulong)(start + offsets[i]))
                return false;
        Data = Data[..start];
        return true;
    }

    private (byte[] Pool, int[] Offsets) BuildNames()
    {
        var pool = new List<byte>();
        var known = new Dictionary<string, int>();
        var offsets = new int[Symbols.Count];
        for (int i = 0; i < offsets.Length; i++)
        {
            string name = Symbols[i].Name;
            if (!known.TryGetValue(name, out offsets[i]))
            {
                if (name.Contains('\0'))
                    throw new SefException("a symbol name contains a NUL character");
                known[name] = offsets[i] = pool.Count;
                pool.AddRange(Utf8.GetBytes(name));
                pool.Add(0);
            }
        }
        return ([.. pool], offsets);
    }

    /* ---- Writing -------------------------------------------------------------- */

    /// <summary>Removes local symbols. Those still needed lose only their name. The table of source lines stays.</summary>
    public void StripLocals()
    {
        var needed = new HashSet<uint>(Relocations.Select(r => r.SymbolIndex));
        for (int at = 0; Instruction.TryRead(Code, at, out Instruction i); at += i.Size)
            if (i.HasSymbol)
                needed.Add(i.SymbolIndex);
        var map = new int[Symbols.Count];
        var kept = new List<SefSymbol>();
        for (int i = 0; i < map.Length; i++)
        {
            SefSymbol s = Symbols[i];
            bool local = s.IsDefined && (s.Flags & SymbolFlags.Local) != 0;
            map[i] = -1;
            if (local && !needed.Contains((uint)i) && (s.Flags & (SymbolFlags.Entry | SymbolFlags.ReadOnly)) == 0)
                continue;
            if (local && s.Name != LineTable.SymbolName)
                s.Name = "";
            map[i] = kept.Count;
            kept.Add(s);
        }
        foreach (SefSymbol s in kept)
            if (s.ModuleIndex != SefFile.NoIndex)
                s.ModuleIndex = (uint)map[(int)s.ModuleIndex];
        RemapCode(Code, map);
        for (int i = 0; i < Relocations.Count; i++)
            if (Relocations[i].SymbolIndex != SefFile.NoIndex)
                Relocations[i] = Relocations[i] with { SymbolIndex = (uint)map[(int)Relocations[i].SymbolIndex] };
        Symbols.Clear();
        Symbols.AddRange(kept);
    }

    /// <summary>Replaces the symbol indices in the instructions.</summary>
    public static void RemapCode(Span<byte> code, int[] map)
    {
        for (int at = 0; Instruction.TryRead(code, at, out Instruction i); at += i.Size)
            if (i.HasSymbol && i.SymbolIndex < (uint)map.Length)
                BinaryPrimitives.WriteInt32LittleEndian(code[(at + 4)..], map[(int)i.SymbolIndex]);
    }

    /// <summary>The bytes covered by a signature: everything before its length field.</summary>
    public byte[] GetSignedBytes(bool signed)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write("SEVM"u8);
        w.Write(FormatVersion);
        foreach (string text in (string[])[Name, Author, Version, License, Url])
        {
            byte[] bytes = Utf8.GetBytes(text);
            w.Write(bytes.Length);
            w.Write(bytes);
        }
        w.Write(signed ? (byte)1 : (byte)0);
        w.Write((ulong)Code.Length);
        w.Write((ulong)Data.Length);
        w.Write(Code);
        w.Write(Data);
        w.Write((ulong)Symbols.Count);
        foreach (SefSymbol s in Symbols)
        {
            w.Write(s.NameOffset);
            w.Write((ushort)s.Type);
            w.Write((ushort)s.Flags);
            w.Write(s.ModuleIndex);
            w.Write(s.Offset);
            w.Write(s.Size);
        }
        w.Write((ulong)Relocations.Count);
        foreach (SefRelocation r in Relocations)
        {
            w.Write(r.DataOffset);
            w.Write(r.SymbolIndex);
            w.Write(r.Addend);
        }
        w.Flush();
        return stream.ToArray();
    }

    public byte[] ToBytes()
    {
        byte[] body = GetSignedBytes(Signature != null);
        if (Signature == null)
            return body;
        byte[] length = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(length, Signature.Length);
        return [.. body, .. length, .. Signature];
    }

    /* ---- Reading --------------------------------------------------------------- */

    private ref struct Reader(ReadOnlySpan<byte> bytes)
    {
        private ReadOnlySpan<byte> rest = bytes;

        public ReadOnlySpan<byte> Take(ulong length)
        {
            if (length > (ulong)rest.Length)
                throw new SefException("the file is truncated");
            ReadOnlySpan<byte> result = rest[..(int)length];
            rest = rest[(int)length..];
            return result;
        }
        public uint U32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));
        public ulong U64() => BinaryPrimitives.ReadUInt64LittleEndian(Take(8));
        public string Text() => Utf8.GetString(Take(U32()));
        public int Count(int size)
        {
            ulong n = U64();
            if (n > (ulong)(rest.Length / size))
                throw new SefException("the file is truncated");
            return (int)n;
        }
        public readonly bool AtEnd => rest.IsEmpty;
    }

    public static SefFile Read(ReadOnlySpan<byte> bytes)
    {
        var r = new Reader(bytes);
        var f = new SefFile();
        try
        {
            if (!r.Take(4).SequenceEqual("SEVM"u8))
                throw new SefException("not a SEVM file");
            uint version = r.U32();
            if (version != FormatVersion)
                throw new SefException($"unsupported format version {version}");
            f.Name = r.Text();
            f.Author = r.Text();
            f.Version = r.Text();
            f.License = r.Text();
            f.Url = r.Text();
            byte signed = r.Take(1)[0];
            if (signed > 1)
                throw new SefException("invalid signature flag");
            ulong code = r.U64(), data = r.U64();
            f.Code = r.Take(code).ToArray();
            f.Data = r.Take(data).ToArray();
            int count = r.Count(SymbolSize);
            for (int i = 0; i < count; i++)
            {
                ulong name = r.U64();
                ReadOnlySpan<byte> s = r.Take(8);
                f.Symbols.Add(new SefSymbol
                {
                    Name = f.ReadName(name),
                    NameOffset = name,
                    Type = (SymbolType)BinaryPrimitives.ReadUInt16LittleEndian(s),
                    Flags = (SymbolFlags)BinaryPrimitives.ReadUInt16LittleEndian(s[2..]),
                    ModuleIndex = BinaryPrimitives.ReadUInt32LittleEndian(s[4..]),
                    Offset = r.U64(),
                    Size = r.U64()
                });
            }
            count = r.Count(RelocationSize);
            for (int i = 0; i < count; i++)
                f.Relocations.Add(new SefRelocation(r.U32(), r.U32(), r.U32()));
            if (signed == 1)
                f.Signature = r.Take(r.U32()).ToArray();
        }
        catch (DecoderFallbackException)
        {
            throw new SefException("a text is not valid UTF-8");
        }
        if (!r.AtEnd)
            throw new SefException("unexpected bytes after the end");
        f.Check();
        return f;
    }

    private string ReadName(ulong offset)
    {
        if (offset >= (ulong)Data.Length)
            throw new SefException("a symbol name lies outside of the data section");
        ReadOnlySpan<byte> s = Data.AsSpan((int)offset);
        int end = s.IndexOf((byte)0);
        if (end < 0)
            throw new SefException("a symbol name is not terminated");
        return Utf8.GetString(s[..end]);
    }

    /// <summary>The checks the VM loader makes too, so that tools can rely on valid indexes and ranges.</summary>
    private void Check()
    {
        if (Code.Length % 8 != 0)
            throw new SefException("the code length is not a multiple of 8");
        foreach (SefSymbol s in Symbols)
        {
            bool import = (s.Flags & SymbolFlags.Import) != 0;
            bool ok = s.Type switch
            {
                SymbolType.None or SymbolType.Library => true,
                SymbolType.Function => import || (s.Offset < (ulong)Code.Length && s.Offset % 8 == 0),
                SymbolType.Global => import || (s.Offset <= (ulong)Data.Length && s.Size <= (ulong)Data.Length - s.Offset),
                SymbolType.Native => true,
                _ => false
            };
            if (s.Type != SymbolType.None && s.ModuleIndex != NoIndex)
                ok &= (import || s.Type == SymbolType.Native) && s.ModuleIndex < (uint)Symbols.Count && Symbols[(int)s.ModuleIndex].Type == SymbolType.Library;
            if (!ok)
                throw new SefException($"symbol '{s.Name}' is invalid");
        }
        foreach (SefRelocation r in Relocations)
            if ((ulong)r.DataOffset + 8 > (ulong)Data.Length || (r.SymbolIndex != NoIndex && r.SymbolIndex >= (uint)Symbols.Count))
                throw new SefException($"the relocation at 0x{r.DataOffset:X} is invalid");
    }
}
