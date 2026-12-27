using System.Buffers.Binary;
using System.Text;

namespace Sevm.Format;

/// <summary>The code from Offset on, up to the next row, belongs to this line. File null: not known.</summary>
public readonly record struct LineRow(uint Offset, string? File, uint Line);

/// <summary>The global `$lines`, which adds file and line to stack traces. See "Source lines" in docs/DESIGN.md.</summary>
public static class LineTable
{
    public const string SymbolName = "$lines";
    private const uint Version = 1;
    private const int Header = 12, RowSize = 12;

    /// <summary>Adds the table to a file. The rows are in the order of their offsets.</summary>
    public static void Add(SefFile file, IEnumerable<LineRow> rows)
    {
        var files = new List<string>();
        var numbers = new List<uint>();
        LineRow last = default;
        foreach (LineRow r in rows)
        {
            LineRow row = r.File == null || r.Line == 0 ? new LineRow(r.Offset, null, 0) : r;
            if (row.File == last.File && row.Line == last.Line)
                continue;
            last = row;
            if (numbers.Count > 0 && numbers[^3] == row.Offset)
                numbers.RemoveRange(numbers.Count - 3, 3); /* the one before has no code */
            int index = row.File == null ? 0 : files.IndexOf(row.File);
            if (index < 0)
            {
                index = files.Count;
                files.Add(row.File!);
            }
            numbers.AddRange([row.Offset, (uint)index, row.Line]);
        }
        if (numbers.Count == 0)
            return;
        byte[][] names = [.. files.Select(f => Encoding.UTF8.GetBytes(f + "\0"))];
        var words = new List<uint> { Version, (uint)files.Count, (uint)(numbers.Count / 3) };
        int at = Header + files.Count * 4 + numbers.Count * 4;
        foreach (byte[] n in names)
        {
            words.Add((uint)at);
            at += n.Length;
        }
        words.AddRange(numbers);

        int start = (file.Data.Length + 7) / 8 * 8;
        var data = new byte[start + at];
        file.Data.CopyTo(data, 0);
        for (int i = 0; i < words.Count; i++)
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(start + i * 4), words[i]);
        int name = start + words.Count * 4;
        foreach (byte[] n in names)
        {
            n.CopyTo(data, name);
            name += n.Length;
        }
        file.Data = data;
        file.Symbols.Add(new SefSymbol
        {
            Name = SymbolName, Type = SymbolType.Global, Flags = SymbolFlags.Local | SymbolFlags.ReadOnly,
            Offset = (ulong)start, Size = (ulong)at
        });
    }

    public static SefSymbol? Find(SefFile file) =>
        file.Symbols.FirstOrDefault(s => s.Type == SymbolType.Global && s.IsDefined && s.Name == SymbolName);

    /// <summary>The rows of a file, or none.</summary>
    public static List<LineRow> Read(SefFile file)
    {
        var rows = new List<LineRow>();
        if (Find(file) is not { } symbol)
            return rows;
        if (symbol.Offset > (ulong)file.Data.Length || symbol.Size > (ulong)file.Data.Length - symbol.Offset)
            throw Damaged();
        byte[] table = file.Data[(int)symbol.Offset..(int)(symbol.Offset + symbol.Size)];
        uint Word(long at) => at + 4 <= table.Length ? BinaryPrimitives.ReadUInt32LittleEndian(table.AsSpan((int)at)) : throw Damaged();
        if (Word(0) != Version)
            throw Damaged();
        uint files = Word(4), count = Word(8);
        for (long i = 0; i < count; i++)
        {
            long at = Header + files * 4L + i * RowSize;
            uint line = Word(at + 8);
            if (line == 0)
            {
                rows.Add(new LineRow(Word(at), null, 0));
                continue;
            }
            uint index = Word(at + 4), name = index < files ? Word(Header + index * 4L) : throw Damaged();
            int end = name < table.Length ? Array.IndexOf(table, (byte)0, (int)name) : -1;
            rows.Add(new LineRow(Word(at), end >= 0 ? Encoding.UTF8.GetString(table, (int)name, end - (int)name) : throw Damaged(), line));
        }
        return rows;
    }

    private static SefException Damaged() => new($"the table {SymbolName} is damaged");
}
