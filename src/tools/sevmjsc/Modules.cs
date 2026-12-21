using Acornima;
using Acornima.Ast;
using Sevm.Format;

namespace Sevm.Js;

/// <summary>Something that an import can name.</summary>
public interface IModule
{
    string Display { get; }
    /// <summary>All exports, in the order of their names, without those that are ambiguous.</summary>
    IEnumerable<string> ExportNames { get; }
    /// <summary>Null if there is no such export, or if two `export *` give different ones.</summary>
    ImportTarget? Resolve(string name);
}

/// <summary>A module of its own: a `.sevm` file with globals `js:name`.</summary>
public sealed class Library(string name, IEnumerable<string> exports, bool hasStart, string? module = null, string prefix = Library.Prefix) : IModule
{
    public const string Prefix = "js:", Start = "js$init", AliasPrefix = "js>";

    public string Name { get; } = name;
    /// <summary>Has code that runs before its exports are ready.</summary>
    public bool HasStart { get; } = hasStart;
    public string Display => Name;
    /// <summary>The `.sevm` module that has the exports.</summary>
    public string Module { get; } = module ?? name;
    public string Symbol(string export) => prefix + export;
    /// <summary>The syscalls of the host.</summary>
    public static Library Host { get; } = new("sevm:host", ["syscall", "syscallExists", "createBuffer"], false, ModuleWriter.Runtime, "js_host:");
    private readonly HashSet<string> exports = [.. exports];
    /// <summary>Exports whose variable is in another separate module.</summary>
    private readonly Dictionary<string, ImportTarget> aliases = [];
    public IEnumerable<string> ExportNames => exports.Union(aliases.Keys).Order(StringComparer.Ordinal);

    public ImportTarget? Resolve(string name) =>
        exports.Contains(name) ? new ImportTarget { Library = this, Name = name } : aliases.GetValueOrDefault(name);

    /* js>4:base8:js:countname: the module, its symbol, and the name of the export. */
    public static string Alias(string name, ImportTarget t)
    {
        string symbol = t.Library!.Symbol(t.Name);
        return $"{AliasPrefix}{t.Library.Module.Length}:{t.Library.Module}{symbol.Length}:{symbol}{name}";
    }

    private void AddAlias(string text)
    {
        int at = AliasPrefix.Length;
        string module = Part(), symbol = Part();
        aliases[text[at..]] = new ImportTarget { Library = new Library(module, [], false, module, ""), Name = symbol };

        string Part()
        {
            int colon = text.IndexOf(':', at), length = int.Parse(text[at..colon]);
            at = colon + 1 + length;
            return text[(colon + 1)..at];
        }
    }

    /// <summary>The exports of a file that this compiler wrote. The name of its module is what programs import.</summary>
    public static Library Read(string path)
    {
        SefFile file = SefFile.Read(File.ReadAllBytes(path));
        List<string> names = [.. file.Symbols.Where(s => s.Type == SymbolType.Global && (s.Flags & SymbolFlags.Export) != 0).Select(s => s.Name)];
        var library = new Library(file.Name, names.Where(n => n.StartsWith(Prefix, StringComparison.Ordinal)).Select(n => n[Prefix.Length..]), true);
        foreach (string n in names.Where(n => n.StartsWith(AliasPrefix, StringComparison.Ordinal)))
            library.AddAlias(n);
        return library;
    }
}

/// <summary>A file with JavaScript.</summary>
public sealed class SourceModule(string file) : IModule
{
    public string File { get; } = file;
    public string Display => File;
    public string Text = "";
    public Acornima.Ast.Program Program = null!;
    public ScopeAnalysis Scopes = null!;
    public FunctionInfo Main = null!;
    public Inference Types = null!;
    /// <summary>Creates the functions of the top level.</summary>
    public int HoistSymbol;
    /// <summary>Everything that this file imports, in the order of the source.</summary>
    public List<IModule> Requests { get; } = [];
    public Dictionary<Node, IModule> Sources { get; } = [];
    public HashSet<SourceModule> Dynamic { get; } = [];
    private readonly Dictionary<string, Func<HashSet<(SourceModule, string)>, ImportTarget?>> exports = [];
    private readonly List<IModule> stars = [];
    /// <summary>Where the imported names come from. No name: the whole module.</summary>
    public Dictionary<Variable, (IModule From, string? Name)> Imported { get; } = [];
    /// <summary>Takes part in a cycle, so that its functions can run before its code.</summary>
    public bool InCycle;

    public IEnumerable<string> ExportNames => Names([]).Where(n => Resolve(n) != null).Order(StringComparer.Ordinal);

    private IEnumerable<string> Names(HashSet<SourceModule> seen)
    {
        if (!seen.Add(this))
            return [];
        return exports.Keys.Union(stars.SelectMany(s => s is SourceModule m ? m.Names(seen) : s.ExportNames).Where(n => n != "default"));
    }

    public void Export(string name, Variable v)
    {
        if (Imported.TryGetValue(v, out var source))
        {
            Export(name, source.From, source.Name);
            return;
        }
        v.Exported = true;
        exports[name] = _ => new ImportTarget { Variable = v };
    }

    public void Export(string name, IModule from, string? other) =>
        exports[name] = seen => other == null ? new ImportTarget { Namespace = from } : from is SourceModule m ? m.Resolve(other, seen) : from.Resolve(other);

    public void ExportAll(IModule from) => stars.Add(from);

    public ImportTarget? Resolve(string name) => Resolve(name, []);

    private ImportTarget? Resolve(string name, HashSet<(SourceModule, string)> seen)
    {
        if (!seen.Add((this, name)))
            return null;
        if (exports.TryGetValue(name, out var export))
            return export(seen);
        ImportTarget? found = null;
        if (name != "default")
            foreach (IModule s in stars)
            {
                ImportTarget? t = s is SourceModule m ? m.Resolve(name, seen) : s.Resolve(name);
                if (t == null)
                    continue;
                if (found != null && !Same(found, t))
                    return null;
                found = t;
            }
        return found;
    }

    private static bool Same(ImportTarget a, ImportTarget b) =>
        a.Variable == b.Variable && a.Namespace == b.Namespace && a.Library?.Module == b.Library?.Module && a.Library?.Symbol(a.Name) == b.Library?.Symbol(b.Name);
}

/// <summary>All files of a bundle, and the separate modules that they need.</summary>
public sealed class ModuleGraph(IReadOnlyList<Library> libraries, Diagnostics diagnostics)
{
    private readonly Dictionary<string, SourceModule> files = [];

    /// <summary>In the order in which their code runs.</summary>
    public List<SourceModule> Files { get; } = [];
    /// <summary>Files that only `import()` needs. Their code runs when it does.</summary>
    public List<SourceModule> Later { get; } = [];
    public List<Library> Libraries { get; } = [];
    /// <summary>Files and separate modules, in the order in which they start with the program.</summary>
    public List<IModule> Steps { get; } = [];
    public SourceModule Main { get; private set; } = null!;

    public bool Load(string path)
    {
        Main = Read(path)!;
        if (diagnostics.HasErrors)
            return false;
        Order(Main, Files, [], Steps);
        for (int i = 0; i < files.Count; i++)
            foreach (SourceModule d in files.Values.ElementAt(i).Dynamic)
                if (!Files.Contains(d) && !Later.Contains(d))
                    Order(d, Later, [.. Files], null);
        List<SourceModule> all = [.. Files, .. Later];
        foreach (SourceModule m in all)
            m.InCycle = Reaches(m, m, []);
        foreach (SourceModule m in all)
            CollectExports(m);
        foreach (SourceModule m in all)
            BindImports(m);
        return !diagnostics.HasErrors;
    }

    private static bool Reaches(SourceModule from, SourceModule to, HashSet<SourceModule> seen) =>
        from.Requests.OfType<SourceModule>().Any(r => r == to || (seen.Add(r) && Reaches(r, to, seen)));

    /* Depth first, as the language says: what a file imports runs before it. */
    private void Order(SourceModule m, List<SourceModule> order, HashSet<SourceModule> seen, List<IModule>? steps)
    {
        if (!seen.Add(m))
            return;
        foreach (IModule r in m.Requests)
            if (r is SourceModule s)
                Order(s, order, seen, steps);
            else
            {
                if (!Libraries.Contains((Library)r))
                    Libraries.Add((Library)r);
                if (steps?.Contains(r) == false)
                    steps.Add(r);
            }
        order.Add(m);
        steps?.Add(m);
    }

    private SourceModule? Read(string path, SourceModule? by = null, Node? at = null)
    {
        string full = Path.GetFullPath(path);
        if (files.TryGetValue(full, out SourceModule? known))
            return known;
        string text;
        try
        {
            text = File.ReadAllText(full);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (by == null)
                diagnostics.Add(Codes.Input, e.Message, path);
            else
                diagnostics.Add(Codes.Module, $"cannot read '{path}'", by.File, at!.Location.Start);
            return null;
        }
        var m = new SourceModule(path) { Text = text };
        files[full] = m;
        var parser = new Parser(new ParserOptions
        {
            EcmaVersion = EcmaVersion.Latest,
            /* Not supported, but a clear message is better than a syntax error. */
            ExperimentalESFeatures = ExperimentalESFeatures.All
        });
        try
        {
            m.Program = parser.ParseModule(text, path);
        }
        catch (ParseErrorException e)
        {
            diagnostics.Add(Codes.Syntax, e.Description ?? e.Message, path, Position.From(Math.Max(e.LineNumber, 1), Math.Max(e.Column, 0)));
            return m;
        }
        catch (InsufficientExecutionStackException)
        {
            diagnostics.Add(Codes.TooLarge, "the code is nested too deeply", path);
            return m;
        }
        m.Scopes = new ScopeAnalysis(m, diagnostics);
        m.Main = m.Scopes.Run(m.Program);

        foreach (Node s in m.Program.Body)
        {
            StringLiteral? source = s switch
            {
                ImportDeclaration i => i.Source,
                ExportNamedDeclaration e => e.Source,
                ExportAllDeclaration e => e.Source,
                _ => null
            };
            if (source != null && Find(m, source) is { } found)
            {
                m.Sources[s] = found;
                if (!m.Requests.Contains(found))
                    m.Requests.Add(found);
            }
        }
        foreach (ImportExpression i in m.Scopes.Imports)
            if (i.Source is StringLiteral name && Find(m, name) is { } found)
            {
                m.Sources[i] = found;
                if (found is SourceModule f)
                    m.Dynamic.Add(f);
                else
                    diagnostics.Add(Codes.Unsupported, "import() of a separate module is not supported", m.File, i.Location.Start);
            }
        return m;
    }

    private IModule? Find(SourceModule by, StringLiteral name)
    {
        if (name.Value.StartsWith("./", StringComparison.Ordinal) || name.Value.StartsWith("../", StringComparison.Ordinal))
        {
            string directory = Path.GetDirectoryName(by.File) ?? "";
            string path = Path.Combine(directory, name.Value).Replace('\\', '/');
            while (path.StartsWith("./", StringComparison.Ordinal))
                path = path[2..];
            return Read(path.Replace("/./", "/"), by, name);
        }
        Library? library = libraries.FirstOrDefault(l => l.Name == name.Value);
        if (library == null)
            diagnostics.Add(Codes.Module, $"the module '{name.Value}' is not known: a file needs a name that starts with ./ or ../, and a separate module the option -r", by.File, name.Location.Start);
        return library;
    }

    public static string NameOf(Expression e) => e is StringLiteral s ? s.Value : ((Identifier)e).Name;

    private static void CollectExports(SourceModule m)
    {
        Scope top = m.Main.Scope;
        foreach (Node s in m.Program.Body)
            if (s is ImportDeclaration i && m.Sources.TryGetValue(s, out IModule? source))
                foreach (ImportDeclarationSpecifier x in i.Specifiers)
                    m.Imported[m.Scopes.Declarations[x]] = (source,
                        x is ImportNamespaceSpecifier ? null : x is ImportDefaultSpecifier ? "default" : NameOf(((ImportSpecifier)x).Imported));
        foreach (Node s in m.Program.Body)
            switch (s)
            {
                case ExportNamedDeclaration { Declaration: { } d }:
                    IEnumerable<string> names = d switch
                    {
                        VariableDeclaration v => v.Declarations.SelectMany(x => ScopeAnalysis.Names(x.Id)).Select(i => i.Name),
                        FunctionDeclaration f => [f.Id!.Name],
                        _ => [((ClassDeclaration)d).Id!.Name]
                    };
                    foreach (string n in names)
                        m.Export(n, top.Variables[n]);
                    break;
                case ExportNamedDeclaration e when m.Sources.TryGetValue(e, out IModule? from):
                    foreach (ExportSpecifier x in e.Specifiers)
                        m.Export(NameOf(x.Exported), from, NameOf(x.Local));
                    break;
                case ExportNamedDeclaration e:
                    foreach (ExportSpecifier x in e.Specifiers)
                        if (top.Variables.TryGetValue(NameOf(x.Local), out Variable? v))
                            m.Export(NameOf(x.Exported), v);
                    break;
                case ExportAllDeclaration { Exported: null } e:
                    if (m.Sources.TryGetValue(e, out IModule? all))
                        m.ExportAll(all);
                    break;
                case ExportAllDeclaration e:
                    if (m.Sources.TryGetValue(e, out IModule? space))
                        m.Export(NameOf(e.Exported!), space, null);
                    break;
                case ExportDefaultDeclaration e:
                    m.Export("default", m.Scopes.Default ?? m.Scopes.Declarations[e.Declaration]);
                    break;
            }
    }

    private void BindImports(SourceModule m)
    {
        foreach (Node s in m.Program.Body)
        {
            if (!m.Sources.TryGetValue(s, out IModule? from))
                continue;
            if (s is ImportDeclaration i)
                foreach (ImportDeclarationSpecifier x in i.Specifiers)
                {
                    Variable v = m.Scopes.Declarations[x];
                    string? name = m.Imported[v].Name;
                    v.Target = name == null ? new ImportTarget { Namespace = from } : from.Resolve(name);
                    if (v.Target == null)
                        Missing(m, from, name!, x);
                }
            else if (s is ExportNamedDeclaration e)
                foreach (ExportSpecifier x in e.Specifiers)
                    if (from.Resolve(NameOf(x.Local)) == null)
                        Missing(m, from, NameOf(x.Local), x);
        }
    }

    private void Missing(SourceModule m, IModule from, string name, Node at) =>
        diagnostics.Add(Codes.Export, $"'{from.Display}' has no export '{name}'", m.File, at.Location.Start);
}
