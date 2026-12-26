using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Sevm.Cil;

/// <summary>
/// Closed copies of generic types and methods, one for each set of arguments. A copy is an ordinary definition without
/// type parameters, with the full name that Cecil gives the instance, such as `List`1&lt;System.Int32&gt;`. The rest of the
/// translator sees only copies. Types get their members at once, and methods their code when something calls them.
/// </summary>
public static class Generics
{
    /// <summary>`class A&lt;T&gt; { A&lt;A&lt;T&gt;&gt; next; }` and methods like it have no end.</summary>
    private const int MaxDepth = 12;

    /* What the parameters stand for. Null: they stay. */
    private readonly record struct Context(IReadOnlyList<TypeReference>? Types, IReadOnlyList<TypeReference>? Methods);

    private sealed class TypeCopy
    {
        public required TypeDefinition Open { get; init; }
        public required GenericInstanceType Instance { get; init; }
        public Dictionary<MethodDefinition, MethodDefinition> Methods { get; } = [];
        public Dictionary<FieldDefinition, FieldDefinition> Fields { get; } = [];
    }

    private sealed class MethodCopy
    {
        public required MethodDefinition Open { get; init; }
        public required Context Context { get; init; }
        public bool HasBody { get; set; }
    }

    private static readonly Dictionary<TypeDefinition, Dictionary<string, TypeDefinition>> instances = [];
    private static readonly Dictionary<TypeDefinition, TypeCopy> types = [];
    private static readonly Dictionary<MethodDefinition, Dictionary<string, MethodDefinition>> methodInstances = [];
    private static readonly Dictionary<MethodDefinition, MethodCopy> methods = [];

    /* ---- Substitution -------------------------------------------------------- */

    private static bool IsOpen(TypeReference t) => t switch
    {
        GenericParameter => true,
        GenericInstanceType g => g.GenericArguments.Any(IsOpen),
        FunctionPointerType f => IsOpen(f.ReturnType) || f.Parameters.Any(p => IsOpen(p.ParameterType)),
        TypeSpecification s => IsOpen(s.ElementType),
        _ => false
    };

    private static TypeReference Substitute(TypeReference t, Context c)
    {
        if (!IsOpen(t))
            return t;
        switch (t)
        {
            case GenericParameter p:
                IReadOnlyList<TypeReference>? list = p.Type == GenericParameterType.Type ? c.Types : c.Methods;
                return list == null ? p : list[p.Position];
            case GenericInstanceType g:
                var result = new GenericInstanceType(g.ElementType);
                foreach (TypeReference a in g.GenericArguments)
                    result.GenericArguments.Add(Substitute(a, c).Strip());
                return result;
            case ArrayType a:
                return a.IsVector ? new ArrayType(Substitute(a.ElementType, c)) : new ArrayType(Substitute(a.ElementType, c), a.Rank);
            case ByReferenceType r:
                return new ByReferenceType(Substitute(r.ElementType, c));
            case PointerType r:
                return new PointerType(Substitute(r.ElementType, c));
            case PinnedType r:
                return new PinnedType(Substitute(r.ElementType, c));
            case RequiredModifierType r:
                return new RequiredModifierType(r.ModifierType, Substitute(r.ElementType, c));
            case OptionalModifierType r:
                return new OptionalModifierType(r.ModifierType, Substitute(r.ElementType, c));
            case FunctionPointerType f:
                var pointer = new FunctionPointerType { ReturnType = Substitute(f.ReturnType, c), CallingConvention = f.CallingConvention, HasThis = f.HasThis };
                foreach (ParameterDefinition p in f.Parameters)
                    pointer.Parameters.Add(new ParameterDefinition(Substitute(p.ParameterType, c)));
                return pointer;
            default:
                throw new CilException(Codes.Generics, $"the generic type {t.FullName} is not supported");
        }
    }

    private static int Depth(TypeReference t) => t switch
    {
        GenericInstanceType g => 1 + g.GenericArguments.Max(Depth),
        TypeSpecification s => Depth(s.ElementType),
        _ => 0
    };

    private static string Key(IEnumerable<TypeReference> arguments, string name)
    {
        foreach (TypeReference a in arguments)
        {
            if (IsOpen(a))
                throw new CilException(Codes.Generics, $"{name} is used without arguments for its type parameters");
            if (Depth(a) > MaxDepth)
                throw new CilException(Codes.Generics, $"{name} needs a new copy for every level, without an end");
        }
        return string.Join(',', arguments.Select(a => a.FullName));
    }

    /* ---- Types ----------------------------------------------------------------- */

    /// <summary>The copy for an instance such as `List&lt;int&gt;`.</summary>
    public static TypeDefinition Type(GenericInstanceType g)
    {
        TypeDefinition open = Types.Definition(g.ElementType);
        if (!instances.TryGetValue(open, out var known))
            instances[open] = known = [];
        string key = Key(g.GenericArguments, open.FullName);
        if (known.TryGetValue(key, out TypeDefinition? found))
            return found;

        var d = new TypeDefinition(open.Namespace, $"{open.Name}<{key}>", open.Attributes);
        if (open.HasLayoutInfo)
            (d.PackingSize, d.ClassSize) = (open.PackingSize, open.ClassSize);
        known[key] = d;
        var copy = types[d] = new TypeCopy { Open = open, Instance = g };
        if (open.DeclaringType != null)
            open.DeclaringType.NestedTypes.Add(d);
        else
            open.Module.Types.Add(d);
        var c = new Context([.. g.GenericArguments.Select(a => a.Strip())], null);
        if (open.BaseType != null)
            d.BaseType = Substitute(open.BaseType, c);
        foreach (InterfaceImplementation i in open.Interfaces)
            d.Interfaces.Add(new InterfaceImplementation(Substitute(i.InterfaceType, c)));
        foreach (CustomAttribute a in open.CustomAttributes)
            d.CustomAttributes.Add(a);
        foreach (FieldDefinition f in open.Fields)
        {
            var field = new FieldDefinition(f.Name, f.Attributes, Substitute(f.FieldType, c));
            if (f.HasConstant)
                field.Constant = f.Constant;
            foreach (CustomAttribute a in f.CustomAttributes)
                field.CustomAttributes.Add(a);
            copy.Fields[f] = field;
            d.Fields.Add(field);
        }
        foreach (MethodDefinition m in open.Methods)
        {
            MethodDefinition method = copy.Methods[m] = Method(m, m.Name, c);
            foreach (GenericParameter p in m.GenericParameters)
                method.GenericParameters.Add(new GenericParameter(p.Name, method));
            foreach (MethodReference o in m.Overrides)
                method.Overrides.Add(Reference(o, c));
            d.Methods.Add(method);
        }
        return d;
    }

    /// <summary>The generic type and the arguments of a copy, or null.</summary>
    public static GenericInstanceType? Instance(TypeDefinition d) => types.TryGetValue(d, out var copy) ? copy.Instance : null;

    public static bool Is(TypeReference t, string open) => t.Strip() switch
    {
        GenericInstanceType g => g.ElementType.FullName == open,
        TypeDefinition d => Instance(d) is { } g && g.ElementType.FullName == open,
        _ => false
    };

    /// <summary>The name as .NET shows it.</summary>
    public static string Name(TypeReference t) => t.Strip() switch
    {
        GenericInstanceType g => $"{Name(g.ElementType)}[{string.Join(',', g.GenericArguments.Select(Name))}]",
        ArrayType a => Name(a.ElementType) + "[]",
        TypeDefinition d when Instance(d) is { } g => Name(g),
        var other => other.FullName.Replace('/', '+')
    };

    /* ---- Members ---------------------------------------------------------------- */

    private static MethodDefinition Method(MethodDefinition open, string name, Context c)
    {
        var m = new MethodDefinition(name, open.Attributes, Substitute(open.ReturnType, c))
        {
            ImplAttributes = open.ImplAttributes, HasThis = open.HasThis, ExplicitThis = open.ExplicitThis, SemanticsAttributes = open.SemanticsAttributes
        };
        foreach (ParameterDefinition p in open.Parameters)
            m.Parameters.Add(new ParameterDefinition(p.Name, p.Attributes, Substitute(p.ParameterType, c)));
        foreach (CustomAttribute a in open.CustomAttributes)
            m.CustomAttributes.Add(a);
        methods[m] = new MethodCopy { Open = open, Context = c };
        return m;
    }

    /* The reference that a copy uses. Its parameters keep their form, as in the instructions of .NET. */
    private static MethodReference Reference(MethodReference r, Context c)
    {
        if (r is GenericInstanceMethod g)
        {
            var result = new GenericInstanceMethod(Reference(g.ElementMethod, c));
            foreach (TypeReference a in g.GenericArguments)
                result.GenericArguments.Add(Substitute(a, c).Strip());
            return result;
        }
        if (!IsOpen(r.DeclaringType))
            return r;
        var method = new MethodReference(r.Name, r.ReturnType, Substitute(r.DeclaringType, c))
        {
            HasThis = r.HasThis, ExplicitThis = r.ExplicitThis, CallingConvention = r.CallingConvention
        };
        foreach (ParameterDefinition p in r.Parameters)
            method.Parameters.Add(new ParameterDefinition(p.ParameterType));
        foreach (GenericParameter p in r.GenericParameters)
            method.GenericParameters.Add(new GenericParameter(p.Name, method));
        return method;
    }

    /// <summary>The method with a body that a reference stands for, or null.</summary>
    public static MethodDefinition? Method(MethodReference r)
    {
        if (r is GenericInstanceMethod g)
            return Method(g.ElementMethod) is { } m ? Instantiate(m, [.. g.GenericArguments]) : null;
        if (r is MethodDefinition known)
            return known;
        TypeDefinition d = Types.Definition(r.DeclaringType);
        return r.Resolve() is { } open ? InBases(d, open.DeclaringType, open, copy => copy.Methods[open]) : null;
    }

    public static FieldDefinition? Field(FieldReference r)
    {
        if (r is FieldDefinition known)
            return known;
        TypeDefinition d = Types.Definition(r.DeclaringType);
        return r.Resolve() is { } open ? InBases(d, open.DeclaringType, open, copy => copy.Fields[open]) : null;
    }

    /* A reference may name a type that is derived from the one with the member. */
    private static T InBases<T>(TypeDefinition d, TypeDefinition open, T member, Func<TypeCopy, T> find)
    {
        for (TypeDefinition? t = d; t != null; t = t.BaseType == null ? null : Types.Definition(t.BaseType))
            if (types.TryGetValue(t, out TypeCopy? copy) && copy.Open == open)
                return find(copy);
        return member;
    }

    private static MethodDefinition Instantiate(MethodDefinition m, IReadOnlyList<TypeReference> arguments)
    {
        if (!methodInstances.TryGetValue(m, out var known))
            methodInstances[m] = known = [];
        string key = Key(arguments, Names.Method(m));
        if (known.TryGetValue(key, out MethodDefinition? found))
            return found;
        MethodCopy? copy = methods.GetValueOrDefault(m);
        MethodDefinition open = copy?.Open ?? m;
        var c = new Context(copy?.Context.Types, [.. arguments.Select(a => a.Strip())]);
        MethodDefinition result = Method(open, $"{m.Name}<{key}>", c);
        result.DeclaringType = m.DeclaringType;
        return known[key] = result;
    }

    /// <summary>Whether this is a copy of a method that has type parameters itself.</summary>
    public static bool IsMethodInstance(MethodDefinition m) => methods.TryGetValue(m, out var copy) && copy.Context.Methods != null;

    /// <summary>The arguments of a copy of a generic method, or null.</summary>
    public static IReadOnlyList<TypeReference>? Arguments(MethodDefinition m) => methods.GetValueOrDefault(m)?.Context.Methods;

    /// <summary>The method in the source, for a copy.</summary>
    public static MethodDefinition Source(MethodDefinition m) => methods.TryGetValue(m, out var copy) ? copy.Open : m;

    /* ---- Code --------------------------------------------------------------------- */

    /// <summary>Gives a copy its instructions. Does nothing for other methods.</summary>
    public static void Prepare(MethodDefinition m)
    {
        if (!methods.TryGetValue(m, out MethodCopy? copy) || copy.HasBody || !copy.Open.HasCode())
            return;
        copy.HasBody = true;
        MethodDefinition open = copy.Open;
        Context c = copy.Context;
        MethodBody from = open.Body, to = new(m) { InitLocals = from.InitLocals, MaxStackSize = from.MaxStackSize };
        m.Body = to;
        foreach (VariableDefinition v in from.Variables)
            to.Variables.Add(new VariableDefinition(Substitute(v.VariableType, c)));
        Dictionary<Instruction, Instruction> copies = [];
        foreach (Instruction i in from.Instructions)
        {
            Instruction n = Instruction.Create(OpCodes.Nop);
            n.OpCode = i.OpCode;
            n.Offset = i.Offset;
            copies[i] = n;
            to.Instructions.Add(n);
        }
        foreach (var (i, n) in copies)
            n.Operand = i.Operand switch
            {
                Instruction target => copies[target],
                Instruction[] targets => targets.Select(t => copies[t]).ToArray(),
                VariableDefinition v => to.Variables[v.Index],
                ParameterDefinition p => p == from.ThisParameter ? to.ThisParameter : m.Parameters[p.Index],
                TypeReference t => Substitute(t, c),
                MethodReference r => Reference(r, c),
                FieldReference f => IsOpen(f.DeclaringType) ? new FieldReference(f.Name, f.FieldType, Substitute(f.DeclaringType, c)) : f,
                CallSite s => Copy(s, c),
                var other => other
            };
        Instruction? At(Instruction? i) => i == null ? null : copies[i];
        foreach (ExceptionHandler h in from.ExceptionHandlers)
            to.ExceptionHandlers.Add(new ExceptionHandler(h.HandlerType)
            {
                TryStart = At(h.TryStart), TryEnd = At(h.TryEnd), HandlerStart = At(h.HandlerStart), HandlerEnd = At(h.HandlerEnd),
                FilterStart = At(h.FilterStart), CatchType = h.CatchType == null ? null : Substitute(h.CatchType, c)
            });
    }

    private static CallSite Copy(CallSite s, Context c)
    {
        var result = new CallSite(Substitute(s.ReturnType, c)) { CallingConvention = s.CallingConvention, HasThis = s.HasThis, ExplicitThis = s.ExplicitThis };
        foreach (ParameterDefinition p in s.Parameters)
            result.Parameters.Add(new ParameterDefinition(Substitute(p.ParameterType, c)));
        return result;
    }

    /* ---- Variance -------------------------------------------------------------------- */

    /// <summary>Whether an object of an interface can stand for another one with other arguments, as with `in` and `out`.</summary>
    public static bool IsVariant(TypeDefinition from, TypeDefinition to)
    {
        if (Instance(from) is not { } a || Instance(to) is not { } b || types[from].Open != types[to].Open)
            return false;
        var parameters = types[from].Open.GenericParameters;
        for (int i = 0; i < parameters.Count; i++)
        {
            TypeReference x = a.GenericArguments[i].Strip(), y = b.GenericArguments[i].Strip();
            if (x.FullName == y.FullName)
                continue;
            if (!(parameters[i].IsCovariant ? Types.IsAssignable(x, y) : parameters[i].IsContravariant && Types.IsAssignable(y, x)))
                return false;
        }
        return true;
    }

    /// <summary>Whether two types are copies of the same generic type.</summary>
    public static bool IsSameSource(TypeDefinition a, TypeDefinition b) => types.TryGetValue(a, out var x) && types.TryGetValue(b, out var y) && x.Open == y.Open;

    /// <summary>The method at the same place in another copy of the same interface.</summary>
    public static MethodDefinition Same(MethodDefinition m, TypeDefinition other) => other.Methods[m.DeclaringType.Methods.IndexOf(m)];
}
