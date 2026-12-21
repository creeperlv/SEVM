using System.Runtime.InteropServices;
using Acornima.Ast;
using Sevm.Format;
using Ins = Sevm.Format.Instruction;

namespace Sevm.Js;

/// <summary>A value in the static data of a module.</summary>
public sealed class Cell(int index, bool isLiteral = false)
{
    public int Index { get; } = index;
    /// <summary>One of the strings, which are together behind all other cells.</summary>
    public bool IsLiteral { get; } = isLiteral;
}

public sealed class Options
{
    /// <summary>Name of the module.</summary>
    public string Name = "";
    /// <summary>A separate module: it has exports and no entry function.</summary>
    public bool IsLibrary;
    /// <summary>For sevm-urt, with console and timers.</summary>
    public bool Urt;
    public bool Optimize = true;
    public bool StripLocals;
}

/// <summary>Translates a graph of files to one module.</summary>
public sealed class ModuleWriter(ModuleGraph graph, Options options, Diagnostics diagnostics)
{
    public const string Runtime = "jsrt", UrtLibrary = "jsrt-urt";
    /* Words that one symbol reaches with the offsets of LOAD and STORE. */
    public const int PageSize = 4096;

    public Options Options { get; } = options;
    private readonly SefFile file = new();
    private readonly List<byte> code = [];
    private readonly List<ulong> cells = [];
    private readonly Dictionary<string, int> named = [];
    private readonly Dictionary<string, Cell> literals = [];
    private readonly List<string> texts = [];
    private readonly List<(string Name, byte[] Content, int Symbol)> constants = [];
    private readonly Queue<FunctionInfo> queue = [];
    private readonly Dictionary<IModule, Cell> namespaces = [];
    private readonly HashSet<IModule> usedNamespaces = [];

    /* ---- Symbols ----------------------------------------------------------- */

    private int AddSymbol(string name, SymbolType type, SymbolFlags flags)
    {
        file.Symbols.Add(new SefSymbol { Name = name, Type = type, Flags = flags });
        return file.Symbols.Count - 1;
    }

    private int Named(string key, Func<int> create)
    {
        if (!named.TryGetValue(key, out int symbol))
            named[key] = symbol = create();
        return symbol;
    }

    public int Import(string library, string name, SymbolType type)
    {
        int from = Named("library " + library, () => AddSymbol(library, SymbolType.Library, SymbolFlags.None));
        return Named($"{type} {library} {name}", () =>
        {
            int s = AddSymbol(name, type, SymbolFlags.Import);
            file.Symbols[s].ModuleIndex = (uint)from;
            return s;
        });
    }

    /// <summary>A function of jsrt.</summary>
    public int RuntimeFunction(string name) => Import(Runtime, name, SymbolType.Function);
    public int RuntimeGlobal(string name) => Import(Runtime, name, SymbolType.Global);

    /* ---- Data -------------------------------------------------------------- */

    public Cell NewCell(ulong value = 0)
    {
        cells.Add(value);
        return new Cell(cells.Count - 1);
    }

    public int CellCount => cells.Count;
    /// <summary>Gives cells back that a first attempt used.</summary>
    public void DropCells(int count)
    {
        cells.RemoveRange(count, cells.Count - count);
        Untagged.RemoveWhere(c => c >= count);
    }

    /// <summary>Cells next to each other, which one symbol reaches. Those that do not hold values are plain bits.</summary>
    public Cell NewCache(int count, params int[] values)
    {
        while (cells.Count / PageSize != (cells.Count + count - 1) / PageSize)
            cells.Add(0);
        var first = new Cell(cells.Count);
        for (int i = 0; i < count; i++)
        {
            if (!values.Contains(i))
                Untagged.Add(cells.Count);
            cells.Add(0);
        }
        return first;
    }

    /// <summary>A symbol from which LOAD and STORE reach the cell.</summary>
    public int Page(Cell cell) => Page(cell.Index / PageSize, cell.IsLiteral);

    private int Page(int page, bool isLiteral) => Named((isLiteral ? "literals " : "page ") + page, () =>
    {
        int s = AddSymbol((isLiteral ? "$literals" : "$cells") + (page == 0 ? "" : "_" + page), SymbolType.Global, SymbolFlags.Local);
        file.Symbols[s].Offset = (ulong)(page * PageSize * 8);
        return s;
    });

    /// <summary>A string that becomes an atom when the module starts.</summary>
    public Cell Literal(string text)
    {
        if (!literals.TryGetValue(text, out Cell? cell))
        {
            literals[text] = cell = new Cell(texts.Count, true);
            texts.Add(text);
        }
        return cell;
    }

    private int Constant(string name, params uint[] words) => Named("constant " + name, () =>
    {
        int s = AddSymbol(name, SymbolType.Global, SymbolFlags.Local | SymbolFlags.ReadOnly);
        constants.Add((name, MemoryMarshal.AsBytes(words.AsSpan()).ToArray(), s));
        return s;
    });

    private const uint Tagged = 0x80000000;
    /// <summary>A scope: the address of the outer one, then values.</summary>
    public int ScopeLayout => Constant("$scope_layout", 1, 1, 8, 8, 0, Tagged);
    /// <summary>The variables of a generator that waits: only values.</summary>
    public int StateLayout => Constant("$state_layout", 0, 1, 0, 8, Tagged);

    /* ---- Functions --------------------------------------------------------- */

    public int Function(FunctionInfo f)
    {
        if (f.Symbol < 0)
        {
            f.Symbol = AddSymbol(NameOf(f), SymbolType.Function, SymbolFlags.Local);
            queue.Enqueue(f);
        }
        return f.Symbol;
    }

    public int ResumeOf(FunctionInfo f) => f.Resume >= 0 ? f.Resume : f.Resume = NewFunction(NameOf(f) + "+");

    public void Warn(string id, string message, string file, Node at) => diagnostics.Add(id, message, file, at.Location.Start, true);

    public int NewFunction(string name) => AddSymbol(name, SymbolType.Function, SymbolFlags.Local);

    private static string NameOf(FunctionInfo f)
    {
        string name = f.Node switch
        {
            FunctionDeclaration d => d.Id?.Name ?? "default",
            FunctionExpression { Id: { } id } => id.Name,
            _ => f.Kind switch
            {
                FunctionKind.Module => "module",
                FunctionKind.Fields => "fields",
                FunctionKind.Constructor or FunctionKind.DerivedConstructor => "constructor",
                _ => "function"
            }
        };
        int line = f.Node?.Location.Start.Line ?? f.Class?.Node.Location.Start.Line ?? 0;
        return $"{name}@{Path.GetFileNameWithoutExtension(f.Module.File)}:{line}";
    }

    public void Define(int symbol, int start)
    {
        file.Symbols[symbol].Offset = (ulong)start;
        file.Symbols[symbol].Size = (ulong)(code.Count - start);
    }

    public List<byte> Code => code;

    /* ---- Modules ------------------------------------------------------------ */

    /// <summary>The object of `import * as`.</summary>
    public Cell Namespace(IModule m)
    {
        usedNamespaces.Add(m);
        return namespaces[m];
    }

    public int LoaderOf(SourceModule m) => Named("loader " + m.File, () => NewFunction("load@" + Path.GetFileNameWithoutExtension(m.File)));

    public SefFile? Run()
    {
        List<SourceModule> all = [.. graph.Files, .. graph.Later];
        file.Name = Options.Name;
        foreach (SourceModule m in all)
        {
            m.Types = new Inference(m.Scopes, Options.Optimize);
            m.Types.Run();
            foreach (Variable v in m.Scopes.All)
                Place(v);
        }
        foreach (IModule m in all.Concat<IModule>(graph.Libraries))
            namespaces[m] = NewCell();
        int start = NewFunction("$start"), run = NewFunction("$run");
        Cell state = NewCell(), failure = NewCell();

        /* The functions of all files exist before the code of the first runs. */
        foreach (SourceModule m in all)
        {
            Function(m.Main);
            m.HoistSymbol = NewFunction("hoist@" + Path.GetFileNameWithoutExtension(m.File));
        }
        try
        {
            while (queue.TryDequeue(out FunctionInfo? f))
                Compile(f);
            /* The code of the files comes first, because it can move variables. */
            foreach (SourceModule m in all)
                Retry(m.Main, () => FunctionCompiler.Hoist(this, m));
            while (queue.TryDequeue(out FunctionInfo? f))
                Compile(f);
        }
        catch (JsException e)
        {
            diagnostics.Add(e.Code, e.Message, graph.Main.File, e.At?.Location.Start ?? default);
        }
        if (diagnostics.HasErrors)
            return null;
        WriteStart(start, run, state, failure);
        WriteData();
        file.Code = [.. code];
        if (Options.StripLocals)
            foreach (SefSymbol s in file.Symbols)
                if ((s.Flags & SymbolFlags.Local) != 0)
                    s.Name = "";
        return file;
    }

    /// <summary>Decides where a variable is.</summary>
    public void Place(Variable v)
    {
        if (v.Slot >= 0 || v.Cell != null || v.Kind == VarKind.Import)
            return;
        if (v.Scope.IsStatic && (v.Captured || v.Exported))
            v.Cell = NewCell(v.HasDeadZone ? FunctionCompiler.Uninit : FunctionCompiler.Undefined);
        else if (v.Captured)
        {
            v.Slot = v.Scope.Block.Count;
            v.Scope.Block.Add(v);
        }
    }

    private void Compile(FunctionInfo f)
    {
        try
        {
            Retry(f, () => FunctionCompiler.Compile(this, f));
        }
        catch (JsException e)
        {
            diagnostics.Add(e.Code, e.Message, f.Module.File, (e.At ?? f.Node)?.Location.Start ?? default);
        }
    }

    /* A function with more variables than registers keeps them in blocks. */
    private void Retry(FunctionInfo f, Action compile)
    {
        try
        {
            compile();
        }
        catch (RegistersException)
        {
            foreach (Variable v in f.Module.Scopes.All)
                if (v.Scope.Function == f)
                {
                    v.Captured = true;
                    Place(v);
                }
            try
            {
                compile();
            }
            catch (RegistersException)
            {
                throw new JsException(Codes.TooLarge, "an expression in this function is too complex", f.Node);
            }
        }
    }

    /* ---- Start ------------------------------------------------------------- */

    private void Append(int symbol, Emitter e)
    {
        int start = code.Count;
        e.AppendTo(code);
        Define(symbol, start);
    }

    private static void Emit(Emitter e, params Ins[] list)
    {
        foreach (Ins i in list)
            e.Emit(i);
    }

    private void Address(Emitter e, int register, Cell cell)
    {
        e.Emit(Ins.LoadSym((byte)register, (uint)Page(cell)));
        if (cell.Index % PageSize != 0)
            Emit(e, Ins.Set(200, (ulong)(cell.Index % PageSize * 8)), Ins.Math2(Math2Op.Add, DType.MemPtr, (byte)register, 200, (byte)register));
    }

    /* $start prepares the data once. $run calls it, then the code of all imports and files. It is `js$init` of a separate module. */
    private void WriteStart(int start, int run, Cell state, Cell failure)
    {
        var e = new Emitter();
        e.Emit(Ins.CallSym(0, 20, (uint)RuntimeFunction("js_start")));
        e.Emit(Ins.LoadSym(0, (uint)Named("strings", () => AddSymbol("$strings", SymbolType.Global, SymbolFlags.Local | SymbolFlags.ReadOnly))));
        e.Emit(Ins.LoadSym(1, (uint)Page(0, true)));
        /* First the roots, because the strings are objects of the collector. */
        Emit(e, Ins.Mov(0, 21), Ins.Mov(1, 22), Ins.LoadSym(0, (uint)Page(0, false)));
        e.Emit(Ins.LoadSym(1, (uint)Named("roots", () => AddSymbol("$roots", SymbolType.Global, SymbolFlags.Local | SymbolFlags.ReadOnly))));
        Emit(e, Ins.Syscall(2, 20, 0x00F0, 0x08), Ins.Mov(21, 0), Ins.Mov(22, 1));
        e.Emit(Ins.CallSym(2, 20, (uint)RuntimeFunction("js_strings")));
        foreach (SourceModule m in graph.Files.Concat(graph.Later))
            e.Emit(Ins.CallSym(0, 20, (uint)m.HoistSymbol));
        foreach (SourceModule m in graph.Later.Concat(graph.Files))
            if (named.ContainsKey("loader " + m.File))
                Namespace(m);
        if (Options.IsLibrary)
            foreach (string name in graph.Main.ExportNames)
                if (graph.Main.Resolve(name)!.Namespace is { } n)
                    Namespace(n);
        /* A namespace can contain others, which it adds to the list. */
        var written = new HashSet<IModule>();
        while (usedNamespaces.FirstOrDefault(m => !written.Contains(m)) is { } module)
        {
            written.Add(module);
            Cell cell = namespaces[module];
            e.Emit(Ins.CallSym(0, 30, (uint)RuntimeFunction("js_namespace")));
            Address(e, 31, cell);
            e.Emit(Ins.Store(DType.UInt64, 31, 30));
            foreach (string name in module.ExportNames)
            {
                ImportTarget t = module.Resolve(name)!;
                e.Emit(Ins.Mov(30, 0));
                Address(e, 32, Literal(name));
                e.Emit(Ins.Load(DType.UInt64, 32, 1));
                if (t.Variable != null)
                    Address(e, 2, t.Variable.Cell!);
                else if (t.Library != null)
                    e.Emit(Ins.LoadSym(2, (uint)LibraryCell(t)));
                else
                    Address(e, 2, Namespace(t.Namespace!));
                e.Emit(Ins.CallSym(3, 20, (uint)RuntimeFunction("js_namespace_add")));
            }
            Emit(e, Ins.Mov(30, 0), Ins.CallSym(1, 20, (uint)RuntimeFunction("js_namespace_done")));
        }
        e.Emit(Ins.Ret(20));
        Append(start, e);

        /* The first word of the state: 0 before the first call, then 1. */
        e = new Emitter();
        int done = e.NewLabel(), failed = e.NewLabel();
        Address(e, 20, state);
        Address(e, 21, failure);
        e.Emit(Ins.Load(DType.UInt64, 20, 22));
        e.JumpIf(22, done);
        Emit(e, Ins.Set(22, 1), Ins.Store(DType.UInt64, 20, 22), Ins.Set(25, FunctionCompiler.ExceptionMark), Ins.CallSym(0, 23, (uint)start));
        foreach (IModule m in graph.Steps)
            if (m is SourceModule s)
                Step(s.Main.Symbol);
            else if (m is Library { HasStart: true } l)
                Step(Import(l.Name, Library.Start, SymbolType.Function));
        e.Mark(done);
        /* A failure stays, and every later call gives it again. */
        int ok = e.NewLabel();
        e.Emit(Ins.Load(DType.UInt64, 21, 0));
        e.JumpIfNot(0, ok);
        Emit(e, Ins.CallSym(1, 23, (uint)RuntimeFunction("js_throw")), Ins.Ret(23));
        e.Mark(ok);
        Emit(e, Ins.Set(23, FunctionCompiler.Undefined), Ins.Ret(23));
        e.Mark(failed);
        Emit(e, Ins.CallSym(0, 23, (uint)RuntimeFunction("js_catch")), Ins.Store(DType.UInt64, 21, 23));
        e.Jump(done);
        Append(run, e);
        if (Options.IsLibrary)
        {
            int init = AddSymbol(Library.Start, SymbolType.Function, SymbolFlags.Export);
            file.Symbols[init].Offset = file.Symbols[run].Offset;
            file.Symbols[init].Size = file.Symbols[run].Size;
        }
        else
            WriteEntry(run);
        foreach (SourceModule m in graph.Later.Concat(graph.Files))
            if (named.TryGetValue("loader " + m.File, out int loader))
                WriteLoader(m, loader);

        void Step(int symbol)
        {
            Emit(e, Ins.CallSym(0, 23, (uint)symbol), Ins.Cmp(CmpOp.Eq, DType.UInt64, 23, 25, 24));
            e.JumpIf(24, failed);
        }
    }

    private void WriteEntry(int run)
    {
        var e = new Emitter();
        int failed = e.NewLabel(), end = e.NewLabel();
        if (Options.Urt)
            e.Emit(Ins.CallSym(0, 23, (uint)Import(UrtLibrary, "js_urt_start", SymbolType.Function)));
        Emit(e, Ins.Set(25, FunctionCompiler.ExceptionMark), Ins.CallSym(0, 23, (uint)run), Ins.Cmp(CmpOp.Eq, DType.UInt64, 23, 25, 24));
        e.JumpIf(24, failed);
        e.Emit(Ins.CallSym(0, 23, (uint)(Options.Urt ? Import(UrtLibrary, "js_urt_loop", SymbolType.Function) : RuntimeFunction("js_run_jobs"))));
        e.Emit(Ins.Cmp(CmpOp.Eq, DType.UInt64, 23, 25, 24));
        e.JumpIfNot(24, end);
        e.Mark(failed);
        e.Emit(Ins.CallSym(0, 23, (uint)(Options.Urt ? Import(UrtLibrary, "js_urt_uncaught", SymbolType.Function) : RuntimeFunction("js_uncaught"))));
        Emit(e, Ins.Set(0, 1), Ins.Ret(0));
        e.Mark(end);
        Emit(e, Ins.Set(0, 0), Ins.Ret(0));
        int entry = AddSymbol("$entry", SymbolType.Function, SymbolFlags.Export | SymbolFlags.Entry);
        Append(entry, e);
    }

    private readonly Dictionary<SourceModule, (Cell State, Cell Failure)> loaded = [];

    /* For import(): runs the code of a file and of all that it needs, unless that has happened. */
    private void WriteLoader(SourceModule m, int symbol)
    {
        var e = new Emitter();
        e.Emit(Ins.Set(25, FunctionCompiler.ExceptionMark));
        var seen = new HashSet<SourceModule>();
        Visit(m);
        Address(e, 20, Namespace(m));
        Emit(e, Ins.Load(DType.UInt64, 20, 21), Ins.Ret(21));
        Append(symbol, e);

        void Visit(SourceModule x)
        {
            if (!seen.Add(x))
                return;
            foreach (IModule r in x.Requests)
                if (r is SourceModule s)
                    Visit(s);
                else if (r is Library { HasStart: true } l && !graph.Steps.Contains(r))
                {
                    /* This function runs its code only once, too. */
                    int fine = e.NewLabel();
                    Emit(e, Ins.CallSym(0, 23, (uint)Import(l.Name, Library.Start, SymbolType.Function)), Ins.Cmp(CmpOp.Eq, DType.UInt64, 23, 25, 24));
                    e.JumpIfNot(24, fine);
                    e.Emit(Ins.Ret(23));
                    e.Mark(fine);
                }
            if (graph.Files.Contains(x))
                return;
            if (!loaded.TryGetValue(x, out var cells))
                loaded[x] = cells = (NewCell(), NewCell());
            int known = e.NewLabel(), next = e.NewLabel();
            Address(e, 20, cells.State);
            Address(e, 21, cells.Failure);
            e.Emit(Ins.Load(DType.UInt64, 20, 22));
            e.JumpIf(22, known);
            Emit(e, Ins.Set(22, 1), Ins.Store(DType.UInt64, 20, 22), Ins.CallSym(0, 23, (uint)x.Main.Symbol), Ins.Cmp(CmpOp.Eq, DType.UInt64, 23, 25, 24));
            e.JumpIfNot(24, next);
            Emit(e, Ins.CallSym(0, 23, (uint)RuntimeFunction("js_catch")), Ins.Store(DType.UInt64, 21, 23));
            e.Mark(known);
            e.Emit(Ins.Load(DType.UInt64, 21, 0));
            e.JumpIfNot(0, next);
            Emit(e, Ins.CallSym(1, 23, (uint)RuntimeFunction("js_throw")), Ins.Ret(23));
            e.Mark(next);
        }
    }

    public int LibraryCell(ImportTarget t) => Import(t.Library!.Module, t.Library.Symbol(t.Name), SymbolType.Global);

    /* ---- Data section ------------------------------------------------------- */

    /// <summary>Cells that hold plain bits, not values.</summary>
    public HashSet<int> Untagged { get; } = [];

    private void WriteData()
    {
        var data = new List<byte>();
        foreach (ulong c in cells)
            data.AddRange(BitConverter.GetBytes(c));
        data.AddRange(new byte[texts.Count * 8]);
        foreach (bool isLiteral in (bool[])[false, true])
        {
            int count = isLiteral ? texts.Count : cells.Count;
            for (int p = 0; p * PageSize < Math.Max(count, 1); p++)
                if (named.TryGetValue((isLiteral ? "literals " : "page ") + p, out int symbol))
                {
                    file.Symbols[symbol].Offset = (ulong)(p * PageSize + (isLiteral ? cells.Count : 0)) * 8;
                    file.Symbols[symbol].Size = (ulong)Math.Min(PageSize, count - p * PageSize) * 8;
                }
        }

        if (Options.IsLibrary)
            foreach (string name in graph.Main.ExportNames)
            {
                ImportTarget t = graph.Main.Resolve(name)!;
                int s = AddSymbol(t.Library != null ? Library.Alias(name, t) : Library.Prefix + name, SymbolType.Global, SymbolFlags.Export);
                file.Symbols[s].Offset = t.Library != null ? 0 : (ulong)(t.Variable?.Cell ?? Namespace(t.Namespace!)).Index * 8;
                file.Symbols[s].Size = 8;
            }

        var strings = new List<byte>(BitConverter.GetBytes(texts.Count));
        foreach (string t in texts)
        {
            bool wide = t.Any(c => c > 255);
            strings.AddRange(BitConverter.GetBytes((uint)t.Length | (wide ? 0x80000000 : 0)));
            strings.AddRange(wide ? MemoryMarshal.AsBytes(t.AsSpan()).ToArray() : [.. t.Select(c => (byte)c)]);
        }
        Add(named["strings"], [.. strings]);
        uint[] tagged = [.. Enumerable.Range(0, cells.Count + texts.Count).Where(i => !Untagged.Contains(i)).Select(i => (uint)i * 8 | Tagged)];
        Add(named["roots"], MemoryMarshal.AsBytes<uint>([(uint)tagged.Length, 0, 0, 0, .. tagged]).ToArray());
        foreach (var (_, content, symbol) in constants)
            Add(symbol, content);
        file.Data = [.. data];

        void Add(int symbol, byte[] content)
        {
            while (data.Count % 8 != 0)
                data.Add(0);
            file.Symbols[symbol].Offset = (ulong)data.Count;
            file.Symbols[symbol].Size = (ulong)content.Length;
            data.AddRange(content);
        }
    }
}
