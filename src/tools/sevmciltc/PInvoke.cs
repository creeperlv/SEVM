using System.Text;
using Mono.Cecil;
using Sevm.Format;
using Ins = Sevm.Format.Instruction;

namespace Sevm.Cil;

/// <summary>Generates the function that binds a native function at its first call, and calls it.</summary>
public static class PInvoke
{
    private const ushort Namespace = 0x10, Invoke = 3;

    public static int Wrapper(ModuleCompiler module, MethodDefinition m, Func<string, int> runtime)
    {
        string? library, entry;
        if (m.Attribute("DllImport") is { } a)
        {
            library = a.Argument(0);
            entry = a.Properties.FirstOrDefault(p => p.Name == "EntryPoint").Argument.Value as string;
        }
        else
        {
            library = m.PInvokeInfo.Module.Name;
            entry = m.PInvokeInfo.EntryPoint;
        }
        if (!m.IsStatic || m.HasCode())
            throw new CilException(Codes.Interop, $"{Names.Method(m)} must be static extern, because it is a native function");
        if (string.IsNullOrEmpty(library))
            throw new CilException(Codes.Interop, $"{Names.Method(m)} needs the name of a library");
        MethodCompiler.CheckPrimitives(m);
        DType result = Types.Primitive(m.ReturnType)!.Value;
        if (result == DType.MemPtr)
            throw new CilException(Codes.Interop, $"{Names.Method(m)} must return a native pointer as ulong");
        string name = string.IsNullOrEmpty(entry) ? m.Name : entry;
        return module.AddFunctionOnce(Names.Method(m), () => Generate(module, m, library, name, result, runtime));
    }

    private static byte[] Text(string s) => [.. Encoding.UTF8.GetBytes(s), 0];

    /* FNV-1a */
    private static string Hash(string s)
    {
        uint hash = 2166136261;
        foreach (byte b in Encoding.UTF8.GetBytes(s))
            hash = (hash ^ b) * 16777619;
        return hash.ToString("x8");
    }

    private static Code Generate(ModuleCompiler module, MethodDefinition m, string library, string name, DType result, Func<string, int> runtime)
    {
        const int handle = 252, scratch = 253, four = 254, first = 16;
        byte cell = (byte)(module.Collected ? 248 : 250), function = (byte)(cell + 1); /* not those of ShadowStack */
        var code = new Code();
        var parameters = m.Parameters.Select(p => p.ParameterType).ToList();
        int count = parameters.Count;
        if (count > 200)
            throw new CilException(Codes.Interop, $"{Names.Method(m)} has too many parameters");
        for (int i = 0; i < count; i++)
        {
            DType t = Types.Primitive(parameters[i])!.Value;
            if (t == DType.MemPtr && i < 16)
                code.PointerArguments[i] = true;
            code.Emit(count > 16 && i >= 15 ? Ins.Load(t, 15, (byte)(first + i), (short)((i - 15) * 8)) : Ins.Mov((byte)i, (byte)(first + i)));
        }

        int bind = code.NewLabel(), call = code.NewLabel();
        string libraryId = Hash(library), functionId = Hash(library + "\0" + Names.Method(m) + "\0" + name);
        code.Emit(Ins.LoadSym(cell, (uint)module.Cell($"$ffi_fn_{functionId}")));
        code.Emit(Ins.Load(DType.UInt64, cell, function));
        code.JumpIf(function, false, call);
        code.Emit(Ins.LoadSym(scratch, (uint)module.Cell($"$ffi_lib_{libraryId}")));
        code.Emit(Ins.Load(DType.UInt64, scratch, handle));
        code.JumpIf(handle, false, bind);
        code.Emit(Ins.LoadSym(0, (uint)module.Constant($"$ffi_libname_{libraryId}", Text(library))));
        code.Emit(Ins.CallSym(1, handle, (uint)runtime("LoadLibrary")));
        code.Emit(Ins.Store(DType.UInt64, scratch, handle));
        code.Mark(bind);
        code.Emit(Ins.Mov(handle, 0));
        code.Emit(Ins.LoadSym(1, (uint)module.Constant($"$ffi_name_{functionId}", Text(name))));
        code.Emit(Ins.Set(2, (ulong)result));
        byte[] types = [.. parameters.Select(p => (byte)Types.Primitive(p)!.Value), 0];
        code.Emit(Ins.LoadSym(3, (uint)module.Constant($"$ffi_types_{functionId}", types)));
        code.Emit(Ins.CallSym(4, function, (uint)runtime("BindFunction")));
        code.Emit(Ins.Store(DType.UInt64, cell, function));
        code.Mark(call);

        /* Native code gets the content of strings and arrays, without the length. */
        code.Emit(Ins.Set(four, 4));
        for (int i = 0; i < count; i++)
        {
            if (parameters[i].Strip() is not ArrayType && !parameters[i].Is("System.String"))
                continue;
            int isNull = code.NewLabel();
            code.JumpIf(first + i, true, isNull);
            code.Emit(Ins.Math2(Math2Op.Add, DType.MemPtr, (byte)(first + i), four, (byte)(first + i)));
            code.Mark(isNull);
        }
        code.Emit(Ins.Mov(function, 0));
        for (int i = 0; i < Math.Min(count, 14); i++)
            code.Emit(Ins.Mov((byte)(first + i), (byte)(i + 1)));
        if (count > 14)
        {
            code.Emit(Ins.Set(15, (ulong)(count - 14) * 8));
            code.Emit(Ins.Alloc(15, 15));
            for (int i = 14; i < count; i++)
                code.Emit(Ins.Store(DType.UInt64, 15, (byte)(first + i), (short)((i - 14) * 8)));
        }
        /* Native code may call back into the guest. The arguments must survive that. */
        var references = Enumerable.Range(0, count).Where(i => Types.Primitive(parameters[i]) == DType.MemPtr).Select(i => first + i).ToList();
        code.EmitCall(Ins.Syscall((byte)(count > 14 ? 16 : count + 1), scratch, Namespace, Invoke), true, references);
        if (count > 14)
            code.Emit(Ins.Free(15));
        if (result.IsInteger() && result.Size() < 8)
            code.Emit(Ins.Cvt(DType.Int64, result, scratch, scratch));
        code.Emit(Ins.Ret(scratch));
        return code;
    }
}
