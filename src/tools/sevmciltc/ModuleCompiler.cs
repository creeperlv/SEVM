using System.Buffers.Binary;
using System.Text;
using Mono.Cecil;
using Instruction = Sevm.Format.Instruction;
using Sevm.Format;

namespace Sevm.Cil;

/// <summary>What a method uses. Decides the order of static constructors.</summary>
public sealed class Uses
{
    public List<MethodDefinition> Calls { get; } = [];
    public List<MethodDefinition> Virtuals { get; } = [];
    /// <summary>Types whose static constructor must have run.</summary>
    public List<TypeDefinition> Types { get; } = [];
}

/// <summary>Translates everything that can be reached from the entry point and the exports.</summary>
public sealed class ModuleCompiler
{
    private readonly ModuleDefinition module;
    private readonly Diagnostics diagnostics;
    private readonly SefFile file = new();
    private readonly List<byte> data = [];
    private readonly List<(int Symbol, Code Code)> functions = [];
    private readonly Dictionary<string, (int Symbol, MethodDefinition Method)> methods = [];
    private readonly Dictionary<string, int> exported = []; /* functions with their address taken, before their code exists */
    private readonly Dictionary<string, (int Symbol, FieldDefinition Field)> fields = [];
    private readonly Dictionary<string, int> literals = [], named = [];
    private readonly Dictionary<TypeDefinition, int> instantiated = [];
    private readonly HashSet<MethodDefinition> calledRoots = [];
    private readonly Dictionary<MethodDefinition, Uses> uses = [];
    private readonly Queue<MethodDefinition> queue = new();
    private TypeDefinition? runtime;

    /// <summary>Whether sevmgc releases the objects.</summary>
    public bool Collected { get; init; }
    /// <summary>The collector is that of the VM, which finds references in registers by itself.</summary>
    public bool Native { get; init; }
    /// <summary>Collects at every allocation, to find errors.</summary>
    public bool Stress { get; init; }

    public ModuleCompiler(ModuleDefinition module, Diagnostics diagnostics)
    {
        this.module = module;
        this.diagnostics = diagnostics;
    }

    public SefFile? Compile()
    {
        runtime = FindRuntime();
        if (runtime == null)
        {
            diagnostics.Add(Codes.Input, "the assembly does not use SevmCore; import Sevm.Program.props in its project");
            return null;
        }
        var all = module.GetTypes().SelectMany(t => t.Methods).ToList();
        MethodDefinition? entry = FindEntry(all);
        if (entry != null)
        {
            Function(entry);
            if (entry.Parameters.Count > 0)
                Guard(() => Function(UrtRuntime("Arguments", "the arguments of Main")), Names.Method(entry));
        }
        var exports = new List<(string? Name, MethodDefinition Method)>();
        foreach (MethodDefinition m in all)
        {
            if (m.Attribute("Export") is not { } a)
                continue;
            if (!m.IsStatic || !m.HasCode())
                diagnostics.Add(Codes.Interop, "only static methods with a body can have [SevmExport]", m);
            else
            {
                exports.Add((a.Argument(0), m));
                Function(m);
            }
        }
        foreach (FieldDefinition f in module.GetTypes().SelectMany(t => t.Fields).Where(f => f.Attribute("Export") != null))
        {
            if (f.IsStatic && !f.HasConstant)
                Guard(() => ExportField(f), Names.Field(f));
            else
                diagnostics.Add(Codes.Interop, $"{Names.Field(f)}: only static fields can have [SevmExport]");
        }
        if (entry == null && diagnostics.Errors.Count == 0 && exports.Count == 0 && fields.Count == 0)
            diagnostics.Add(Codes.Input, "there is nothing to translate: no Main, no [SevmEntry] and no [SevmExport]");

        if (Native)
            Function(Runtime("NoCollector")); /* for the code that ShadowStack adds */
        while (queue.TryDequeue(out MethodDefinition? m))
        {
            var u = new Uses();
            uses[m] = u;
            if (new MethodCompiler(this, m, u, diagnostics).Compile() is { } code)
                functions.Add((methods[m.FullName].Symbol, code));
        }
        if (diagnostics.Errors.Count > 0)
            return null;
        int init = ModuleInit();
        foreach (var (name, m) in exports)
            ExportMethod(name, m, init);
        if (entry != null)
            EntryThunk(entry, init);
        foreach (var (type, symbol) in instantiated)
            FillVTable(type, symbol);
        if (Collected)
        {
            try
            {
                new ShadowStack(this, functions).Protect();
            }
            catch (CilException e)
            {
                diagnostics.Add(e.Code, e.Message);
                return null;
            }
        }
        return Finish();
    }

    private void Guard(Action action, string where)
    {
        try
        {
            action();
        }
        catch (CilException e)
        {
            diagnostics.Add(e.Code, $"{e.Message} ({where})");
        }
    }

    /* Cecil's own idea of the core library does not include SevmCore. */
    private TypeDefinition? FindRuntime()
    {
        foreach (AssemblyNameReference r in module.AssemblyReferences)
        {
            try
            {
                if (module.AssemblyResolver.Resolve(r).MainModule.GetType("System.SevmRuntime") is { } found)
                    return found;
            }
            catch (AssemblyResolutionException)
            {
            }
        }
        return null;
    }

    /// <summary>A type of SevmCore.</summary>
    public TypeDefinition Core(string name) => runtime!.Module.GetType(name);

    private MethodDefinition? FindEntry(List<MethodDefinition> all)
    {
        var marked = all.Where(m => m.Attribute("Entry") != null).ToList();
        if (marked.Count == 0 && module.EntryPoint != null)
            marked.Add(module.EntryPoint);
        if (marked.Count == 0)
            marked = all.Where(m => m is { Name: "Main", IsStatic: true } && m.HasCode()).ToList();
        if (marked.Count > 1)
            diagnostics.Add(Codes.Input, $"more than one entry point: {string.Join(", ", marked.Select(Names.Method))}");
        if (marked.Count == 0)
            return null;
        MethodDefinition entry = marked[0];
        bool result = entry.ReturnType.IsVoid() || entry.ReturnType.Is("System.Int32");
        bool parameters = entry.Parameters.Count == 0 || (entry.Parameters.Count == 1 && entry.Parameters[0].ParameterType.Is("System.String[]"));
        if (!entry.IsStatic || !entry.HasCode() || !result || !parameters)
            diagnostics.Add(Codes.Input, "the entry point must be static, take nothing or string[], and return void or int", entry);
        return entry;
    }

    /* ---- Symbols ---------------------------------------------------------- */

    private int AddSymbol(string name, SymbolType type, SymbolFlags flags)
    {
        file.Symbols.Add(new SefSymbol { Name = name, Type = type, Flags = flags });
        return file.Symbols.Count - 1;
    }

    public MethodDefinition Runtime(string name) => runtime!.Methods.First(m => m.Name == name);

    /// <summary>A method that needs sevm-urt. The program may not refer to its assembly by itself.</summary>
    public MethodDefinition UrtRuntime(string name, string feature)
    {
        try
        {
            return module.AssemblyResolver.Resolve(new AssemblyNameReference("Sevm.Net.Standard", new Version()))
                .MainModule.GetType("System.UrtRuntime").Methods.First(m => m.Name == name);
        }
        catch (AssemblyResolutionException)
        {
            throw new CilException(Codes.Input, $"{feature} need sevm-urt; reference Sevm.Net.Standard in the project");
        }
    }

    /* The SDK exists twice: in sevmciltcore and, internal, in SevmCore. Every assembly
     * has its own <PrivateImplementationDetails>, with names that depend on the content. */
    private static void CheckSame(IMemberDefinition a, IMemberDefinition b)
    {
        string ns = a.DeclaringType.FullName;
        if (a != b && !ns.StartsWith("sevmciltcore.") && !ns.StartsWith("<PrivateImplementationDetails>"))
            throw new CilException(Codes.Unsupported, $"{a.FullName} is defined in two assemblies");
    }

    /// <summary>Symbol of a method with a body. Queues it for translation.</summary>
    public int Function(MethodDefinition m)
    {
        if (methods.TryGetValue(m.FullName, out var known))
        {
            CheckSame(known.Method, m);
            return known.Symbol;
        }
        int symbol = AddSymbol(Names.Method(m), SymbolType.Function, SymbolFlags.Local);
        methods[m.FullName] = (symbol, m);
        queue.Enqueue(m);
        return symbol;
    }

    /// <summary>The method that stands for all with the same name, see CheckSame.</summary>
    public MethodDefinition Representative(MethodDefinition m) => methods.TryGetValue(m.FullName, out var known) ? known.Method : m;

    public int ExportedFunction(string name)
    {
        foreach (MethodDefinition m in module.GetTypes().SelectMany(t => t.Methods))
            if (m.Attribute("Export") is { } a && (a.Argument(0) ?? Names.Method(m)) == name)
            {
                int symbol = Function(m);
                if (!Collected)
                    return symbol;
                /* A new thread, or one of native code, has no shadow stack yet. The exported function sees to it. */
                if (!exported.TryGetValue(m.FullName, out int thunk))
                    exported[m.FullName] = thunk = AddSymbol(name, SymbolType.Function, SymbolFlags.Export);
                return thunk;
            }
        throw new CilException(Codes.Interop, $"no method is exported as '{name}'");
    }

    private int Library(string name)
    {
        if (!named.TryGetValue("library " + name, out int symbol))
            named["library " + name] = symbol = AddSymbol(name, SymbolType.Library, SymbolFlags.None);
        return symbol;
    }

    /// <summary>Symbol of a method or field in another module.</summary>
    public int Import(CustomAttribute import, string member, SymbolType type)
    {
        string library = import.Argument(0) ?? throw new CilException(Codes.Interop, "[SevmImport] needs a library");
        return ImportFrom(library, import.Argument(1) ?? member, type);
    }

    /* ---- Garbage collector -------------------------------------------------- */

    private static readonly string[] quiet = ["gc_free", "gc_attach", "gc_add_roots", "gc_configure", "gc_info"];

    private int ImportFrom(string library, string name, SymbolType type)
    {
        string key = $"{type} {library} {name}";
        if (named.TryGetValue(key, out int symbol))
            return symbol;
        int from = Library(library);
        symbol = AddSymbol(name, type, SymbolFlags.Import);
        file.Symbols[symbol].ModuleIndex = (uint)from;
        return named[key] = symbol;
    }

    public const ushort NativeCollector = 0x00F0;
    private static readonly string[] collector = ["", "gc_alloc", "gc_realloc", "gc_free", "gc_collect", "gc_attach", "gc_detach", "gc_reset",
        "gc_add_roots", "gc_handle_new", "gc_handle_get", "gc_handle_free", "gc_configure", "gc_info"];

    /// <summary>Calls a function of sevmgc, or the same one inside the VM.</summary>
    public Instruction Collector(string name, byte count, byte result) => Native
        ? Instruction.Syscall(count, result, NativeCollector, (ushort)Array.IndexOf(collector, name))
        : Instruction.CallSym(count, result, (uint)ImportFrom("sevmgc", name, SymbolType.Function));

    public bool NeverCollects(int symbol) =>
        quiet.Any(name => named.TryGetValue($"{SymbolType.Function} sevmgc {name}", out int s) && s == symbol);

    /// <summary>Tells the collector where the references are.</summary>
    public int Layout(IReadOnlyCollection<int> fixedOffsets, int fixedSize, IReadOnlyCollection<int> elementOffsets, int stride)
    {
        if (fixedOffsets.Count + elementOffsets.Count == 0 && stride != 0)
            fixedSize = stride = 0; /* all arrays without references are the same */
        uint[] words = [(uint)fixedOffsets.Count, (uint)elementOffsets.Count, (uint)fixedSize, (uint)stride,
            .. fixedOffsets.Select(o => (uint)o), .. elementOffsets.Select(o => (uint)o)];
        var content = new byte[words.Length * 4];
        for (int i = 0; i < words.Length; i++)
            BinaryPrimitives.WriteUInt32LittleEndian(content.AsSpan(i * 4), words[i]);
        return Constant($"$layout_{string.Join('_', words)}", content);
    }

    /// <summary>Tells the collector about the static fields.</summary>
    private void AddRoots(Code code)
    {
        void Configure(ulong option)
        {
            code.Emit(Instruction.Set(0, option));
            code.Emit(Instruction.Set(1, 1));
            code.EmitCall(Collector("gc_configure", 2, 18), true);
        }
        if (Native)
        {
            Configure(5); /* registers are roots */
            int able = code.NewLabel();
            code.JumpIf(18, false, able);
            code.EmitCall(Instruction.CallSym(0, 18, (uint)Function(Runtime("NoCollector"))), true);
            code.Mark(able);
        }
        else
            ImportFrom("sevmgc", "gc_abi_1", SymbolType.Global);
        if (Stress)
            Configure(4);
        var known = fields.Values.Where(f => f.Field.Attribute("ReadOnly") == null && Types.References(f.Field.FieldType).Count > 0)
            .OrderBy(f => file.Symbols[f.Symbol].Offset).ToList();
        if (known.Count == 0)
            return;
        ulong start = file.Symbols[known[0].Symbol].Offset;
        List<int> offsets = [.. known.SelectMany(f => Types.References(f.Field.FieldType).Select(o => (int)(file.Symbols[f.Symbol].Offset - start) + o))];
        code.Emit(Instruction.LoadSym(0, (uint)known[0].Symbol));
        code.Emit(Instruction.LoadSym(1, (uint)Layout(offsets, 0, [], 0)));
        code.EmitCall(Collector("gc_add_roots", 2, 18), true);
    }

    /* ---- Data ------------------------------------------------------------- */

    private int AddData(string name, int size, int align, SymbolFlags flags)
    {
        while (data.Count % align != 0)
            data.Add(0);
        int symbol = AddSymbol(name, SymbolType.Global, flags);
        file.Symbols[symbol].Offset = (ulong)data.Count;
        file.Symbols[symbol].Size = (ulong)size;
        data.AddRange(new byte[size]);
        return symbol;
    }

    private int AddConstant(string name, byte[] content)
    {
        int symbol = AddData(name, content.Length, 8, SymbolFlags.Local | SymbolFlags.ReadOnly);
        for (int i = 0; i < content.Length; i++)
            data[(int)file.Symbols[symbol].Offset + i] = content[i];
        return symbol;
    }

    /// <summary>A string object: length, UTF-8, NUL.</summary>
    public int Literal(string text)
    {
        if (literals.TryGetValue(text, out int symbol))
            return symbol;
        byte[] utf8 = Encoding.UTF8.GetBytes(text), content = new byte[utf8.Length + 5];
        BinaryPrimitives.WriteInt32LittleEndian(content, utf8.Length);
        utf8.CopyTo(content, 4);
        return literals[text] = AddConstant($"$str_{literals.Count}", content);
    }

    /// <summary>Read-only bytes.</summary>
    public int Constant(string name, byte[] content)
    {
        if (!named.TryGetValue("constant " + name, out int symbol))
            named["constant " + name] = symbol = AddConstant(name, content);
        return symbol;
    }

    /// <summary>A hidden uint64 that starts as 0.</summary>
    public int Cell(string name)
    {
        if (!named.TryGetValue("cell " + name, out int symbol))
            named["cell " + name] = symbol = AddData(name, 8, 8, SymbolFlags.Local);
        return symbol;
    }

    public int Field(FieldDefinition f)
    {
        if (fields.TryGetValue(f.FullName, out var known))
        {
            CheckSame(known.Field, f);
            return known.Symbol;
        }
        (int size, int align) = Types.SizeOf(f.FieldType);
        var flags = SymbolFlags.Local | (f.Attribute("ReadOnly") != null ? SymbolFlags.ReadOnly : 0);
        int symbol = AddData(Names.Field(f), size, align, flags);
        fields[f.FullName] = (symbol, f);
        return symbol;
    }

    private void ExportField(FieldDefinition f)
    {
        SefSymbol s = file.Symbols[Field(f)];
        s.Flags = s.Flags & ~SymbolFlags.Local | SymbolFlags.Export;
        s.Name = f.Attribute("Export")!.Argument(0) ?? s.Name;
        if (StaticConstructor(f.DeclaringType) is { } c)
            Function(c);
    }

    /// <summary>Gives a [SevmReadOnly] field its value.</summary>
    public void Initialize(FieldDefinition f, ulong value)
    {
        int at = (int)file.Symbols[Field(f)].Offset;
        for (int i = 0; i < Types.SizeOf(f.FieldType).Size; i++)
            data[at + i] = (byte)(value >> (8 * i));
    }

    public void Initialize(FieldDefinition f, string literal) =>
        AddRelocation((int)file.Symbols[Field(f)].Offset, Literal(literal));

    private void AddRelocation(int at, int symbol) => file.Relocations.Add(new SefRelocation((uint)at, (uint)symbol, 0));

    /* ---- Virtual methods --------------------------------------------------- */

    /// <summary>Symbol of the table of a class that the program creates.
    /// The name of the class, which Object.ToString returns, is in front of slot 0.</summary>
    public int VTableOf(TypeDefinition d)
    {
        if (instantiated.TryGetValue(d, out int symbol))
            return symbol;
        VTable table = Types.Virtuals(d);
        AddData($"{d.FullName.Replace('/', '.')}::$name", 8, 8, SymbolFlags.Local);
        symbol = AddData($"{d.FullName.Replace('/', '.')}::$vtable", table.Slots.Count * 8, 8, SymbolFlags.Local);
        instantiated[d] = symbol;
        AddRelocation((int)file.Symbols[symbol].Offset - 8, Literal(d.FullName.Replace('/', '+')));
        foreach (var slot in table.Slots.Where(s => calledRoots.Contains(s.Root)))
            Function(slot.Implementation);
        return symbol;
    }

    public void CallsVirtual(MethodDefinition root)
    {
        if (!calledRoots.Add(root))
            return;
        foreach (TypeDefinition d in instantiated.Keys.ToList())
            foreach (var slot in Types.Virtuals(d).Slots.Where(s => s.Root == root))
                Function(slot.Implementation);
    }

    /* Slots that nothing calls stay 0. */
    private void FillVTable(TypeDefinition d, int symbol)
    {
        int at = (int)file.Symbols[symbol].Offset;
        foreach (var slot in Types.Virtuals(d).Slots)
        {
            if (calledRoots.Contains(slot.Root))
                AddRelocation(at, Function(slot.Implementation));
            at += 8;
        }
    }

    /* ---- Static constructors ----------------------------------------------- */

    public static MethodDefinition? StaticConstructor(TypeDefinition d) => d.Methods.FirstOrDefault(m => m is { IsConstructor: true, IsStatic: true });

    private List<MethodDefinition> OrderStaticConstructors()
    {
        var order = new List<MethodDefinition>();
        var started = new HashSet<TypeDefinition>();

        void Visit(MethodDefinition m, HashSet<MethodDefinition> seen)
        {
            m = Representative(m);
            if (!seen.Add(m) || !uses.TryGetValue(m, out Uses? u))
                return;
            foreach (TypeDefinition t in u.Types)
                Run(t);
            foreach (MethodDefinition c in u.Calls)
                Visit(c, seen);
            foreach (MethodDefinition root in u.Virtuals)
                foreach (TypeDefinition d in instantiated.Keys)
                    foreach (var slot in Types.Virtuals(d).Slots.Where(s => s.Root == root))
                        Visit(slot.Implementation, seen);
        }

        void Run(TypeDefinition t)
        {
            if (StaticConstructor(t) is not { } c || !methods.ContainsKey(c.FullName) || !started.Add(Representative(c).DeclaringType))
                return;
            Visit(c, []);
            order.Add(Representative(c));
        }

        foreach (MethodDefinition c in methods.Values.Select(m => m.Method).Where(m => m.IsConstructor && m.IsStatic).ToList())
            Run(c.DeclaringType);
        return order;
    }

    /// <summary>Generates $module_init, or returns -1 if there is nothing to do.</summary>
    private int ModuleInit()
    {
        List<MethodDefinition> order = OrderStaticConstructors();
        if (order.Count == 0 && !Collected)
            return -1;
        var code = new Code();
        int done = code.NewLabel();
        code.Emit(Instruction.LoadSym(16, (uint)Cell("$initialized")));
        code.Emit(Instruction.Load(DType.UInt64, 16, 17));
        code.JumpIf(17, false, done);
        code.Emit(Instruction.Set(17, 1));
        code.Emit(Instruction.Store(DType.UInt64, 16, 17));
        if (Collected)
            AddRoots(code);
        foreach (MethodDefinition c in order)
            code.EmitCall(Instruction.CallSym(0, 18, (uint)methods[c.FullName].Symbol), true);
        code.Mark(done);
        code.ReturnNothing();
        return AddFunction("$module_init", SymbolFlags.Local, code);
    }

    public int AddFunction(string name, SymbolFlags flags, Code code)
    {
        int symbol = AddSymbol(name, SymbolType.Function, flags);
        functions.Add((symbol, code));
        return symbol;
    }

    public int AddFunctionOnce(string name, Func<Code> generate)
    {
        if (!named.TryGetValue("function " + name, out int symbol))
            named["function " + name] = symbol = AddFunction(name, SymbolFlags.Local, generate());
        return symbol;
    }

    /* ---- Entry and exports ------------------------------------------------- */

    private void ExportMethod(string? name, MethodDefinition m, int init)
    {
        int symbol = methods[m.FullName].Symbol;
        SefSymbol s = file.Symbols[symbol];
        name ??= s.Name;
        if (init < 0)
        {
            s.Name = name;
            s.Flags = SymbolFlags.Export;
            return;
        }
        /* The arguments are still in their registers after the call without arguments. */
        int count = m.Parameters.Count + (Types.Primitive(m.ReturnType) == null ? 1 : 0);
        var code = new Code { IsEntry = true };
        Array.Fill(code.PointerArguments, true, 0, Math.Min(count, 16)); /* numbers do no harm */
        code.EmitCall(Instruction.CallSym(0, 16, (uint)init), true);
        code.Emit(Instruction.CallSym((byte)Math.Min(count, 16), 0, (uint)symbol));
        code.Emit(Instruction.Ret(0));
        if (name == s.Name)
            s.Name += "$body";
        if (exported.TryGetValue(m.FullName, out int thunk))
            functions.Add((thunk, code));
        else
            AddFunction(name, SymbolFlags.Export, code);
    }

    private void EntryThunk(MethodDefinition entry, int init)
    {
        var code = new Code { IsEntry = true };
        if (init >= 0)
            code.EmitCall(Instruction.CallSym(0, 16, (uint)init), true);
        if (entry.Parameters.Count > 0)
            code.Emit(Instruction.CallSym(0, 0, (uint)Function(UrtRuntime("Arguments", "the arguments of Main"))));
        code.Emit(Instruction.CallSym((byte)entry.Parameters.Count, 0, (uint)methods[entry.FullName].Symbol));
        if (entry.ReturnType.IsVoid())
            code.Emit(Instruction.Set(0, 0));
        code.Emit(Instruction.Ret(0));
        AddFunction("$entry", SymbolFlags.Local | SymbolFlags.Entry, code);
    }

    private SefFile Finish()
    {
        var code = new List<byte>();
        foreach (var (symbol, c) in functions)
        {
            int start = code.Count;
            c.AppendTo(code);
            file.Symbols[symbol].Offset = (ulong)start;
        }
        /* Relocations write 8 bytes; the placeholders are 0 already. */
        file.Relocations.Sort((a, b) => a.DataOffset.CompareTo(b.DataOffset));
        file.Code = [.. code];
        file.Data = [.. data];
        return file;
    }
}

public static class Extensions
{
    /// <summary>A string argument of an attribute, or null.</summary>
    public static string? Argument(this CustomAttribute a, int index) =>
        index < a.ConstructorArguments.Count ? a.ConstructorArguments[index].Value as string : null;

    /// <summary>Cecil's HasBody is also true for `extern` methods.</summary>
    public static bool HasCode(this MethodDefinition m) => m.HasBody && m.RVA != 0;
}
