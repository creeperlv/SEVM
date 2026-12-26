using Mono.Cecil;
using Mono.Cecil.Cil;
using Sevm.Format;
using Instruction = Mono.Cecil.Cil.Instruction;

namespace Sevm.Cil;

/// <summary>
/// Methods that .NET implements with reflection, as CIL: ToString of enums, and Equals and GetHashCode of structs
/// that do not override them. They are translated only if something calls them.
/// </summary>
public sealed class Synthesizer(ModuleCompiler module)
{
    private static readonly HashSet<MethodDefinition> made = [];
    private readonly HashSet<TypeDefinition> done = [];

    public static bool IsMade(MethodDefinition m) => made.Contains(m);

    /* ---- Generic methods that depend on what their argument is ------------------- */

    /// <summary>Whether this method gets its code here instead of from its source.</summary>
    public bool Fill(MethodDefinition m)
    {
        if (made.Contains(m))
            return true;
        if (m.DeclaringType.FullName is not ("System.SevmRuntime" or "System.Activator") || Generics.Arguments(m) is not [var t])
            return false;
        t = t.Strip();
        Action<ILProcessor>? write = Generics.Source(m).Name switch
        {
            "AreEqual" => Equal(t),
            "Compare" => Compare(t),
            "CreateInstance" when !Types.IsValue(t) => New(t),
            _ => null
        };
        if (write == null)
            return false;
        made.Add(m);
        m.Body = new MethodBody(m);
        write(m.Body.GetILProcessor());
        return true;
    }

    /* The method for an interface such as IEquatable<T>, if T has it for itself. */
    private MethodDefinition? Own(TypeReference t, string name)
    {
        if (t is TypeSpecification and not GenericInstanceType)
            return null;
        TypeDefinition d = Types.Definition(t);
        var wanted = new GenericInstanceType(module.Core(name)) { GenericArguments = { t } };
        TypeDefinition i = Types.Definition(wanted);
        return Types.Interfaces(d).Contains(i) ? i.Methods[0] : null;
    }

    private Action<ILProcessor>? Equal(TypeReference t)
    {
        if (IsInteger(t) || IsPointer(t))
            return il =>
            {
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Ceq);
                il.Emit(OpCodes.Ret);
            };
        MethodDefinition? own = Own(t, "System.IEquatable`1");
        if (!Types.IsValue(t))
            return own == null ? null : il => References(il, own, il.Create(OpCodes.Ldc_I4_0), il.Create(OpCodes.Ldc_I4_0));
        return il =>
        {
            il.Emit(OpCodes.Ldarga, il.Body.Method.Parameters[0]);
            il.Emit(OpCodes.Ldarg_1);
            if (own == null)
                il.Emit(OpCodes.Box, t);
            il.Emit(OpCodes.Constrained, t);
            il.Emit(OpCodes.Callvirt, own ?? module.Core("System.Object").Methods.First(m => m is { Name: "Equals", IsStatic: false }));
            il.Emit(OpCodes.Ret);
        };
    }

    private Action<ILProcessor>? Compare(TypeReference t)
    {
        MethodDefinition? own = Own(t, "System.IComparable`1");
        if (own == null)
            return null;
        if (!Types.IsValue(t))
            return il => References(il, own, il.Create(OpCodes.Ldc_I4_1), il.Create(OpCodes.Ldc_I4_M1));
        return il =>
        {
            il.Emit(OpCodes.Ldarga, il.Body.Method.Parameters[0]);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Constrained, t);
            il.Emit(OpCodes.Callvirt, own);
            il.Emit(OpCodes.Ret);
        };
    }

    /* Null equals null and comes before everything else. */
    private static void References(ILProcessor il, MethodDefinition own, Instruction otherIsNull, Instruction thisIsNull)
    {
        Instruction first = il.Create(OpCodes.Ldarg_1), call = il.Create(OpCodes.Ldarg_0), equal = own.Name == "Equals" ? il.Create(OpCodes.Ldc_I4_1) : il.Create(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Brtrue, first);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Brfalse, equal);
        il.Append(thisIsNull);
        il.Emit(OpCodes.Ret);
        il.Append(equal);
        il.Emit(OpCodes.Ret);
        il.Append(first);
        il.Emit(OpCodes.Brtrue, call);
        il.Append(otherIsNull);
        il.Emit(OpCodes.Ret);
        il.Append(call);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Callvirt, own);
        il.Emit(OpCodes.Ret);
    }

    private static Action<ILProcessor> New(TypeReference t)
    {
        MethodDefinition constructor = Types.Definition(t).Methods.FirstOrDefault(m => m is { IsConstructor: true, IsStatic: false, Parameters.Count: 0 })
            ?? throw new CilException(Codes.Unresolved, $"{t.FullName} has no constructor without parameters");
        return il =>
        {
            il.Emit(OpCodes.Newobj, constructor);
            il.Emit(OpCodes.Ret);
        };
    }

    /* ---- Interfaces with other arguments ---------------------------------------------- */

    private readonly Dictionary<(TypeDefinition, MethodDefinition), MethodDefinition> bridges = [];

    /// <summary>The method of `d` for `wanted`, when `d` has the interface with other arguments, and so `actual`, as `in` and `out` allow.
    /// Strings and arrays go into boxes on the way.</summary>
    public MethodDefinition Bridge(TypeDefinition d, MethodDefinition actual, MethodDefinition wanted)
    {
        MethodDefinition target = Types.InterfaceMethod(d, actual);
        if (!Changes(actual, wanted))
            return target;
        if (bridges.TryGetValue((d, wanted), out MethodDefinition? known))
            return known;
        var m = new MethodDefinition($"{wanted.DeclaringType.FullName}.{wanted.Name}", MethodAttributes.Private | MethodAttributes.HideBySig, wanted.ReturnType) { HasThis = true };
        foreach (ParameterDefinition p in wanted.Parameters)
            m.Parameters.Add(new ParameterDefinition(p.ParameterType));
        made.Add(m);
        d.Methods.Add(m);
        ILProcessor il = m.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0);
        foreach (ParameterDefinition p in m.Parameters)
            il.Emit(OpCodes.Ldarg, p);
        il.Emit(OpCodes.Call, target);
        il.Emit(OpCodes.Ret);
        return bridges[(d, wanted)] = m;
    }

    /// <summary>Whether something that calls `wanted` can call `actual` only through another method.</summary>
    private static bool Changes(MethodDefinition actual, MethodDefinition wanted, int skip = 0) => Types.Changes(actual.ReturnType, wanted.ReturnType)
        || wanted.Parameters.Where((p, i) => Types.Changes(p.ParameterType, actual.Parameters[i + skip].ParameterType)).Any();

    /* ---- Delegates ------------------------------------------------------------------------ */

    private readonly Dictionary<string, MethodDefinition> delegateFunctions = [];

    /// <summary>The function for a new delegate: `m` itself if it takes the target and the arguments in the right form, or one that calls it.</summary>
    public MethodDefinition DelegateFunction(TypeDefinition d, MethodDefinition m, bool isVirtual)
    {
        MethodDefinition invoke = Types.Invoke(d);
        TypeDefinition owner = m.DeclaringType;
        isVirtual &= Types.HasSlot(m) && !(m.IsFinal || (owner.IsSealed && !owner.IsInterface));
        if (isVirtual && !Generics.IsMethodInstance(m))
            m = Types.Root(m);
        /* An extension method, whose first argument is the target */
        int skip = m.IsStatic && m.Parameters.Count == invoke.Parameters.Count + 1 ? 1 : 0;
        bool plain = m.HasCode() && !Changes(m, invoke, skip);
        if (plain && !m.IsStatic && !isVirtual && !owner.IsValueType && !Types.IsBare(owner) && !m.CustomAttributes.Any(a => a.AttributeType.Namespace == "sevmciltcore"))
            return m;
        if (plain && skip == 1 && Types.Primitive(m.ReturnType) != null && !Types.IsBare(m.Parameters[0].ParameterType.Strip()))
            return m;

        var f = new MethodDefinition($"$delegate_{Names.Method(m)}{(isVirtual ? "$virtual" : "")}", MethodAttributes.Private | MethodAttributes.HideBySig, invoke.ReturnType)
        {
            HasThis = true, DeclaringType = module.Core("System.Object")
        };
        foreach (ParameterDefinition p in invoke.Parameters)
            f.Parameters.Add(new ParameterDefinition(p.ParameterType));
        if (delegateFunctions.TryGetValue(f.FullName, out MethodDefinition? known))
            return known;
        made.Add(f);
        ILProcessor il = f.Body.GetILProcessor();
        if (!m.IsStatic || skip == 1)
        {
            TypeReference type = m.IsStatic ? m.Parameters[0].ParameterType.Strip() : owner;
            il.Emit(OpCodes.Ldarg_0);
            if (Types.IsBare(type))
                il.Emit(OpCodes.Castclass, type);
            else if (!m.IsStatic && owner.IsValueType)
                il.Emit(OpCodes.Unbox, owner);
        }
        foreach (ParameterDefinition p in f.Parameters)
            il.Emit(OpCodes.Ldarg, p);
        il.Emit(isVirtual ? OpCodes.Callvirt : OpCodes.Call, m);
        il.Emit(OpCodes.Ret);
        return delegateFunctions[f.FullName] = f;
    }

    /* What a delegate for several methods needs, see System.Delegate */
    private void DelegateList(TypeDefinition d)
    {
        MethodDefinition invoke = Types.Invoke(d);
        TypeDefinition core = module.Core("System.Delegate"), number = module.Core("System.Int32");
        FieldDefinition parts = core.Fields.First(f => f.Name == "list");

        var all = new MethodDefinition("$list", MethodAttributes.Private | MethodAttributes.HideBySig, invoke.ReturnType) { HasThis = true };
        foreach (ParameterDefinition p in invoke.Parameters)
            all.Parameters.Add(new ParameterDefinition(p.ParameterType));
        made.Add(all);
        d.Methods.Add(all);
        ILProcessor il = all.Body.GetILProcessor();
        var i = new VariableDefinition(number);
        all.Body.Variables.Add(i);
        VariableDefinition? result = invoke.ReturnType.IsVoid() ? null : new VariableDefinition(invoke.ReturnType);
        if (result != null)
            all.Body.Variables.Add(result);
        all.Body.InitLocals = true;
        Instruction next = il.Create(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Stloc, i);
        il.Append(next);
        il.Emit(OpCodes.Ldfld, parts);
        il.Emit(OpCodes.Ldloc, i);
        il.Emit(OpCodes.Ldelem_Ref);
        foreach (ParameterDefinition p in all.Parameters)
            il.Emit(OpCodes.Ldarg, p);
        il.Emit(OpCodes.Callvirt, invoke);
        if (result != null)
            il.Emit(OpCodes.Stloc, result);
        il.Emit(OpCodes.Ldloc, i);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Stloc, i);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, parts);
        il.Emit(OpCodes.Ldlen);
        il.Emit(OpCodes.Conv_I4);
        il.Emit(OpCodes.Blt, next);
        if (result != null)
            il.Emit(OpCodes.Ldloc, result);
        il.Emit(OpCodes.Ret);

        var make = new MethodDefinition("MakeList", MethodAttributes.Assembly | MethodAttributes.Virtual | MethodAttributes.HideBySig, core);
        make.Parameters.Add(new ParameterDefinition(parts.FieldType));
        made.Add(make);
        d.Methods.Add(make);
        il = make.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0); /* the target, until the next instructions change it */
        il.Emit(OpCodes.Ldftn, all);
        il.Emit(OpCodes.Newobj, d.Methods.First(m => m.IsConstructor && !m.IsStatic));
        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Stfld, core.Fields.First(f => f.Name == "target"));
        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Stfld, parts);
        il.Emit(OpCodes.Ret);
    }

    /* ---- Enums and structs -------------------------------------------------------------- */

    public void Complete(TypeDefinition d)
    {
        if (Types.IsDelegate(d) && !d.HasGenericParameters && done.Add(d))
            DelegateList(d);
        if (!d.IsValueType || !done.Add(d) || d.HasGenericParameters)
            return;
        if (d.IsEnum)
        {
            if (Has(d, "ToString", 0))
                return;
            EnumToString(d);
            EnumCompare(d);
        }
        else if (Types.Primitive(d) == null)
        {
            if (!Has(d, "Equals", 1))
                StructEquals(d);
            if (!Has(d, "GetHashCode", 0))
                StructHash(d);
        }
    }

    private static bool Has(TypeDefinition d, string name, int parameters) => d.Methods.Any(m => m is { IsVirtual: true, IsNewSlot: false }
        && m.Name == name && m.Parameters.Count == parameters && (parameters == 0 || m.Parameters[0].ParameterType.Is("System.Object")));

    private ILProcessor Add(TypeDefinition d, string name, string result, params string[] parameters)
    {
        var m = new MethodDefinition(name, MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.HideBySig, module.Core(result));
        foreach (string p in parameters)
            m.Parameters.Add(new ParameterDefinition(module.Core(p)));
        made.Add(m);
        d.Methods.Add(m);
        return m.Body.GetILProcessor();
    }

    private static bool IsInteger(TypeReference t) => Types.IsValue(t) && !t.Is(Types.MemPtr)
        && Types.Primitive(t) is { } p && p.IsInteger();

    /* Addresses, which nothing but == can compare */
    private static bool IsPointer(TypeReference t) => t.Strip() is FunctionPointerType || t.Is(Types.MemPtr);

    /// <summary>Whether a field needs a box to become an object.</summary>
    private static bool IsStruct(TypeReference t) =>
        Types.IsValue(t) && !IsInteger(t) && !IsPointer(t);

    private void StructEquals(TypeDefinition d)
    {
        ILProcessor il = Add(d, "Equals", "System.Boolean", "System.Object");
        Instruction no = il.Create(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Isinst, d);
        il.Emit(OpCodes.Brfalse, no);
        MethodDefinition equals = module.Core("System.Object").Methods.First(m => m is { Name: "Equals", IsStatic: true });
        foreach (FieldDefinition f in d.Fields.Where(f => !f.IsStatic))
        {
            bool boxed = IsStruct(f.FieldType);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, f);
            if (boxed)
                il.Emit(OpCodes.Box, f.FieldType);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Unbox, d);
            il.Emit(OpCodes.Ldfld, f);
            if (boxed)
                il.Emit(OpCodes.Box, f.FieldType);
            if (IsInteger(f.FieldType) || IsPointer(f.FieldType))
                il.Emit(OpCodes.Bne_Un, no);
            else
            {
                il.Emit(OpCodes.Call, equals);
                il.Emit(OpCodes.Brfalse, no);
            }
        }
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Ret);
        il.Append(no);
        il.Emit(OpCodes.Ret);
    }

    private void StructHash(TypeDefinition d)
    {
        ILProcessor il = Add(d, "GetHashCode", "System.Int32");
        il.Emit(OpCodes.Ldc_I4, 17);
        foreach (FieldDefinition f in d.Fields.Where(f => !f.IsStatic && !IsPointer(f.FieldType)))
        {
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, f);
            if (IsInteger(f.FieldType))
                il.Emit(OpCodes.Conv_I8);
            else if (IsStruct(f.FieldType))
                il.Emit(OpCodes.Box, f.FieldType);
            il.Emit(OpCodes.Call, module.Runtime(IsInteger(f.FieldType) ? "AddHash" : "AddObjectHash"));
        }
        il.Emit(OpCodes.Ret);
    }

    /* Equals, GetHashCode and CompareTo, with those of the number */
    private void EnumCompare(TypeDefinition d)
    {
        TypeDefinition number = Types.Definition(d.Fields.First(f => !f.IsStatic).FieldType);
        MethodDefinition Of(string name, params string[] parameters) => number.Methods.First(m => m.Name == name
            && m.Parameters.Select(p => p.ParameterType.FullName).SequenceEqual(parameters));

        ILProcessor il = Add(d, "Equals", "System.Boolean", "System.Object");
        Instruction no = il.Create(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Isinst, d);
        il.Emit(OpCodes.Brfalse, no);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldobj, d);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Unbox_Any, d);
        il.Emit(OpCodes.Ceq);
        il.Emit(OpCodes.Ret);
        il.Append(no);
        il.Emit(OpCodes.Ret);

        il = Add(d, "GetHashCode", "System.Int32");
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, Of("GetHashCode"));
        il.Emit(OpCodes.Ret);

        il = Add(d, "CompareTo", "System.Int32", "System.Object");
        Instruction other = il.Create(OpCodes.Ldarg_1), same = il.Create(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Brtrue, other);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Ret);
        il.Append(other);
        il.Emit(OpCodes.Isinst, d);
        il.Emit(OpCodes.Brtrue, same);
        il.Emit(OpCodes.Call, module.Runtime("WrongEnum"));
        il.Append(same);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Unbox_Any, number);
        il.Emit(OpCodes.Call, Of("CompareTo", number.FullName));
        il.Emit(OpCodes.Ret);
    }

    private void EnumToString(TypeDefinition d)
    {
        TypeReference number = d.Fields.First(f => !f.IsStatic).FieldType;
        bool signed = Types.Primitive(number)!.Value.ToString().StartsWith("Int");
        bool flags = d.CustomAttributes.Any(a => a.AttributeType.FullName == "System.FlagsAttribute");
        var values = new List<(ulong Value, string Name)>();
        foreach (FieldDefinition f in d.Fields.Where(f => f is { IsStatic: true, HasConstant: true }))
        {
            ulong v = signed ? (ulong)Convert.ToInt64(f.Constant) : Convert.ToUInt64(f.Constant);
            if (values.All(x => x.Value != v))
                values.Add((v, f.Name));
        }
        ILProcessor il = Add(d, "ToString", "System.String");

        void Value()
        {
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldobj, d);
            il.Emit(signed ? OpCodes.Conv_I8 : OpCodes.Conv_U8);
        }

        /* One value with a name, also in an enum with flags */
        foreach (var (value, name) in values)
        {
            Instruction next = il.Create(OpCodes.Nop);
            Value();
            il.Emit(OpCodes.Ldc_I8, (long)value);
            il.Emit(OpCodes.Bne_Un, next);
            il.Emit(OpCodes.Ldstr, name);
            il.Emit(OpCodes.Ret);
            il.Append(next);
        }
        if (flags && values.Any(v => v.Value != 0))
        {
            var rest = new VariableDefinition(module.Core("System.UInt64"));
            var text = new VariableDefinition(module.Core("System.String"));
            il.Body.Variables.Add(rest);
            il.Body.Variables.Add(text);
            Value();
            il.Emit(OpCodes.Stloc, rest);
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Stloc, text);
            foreach (var (value, name) in values.Where(v => v.Value != 0).OrderByDescending(v => v.Value))
            {
                il.Emit(OpCodes.Ldloca, rest);
                il.Emit(OpCodes.Ldloc, text);
                il.Emit(OpCodes.Ldc_I8, (long)value);
                il.Emit(OpCodes.Ldstr, name);
                il.Emit(OpCodes.Call, module.Runtime("AddFlag"));
                il.Emit(OpCodes.Stloc, text);
            }
            Instruction unknown = il.Create(OpCodes.Nop);
            il.Emit(OpCodes.Ldloc, rest);
            il.Emit(OpCodes.Brtrue, unknown);
            il.Emit(OpCodes.Ldloc, text);
            il.Emit(OpCodes.Brfalse, unknown);
            il.Emit(OpCodes.Ldloc, text);
            il.Emit(OpCodes.Ret);
            il.Append(unknown);
        }
        Value();
        il.Emit(OpCodes.Call, module.Runtime(signed ? "SignedText" : "UnsignedText"));
        il.Emit(OpCodes.Ret);
    }
}
