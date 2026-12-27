using Mono.Cecil;
using Mono.Cecil.Cil;
using Sevm.Format;
using CecilCode = Mono.Cecil.Cil.Code;
using Instruction = Mono.Cecil.Cil.Instruction;

namespace Sevm.Cil;

/// <summary>
/// Puts the code of very small methods where they are called. A call costs more than the work of a method like
/// `v >> 48 == tag`. Works on the instructions of .NET, before the translation. Debug builds stay as they are.
/// Only methods without calls disappear, so that stack traces show everything that calls something. [MethodImpl] can keep the others.
/// </summary>
public sealed class Inliner(ModuleCompiler module)
{
    private const int MaxInstructions = 20, MaxGrowth = 1500, Passes = 3;

    /* What a method was before other methods were put into it. Null: it cannot be put anywhere. */
    private readonly Dictionary<MethodDefinition, List<Instruction>?> templates = [];
    private readonly Dictionary<AssemblyDefinition, bool> optimized = [];

    public void Run(MethodDefinition m)
    {
        /* Handlers refer to instructions, and the validation recognises statements by the calls in them. */
        if (!m.HasCode() || !IsOptimized(m) || m.Body.HasExceptionHandlers)
            return;
        Template(m);
        int growth = 0;
        for (int pass = 0; pass < Passes && Pass(m, pass, ref growth); pass++)
        {
        }
    }

    private bool IsOptimized(MethodDefinition m)
    {
        AssemblyDefinition a = m.Module.Assembly;
        if (!optimized.TryGetValue(a, out bool yes))
        {
            const int DisableOptimizations = 0x100;
            CustomAttribute? d = a.CustomAttributes.FirstOrDefault(c => c.AttributeType.FullName == "System.Diagnostics.DebuggableAttribute");
            optimized[a] = yes = d is not { ConstructorArguments: [{ Value: int modes }] } || (modes & DisableOptimizations) == 0;
        }
        return yes;
    }

    private bool Pass(MethodDefinition m, int pass, ref int growth)
    {
        var body = m.Body;
        Dictionary<Instruction, Instruction> moved = [];
        List<Instruction> code = [];
        Dictionary<(string, int), VariableDefinition> variables = [];

        VariableDefinition Variable(TypeReference type, int index)
        {
            if (!variables.TryGetValue((type.FullName, index), out var v))
            {
                variables[(type.FullName, index)] = v = new VariableDefinition(type);
                body.Variables.Add(v);
            }
            return v;
        }

        foreach (Instruction i in body.Instructions)
        {
            if (i.OpCode.Code is not (CecilCode.Call or CecilCode.Callvirt) || growth > MaxGrowth || i.Previous?.OpCode.OpCodeType == OpCodeType.Prefix
                || i.Operand is not MethodReference r || Find(r, i.OpCode.Code == CecilCode.Callvirt) is not { } callee || callee == m
                || Template(callee) is not { } template || !StartsAlone(m, callee))
            {
                code.Add(i);
                continue;
            }
            growth += template.Count;
            int start = code.Count, from = 0;
            List<TypeReference> types = [.. callee.Parameters.Select(p => p.ParameterType)];
            if (callee.HasThis)
                types.Insert(0, callee.DeclaringType);
            /* If the method begins by putting its arguments on the stack, they are there already. */
            int uses = template.Count(t => Argument(t, callee) >= 0);
            if (uses == types.Count && types.All(t => Types.IsValue(t) && Types.Primitive(t) is { } p && p.Size() >= 4)
                && Enumerable.Range(0, types.Count).All(k => Argument(template[k], callee) == k))
                from = types.Count;
            else
                for (int k = types.Count - 1; k >= 0; k--)
                    code.Add(Instruction.Create(OpCodes.Stloc, Variable(types[k], k)));

            Dictionary<Instruction, Instruction> copies = [];
            Instruction end = Instruction.Create(OpCodes.Nop);
            bool several = template.Count(t => t.OpCode.Code == CecilCode.Ret) > 1;
            for (int k = from; k < template.Count; k++)
            {
                Instruction t = template[k];
                int argument = Argument(t, callee);
                Instruction copy = argument >= 0 ? Instruction.Create(OpCodes.Ldloc, Variable(types[argument], argument))
                    : t.OpCode.Code != CecilCode.Ret ? Copy(t)
                    : several && callee.ReturnType.MetadataType != MetadataType.Void ? Instruction.Create(OpCodes.Stloc, Variable(callee.ReturnType, -1))
                    : several ? Instruction.Create(OpCodes.Br, end) : Instruction.Create(OpCodes.Nop);
                copies[t] = copy;
                code.Add(copy);
                if (several && copy.OpCode.Code == CecilCode.Stloc)
                    code.Add(Instruction.Create(OpCodes.Br, end));
            }
            foreach (Instruction c in copies.Values)
                if (c.Operand is Instruction target && target != end)
                    c.Operand = copies[target];
            code.Add(end);
            if (several && callee.ReturnType.MetadataType != MetadataType.Void)
                code.Add(Instruction.Create(OpCodes.Ldloc, Variable(callee.ReturnType, -1)));
            /* Messages about this code show the place of the call. */
            for (int k = start; k < code.Count; k++)
                code[k].Offset = i.Offset;
            moved[i] = code[start];
        }
        if (moved.Count == 0)
            return false;

        foreach (Instruction i in code)
            if (i.Operand is Instruction t && moved.TryGetValue(t, out Instruction? now))
                i.Operand = now;
            else if (i.Operand is Instruction[] list)
                i.Operand = list.Select(x => moved.GetValueOrDefault(x, x)).ToArray();
        body.Instructions.Clear();
        foreach (Instruction i in code)
            body.Instructions.Add(i);
        return true;
    }

    private static Instruction Copy(Instruction i)
    {
        Instruction copy = Instruction.Create(OpCodes.Nop);
        copy.OpCode = i.OpCode;
        copy.Operand = i.Operand;
        return copy;
    }

    /// <summary>The index of the argument that an instruction loads, counted with `this`, or -1.</summary>
    private static int Argument(Instruction i, MethodDefinition m) => i.OpCode.Code switch
    {
        CecilCode.Ldarg_0 => 0,
        CecilCode.Ldarg_1 => 1,
        CecilCode.Ldarg_2 => 2,
        CecilCode.Ldarg_3 => 3,
        CecilCode.Ldarg or CecilCode.Ldarg_S => ((ParameterDefinition)i.Operand).Index + (m.HasThis ? 1 : 0),
        _ => -1
    };

    private static MethodDefinition? Find(MethodReference r, bool isVirtual)
    {
        MethodDefinition? m;
        try
        {
            m = MethodScanner.Method(r);
        }
        catch (CilException)
        {
            return null; /* the translation reports it */
        }
        return m == null || (isVirtual && Types.HasSlot(m)) ? null : m;
    }

    /* A call can be what runs a static constructor. */
    private static bool StartsAlone(MethodDefinition caller, MethodDefinition callee) =>
        caller.DeclaringType == callee.DeclaringType || callee.DeclaringType.IsBeforeFieldInit || callee.DeclaringType.Methods.All(m => !m.IsConstructor || !m.IsStatic);

    private List<Instruction>? Template(MethodDefinition m)
    {
        if (!templates.TryGetValue(m, out var template))
        {
            templates[m] = null; /* for methods that call each other */
            try
            {
                template = CanInline(m) && MethodScanner.Scan(m, new Diagnostics()) ? [.. m.Body.Instructions] : null;
            }
            catch (CilException)
            {
                template = null; /* the translation reports it */
            }
            templates[m] = template;
        }
        return template;
    }

    private bool CanInline(MethodDefinition m)
    {
        module.Prepare(m);
        if (!m.HasCode() || !IsOptimized(m) || m.NoInlining || m.IsConstructor || m.HasCustomAttributes
            || (m.HasThis && m.DeclaringType.IsValueType) || m.Body.HasExceptionHandlers || m.Body.HasVariables || m.Body.Instructions.Count > MaxInstructions
            || !IsPlain(m.ReturnType, true) || m.Parameters.Any(p => !IsPlain(p.ParameterType, false)))
            return false;
        var code = m.Body.Instructions;
        /* Without an access to the object, a call on null would not end the program. */
        if (m.HasThis && !(code[0].OpCode.Code == CecilCode.Ldarg_0 && code[1].OpCode.Code == CecilCode.Ldfld))
            return false;
        var seen = new HashSet<Instruction>();
        foreach (Instruction i in code)
        {
            seen.Add(i);
            switch (i.OpCode.Code)
            {
                case CecilCode.Starg or CecilCode.Starg_S or CecilCode.Ldarga or CecilCode.Ldarga_S or CecilCode.Switch or CecilCode.Localloc or CecilCode.Jmp:
                case CecilCode.Call or CecilCode.Callvirt when i.Operand is MethodReference r && r.FullName == m.FullName:
                    return false;
                case CecilCode.Newobj or CecilCode.Calli:
                case CecilCode.Call or CecilCode.Callvirt when Find((MethodReference)i.Operand, i.OpCode.Code == CecilCode.Callvirt) is not { } callee
                        || (Template(callee) == null && callee.Attribute("Reinterpret") == null && callee.Attribute("Intrinsic") == null):
                    return false;
            }
            /* No loops */
            if (i.Operand is Instruction target && seen.Contains(target))
                return false;
        }
        return code[^1].OpCode.Code == CecilCode.Ret;
    }

    private static bool IsPlain(TypeReference t, bool isResult) =>
        t.MetadataType == MetadataType.Void ? isResult : t is not ByReferenceType && Types.Primitive(t) != null;
}
