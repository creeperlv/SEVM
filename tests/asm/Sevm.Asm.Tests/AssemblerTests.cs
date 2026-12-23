using System.Text.RegularExpressions;
using Sevm.Format;

namespace Sevm.Asm.Tests;

public class AssemblerTests
{
    private static string CodeHex(string body)
    {
        SefFile f = Tools.Assemble("symbols:\nextern func .ext\ndata:\nmsg \"abc\"\ncode:\n.main:\n" + body);
        return Convert.ToHexString(f.Code);
    }

    /* Expected bytes derived by hand from INSTRUCTIONS.md. Symbols: 0 ext, 1 msg, 2 main. */
    [Theory]
    [InlineData("nop", "0000000000000000")]
    [InlineData("halt", "0F00000000000000")]
    [InlineData("math2 add uint8 $18 $19 $20", "0101051213140000")]
    [InlineData("math2 shr int64 $1 $2 $255", "010E040102FF0000")]
    [InlineData("math2 atan2 double $1 $2 $3", "01070A0102030000")]
    [InlineData("math2 sub memptr $1 $2 $3", "01020B0102030000")]
    [InlineData("math1 sin float $20 $21", "0205091415000000")]
    [InlineData("math1 round double $1 $2", "020A0A0102000000")]
    [InlineData("cvt uint8 float $20", "0305091414000000")]
    [InlineData("cvt int64 int8 $1 $2", "0304010102000000")]
    [InlineData("mov $1 $2", "1001020000000000")]
    [InlineData("set.uint8 $18 10", "11120800000000000A00000000000000")]
    [InlineData("set.int32 $1 -2", "1101080000000000FEFFFFFFFFFFFFFF")]
    [InlineData("set.int32 $1 0xFFFFFFFE", "1101080000000000FEFFFFFFFFFFFFFF")]
    [InlineData("set.uint64 $1 0x1122334455667788", "11010800000000008877665544332211")]
    [InlineData("set.float $1 1.5", "11010800000000000000C03F00000000")]
    [InlineData("set.double $1 -2e0", "110108000000000000000000000000C0")]
    [InlineData("set.double $1 -inf", "1101080000000000000000000000F0FF")]
    [InlineData("set.uint64 $2 %msg", "11020800000000000300000000000000")]
    [InlineData("sym $3 msg", "1203000001000000")]
    [InlineData("sym $3 .main", "1203000002000000")]
    [InlineData("load int16 $1 $2", "1302010200000000")]
    [InlineData("load memptr $1 $2 -2", "130B0102FEFF0000")]
    [InlineData("store double $1 $2 0x10", "140A010210000000")]
    [InlineData("alloc $1 $2", "1501020000000000")]
    [InlineData("free $9", "1609000000000000")]
    [InlineData("memcpy $1 $2 $3", "1701020300000000")]
    [InlineData("realloc $1 $2 $3", "1801020300000000")]
    [InlineData("cmp gte uint32 $1 $2 $3", "2006070102030000")]
    [InlineData("jmp .main", "2100000000000000")]
    [InlineData("nop\njnz $4 .main", "000000000000000022040000F8FFFFFF")]
    [InlineData("jz $4 .end\n.end:\nnop", "22040100080000000000000000000000")]
    [InlineData("call 2 $4 .ext", "2302040000000000")]
    [InlineData("callptr 16 $5 $6", "2410050600000000")]
    [InlineData("ret $7", "2507000000000000")]
    [InlineData("syscall 3 $7 0x0102 772", "2603070002010403")]
    [InlineData("syscallt $7 0x0102 772", "2707000002010403")]
    [InlineData("syscallt $7 0 1", "2707000000000100")]
    [InlineData("syscallr 3 $7 $8 $9", "2803070809000000")]
    [InlineData("syscallrt $7 $8 $9", "2907080900000000")]
    [InlineData("exc handler $20 .end\n.end:\nnop", "2A011400080000000000000000000000")]
    [InlineData("nop\nexc handler $4 .main", "00000000000000002A010400F8FFFFFF")]
    [InlineData("exc handler none", "2A01000000000000")]
    [InlineData("exc throw $255", "2A02FF0000000000")]
    [InlineData("bytes x\"77 00 00 00 00 00 00 01\"", "7700000000000001")]
    public void EncodesEveryMnemonic(string source, string expected) => Assert.Equal(expected, CodeHex(source));

    [Fact]
    public void LaysOutData()
    {
        SefFile f = Tools.Assemble("""
            data:
            a "x"
            n %s
            s "héllo\n\x41"
            l lstr "ab"
            b int16 -1 2 double 0.5
            p @s+2 x"01" @.f
            _ zero 3
            q @+0x10
            align 8
            e zero 0
            code:
            .f:
            halt
            """);
        Assert.True(f.RemoveNames());
        byte[] d = f.Data;
        SefSymbol S(string n) => f.Symbols.Single(s => s.Name == n);
        Assert.Equal((0ul, 2ul), (S("a").Offset, S("a").Size));
        Assert.Equal(8ul, S("n").Offset);
        Assert.Equal(8ul, BitConverter.ToUInt64(d, 8)); /* é has two bytes, the NUL is not counted */
        Assert.Equal((16ul, 9ul), (S("s").Offset, S("s").Size));
        Assert.Equal((28ul, 7ul), (S("l").Offset, S("l").Size));
        Assert.Equal("02000000616200", Convert.ToHexString(d.AsSpan(28, 7)));
        Assert.Equal((36ul, 12ul), (S("b").Offset, S("b").Size));
        Assert.Equal("FFFF0200000000000000E03F", Convert.ToHexString(d.AsSpan(36, 12)));
        Assert.Equal((48ul, 17ul), (S("p").Offset, S("p").Size));
        Assert.Equal(72ul, S("q").Offset);
        Assert.Equal(0x10ul, BitConverter.ToUInt64(d, 72));
        Assert.Equal([new(48, 2, 2), new(57, (uint)f.Symbols.FindIndex(s => s.Name == "f"), 0), new(72, SefFile.NoIndex, 0)], f.Relocations);
        Assert.Equal(80ul, S("e").Offset);
    }

    [Fact]
    public void SetsSymbolKindsAndFlags()
    {
        SefFile f = Tools.Assemble("""
            symbols:
            module name "demo"
            library io "std.io"
            import func io .puts
            import global io 'the counter' "counter"
            extern global tbl
            native func "host" .now "now_ns"
            native func "" .bare
            export .main "start"
            func .util
            readonly msg
            data:
            msg "x"
            other "y"
            code:
            .main:
            call 0 $1 .used
            jmp .label
            .label:
            halt
            .used:
            .util:
            ret $0
            """);
        Assert.Equal("demo", f.Name);
        var actual = f.Symbols.Select(s => $"{s.Name} {s.Type} {s.Flags} {(int)s.ModuleIndex} {s.Offset}");
        Assert.Equal([
            "std.io Library None -1 0",
            "puts Function Import 0 0",
            "counter Global Import 0 0",
            "tbl Global Import -1 0",
            "host Library None -1 0",
            "now_ns Native None 4 0",
            "bare Native None -1 0",
            "start Function Export, Entry -1 0",
            "util Function Local -1 24",
            "msg Global Local, ReadOnly -1 0",
            "other Global Local -1 2",
            "used Function Local -1 24"], actual);
    }

    [Theory]
    [InlineData("data:\na \"x", 2, 3, "ASM001")]
    [InlineData("data:\na \"\\q\"", 2, 4, "ASM001")]
    [InlineData("symbols:\nfoo", 2, 1, "ASM002")]
    [InlineData("code:\n  blah $1", 2, 3, "ASM002")]
    [InlineData("code:\nmov $1", 2, 7, "ASM003")]
    [InlineData("code:\nmov $1 $2 $3", 2, 11, "ASM003")]
    [InlineData("code:\nmov 1 $2", 2, 5, "ASM004")]
    [InlineData("code:\nret $256", 2, 5, "ASM004")]
    [InlineData("data:\na x\"123\"", 2, 3, "ASM004")]
    [InlineData("code:\ncvt int3 int8 $1", 2, 5, "ASM005")]
    [InlineData("code:\nmath2 foo int8 $1 $1 $1", 2, 7, "ASM005")]
    [InlineData("code:\nset.uint8 $1 256", 2, 14, "ASM006")]
    [InlineData("code:\nset.uint8 $1 -1", 2, 14, "ASM006")]
    [InlineData("code:\nload int8 $1 $2 32768", 2, 17, "ASM006")]
    [InlineData("code:\ncallptr 17 $1 $2", 2, 9, "ASM006")]
    [InlineData("data:\na \"x\"\na \"y\"", 3, 1, "ASM007")]
    [InlineData("code:\njmp .x", 2, 5, "ASM008")]
    [InlineData("symbols:\nexport .x", 2, 8, "ASM008")]
    [InlineData("data:\np @x", 2, 4, "ASM008")]
    [InlineData("symbols:\nimport func io .x", 2, 13, "ASM008")]
    [InlineData("symbols:\nextern func x", 2, 13, "ASM009")]
    [InlineData("data:\nd \"x\"\ncode:\ncall 0 $1 d", 4, 11, "ASM009")]
    [InlineData("symbols:\nreadonly e\ndata:\ne zero 0", 4, 1, "ASM009")]
    [InlineData("data:\nf $\"does not exist\"", 2, 3, "ASM010")]
    [InlineData("nop", 1, 1, "ASM011")]
    [InlineData("code:\nmath2 and double $1 $1 $1", 2, 1, "ASM012")]
    [InlineData("code:\nsyscall 0 $1 0 1", 2, 1, "ASM012")]
    [InlineData("code:\n.a:\nexc handler $1 .a", 3, 16, "ASM012")]
    [InlineData("code:\nexc handler $1 .x", 2, 16, "ASM008")]
    [InlineData("code:\nexc catch $1", 2, 5, "ASM005")]
    [InlineData("code:\nexc throw none", 2, 11, "ASM004")]
    [InlineData("code:\nexc handler $1", 2, 15, "ASM003")]
    public void ReportsErrorsWithPosition(string source, int line, int column, string code)
    {
        Assert.Null(Assembler.Assemble("t.sevmasm", source, out var diagnostics));
        Diagnostic d = Assert.Single(diagnostics);
        Assert.Equal((line, column, code), (d.Line, d.Column, d.Code));
        Assert.StartsWith($"t.sevmasm:{line}:{column}: error {code}: ", d.ToString());
    }

    [Fact]
    public void ReportsSeveralErrorsInOneRun()
    {
        Assembler.Assemble("t", "code:\nfoo\nret $1\nret 1\njmp .x", out var diagnostics);
        Assert.Equal([(2, "ASM002"), (4, "ASM004"), (5, "ASM008")], diagnostics.Select(d => (d.Line, d.Code)));
    }

    [Fact]
    public void ExamplesInTheDocumentationAssemble()
    {
        string text = File.ReadAllText(Path.Combine(Tools.Root, "docs", "ASSEMBLY.md"));
        var examples = Regex.Matches(text.ReplaceLineEndings("\n"), "```asm\n(.*?)```", RegexOptions.Singleline);
        Assert.True(examples.Count >= 3);
        string dir = Directory.CreateTempSubdirectory("sevmasm").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "file"), "content");
            foreach (Match m in examples)
            {
                SefFile? f = Assembler.Assemble(Path.Combine(dir, "example.sevmasm"), m.Groups[1].Value, out var diagnostics);
                Assert.Empty(diagnostics);
                Tools.CheckRoundTrip(f!);
            }
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
