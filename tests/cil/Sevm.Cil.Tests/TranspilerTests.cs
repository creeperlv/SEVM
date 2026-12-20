using System.Reflection;
using System.Text.RegularExpressions;
using Sevm.Cil;
using Sevm.Format;

namespace Sevm.Cil.Tests;

public class TranspilerTests
{
    private static string Metadata(string key) =>
        typeof(TranspilerTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == key).Value!;

    private static string Source(string path) => Path.GetFullPath(Path.Combine(Metadata("Programs"), path));
    private static string Program(string project, string name, string framework = "netstandard2.0") =>
        Source(Path.Combine(project, "bin", Metadata("Configuration"), framework, name + ".dll"));

    private static SefFile Translate(string path)
    {
        var diagnostics = new Diagnostics();
        SefFile? file = Cil.Program.Translate(path, diagnostics);
        Assert.Empty(diagnostics.Errors);
        return file!;
    }

    /// <summary>Runs the command line tool in a directory that disappears.</summary>
    private static (int Result, string Errors) Run(Func<string, string[]> args, Action<string>? check = null)
    {
        string dir = Directory.CreateTempSubdirectory("sevm").FullName;
        TextWriter old = Console.Error;
        var errors = new StringWriter();
        try
        {
            Console.SetError(errors);
            int result = Cil.Program.Main(args(dir));
            Console.SetError(old);
            check?.Invoke(dir);
            return (result, errors.ToString());
        }
        finally
        {
            Console.SetError(old);
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void RejectedConstructsAreReportedWithCodeAndLine()
    {
        string[] source = File.ReadAllLines(Source("rejected/Rejected.cs"));
        var expected = source.Select((text, i) => (Match: Regex.Match(text, "//! (SCIL\\d+)$"), Line: i + 1))
            .Where(x => x.Match.Success).Select(x => $"{x.Line}: {x.Match.Groups[1].Value}").ToList();
        var diagnostics = new Diagnostics();
        Assert.Null(Cil.Program.Translate(Program("rejected", "rejected"), diagnostics));
        var actual = diagnostics.Errors.OrderBy(d => d.Line).Select(d => $"{d.Line}: {d.Code}").Distinct().ToList();
        Assert.True(expected.SequenceEqual(actual), string.Join("\n", ["missing:", .. expected.Except(actual), "unexpected:",
            .. diagnostics.Errors.Where(d => !expected.Contains($"{d.Line}: {d.Code}")).Select(d => d.ToString())]));
        Assert.All(diagnostics.Errors, d => Assert.EndsWith("Rejected.cs", d.File));
        Assert.Contains(diagnostics.Errors, d => d.Message.Contains("the using statement"));
        Assert.Contains(diagnostics.Errors, d => d.Message.Contains("the lock statement"));
    }

    [Fact]
    public void AnAssemblyForDotNetIsRejected()
    {
        var diagnostics = new Diagnostics();
        Assert.Null(Cil.Program.Translate(Program("differential/net", "differential-net", "net10.0"), diagnostics));
        Assert.Equal(Codes.Input, Assert.Single(diagnostics.Errors).Code);
    }

    [Fact]
    public void TheSymbolsFollowTheSpecification()
    {
        SefFile file = Translate(Program("hosted", "cil-hosted"));
        SefSymbol Symbol(string name) => file.Symbols.Single(s => s.Name == name);
        Assert.Equal(SymbolFlags.Export, Symbol("add").Flags);
        Assert.Equal(SymbolFlags.Export, Symbol("Hosted::Mangled(single,string)").Flags);
        Assert.Equal(SymbolType.Global, Symbol("counter").Type);
        Assert.Equal(SymbolFlags.Export | SymbolFlags.ReadOnly, Symbol("Hosted::Limit").Flags);
        Assert.Equal(SymbolFlags.Local | SymbolFlags.ReadOnly, Symbol("Hosted::name").Flags);
        Assert.DoesNotContain(file.Symbols, s => s.Name.Contains("Sum17")); /* syscalls have no symbol */

        /* Slots: ToString, Equals, GetHashCode of Object; First, Second, Third. Nothing calls the first three. */
        SefSymbol table = Symbol("Derived::$vtable");
        Assert.Equal(6u * 8, table.Size);
        string? Slot(int i) => file.Relocations.Where(r => r.DataOffset == table.Offset + (ulong)i * 8)
            .Select(r => file.Symbols[(int)r.SymbolIndex].Name).SingleOrDefault();
        Assert.Equal([null, null, null, "Base::First()", "Derived::Second()", "Derived::Third()"], Enumerable.Range(0, 6).Select(Slot));
    }

    [Fact]
    public void OnlyReachableMethodsAreTranslated()
    {
        SefFile file = Translate(Program("hosted", "cil-hosted"));
        Assert.DoesNotContain(file.Symbols, s => s.Name.Contains("System.Console") || s.Name.Contains("System.Math"));
    }

    [Theory]
    [InlineData("hosted", "cil-hosted")]
    [InlineData("differential/sevm", "differential")]
    public void DumpedAssemblyGivesTheSameFile(string project, string name)
    {
        var (result, errors) = Run(dir => [Program(project, name), "-o", Path.Combine(dir, "a.sevm"), "--dump-asm", "--author", "me"], dir =>
        {
            string back = Path.Combine(dir, "b.sevm");
            Assert.Equal(0, Asm.Program.Main(["build", Path.Combine(dir, "a.sevmasm"), "-o", back]));
            Assert.Equal(File.ReadAllBytes(Path.Combine(dir, "a.sevm")), File.ReadAllBytes(back));
        });
        Assert.Equal("", errors);
        Assert.Equal(0, result);
    }

    [Fact]
    public void OptionsSetTheMetadata()
    {
        Run(dir => [Program("hosted", "cil-hosted"), "--output", Path.Combine(dir, "a.sevm"), "--name", "n", "--author", "a", "--version", "1.2",
            "--license", "MIT", "--url", "http://localhost", "--strip-locals"], dir =>
        {
            SefFile file = SefFile.Read(File.ReadAllBytes(Path.Combine(dir, "a.sevm")));
            Assert.Equal(("n", "a", "1.2", "MIT", "http://localhost"), (file.Name, file.Author, file.Version, file.License, file.Url));
            Assert.All(file.Symbols.Where(s => (s.Flags & SymbolFlags.Local) != 0), s => Assert.Equal("", s.Name));
        });
    }

    [Theory]
    [InlineData("no input", "")]
    [InlineData("unknown option --what", "x.dll --what")]
    [InlineData("--name needs a value", "x.dll --name")]
    [InlineData("can be only one input", "x.dll y.dll")]
    public void WrongUsage(string message, string args)
    {
        var (result, errors) = Run(_ => args.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        Assert.Equal(2, result);
        Assert.Contains(message, errors);
    }

    [Fact]
    public void MissingInputFile()
    {
        var (result, errors) = Run(dir => [Path.Combine(dir, "no.dll")]);
        Assert.Equal(1, result);
        Assert.StartsWith("error SCIL001", errors);
    }
}
