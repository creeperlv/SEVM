using Sevm.Format;

namespace Sevm.Js;

public static class Program
{
    private const string Usage = """
        sevmjsc <main.js> [-o <output.sevm>] [options]

        --module <name>        a module of its own: exports for other modules, no entry function
        -r <file.sevm>         a separate module that the program can import by its name, any number of times
        --urt                  console and timers of sevm-urt
        --name --author --version --license --url <text>   metadata of the module
        --strip-locals         remove the names of internal functions
        --no-optimize          no inference of types and no caches, to find errors
        --dump-asm             also write <output>.sevmasm
        """;

    private sealed class UsageException(string message) : Exception(message);

    public static int Main(string[] args)
    {
        /* The parser and this compiler follow the nesting of the program. */
        int result = 1;
        var thread = new Thread(() => result = Start(args), 256 * 1024 * 1024);
        thread.Start();
        thread.Join();
        return result;
    }

    private static int Start(string[] args)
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
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SefException)
        {
            Console.Error.WriteLine($"error {Codes.Input}: {e.Message}");
            return 1;
        }
    }

    private static int Run(string[] args)
    {
        string? input = null;
        bool dump = false;
        var options = new Options();
        var values = new Dictionary<string, string>();
        var libraries = new List<Library> { Library.Host };
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i] == "--output" ? "-o" : args[i];
            string Next() => ++i < args.Length ? args[i] : throw new UsageException($"{a} needs a value");
            if (a == "--strip-locals")
                options.StripLocals = true;
            else if (a == "--no-optimize")
                options.Optimize = false;
            else if (a == "--dump-asm")
                dump = true;
            else if (a == "--urt")
                options.Urt = true;
            else if (a == "--module")
                (options.IsLibrary, options.Name) = (true, Next());
            else if (a == "-r")
            {
                Library library = Library.Read(Next());
                if (libraries.Any(l => l.Name == library.Name))
                    throw new UsageException($"there are two modules with the name '{library.Name}'");
                libraries.Add(library);
            }
            else if (a is "-o" or "--name" or "--author" or "--version" or "--license" or "--url")
                values[a] = Next();
            else if (a.StartsWith('-'))
                throw new UsageException($"unknown option {a}");
            else if (input != null)
                throw new UsageException("there can be only one input file; the others come through its imports");
            else
                input = a;
        }
        if (input == null)
            throw new UsageException("no input file");
        if (options.IsLibrary && values.ContainsKey("--name"))
            throw new UsageException("--module gives the name already");
        if (!options.IsLibrary)
            options.Name = values.GetValueOrDefault("--name") ?? Path.GetFileNameWithoutExtension(input);

        var diagnostics = new Diagnostics();
        SefFile? file = Translate(input, options, libraries, diagnostics);
        foreach (Diagnostic d in diagnostics.All)
            Console.Error.WriteLine(d);
        if (file == null)
            return 1;
        file.Version = values.GetValueOrDefault("--version") ?? "";
        file.Author = values.GetValueOrDefault("--author") ?? "";
        file.License = values.GetValueOrDefault("--license") ?? "";
        file.Url = values.GetValueOrDefault("--url") ?? "";
        file.AppendNames();
        string output = values.GetValueOrDefault("-o") ?? Path.ChangeExtension(input, ".sevm");
        File.WriteAllBytes(output, file.ToBytes());
        if (dump)
            File.WriteAllText(Path.ChangeExtension(output, ".sevmasm"), Disassembler.Run(file));
        return 0;
    }

    /// <summary>Returns a file without names in its data section, or null after errors.</summary>
    public static SefFile? Translate(string path, Options options, IReadOnlyList<Library> libraries, Diagnostics diagnostics)
    {
        var graph = new ModuleGraph(libraries, diagnostics);
        return graph.Load(path) ? new ModuleWriter(graph, options, diagnostics).Run() : null;
    }
}
