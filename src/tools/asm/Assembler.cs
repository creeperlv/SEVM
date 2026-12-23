using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using Sevm.Format;

namespace Sevm.Asm;

/// <summary>Translates one source file into an object file. The language is defined in ASSEMBLY.md.</summary>
public sealed class Assembler
{
    private enum Section { None, Symbols, Data, Code }

    private sealed class Entry
    {
        public required SefSymbol Symbol;
        public int Index = -1; /* in the symbol table, -1 while it is only a label or a data name */
        public bool External;
        public bool Defined;
        public ulong TextLength; /* what %name gives */
        public int Line, Column;
    }

    private readonly record struct Patch(int Line, int Column, int At, Name Name, uint Addend);
    private readonly record struct Pending(int Line, int At, List<Token> Tokens);

    private readonly string path;
    private readonly SefFile file = new();
    private readonly List<Diagnostic> errors = [];
    private readonly Dictionary<Name, Entry> names = [];
    private readonly List<Entry> definitions = []; /* in source order */
    private readonly Dictionary<string, int> libraries = [];
    private readonly List<byte> data = [];
    private readonly List<Patch> pointers = [], lengths = [];
    private readonly List<(int At, uint Offset)> anonymous = [];
    private readonly List<Pending> instructions = [];
    private readonly HashSet<Name> referenced = [];
    private int codeSize, line;
    private bool hasEntry;

    private Assembler(string path) => this.path = path;

    /// <summary>Returns null and fills <paramref name="diagnostics"/> if the source has errors.</summary>
    public static SefFile? Assemble(string path, string source, out IReadOnlyList<Diagnostic> diagnostics)
    {
        var a = new Assembler(path);
        a.Parse(source);
        a.CreateSymbols();
        a.Encode();
        diagnostics = [.. a.errors.OrderBy(e => e.Line).ThenBy(e => e.Column)];
        if (diagnostics.Count > 0)
            return null;
        a.file.Data = [.. a.data];
        a.file.AppendNames();
        return a.file;
    }

    private void Try(Action action)
    {
        try
        {
            action();
        }
        catch (AsmException e)
        {
            errors.Add(new Diagnostic(path, line, e.Column, e.Code, e.Message));
        }
    }

    /* ---- Pass 1: statements and layout --------------------------------------------- */

    private void Parse(string source)
    {
        Section section = Section.None;
        foreach (string text in source.Split('\n'))
        {
            line++;
            Try(() =>
            {
                List<Token> t = Lexer.Split(text.TrimEnd('\r'));
                if (t.Count == 0)
                    return;
                Section? header = t[0].Text switch
                {
                    "symbols:" => Section.Symbols,
                    "data:" => Section.Data,
                    "code:" => Section.Code,
                    _ => null
                };
                if (header != null)
                {
                    Count(t, 0);
                    section = header.Value;
                    return;
                }
                switch (section)
                {
                    case Section.Symbols: SymbolStatement(t); break;
                    case Section.Data: DataStatement(t); break;
                    case Section.Code: CodeStatement(t); break;
                    default: throw new AsmException("ASM011", t[0].Column, "statement outside of a section");
                }
            });
        }
    }

    private static void Count(List<Token> t, int min, int max = -1)
    {
        if (max < 0)
            max = min;
        if (t.Count - 1 < min)
            throw new AsmException("ASM003", t[^1].Column + t[^1].Text.Length, $"{t[0].Text} needs {min} operand{(min == 1 ? "" : "s")}");
        if (t.Count - 1 > max)
            throw new AsmException("ASM003", t[max + 1].Column, $"too many operands for {t[0].Text}");
    }

    private static string? Alias(List<Token> t, int index) => t.Count > index ? Lexer.UnquoteText(t[index]) : null;

    private Entry Declare(Token token, Name name, SymbolType type, SymbolFlags flags, uint library, string? external)
    {
        if (names.TryGetValue(name, out Entry? e))
            throw new AsmException("ASM007", token.Column, $"{name} is already declared in line {e.Line}");
        e = new Entry
        {
            Symbol = new SefSymbol { Name = external ?? name.Text, Type = type, Flags = flags, ModuleIndex = library },
            External = (flags & SymbolFlags.Import) != 0 || type == SymbolType.Native,
            Line = line,
            Column = token.Column
        };
        names[name] = e;
        return e;
    }

    private void AddToTable(Entry e)
    {
        if (e.Index < 0)
        {
            e.Index = file.Symbols.Count;
            file.Symbols.Add(e.Symbol);
        }
    }

    private static SymbolType TypeOf(Name n) => n.IsCode ? SymbolType.Function : SymbolType.Global;

    private static Name NameOfKind(string kind, Token token)
    {
        Name n = Lexer.Name(token);
        if (n.IsCode != (kind == "func"))
            throw new AsmException("ASM009", token.Column, n.IsCode ? "a global name does not start with a dot" : "a function name starts with a dot");
        return n;
    }

    private static Name NameOfKind(Token kind, Token token) =>
        kind.Text is "func" or "global" ? NameOfKind(kind.Text, token)
            : throw new AsmException("ASM004", kind.Column, $"expected func or global, found {kind.Text}");

    private int Library(string name)
    {
        int i = file.Symbols.FindIndex(s => s.Type == SymbolType.Library && s.Name == name);
        if (i >= 0)
            return i;
        file.Symbols.Add(new SefSymbol { Name = name, Type = SymbolType.Library });
        return file.Symbols.Count - 1;
    }

    /// <summary>The entry of a name defined in this file. It may be declared before its definition.</summary>
    private Entry Local(Token token)
    {
        Name n = Lexer.Name(token);
        if (!names.TryGetValue(n, out Entry? e))
            e = Declare(token, n, TypeOf(n), SymbolFlags.Local, SefFile.NoIndex, null);
        if (e.External)
            throw new AsmException("ASM009", token.Column, $"{n} is not defined in this file");
        AddToTable(e);
        return e;
    }

    private void SymbolStatement(List<Token> t)
    {
        switch (t[0].Text)
        {
            case "module":
                Count(t, 2);
                ModuleProperty(t[1], Lexer.UnquoteText(t[2]));
                break;
            case "library":
            {
                Count(t, 2);
                Name alias = NameOfKind("global", t[1]);
                string target = Lexer.UnquoteText(t[2]);
                if (libraries.ContainsKey(alias.Text))
                    throw new AsmException("ASM007", t[1].Column, $"library {alias.Text} is already declared");
                libraries[alias.Text] = Library(target);
                break;
            }
            case "import":
            {
                Count(t, 3, 4);
                Name n = NameOfKind(t[1], t[3]);
                if (!libraries.TryGetValue(Lexer.Name(t[2]).Text, out int library))
                    throw new AsmException("ASM008", t[2].Column, $"unknown library {t[2].Text}");
                AddToTable(Declare(t[3], n, TypeOf(n), SymbolFlags.Import, (uint)library, Alias(t, 4)));
                break;
            }
            case "extern":
            {
                Count(t, 2, 3);
                Name n = NameOfKind(t[1], t[2]);
                AddToTable(Declare(t[2], n, TypeOf(n), SymbolFlags.Import, SefFile.NoIndex, Alias(t, 3)));
                break;
            }
            case "native":
            {
                Count(t, 3, 4);
                if (t[1].Text != "func")
                    throw new AsmException("ASM004", t[1].Column, "expected func");
                Name n = NameOfKind("func", t[3]);
                string library = Lexer.UnquoteText(t[2]);
                uint index = library.Length == 0 ? SefFile.NoIndex : (uint)Library(library);
                AddToTable(Declare(t[3], n, SymbolType.Native, SymbolFlags.None, index, Alias(t, 4)));
                break;
            }
            case "func" or "global":
            {
                Count(t, 1, 2);
                NameOfKind(t[0], t[1]);
                Entry e = Local(t[1]);
                e.Symbol.Name = Alias(t, 2) ?? e.Symbol.Name;
                break;
            }
            case "export":
            {
                Count(t, 1, 2);
                Entry e = Local(t[1]);
                e.Symbol.Flags = (e.Symbol.Flags | SymbolFlags.Export) & ~SymbolFlags.Local;
                e.Symbol.Name = Alias(t, 2) ?? e.Symbol.Name;
                break;
            }
            case "entry":
                Count(t, 1);
                NameOfKind("func", t[1]);
                if (hasEntry)
                    throw new AsmException("ASM007", t[0].Column, "there is already an entry point");
                hasEntry = true;
                Local(t[1]).Symbol.Flags |= SymbolFlags.Entry;
                break;
            case "readonly":
                Count(t, 1);
                NameOfKind("global", t[1]);
                Local(t[1]).Symbol.Flags |= SymbolFlags.ReadOnly;
                break;
            default:
                throw new AsmException("ASM002", t[0].Column, $"unknown statement {t[0].Text}");
        }
    }

    private void ModuleProperty(Token key, string value)
    {
        switch (key.Text)
        {
            case "name": file.Name = value; break;
            case "author": file.Author = value; break;
            case "version": file.Version = value; break;
            case "license": file.License = value; break;
            case "url": file.Url = value; break;
            default: throw new AsmException("ASM004", key.Column, "expected name, author, version, license or url");
        }
    }

    private Entry Define(Token token, Name n, ulong offset)
    {
        if (!names.TryGetValue(n, out Entry? e))
            e = Declare(token, n, TypeOf(n), SymbolFlags.Local, SefFile.NoIndex, null);
        else if (e.Defined || e.External)
            throw new AsmException("ASM007", token.Column, $"{n} is already declared in line {e.Line}");
        e.Defined = true;
        e.Line = line;
        e.Column = token.Column;
        e.Symbol.Offset = offset;
        definitions.Add(e);
        return e;
    }

    /* ---- Data ------------------------------------------------------------------------- */

    private void Align(int alignment)
    {
        while (data.Count % alignment != 0)
            data.Add(0);
    }

    private static bool IsType(string text, out DType type) => Isa.TryParseDType(text, out type) && type != DType.Void;

    private void DataStatement(List<Token> t)
    {
        if (t[0].Text == "align")
        {
            Count(t, 1);
            ulong n = Integer(t[1], DType.UInt32);
            if (!BitOperations.IsPow2(n) || n > 4096)
                throw new AsmException("ASM006", t[1].Column, "the alignment must be a power of two up to 4096");
            Align((int)n);
            return;
        }
        Count(t, 1, int.MaxValue);
        string first = t[1].Text;
        Align(first[0] is '@' or '%' ? 8 : first == "lstr" ? 4 : IsType(first, out DType ft) ? ft.Size() : 1);
        int start = data.Count;
        Entry? e = t[0].Text == "_" ? null : Define(t[0], NameOfKind("global", t[0]), (ulong)start);
        bool terminated = false;
        for (int i = 1; i < t.Count;)
            terminated = DataItem(t, ref i);
        if (e != null)
        {
            e.Symbol.Size = (ulong)(data.Count - start);
            e.TextLength = e.Symbol.Size - (terminated ? 1u : 0u);
        }
    }

    /// <summary>Adds one item. True if it ended with a NUL that %name does not count.</summary>
    private bool DataItem(List<Token> t, ref int i)
    {
        Token item = t[i++];
        string s = item.Text;
        if (s[0] == '"')
        {
            data.AddRange(Lexer.Unquote(item, 0));
            data.Add(0);
            return true;
        }
        if (s.StartsWith("x\""))
            data.AddRange(HexBytes(item));
        else if (s.StartsWith("$\""))
            Include(item);
        else if (s[0] == '%')
        {
            lengths.Add(new Patch(line, item.Column, data.Count, Lexer.Name(new Token(s[1..], item.Column + 1)), 0));
            Zero(8, item);
        }
        else if (s[0] == '@')
            Pointer(item);
        else if (s is "zero" or "lstr")
        {
            if (i == t.Count)
                throw new AsmException("ASM003", item.Column, $"{s} needs a value");
            Token operand = t[i++];
            if (s == "zero")
            {
                Zero(Integer(operand, DType.Int32), operand);
                return false;
            }
            byte[] text = Lexer.Unquote(operand, 0);
            Value(DType.UInt32, (uint)text.Length);
            data.AddRange(text);
            data.Add(0);
        }
        else if (IsType(s, out DType type))
        {
            int values = i;
            while (i < t.Count && (char.IsAsciiDigit(t[i].Text[0]) || t[i].Text[0] == '-' || (type.IsFloat() && t[i].Text is "nan" or "inf")))
                Value(type, Literal(t[i++], type));
            if (i == values)
                throw new AsmException("ASM003", item.Column, $"{s} needs a value");
        }
        else
            throw new AsmException("ASM004", item.Column, $"unexpected {s}");
        return false;
    }

    private void Zero(ulong count, Token token)
    {
        if (count > int.MaxValue / 2 || data.Count > int.MaxValue / 2 - (int)count)
            throw new AsmException("ASM006", token.Column, "the data section is too large");
        data.AddRange(new byte[count]);
    }

    private void Value(DType type, ulong value)
    {
        for (int i = 0; i < type.Size(); i++)
            data.Add((byte)(value >> (8 * i)));
    }

    private static byte[] HexBytes(Token item)
    {
        bool quoted = item.Text.Length >= 3 && item.Text[^1] == '"';
        string digits = quoted ? string.Concat(item.Text[2..^1].Where(c => !char.IsWhiteSpace(c))) : "?";
        if (digits.Length % 2 != 0 || !digits.All(char.IsAsciiHexDigit))
            throw new AsmException("ASM004", item.Column, "expected pairs of hexadecimal digits");
        return Convert.FromHexString(digits);
    }

    private void Include(Token item)
    {
        string name = Lexer.UnquoteText(item, 1);
        string full = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".", name);
        try
        {
            data.AddRange(File.ReadAllBytes(full));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            throw new AsmException("ASM010", item.Column, $"cannot read {name}: {e.Message}");
        }
    }

    /// <summary>@name, @name+offset or @+offset (into this file's data section).</summary>
    private void Pointer(Token item)
    {
        string s = item.Text[1..];
        int plus = -1;
        char quote = '\0';
        for (int k = 0; k < s.Length && plus < 0; k++)
        {
            if (quote != '\0')
            {
                if (s[k] == '\\')
                    k++;
                else if (s[k] == quote)
                    quote = '\0';
            }
            else if (s[k] is '\'' or '"')
                quote = s[k];
            else if (s[k] == '+')
                plus = k;
        }
        uint addend = plus < 0 ? 0 : (uint)Integer(new Token(s[(plus + 1)..], item.Column + plus + 2), DType.UInt32);
        if (plus == 0)
            anonymous.Add((data.Count, addend));
        else
        {
            Name n = Lexer.Name(new Token(plus < 0 ? s : s[..plus], item.Column + 1));
            referenced.Add(n);
            pointers.Add(new Patch(line, item.Column + 1, data.Count, n, addend));
        }
        Zero(8, item);
    }

    private void CodeStatement(List<Token> t)
    {
        string s = t[0].Text;
        if (s.StartsWith('.') && s.EndsWith(':'))
        {
            Count(t, 0);
            Token token = new(s[..^1], t[0].Column);
            Define(token, Lexer.Name(token), (ulong)codeSize);
            return;
        }
        if (s is "call" or "sym")
        {
            Count(t, s == "call" ? 3 : 2);
            referenced.Add(Lexer.Name(t[^1]));
        }
        int size = s.StartsWith("set.") ? 16 : 8;
        if (s == "bytes")
        {
            Count(t, 1);
            size = t[1].Text.StartsWith("x\"") ? HexBytes(t[1]).Length : 1;
            if (size % 8 != 0)
                throw new AsmException("ASM004", t[1].Column, "expected bytes in a multiple of 8");
        }
        instructions.Add(new Pending(line, codeSize, t));
        codeSize += size;
    }

    /* ---- Literals --------------------------------------------------------------------- */

    private static ulong Integer(Token token, DType type)
    {
        string s = token.Text;
        bool negative = s.StartsWith('-');
        string digits = negative ? s[1..] : s;
        bool hex = digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
        BigInteger v;
        bool ok = hex
            ? BigInteger.TryParse("0" + digits[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out v) && digits.Length > 2
            : BigInteger.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out v);
        if (!ok)
            throw new AsmException("ASM004", token.Column, $"expected an integer, found {s}");
        if (negative)
            v = -v;
        int bits = type.Size() * 8;
        BigInteger min = type.IsSigned() ? -(BigInteger.One << (bits - 1)) : 0;
        /* A hexadecimal literal may use all bits of a signed type. */
        BigInteger max = (BigInteger.One << (type.IsSigned() && (!hex || negative) ? bits - 1 : bits)) - 1;
        if (v < min || v > max)
            throw new AsmException("ASM006", token.Column, $"{s} does not fit into {Isa.Name(type)}");
        return (ulong)(v & ulong.MaxValue);
    }

    private static ulong Literal(Token token, DType type)
    {
        if (!type.IsFloat())
            return Integer(token, type);
        string s = token.Text;
        double special = s switch { "nan" => double.NaN, "inf" => double.PositiveInfinity, "-inf" => double.NegativeInfinity, _ => 0 };
        if (special != 0)
            return type == DType.Double ? BitConverter.DoubleToUInt64Bits(special) : BitConverter.SingleToUInt32Bits((float)special);
        const NumberStyles style = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent;
        if (type == DType.Double && char.IsAsciiDigit(s[^1]) && double.TryParse(s, style, CultureInfo.InvariantCulture, out double d))
            return BitConverter.DoubleToUInt64Bits(d);
        if (type == DType.Single && char.IsAsciiDigit(s[^1]) && float.TryParse(s, style, CultureInfo.InvariantCulture, out float f))
            return BitConverter.SingleToUInt32Bits(f);
        throw new AsmException("ASM004", token.Column, $"expected a number, found {s}");
    }

    /* ---- Pass 2 ---------------------------------------------------------------------------- */

    private void CreateSymbols()
    {
        foreach (var (name, e) in names)
            if (!e.Defined && !e.External)
                errors.Add(new Diagnostic(path, e.Line, e.Column, "ASM008", $"{name} is not defined"));
        var needed = referenced.Where(names.ContainsKey).Select(n => names[n]).ToHashSet();
        if (!hasEntry && names.TryGetValue(new Name(true, "main"), out Entry? main) && main.Defined)
        {
            main.Symbol.Flags |= SymbolFlags.Entry;
            needed.Add(main);
        }
        foreach (Entry e in definitions.Where(e => e.Symbol.Type == SymbolType.Global))
            AddToTable(e);
        foreach (Entry e in definitions.Where(needed.Contains))
            AddToTable(e);
        foreach (Entry e in definitions)
        {
            if (e.Index >= 0 && e.Symbol.Type == SymbolType.Function && e.Symbol.Offset >= (ulong)codeSize)
                errors.Add(new Diagnostic(path, e.Line, e.Column, "ASM009", "a function needs at least one instruction"));
            if ((e.Symbol.Flags & SymbolFlags.ReadOnly) != 0 && e.Symbol.Size == 0)
                errors.Add(new Diagnostic(path, e.Line, e.Column, "ASM009", "a readonly global cannot be empty"));
        }
    }

    private Entry Find(Name name, int column) =>
        names.TryGetValue(name, out Entry? e) ? e : throw new AsmException("ASM008", column, $"{name} is not defined");

    private ulong Length(Name name, int column)
    {
        Entry e = Find(name, column);
        if (e.Symbol.Type != SymbolType.Global || e.External)
            throw new AsmException("ASM009", column, $"the length of {name} is not known in this file");
        return e.TextLength;
    }

    private void Encode()
    {
        foreach (Patch p in lengths)
        {
            line = p.Line;
            Try(() => StoreAt(p.At, Length(p.Name, p.Column)));
        }
        foreach (Patch p in pointers)
        {
            line = p.Line;
            Try(() =>
            {
                Entry e = Find(p.Name, p.Column);
                if (e.Symbol.Type is not (SymbolType.Function or SymbolType.Global))
                    throw new AsmException("ASM009", p.Column, $"{p.Name} has no address");
                file.Relocations.Add(new SefRelocation((uint)p.At, (uint)e.Index, p.Addend));
            });
        }
        foreach (var (at, offset) in anonymous)
        {
            StoreAt(at, offset);
            file.Relocations.Add(new SefRelocation((uint)at, SefFile.NoIndex, 0));
        }
        file.Relocations.Sort((a, b) => a.DataOffset.CompareTo(b.DataOffset));
        var code = new List<byte>();
        foreach (Pending p in instructions)
        {
            line = p.Line;
            Try(() =>
            {
                if (p.Tokens[0].Text == "bytes")
                    code.AddRange(HexBytes(p.Tokens[1]));
                else
                    Encode(p.Tokens, p.At).AppendTo(code);
            });
        }
        file.Code = [.. code];
    }

    private void StoreAt(int at, ulong value)
    {
        Span<byte> b = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(b, value);
        for (int i = 0; i < 8; i++)
            data[at + i] = b[i];
    }

    private static byte Register(Token t) =>
        t.Text.Length is > 1 and <= 4 && t.Text[0] == '$' && t.Text[1..].All(char.IsAsciiDigit)
        && int.Parse(t.Text[1..], CultureInfo.InvariantCulture) is var n and <= 255
            ? (byte)n
            : throw new AsmException("ASM004", t.Column, $"expected a register $0 to $255, found {t.Text}");

    private static DType Type(Token t) =>
        IsType(t.Text, out DType type) ? type : throw new AsmException("ASM005", t.Column, $"unknown data type {t.Text}");

    private static T Operation<T>(Token t) where T : struct, Enum =>
        Isa.TryParse(t.Text, out T op) ? op : throw new AsmException("ASM005", t.Column, $"unknown operation {t.Text}");

    private static byte Arguments(Token t) =>
        Integer(t, DType.UInt8) is var n and <= 16 ? (byte)n
            : throw new AsmException("ASM006", t.Column, "at most 16 direct arguments are possible");

    private int Target(Token t, int at)
    {
        Entry e = Find(Lexer.Name(t), t.Column);
        if (e.Symbol.Type != SymbolType.Function || e.External)
            throw new AsmException("ASM009", t.Column, $"{t.Text} is not a label of this file");
        return (int)e.Symbol.Offset - at;
    }

    private uint Symbol(Token t, SymbolType other)
    {
        Entry e = Find(Lexer.Name(t), t.Column);
        if (e.Symbol.Type != SymbolType.Function && e.Symbol.Type != other)
            throw new AsmException("ASM009", t.Column, $"{t.Text} cannot be used here");
        return (uint)e.Index;
    }

    private Instruction EncodeSet(List<Token> t)
    {
        DType type = Type(new Token(t[0].Text[4..], t[0].Column + 4));
        Count(t, 2);
        byte register = Register(t[1]);
        if (t[2].Text[0] != '%')
            return Instruction.Set(register, Isa.Canonical(type, Literal(t[2], type)));
        ulong length = Length(Lexer.Name(new Token(t[2].Text[1..], t[2].Column + 1)), t[2].Column + 1);
        if (type.IsFloat() || Isa.Canonical(type, length) != length)
            throw new AsmException("ASM006", t[2].Column, $"the length does not fit into {Isa.Name(type)}");
        return Instruction.Set(register, length);
    }

    private Instruction Encode(List<Token> t, int at)
    {
        string mnemonic = t[0].Text;
        Instruction Checked(Instruction i) => i.Problem() is { } p ? throw new AsmException("ASM012", t[0].Column, p) : i;
        short Offset() => t.Count > 4 ? (short)Integer(t[4], DType.Int16) : (short)0;
        if (mnemonic.StartsWith("set."))
            return EncodeSet(t);
        switch (mnemonic)
        {
            case "nop":
                Count(t, 0);
                return Instruction.Nop();
            case "halt":
                Count(t, 0);
                return Instruction.Halt();
            case "math2":
                Count(t, 5);
                return Checked(Instruction.Math2(Operation<Math2Op>(t[1]), Type(t[2]), Register(t[3]), Register(t[4]), Register(t[5])));
            case "math1":
                Count(t, 4);
                return Checked(Instruction.Math1(Operation<Math1Op>(t[1]), Type(t[2]), Register(t[3]), Register(t[4])));
            case "cvt":
                Count(t, 3, 4);
                return Instruction.Cvt(Type(t[1]), Type(t[2]), Register(t[3]), Register(t[^1]));
            case "cmp":
                Count(t, 5);
                return Instruction.Cmp(Operation<CmpOp>(t[1]), Type(t[2]), Register(t[3]), Register(t[4]), Register(t[5]));
            case "mov":
                Count(t, 2);
                return Instruction.Mov(Register(t[1]), Register(t[2]));
            case "sym":
                return Instruction.LoadSym(Register(t[1]), Symbol(t[2], SymbolType.Global));
            case "load":
                Count(t, 3, 4);
                return Instruction.Load(Type(t[1]), Register(t[2]), Register(t[3]), Offset());
            case "store":
                Count(t, 3, 4);
                return Instruction.Store(Type(t[1]), Register(t[2]), Register(t[3]), Offset());
            case "alloc":
                Count(t, 2);
                return Instruction.Alloc(Register(t[1]), Register(t[2]));
            case "free":
                Count(t, 1);
                return Instruction.Free(Register(t[1]));
            case "memcpy":
                Count(t, 3);
                return Instruction.MemCpy(Register(t[1]), Register(t[2]), Register(t[3]));
            case "realloc":
                Count(t, 3);
                return Instruction.Realloc(Register(t[1]), Register(t[2]), Register(t[3]));
            case "jmp":
                Count(t, 1);
                return Instruction.Jmp(Target(t[1], at));
            case "jnz" or "jz":
                Count(t, 2);
                return Instruction.JmpIf(Register(t[1]), mnemonic == "jz", Target(t[2], at));
            case "call":
                return Instruction.CallSym(Arguments(t[1]), Register(t[2]), Symbol(t[3], SymbolType.Native));
            case "callptr":
                Count(t, 3);
                return Instruction.CallPtr(Arguments(t[1]), Register(t[2]), Register(t[3]));
            case "ret":
                Count(t, 1);
                return Instruction.Ret(Register(t[1]));
            case "syscall":
                Count(t, 4);
                return Checked(Instruction.Syscall(Arguments(t[1]), Register(t[2]), (ushort)Integer(t[3], DType.UInt16), (ushort)Integer(t[4], DType.UInt16)));
            case "syscallt":
                Count(t, 3);
                return Instruction.SyscallT(Register(t[1]), (ushort)Integer(t[2], DType.UInt16), (ushort)Integer(t[3], DType.UInt16));
            case "syscallr":
                Count(t, 4);
                return Instruction.SyscallR(Arguments(t[1]), Register(t[2]), Register(t[3]), Register(t[4]));
            case "syscallrt":
                Count(t, 3);
                return Instruction.SyscallRT(Register(t[1]), Register(t[2]), Register(t[3]));
            case "exc" when t.Count > 1 && Operation<ExcOp>(t[1]) == ExcOp.Throw:
                Count(t, 2);
                return Instruction.Throw(Register(t[2]));
            case "exc" when t.Count == 3 && t[2].Text == "none":
                return Instruction.NoHandler();
            case "exc":
                Count(t, 3);
                int distance = Target(t[3], at);
                return distance != 0 ? Instruction.Handler(Register(t[2]), distance)
                    : throw new AsmException("ASM012", t[3].Column, "a handler cannot start at the instruction that sets it");
            default:
                throw new AsmException("ASM002", t[0].Column, $"unknown instruction {mnemonic}");
        }
    }
}
