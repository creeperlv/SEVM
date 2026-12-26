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
            diagnostics.Add(Codes.Generics, "a method of a generic type, or with type parameters, cannot be exported", m);
            return false;
        }
        foreach (ParameterDefinition p in m.Parameters)
            Guard(() => Types.Check(p.ParameterType));
        Guard(() => Types.Check(m.ReturnType));
        if (m.CallingConvention == MethodCallingConvention.VarArg)
            diagnostics.Add(Codes.Unsupported, "variable argument lists are not supported", m);
        foreach (VariableDefinition v in m.Body.Variables)
            Guard(() => Types.Check(v.VariableType));
        foreach (ExceptionHandler h in m.Body.ExceptionHandlers.Where(h => h.CatchType != null))
            Guard(() => Types.Check(h.CatchType), h.HandlerStart);
        foreach (Instruction i in m.Body.Instructions)
            Guard(() => ScanInstruction(i), i);
        return diagnostics.Errors.Count == before;
    }

    private static void ScanInstruction(Instruction i)
    {
        switch (i.OpCode.Code)
        {
            case CecilCode.Ldvirtftn or CecilCode.Ldftn when !IsDelegateNext(i) && !Method((MethodReference)i.Operand).IsStatic:
                throw new CilException(Codes.Delegates, "only static methods have an address; use a delegate");
            case CecilCode.Calli:
                var site = (CallSite)i.Operand;
                if (site.CallingConvention != MethodCallingConvention.Default || site.HasThis)
                    throw new CilException(Codes.Delegates, "only managed function pointers are supported");
                foreach (ParameterDefinition p in site.Parameters)
                    Types.Check(p.ParameterType);
                Types.Check(site.ReturnType);
                return;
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
                if (i.OpCode.Code == CecilCode.Newobj && Types.IsDelegate(d.DeclaringType) && i.Previous?.OpCode.Code is not (CecilCode.Ldftn or CecilCode.Ldvirtftn))
                    throw new CilException(Codes.Delegates, "a delegate cannot be made from a number");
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

    /// <summary>Whether the address of a function is only for a new delegate.</summary>
    public static bool IsDelegateNext(Instruction i) =>
        i.Next is { OpCode.Code: CecilCode.Newobj, Operand: MethodReference r } && Types.IsDelegate(Method(r).DeclaringType);

    private static void CheckFinalizer(TypeDefinition t)
    {
        for (TypeDefinition d = t; d.BaseType != null; d = Types.Definition(d.BaseType))
            if (d.Methods.Any(x => x.Name == "Finalize" && x.Parameters.Count == 0 && x.IsVirtual))
                throw new CilException(Codes.Finalizer, $"{d.FullName} has a finalizer, which never runs without a garbage collector");
    }

    public static MethodDefinition Method(MethodReference r)
    {
        if (r.DeclaringType is ArrayType)
            throw new CilException(Codes.MultiDimensional, $"the multi-dimensional array {r.DeclaringType.FullName} is not supported; use an array of arrays");
        Types.Definition(r.DeclaringType);
        return Generics.Method(r) ?? throw new CilException(Codes.Unresolved, $"{r.FullName} is not available; SevmCore has only a small part of .NET");
    }

    public static FieldDefinition Field(FieldReference r)
    {
        Types.Definition(r.DeclaringType);
        return Generics.Field(r) ?? throw new CilException(Codes.Unresolved, $"{r.FullName} is not available");
    }
}
