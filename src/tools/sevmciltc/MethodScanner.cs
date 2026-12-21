using Mono.Cecil;
using Mono.Cecil.Cil;
using CecilCode = Mono.Cecil.Cil.Code;

namespace Sevm.Cil;

/// <summary>Finds everything in a method that is not supported, without stopping at the first problem.</summary>
public static class MethodScanner
{
    public static bool Scan(MethodDefinition m, Diagnostics diagnostics)
    {
        int before = diagnostics.Errors.Count;

        void Guard(Action check, Instruction? at = null)
        {
            try
            {
                check();
            }
            catch (CilException e)
            {
                diagnostics.Add(e.Code, e.Message, m, at);
            }
        }

        if (m.HasGenericParameters || m.DeclaringType.HasGenericParameters)
        {
            diagnostics.Add(Codes.Generics, "generic methods and types are not supported", m);
            return false;
        }
        foreach (ParameterDefinition p in m.Parameters)
            Guard(() => Types.Check(p.ParameterType));
        Guard(() => Types.Check(m.ReturnType));
        if (m.CallingConvention == MethodCallingConvention.VarArg)
            diagnostics.Add(Codes.Unsupported, "variable argument lists are not supported", m);
        foreach (VariableDefinition v in m.Body.Variables)
            Guard(() => Types.Check(v.VariableType));
        var known = new HashSet<Instruction>();
        ScanHandlers(m, known, diagnostics);
        foreach (Instruction i in m.Body.Instructions.Where(i => !known.Contains(i)))
            Guard(() => ScanInstruction(i), i);
        return diagnostics.Errors.Count == before;
    }

    /* Adds the hidden code of statements to `known`. */
    private static void ScanHandlers(MethodDefinition m, HashSet<Instruction> known, Diagnostics diagnostics)
    {
        var starts = new HashSet<Instruction>();
        foreach (ExceptionHandler h in m.Body.ExceptionHandlers)
        {
            if (!starts.Add(h.HandlerStart))
                continue;
            string? statement = null;
            if (h.HandlerType == ExceptionHandlerType.Finally)
                for (Instruction? i = h.HandlerStart; i != null && i != h.HandlerEnd; i = i.Next)
                    if (i.Operand is MethodReference r)
                        statement = r.Name == "Dispose" && r.Parameters.Count == 0 ? "using"
                            : r.FullName.Contains("System.Threading.Monitor::Exit") ? "lock" : statement;
            for (Instruction? i = h.HandlerStart; statement != null && i != null && i != h.HandlerEnd; i = i.Next)
                known.Add(i);
            if (statement != null)
                diagnostics.Add(Codes.UsingLock, $"the {statement} statement is not supported, because it needs try/finally", m, h.TryStart);
            else
                diagnostics.Add(Codes.Exceptions, $"try/{h.HandlerType.ToString().ToLowerInvariant()} is not supported; use return codes", m, h.TryStart);
        }
    }

    private static void ScanInstruction(Instruction i)
    {
        switch (i.OpCode.Code)
        {
            case CecilCode.Throw or CecilCode.Rethrow:
                throw new CilException(Codes.Exceptions, "throw is not supported; use return codes or Environment.FailFast");
            case CecilCode.Ldvirtftn:
            case CecilCode.Ldftn when !Method((MethodReference)i.Operand).IsStatic || IsDelegateNext(i):
                throw new CilException(Codes.Delegates, "delegates and lambdas are not supported; use virtual methods or pointers to static methods");
            case CecilCode.Calli:
                var site = (CallSite)i.Operand;
                if (site.CallingConvention != MethodCallingConvention.Default || site.HasThis)
                    throw new CilException(Codes.Delegates, "only managed function pointers are supported");
                foreach (ParameterDefinition p in site.Parameters)
                    Types.Check(p.ParameterType);
                Types.Check(site.ReturnType);
                return;
            case CecilCode.Box or CecilCode.Unbox or CecilCode.Unbox_Any:
                throw new CilException(Codes.Boxing, $"boxing of {((TypeReference)i.Operand).FullName} is not supported");
            case CecilCode.Isinst or CecilCode.Castclass:
                throw new CilException(Codes.Casts, $"a type test or cast to {((TypeReference)i.Operand).FullName} is not supported");
            case CecilCode.Localloc or CecilCode.Cpblk or CecilCode.Initblk:
                throw new CilException(Codes.Pointers, "stackalloc and raw memory are not supported; use arrays or sevmciltcore.Memory");
            case CecilCode.Volatile:
                throw new CilException(Codes.Unsupported, "volatile is not supported; use Sevm.Net.Standard.Posix.Atomic");
            case CecilCode.Conv_Ovf_I or CecilCode.Conv_Ovf_I_Un or CecilCode.Conv_Ovf_U or CecilCode.Conv_Ovf_U_Un:
                return; /* array[long]: the bounds check finds bad values */
            case CecilCode.Ldtoken when i.Operand is not FieldReference:
                throw new CilException(Codes.Reflection, "typeof is not supported");
            case CecilCode.Arglist or CecilCode.Mkrefany or CecilCode.Refanytype or CecilCode.Refanyval or CecilCode.Ckfinite or CecilCode.Jmp:
                throw new CilException(Codes.Unsupported, $"the CIL instruction {i.OpCode.Name} is not supported");
        }
        if (i.OpCode.Name.Contains(".ovf"))
            throw new CilException(Codes.Checked, "checked arithmetic is not supported");
        switch (i.Operand)
        {
            case TypeReference t:
                Types.Check(i.OpCode.Code == CecilCode.Newarr ? new ArrayType(t) : t);
                break;
            case FieldReference f when i.OpCode.Code == CecilCode.Ldtoken:
                Field(f); /* data of an array initialiser */
                break;
            case FieldReference f:
                Types.Check(Field(f).FieldType);
                Types.References(Field(f)); /* a wrong [SevmTagged] */
                break;
            case MethodReference r:
                MethodDefinition d = Method(r);
                if (i.OpCode.Code == CecilCode.Newobj && Types.IsDelegate(d.DeclaringType))
                    throw new CilException(Codes.Delegates, "delegates and lambdas are not supported; use virtual methods or pointers to static methods");
                if (d.DeclaringType.IsInterface && i.Previous?.OpCode.Code != CecilCode.Constrained)
                    throw new CilException(Codes.Interfaces, $"the call of the interface method {Names.Method(d)} is not supported; use an abstract class");
                if (d.Name == "GetType" && d.DeclaringType.FullName == "System.Object")
                    throw new CilException(Codes.Reflection, "GetType is not supported");
                if (i.OpCode.Code == CecilCode.Newobj && !d.DeclaringType.IsValueType)
                    CheckFinalizer(d.DeclaringType);
                if (d.Name == "InitializeArray")
                    break;
                foreach (ParameterDefinition p in d.Parameters)
                    Types.Check(p.ParameterType);
                Types.Check(d.ReturnType);
                break;
        }
    }

    private static bool IsDelegateNext(Instruction i) =>
        i.Next is { OpCode.Code: CecilCode.Newobj, Operand: MethodReference r } && Types.IsDelegate(Method(r).DeclaringType);

    private static void CheckFinalizer(TypeDefinition t)
    {
        for (TypeDefinition d = t; d.BaseType != null; d = Types.Definition(d.BaseType))
            if (d.Methods.Any(x => x.Name == "Finalize" && x.Parameters.Count == 0 && x.IsVirtual))
                throw new CilException(Codes.Finalizer, $"{d.FullName} has a finalizer, which never runs without a garbage collector");
    }

    public static MethodDefinition Method(MethodReference r)
    {
        if (r is GenericInstanceMethod || r.DeclaringType is GenericInstanceType || r.HasGenericParameters)
            throw new CilException(Codes.Generics, $"the generic method {r.FullName} is not supported");
        if (r.DeclaringType is ArrayType)
            throw new CilException(Codes.MultiDimensional, $"the multi-dimensional array {r.DeclaringType.FullName} is not supported; use an array of arrays");
        Types.Definition(r.DeclaringType);
        return r.Resolve() ?? throw new CilException(Codes.Unresolved, $"{r.FullName} is not available; SevmCore has only a small part of .NET");
    }

    public static FieldDefinition Field(FieldReference r)
    {
        if (r.DeclaringType is GenericInstanceType)
            throw new CilException(Codes.Generics, $"the generic type {r.DeclaringType.FullName} is not supported");
        Types.Definition(r.DeclaringType);
        return r.Resolve() ?? throw new CilException(Codes.Unresolved, $"{r.FullName} is not available");
    }
}
