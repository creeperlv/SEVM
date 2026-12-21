using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Sevm.Format;

namespace Sevm.Cil;

public static class Program
{
    private const string Usage = """
        sevmciltc <input.dll> [-o <output.sevm>] [options]

        --name --author --version --license --url <text>   metadata of the module
        --strip-locals                                      remove the names of internal functions
        --sign <file.pfx>, --sign-password <password>       sign the module
        --gc                                                release unused objects; needs sevmgc.sevm to run
        --gc-native                                         the same with the collector of the VM: faster, needs no sevmgc.sevm,
                                                            and allows threads, but not every host has it
        --gc-stress                                         with one of these: collect at every allocation, to find errors
        --dump-asm                                          also write <output>.sevmasm
        """;

    private sealed class UsageException(string message) : Exception(message);

    public static int Main(string[] args)
    {
        try
        {
            return Run(args);
        }
        catch (UsageException e)
        {
            Console.Error.WriteLine($"error: {e.Message}\n\n{Usage}");
            return 2;
        }
        catch (CryptographicException e)
        {
            Console.Error.WriteLine($"error: cannot sign: {e.Message}");
            return 1;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or BadImageFormatException)
        {
            Console.Error.WriteLine($"error {Codes.Input}: {e.Message}");
            return 1;
        }
    }

    private static int Run(string[] args)
    {
        string? input = null;
        bool strip = false, dump = false, collected = false, native = false, stress = false;
        var options = new Dictionary<string, string>();
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i] == "--output" ? "-o" : args[i];
            if (a == "--strip-locals")
                strip = true;
            else if (a == "--dump-asm")
                dump = true;
            else if (a is "--gc" or "--gc-stress")
                (collected, stress) = (true, stress || a == "--gc-stress");
            else if (a == "--gc-native")
                (collected, native) = (true, true);
            else if (a is "-o" or "--name" or "--author" or "--version" or "--license" or "--url" or "--sign" or "--sign-password")
                options[a] = ++i < args.Length ? args[i] : throw new UsageException($"{a} needs a value");
            else if (a.StartsWith('-'))
                throw new UsageException($"unknown option {a}");
            else if (input != null)
                throw new UsageException("there can be only one input file");
            else
                input = a;
        }
        if (input == null)
            throw new UsageException("no input file");
        if (options.ContainsKey("--sign-password") && !options.ContainsKey("--sign"))
            throw new UsageException("--sign-password needs --sign");
        using X509Certificate2? certificate = options.TryGetValue("--sign", out string? pfx)
            ? LoadCertificate(pfx, options.GetValueOrDefault("--sign-password")) : null;

        var diagnostics = new Diagnostics();
        SefFile? file = Translate(input, diagnostics, collected, stress, native);
        foreach (Diagnostic d in diagnostics.Errors)
            Console.Error.WriteLine(d);
        if (file == null)
            return 1;
        file.Name = options.GetValueOrDefault("--name") ?? file.Name;
        file.Version = options.GetValueOrDefault("--version") ?? file.Version;
        file.Author = options.GetValueOrDefault("--author") ?? "";
        file.License = options.GetValueOrDefault("--license") ?? "";
        file.Url = options.GetValueOrDefault("--url") ?? "";
        if (strip)
            file.StripLocals();
        file.AppendNames();
        if (certificate != null)
            Signing.Sign(file, certificate);
        string output = options.GetValueOrDefault("-o") ?? Path.ChangeExtension(input, ".sevm");
        File.WriteAllBytes(output, file.ToBytes());
        if (dump)
            File.WriteAllText(Path.ChangeExtension(output, ".sevmasm"), Disassembler.Run(file));
        return 0;
    }

    private static X509Certificate2 LoadCertificate(string path, string? password)
    {
        /* Without this flag, Windows writes the key to the disk. macOS does not know the flag. */
        X509KeyStorageFlags flags = OperatingSystem.IsMacOS() ? X509KeyStorageFlags.DefaultKeySet : X509KeyStorageFlags.EphemeralKeySet;
        return X509CertificateLoader.LoadPkcs12(File.ReadAllBytes(path), password, flags);
    }

    /// <summary>Returns a file without names in its data section, or null after errors.</summary>
    public static SefFile? Translate(string path, Diagnostics diagnostics, bool collected = false, bool stress = false, bool native = false)
    {
        using var resolver = new Resolver(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var parameters = new ReaderParameters
        {
            AssemblyResolver = resolver,
            ReadSymbols = true,
            SymbolReaderProvider = new DefaultSymbolReaderProvider(throwIfNoSymbol: false)
        };
        using AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(path, parameters);
        SefFile? file = new ModuleCompiler(assembly.MainModule, diagnostics) { Collected = collected, Native = native, Stress = stress }.Compile();
        if (file != null)
        {
            file.Name = assembly.Name.Name;
            file.Version = assembly.Name.Version.ToString(3);
        }
        return file;
    }
}
