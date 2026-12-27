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
        --gc                                                release unused objects; not every host has the garbage collector
        --gc-stress                                         the same with a collection at every allocation, to find errors
        --lock-without-threads <fail|ignore>                what lock does in a host without threads (default: fail)
        --source-lines                                      add files and lines to stack traces
        --source-root <directory>                           what the names of the files are relative to (default: here)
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
        bool strip = false, dump = false, collected = false, stress = false, lines = false;
        var options = new Dictionary<string, string>();
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i] == "--output" ? "-o" : args[i];
            if (a == "--strip-locals")
                strip = true;
            else if (a == "--dump-asm")
                dump = true;
            else if (a == "--source-lines")
                lines = true;
            else if (a is "--gc" or "--gc-stress")
                (collected, stress) = (true, stress || a == "--gc-stress");
            else if (a is "-o" or "--name" or "--author" or "--version" or "--license" or "--url" or "--sign" or "--sign-password" or "--lock-without-threads" or "--source-root")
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
        if (options.GetValueOrDefault("--lock-without-threads") is not (null or "fail" or "ignore"))
            throw new UsageException("--lock-without-threads must be fail or ignore");
        if (options.ContainsKey("--source-root") && !lines)
            throw new UsageException("--source-root needs --source-lines");
        using X509Certificate2? certificate = options.TryGetValue("--sign", out string? pfx)
            ? LoadCertificate(pfx, options.GetValueOrDefault("--sign-password")) : null;

        var diagnostics = new Diagnostics();
        SefFile? file = Translate(input, diagnostics, collected, stress, options.GetValueOrDefault("--lock-without-threads") == "ignore",
            lines ? options.GetValueOrDefault("--source-root") ?? "." : null);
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

    /// <summary>Returns a file without names in its data section, or null after errors. With `sourceRoot`, it has the lines of the
    /// source, in files below this directory.</summary>
    public static SefFile? Translate(string path, Diagnostics diagnostics, bool collected = false, bool stress = false, bool lockWithoutThreads = false, string? sourceRoot = null)
    {
        using var resolver = new Resolver(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var parameters = new ReaderParameters
        {
            AssemblyResolver = resolver,
            ReadSymbols = true,
            SymbolReaderProvider = new DefaultSymbolReaderProvider(throwIfNoSymbol: false)
        };
        using AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(path, parameters);
        SefFile? file = new ModuleCompiler(assembly.MainModule, diagnostics) { Collected = collected, Stress = stress, LockWithoutThreads = lockWithoutThreads,
            Lines = sourceRoot == null ? null : new SourceLines(sourceRoot) }.Compile();
        if (file != null)
        {
            file.Name = assembly.Name.Name;
            file.Version = assembly.Name.Version.ToString(3);
        }
        return file;
    }
}
