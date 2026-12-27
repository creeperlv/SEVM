using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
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
    }

    [Fact]
    public void AnAssemblyForDotNetIsRejected()
    {
        var diagnostics = new Diagnostics();
        Assert.Null(Cil.Program.Translate(Program("differential/net", "differential-net", "net10.0"), diagnostics));
        Assert.Equal(Codes.Input, Assert.Single(diagnostics.Errors).Code);
    }

    [Fact]
    public void OnlyWhatUsesObjectsHasOtherCodeWithTheCollector()
    {
        var diagnostics = new Diagnostics();
        SefFile plain = Translate(Program("hosted", "cil-hosted"));
        SefFile collected = Cil.Program.Translate(Program("hosted", "cil-hosted"), diagnostics, collected: true)!;
        byte[] Body(SefFile f, string name)
        {
            ulong start = f.Symbols.Single(s => s.Name.StartsWith($"Hosted::{name}(")).Offset;
            var next = f.Symbols.Where(s => s.Type == SymbolType.Function && s.Offset > start && !s.Flags.HasFlag(SymbolFlags.Import)).Select(s => s.Offset).DefaultIfEmpty((ulong)f.Code.Length).Min();
            return f.Code[(int)start..(int)next];
        }
        foreach (string name in new[] { "Add", "Small", "Seventeen", "Touch" })
            Assert.Equal(Body(plain, name), Body(collected, name));
        Assert.NotEqual(Body(plain, "Yielding"), Body(collected, "Yielding"));
    }

    [Fact]
    public void SourceLinesNameTheFilesOfTheProgram()
    {
        string path = Program("hosted", "cil-hosted"), root = Path.GetDirectoryName(Source("hosted/Program.cs"))!;
        SefFile With(string from) => Cil.Program.Translate(path, new Diagnostics(), sourceRoot: from)!;
        string[] source = File.ReadAllLines(Source("hosted/Program.cs"));
        SefFile f = With(root), plain = Translate(path);
        Assert.Empty(LineTable.Read(plain));
        Assert.Equal(plain.Code, f.Code);
        Assert.Equal(plain.Data, f.Data[..plain.Data.Length]);

        List<LineRow> rows = LineTable.Read(f);
        Assert.Equal(rows.OrderBy(r => r.Offset), rows);
        LineRow At(string function) => rows.Last(r => r.Offset <= f.Symbols.Single(s => s.Name.StartsWith(function)).Offset);
        Assert.All(rows, r => Assert.True(r.File is null or "Program.cs" && r.Line <= source.Length));
        Assert.Contains("int Kept(int x)", source[At("Hosted::Kept(").Line - 1]);
        Assert.Null(At("System.String::Allocate(").File); /* the library has none */
        LineRow thrown = Assert.Single(rows, r => r.Line == Array.FindIndex(source, l => l.Contains("GiveItem(id);")) + 1);
        SefSymbol give = f.Symbols.Single(s => s.Name.StartsWith("Hosted::Give("));
        Assert.True(thrown.Offset > give.Offset);

        /* The same in another place, and names only for what is not below the root */
        Assert.Contains(LineTable.Read(With(Path.GetDirectoryName(root)!)), r => r.File == "hosted/Program.cs");
        Assert.All(LineTable.Read(With(Path.Combine(root, "other"))), r => Assert.True(r.File is null or "Program.cs"));

        f.StripLocals();
        Assert.Equal(rows, LineTable.Read(f));
    }

    [Fact]
    public void SourceLinesNeedThePdb()
    {
        string source = Program("hosted", "cil-hosted");
        var (result, errors) = Run(dir =>
        {
            foreach (string file in Directory.GetFiles(Path.GetDirectoryName(source)!, "*.dll"))
                File.Copy(file, Path.Combine(dir, Path.GetFileName(file)));
            return [Path.Combine(dir, Path.GetFileName(source)), "--source-lines"];
        });
        Assert.Equal(1, result);
        Assert.Contains("SCIL001: --source-lines needs the .pdb", errors);
        Assert.Equal(2, Run(_ => [source, "--source-root", "."]).Result);
    }

    [Fact]
    public void NoInliningKeepsTheMethod()
    {
        SefFile f = Translate(Program("hosted", "cil-hosted"));
        Assert.Contains(f.Symbols, s => s.Name.StartsWith("Hosted::Kept("));
        Assert.DoesNotContain(f.Symbols, s => s.Name.StartsWith("Hosted::Merged("));
    }

    [Fact]
    public void TheCollectorNeedsNoModule()
    {
        SefFile f = Cil.Program.Translate(Program("hosted", "cil-hosted"), new Diagnostics(), collected: true)!;
        Assert.DoesNotContain(f.Symbols, s => s.Type == SymbolType.Library);
    }

    [Fact]
    public void WhatNeedsTheRuntimeNamesItsLibrary()
    {
        var diagnostics = new Diagnostics();
        Assert.Null(Cil.Program.Translate(Program("core_only", "core_only"), diagnostics));
        Assert.Equal(2, diagnostics.Errors.Count);
        Assert.All(diagnostics.Errors, d => Assert.Equal(Codes.Input, d.Code));
        Assert.All(diagnostics.Errors, d => Assert.Contains("reference Sevm.Net.Standard", d.Message));
    }

    private static IEnumerable<(ushort, ushort)> Syscalls(Mono.Cecil.ModuleDefinition m) =>
        m.GetTypes().SelectMany(t => t.Methods).Select(m => m.Attribute("Syscall")).OfType<Mono.Cecil.CustomAttribute>()
            .Select(a => ((ushort)a.ConstructorArguments[0].Value, (ushort)a.ConstructorArguments[1].Value));

    /// <summary>SevmCore and the SDK must work in every host, so they may only use core.panic, which is optional, and what every VM has.</summary>
    [Fact]
    public void SevmCoreAndTheSdkUseOnlyPanicAndWhatEveryVmHas()
    {
        using var core = Mono.Cecil.ModuleDefinition.ReadModule(Program("hosted", "SevmCore"));
        using var sdk = Mono.Cecil.ModuleDefinition.ReadModule(Program("hosted", "sevmciltcore"));
        Assert.Equal([((ushort)1, (ushort)2), ((ushort)0xF1, (ushort)1), ((ushort)0xF1, (ushort)2), ((ushort)0xF1, (ushort)3), ((ushort)0xF1, (ushort)4)], Syscalls(core).Order());
        Assert.Empty(Syscalls(sdk));
        Assert.DoesNotContain(core.GetTypes(), t => t.FullName is "System.Console" or "System.Environment" or "System.IO.File"
            or "System.Runtime.InteropServices.DllImportAttribute");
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
        Assert.DoesNotContain(file.Symbols, s => s.Name.StartsWith("System.Math::Round") || s.Name.StartsWith("System.String::EndsWith"));
    }

    [Theory]
    [InlineData("hosted", "cil-hosted")]
    [InlineData("differential/sevm", "differential")]
    [InlineData("hosted", "cil-hosted", "--gc")]
    public void DumpedAssemblyGivesTheSameFile(string project, string name, string? option = null)
    {
        var (result, errors) = Run(dir => [Program(project, name), "-o", Path.Combine(dir, "a.sevm"), "--dump-asm", "--author", "me", .. option == null ? Array.Empty<string>() : [option]], dir =>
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

    private static byte[] NewCertificate(bool rsa, string password)
    {
        using RSA r = RSA.Create(2048);
        using ECDsa e = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        CertificateRequest request = rsa ? new("CN=SEVM test", r, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            : new("CN=SEVM test", e, HashAlgorithmName.SHA256);
        using X509Certificate2 c = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        return c.Export(X509ContentType.Pfx, password);
    }

    private static bool Verifies(byte[] bytes)
    {
        try
        {
            using X509Certificate2 c = Signing.Verify(SefFile.Read(bytes));
            return true;
        }
        catch (Exception e) when (e is SefException or CryptographicException)
        {
            return false;
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASignedModuleVerifiesUntilAByteChanges(bool rsa)
    {
        var (result, errors) = Run(dir =>
        {
            File.WriteAllBytes(Path.Combine(dir, "key.pfx"), NewCertificate(rsa, "secret"));
            return [Program("hosted", "cil-hosted"), "-o", Path.Combine(dir, "a.sevm"), "--sign", Path.Combine(dir, "key.pfx"), "--sign-password", "secret"];
        }, dir =>
        {
            string path = Path.Combine(dir, "a.sevm");
            byte[] bytes = File.ReadAllBytes(path);
            Assert.True(Verifies(bytes));
            Assert.Equal(0, Asm.Program.Main(["inspect", "--verify", path]));
            /* Every byte of the signature, and a part of the others */
            int signature = bytes.Length - SefFile.Read(bytes).Signature!.Length - 4;
            for (int i = 0; i < bytes.Length; i += i < signature ? 7 : 1)
                foreach (byte change in (byte[])[1, 0x80, 0xFF])
                {
                    if (i < signature && change != 1)
                        continue;
                    bytes[i] ^= change;
                    Assert.False(Verifies(bytes), $"byte {i} of {bytes.Length}, signature at {signature}, change {change}");
                    bytes[i] ^= change;
                }
            bytes[^1] ^= 1;
            File.WriteAllBytes(path, bytes);
            Assert.Equal(1, Asm.Program.Main(["inspect", "--verify", path]));
        });
        Assert.Equal("", errors);
        Assert.Equal(0, result);
    }

    [Fact]
    public void SigningNeedsTheRightPassword()
    {
        var (result, errors) = Run(dir =>
        {
            File.WriteAllBytes(Path.Combine(dir, "key.pfx"), NewCertificate(false, "secret"));
            return [Program("hosted", "cil-hosted"), "-o", Path.Combine(dir, "a.sevm"), "--sign", Path.Combine(dir, "key.pfx"), "--sign-password", "wrong"];
        }, dir => Assert.False(File.Exists(Path.Combine(dir, "a.sevm"))));
        Assert.Equal(1, result);
        Assert.StartsWith("error: cannot sign", errors);
    }

    [Fact]
    public void AnUnsignedModuleDoesNotVerify() =>
        Assert.Throws<CryptographicException>(() => Signing.Verify(Translate(Program("hosted", "cil-hosted"))));

    [Theory]
    [InlineData("no input", "")]
    [InlineData("needs --sign", "x.dll --sign-password x")]
    [InlineData("unknown option --what", "x.dll --what")]
    [InlineData("must be fail or ignore", "x.dll --lock-without-threads maybe")]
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
