using System.Text;
using Sevm.Format;

namespace Sevm.Asm;

public static class Program
{
    private const string Usage = """
        sevmasm asm <in.sevmasm> -o <out.sevo>
        sevmasm link <in.sevo>... -o <out.sevm> [options]
        sevmasm build <in.sevmasm|in.sevo>... -o <out.sevm> [options]
        sevmasm disasm <file> [-o <out.sevmasm>]
        sevmasm inspect <file>

        link options: --name --author --version --license --url --entry <text>, --strip-locals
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
        catch (LinkException e)
        {
            Console.Error.WriteLine($"error {e.Code}: {e.Message}");
            return 1;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SefException)
        {
            Console.Error.WriteLine($"error: {e.Message}");
            return 1;
        }
    }

    private static int Run(string[] args)
    {
        if (args.Length == 0)
            throw new UsageException("no command");
        string command = args[0];
        var inputs = new List<string>();
        var options = new Dictionary<string, string>();
        bool strip = false;
        for (int i = 1; i < args.Length; i++)
        {
            string a = args[i];
            if (a == "--strip-locals")
                strip = true;
            else if (a is "-o" or "--name" or "--author" or "--version" or "--license" or "--url" or "--entry")
                options[a] = ++i < args.Length ? args[i] : throw new UsageException($"{a} needs a value");
            else if (a.StartsWith('-'))
                throw new UsageException($"unknown option {a}");
            else
                inputs.Add(a);
        }
        if (inputs.Count == 0)
            throw new UsageException("no input file");
        bool links = command is "link" or "build";
        if (!links && (inputs.Count > 1 || strip || options.Keys.Any(k => k != "-o")))
            throw new UsageException($"{command} takes one input file and no link options");
        string Output() => options.GetValueOrDefault("-o") ?? throw new UsageException("-o is missing");
        switch (command)
        {
            case "asm":
            {
                string output = Output();
                if (Assemble(inputs[0]) is not { } o)
                    return 1;
                File.WriteAllBytes(output, o.ToBytes());
                return 0;
            }
            case "link" or "build":
            {
                string output = Output();
                var objects = new List<(string, SefFile)>();
                bool failed = false;
                foreach (string p in inputs)
                {
                    SefFile? f = command == "link" || p.EndsWith(".sevo") ? ReadFile(p) : Assemble(p);
                    failed |= f == null;
                    if (f != null)
                        objects.Add((p, f));
                }
                if (failed)
                    return 1;
                SefFile module = Linker.Link(objects, Path.GetFileNameWithoutExtension(output), new LinkOptions
                {
                    Name = options.GetValueOrDefault("--name"),
                    Author = options.GetValueOrDefault("--author"),
                    Version = options.GetValueOrDefault("--version"),
                    License = options.GetValueOrDefault("--license"),
                    Url = options.GetValueOrDefault("--url"),
                    Entry = options.GetValueOrDefault("--entry"),
                    StripLocals = strip
                });
                File.WriteAllBytes(output, module.ToBytes());
                return 0;
            }
            case "disasm":
            {
                string text = Disassembler.Run(ReadFile(inputs[0]));
                if (options.TryGetValue("-o", out string? output))
                    File.WriteAllText(output, text);
                else
                    Write(text);
                return 0;
            }
            case "inspect":
                Write(Inspector.Run(ReadFile(inputs[0])));
                return 0;
            default:
                throw new UsageException($"unknown command {command}");
        }
    }

    private static void Write(string text)
    {
        using Stream o = Console.OpenStandardOutput();
        o.Write(Encoding.UTF8.GetBytes(text));
    }

    private static SefFile ReadFile(string path)
    {
        try
        {
            return SefFile.Read(File.ReadAllBytes(path));
        }
        catch (SefException e)
        {
            throw new SefException($"{path}: {e.Message}");
        }
    }

    private static SefFile? Assemble(string path)
    {
        SefFile? f = Assembler.Assemble(path, File.ReadAllText(path), out IReadOnlyList<Diagnostic> diagnostics);
        foreach (Diagnostic d in diagnostics)
            Console.Error.WriteLine(d);
        return f;
    }
}
