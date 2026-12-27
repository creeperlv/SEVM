using Sevm.Format;

namespace Sevm.Asm.Tests;

public static class Tools
{
    public static string Root { get; } = FindRoot();

    private static string FindRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "Sevm.slnx")))
            dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("repository not found");
    }

    public static SefFile Assemble(string source)
    {
        SefFile? f = Assembler.Assemble("test.sevmasm", source, out var diagnostics);
        Assert.Empty(diagnostics);
        return f!;
    }

    public static SefFile Link(params string[] sources) => Link(new LinkOptions(), sources);

    public static SefFile Link(LinkOptions options, params string[] sources) =>
        Linker.Link([.. sources.Select((s, i) => ($"o{i}", Assemble(s)))], "out", options);

    /// <summary>File -> assembly -> file gives the same bytes.</summary>
    public static void CheckRoundTrip(SefFile f)
    {
        string text = Disassembler.Run(f);
        SefFile? again = Assembler.Assemble("disassembled", text, out var diagnostics);
        Assert.True(diagnostics.Count == 0, string.Join("\n", diagnostics) + "\n" + text);
        Assert.True(f.ToBytes().AsSpan().SequenceEqual(again!.ToBytes()), text);
    }

    public static byte[] ReadHex(string path) => [.. File.ReadLines(path)
        .SelectMany(l => l.Split('#')[0].Split(' ', StringSplitOptions.RemoveEmptyEntries))
        .Select(h => Convert.ToByte(h, 16))];
}

public class FormatTests
{
    public static TheoryData<string> Vectors => [.. Directory.GetFiles(Path.Combine(Tools.Root, "tests", "vectors"), "*.hex").Select(p => Path.GetFileName(p))];

    [Theory]
    [MemberData(nameof(Vectors))]
    public void ReproducesGoldenVectors(string name)
    {
        byte[] bytes = Tools.ReadHex(Path.Combine(Tools.Root, "tests", "vectors", name));
        Assert.Equal(bytes, SefFile.Read(bytes).ToBytes());
    }

    [Fact]
    public void GoldenVectorMeansWhatItSays()
    {
        SefFile f = SefFile.Read(Tools.ReadHex(Path.Combine(Tools.Root, "tests", "vectors", "all.hex")));
        Assert.Equal(("vec", "a", "1.0"), (f.Name, f.Author, f.Version));
        Assert.Equal(["main", "helper", "msg"], f.Symbols.Select(s => s.Name));
        Assert.Empty(Inspector.Warnings(f));
        string text = Disassembler.Run(f);
        foreach (string expected in (string[])["set.int64 $0 42", "math1 sqrt double $4 $5", "load int16 $10 $11 -2", "jmp .main", "call 2 $4 .helper", "syscall 3 $7 0x0102 0x0304", "syscallt $7 0x0102 0x0304", "syscallr 3 $7 $8 $9", "syscallrt $7 $8 $9", "exc handler $20 .LD0", "exc throw $20", "@.helper", "readonly msg"])
            Assert.Contains(expected, text);
    }

    [Fact]
    public void RejectsEveryTruncation()
    {
        byte[] bytes = Tools.ReadHex(Path.Combine(Tools.Root, "tests", "vectors", "all.hex"));
        for (int i = 0; i < bytes.Length; i++)
            Assert.Throws<SefException>(() => SefFile.Read(bytes.AsSpan(0, i)));
        Assert.Throws<SefException>(() => SefFile.Read([.. bytes, 0]));
    }

    [Fact]
    public void SurvivesEveryBitFlip()
    {
        byte[] bytes = Tools.ReadHex(Path.Combine(Tools.Root, "tests", "vectors", "all.hex"));
        for (int i = 0; i < bytes.Length * 8; i++)
        {
            bytes[i / 8] ^= (byte)(1 << (i % 8));
            try
            {
                SefFile f = SefFile.Read(bytes);
                Inspector.Run(f);
                Disassembler.Run(f);
            }
            catch (SefException)
            {
            }
            bytes[i / 8] ^= (byte)(1 << (i % 8));
        }
    }

    [Fact]
    public void KeepsSignature()
    {
        SefFile f = Tools.Assemble("code:\n.main:\nhalt");
        f.Signature = [1, 2, 3];
        byte[] bytes = f.ToBytes();
        Assert.Equal([1, 2, 3], SefFile.Read(bytes).Signature);
        Assert.Equal(f.GetSignedBytes(true), bytes[..^7]);
    }

    [Fact]
    public void RoundTripsDifficultContent()
    {
        Tools.CheckRoundTrip(Tools.Assemble("""
            symbols:
            func .'a b' "same"
            func .c "same"
            global '_' "x y"
            extern func .'q\'"' "weird;name"
            data:
            s1 "a\tb;c\"d"
            '_' x"00 00 00 00 00 00"
            bin x"FF FE 00"
            '1st' lstr ""
            _ x"01 02"
            p x"" @s1+3 @.c
            'align' uint8 1
            'colon:' zero 1
            code:
            .'a b':
            jmp .x
            .c:
            bytes x"11 01 04 00 00 00 00 00 01 02 03 04 00 00 00 00"
            .x:
            jz $1 .end
            bytes x"21 00 00 00 03 00 00 00"
            set.double $1 1.25
            sym $2 'align'
            .end:
            """));
    }

    [Fact]
    public void DoesNotInventAnEntryPoint()
    {
        SefFile f = Tools.Assemble("symbols:\nentry .other\ncode:\n.main:\nnop\n.other:\nhalt\ncall 0 $0 .main");
        foreach (SefSymbol s in f.Symbols)
            s.Flags &= ~SymbolFlags.Entry;
        Tools.CheckRoundTrip(f);
    }
}

public class LinkerTests
{
    private const string Main = """
        symbols:
        extern func .helper
        extern global shared
        library io "std.io"
        import func io .puts
        native func "host" .now
        data:
        text "main"
        ptr @shared+4
        self @+0x2
        code:
        .main:
        set.uint64 $1 0x23
        call 1 $2 .helper
        sym $3 shared
        call 0 $4 .puts
        call 0 $4 .now
        jmp .main
        """;

    private const string Helper = """
        symbols:
        library other "std.io"
        import func other .puts2
        import func other .puts
        native func "host" .now
        export .helper
        data:
        text "helper"
        shared int32 1 2
        me @+0x1
        code:
        .local:
        nop
        .helper:
        call 0 $1 .puts
        call 0 $1 .now
        call 0 $1 .local
        ret $0
        """;

    [Fact]
    public void BindsAndRebases()
    {
        SefFile f = Tools.Link(Main, Helper);
        Assert.Equal("out", f.Name);
        Assert.Equal(["std.io", "puts", "host", "now", "text", "ptr", "self", "main", "puts2", "helper", "text", "shared", "me", "local"],
            f.Symbols.Select(s => s.Name));
        var i = new List<Instruction>();
        for (int at = 0; Instruction.TryRead(f.Code, at, out Instruction x); at += x.Size)
            i.Add(x);
        string Target(int n) => f.Symbols[(int)i[n].SymbolIndex].Name;
        Assert.Equal(0x23ul, i[0].Payload); /* data that looks like an opcode is left alone */
        Assert.Equal(["helper", "shared", "puts", "now"], new[] { 1, 2, 3, 4 }.Select(Target));
        Assert.Equal(-48, i[5].Imm32);
        Assert.Equal(["puts", "now", "local"], new[] { 7, 8, 9 }.Select(Target));
        SefSymbol helper = f.Symbols.Single(s => s.Name == "helper");
        Assert.Equal(56ul + 8, helper.Offset);
        SefSymbol shared = f.Symbols.Single(s => s.Name == "shared");
        Assert.Equal(new SefRelocation(8, (uint)f.Symbols.IndexOf(shared), 4), f.Relocations[0]);
        Assert.Equal(24ul + 8, shared.Offset);
        SefSymbol me = f.Symbols.Single(s => s.Name == "me");
        Assert.Equal(24u + 1, BitConverter.ToUInt32(f.Data, (int)me.Offset));
        Tools.CheckRoundTrip(f);
        Assert.Equal(f.ToBytes(), Tools.Link(Main, Helper).ToBytes());
        Tools.CheckRoundTrip(Tools.Link(Helper, Main));
    }

    [Fact]
    public void StripsLocals()
    {
        SefFile f = Tools.Link(new LinkOptions { StripLocals = true, Name = "n", Url = "u" }, Main, Helper);
        Assert.Equal(("n", "u"), (f.Name, f.Url));
        Assert.DoesNotContain(f.Symbols, s => s.Name is "text" or "local" or "main" or "shared");
        Assert.Contains(f.Symbols, s => s.Name == "helper");
        Assert.Single(f.Symbols, s => (s.Flags & SymbolFlags.Entry) != 0);
        Assert.Empty(Inspector.Warnings(f));
        Tools.CheckRoundTrip(f);
    }

    [Theory]
    [InlineData("LNK001", "symbols:\nextern func .x\ncode:\n.main:\ncall 0 $0 .x")]
    [InlineData("LNK001", "symbols:\nextern global x\ncode:\n.main:\nsym $0 x", "symbols:\nexport .x\ncode:\n.x:\nhalt")]
    [InlineData("LNK002", "symbols:\nexport .x\ncode:\n.x:\nhalt", "symbols:\nexport .x\ncode:\n.x:\nhalt")]
    [InlineData("LNK003", "symbols:\nextern func .x\ncode:\n.main:\ncall 0 $0 .x", "symbols:\nfunc .x\ncode:\n.x:\nhalt", "symbols:\nfunc .x\ncode:\n.x:\nhalt")]
    [InlineData("LNK005", "code:\n.main:\nhalt", "code:\n.main:\nhalt")]
    public void ReportsErrors(string code, params string[] sources) =>
        Assert.Equal(code, Assert.Throws<LinkException>(() => Tools.Link(sources)).Code);

    [Fact]
    public void ChoosesTheEntry()
    {
        const string source = "symbols:\nfunc .other\ncode:\n.main:\nhalt\n.other:\nhalt";
        SefFile f = Tools.Link(new LinkOptions { Entry = "other" }, source);
        Assert.Equal("other", f.Symbols.Single(s => (s.Flags & SymbolFlags.Entry) != 0).Name);
        Assert.Equal("LNK004", Assert.Throws<LinkException>(() => Tools.Link(new LinkOptions { Entry = "x" }, source)).Code);
    }

    [Fact]
    public void SourceLinesOfAllObjectsGoIntoOneTable()
    {
        SefFile[] objects = [Tools.Assemble(Main), Tools.Assemble(Helper), Tools.Assemble("symbols:\nexport .last\ncode:\n.last:\nnop\nhalt")];
        objects[0].RemoveNames();
        objects[2].RemoveNames();
        LineRow[] first = [new(0, "a/A.cs", 3), new(8, null, 0), new(16, "B.cs", 4_000_000_000)], third = [new(0, "\u00FC.cs", 1)];
        LineTable.Add(objects[0], [first[0], first[0] with { Offset = 4 }, first[1], new(12, "A.cs", 0), first[2]]);
        Assert.Equal(first, LineTable.Read(objects[0]));
        LineTable.Add(objects[2], third);
        Assert.Empty(LineTable.Read(objects[1]));
        objects[0].AppendNames();
        objects[2].AppendNames();

        SefFile f = Linker.Link([("a", objects[0]), ("b", objects[1])], "out", new LinkOptions { StripLocals = true });
        uint size = (uint)objects[0].Code.Length;
        LineRow[] expected = [.. first, new(size, null, 0)];
        Assert.Equal(expected, LineTable.Read(f));
        Assert.Equal(expected, LineTable.Read(SefFile.Read(f.ToBytes())));
        SefFile again = Linker.Link([("c", objects[2]), ("f", f)], "out", new LinkOptions());
        uint before = (uint)objects[2].Code.Length;
        Assert.Equal([third[0], .. expected.Select(r => r with { Offset = r.Offset + before })], LineTable.Read(again));
        Assert.Single(again.Symbols, s => s.Name == LineTable.SymbolName);

        SefSymbol table = LineTable.Find(objects[2])!;
        foreach (int word in new[] { 0, 1, 2, 3, 5 }) /* the version, both counts, the name, the file */
        {
            SefFile damaged = SefFile.Read(objects[2].ToBytes());
            damaged.Data[(int)table.Offset + word * 4 + 3] = 0x7F;
            Assert.Throws<SefException>(() => LineTable.Read(damaged));
        }
    }

    [Fact]
    public void WholeCorpusRoundTrips()
    {
        string[] sources = [.. Directory.GetFiles(Path.Combine(Tools.Root, "tests"), "*.sevmasm", SearchOption.AllDirectories)];
        Assert.NotEmpty(sources);
        foreach (string path in sources)
        {
            SefFile? f = Assembler.Assemble(path, File.ReadAllText(path), out var diagnostics);
            Assert.Empty(diagnostics);
            Tools.CheckRoundTrip(f!);
        }
    }
}
