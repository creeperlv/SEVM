namespace Sevm.Format;

/// <summary>Data type codes of INSTRUCTIONS.md.</summary>
public enum DType : byte
{
    Void, Int8, Int16, Int32, Int64, UInt8, UInt16, UInt32, UInt64, Single, Double, MemPtr
}

public enum Opcode : byte
{
    Nop = 0x00, Math2 = 0x01, Math1 = 0x02, Cvt = 0x03, Halt = 0x0F,
    Mov = 0x10, Set = 0x11, LoadSym = 0x12, Load = 0x13, Store = 0x14, Alloc = 0x15, Free = 0x16,
    MemCpy = 0x17, Realloc = 0x18,
    Cmp = 0x20, Jmp = 0x21, JmpIf = 0x22, CallSym = 0x23, CallPtr = 0x24, Ret = 0x25, Syscall = 0x26,
    SyscallT = 0x27, SyscallR = 0x28, SyscallRT = 0x29, Exc = 0x2A
}

public enum Math2Op : byte
{
    Add = 1, Sub, Mul, Div, Mod, Pow, Atan2, Max, Min, And, Or, Xor, Shl, Shr
}

public enum Math1Op : byte
{
    Neg = 1, Abs, Not, Sqrt, Sin, Cos, Tan, Floor, Ceil, Round
}

public enum CmpOp : byte
{
    Eq = 1, Neq, Lt, Lte, Gt, Gte
}

public enum ExcOp : byte
{
    Handler = 1, Throw
}

/// <summary>Names, sizes and legal combinations of the instruction set.</summary>
public static class Isa
{
    public static int Size(this DType t) => t switch
    {
        DType.Int8 or DType.UInt8 => 1,
        DType.Int16 or DType.UInt16 => 2,
        DType.Int32 or DType.UInt32 or DType.Single => 4,
        DType.Int64 or DType.UInt64 or DType.Double or DType.MemPtr => 8,
        _ => 0
    };

    public static bool IsInteger(this DType t) => t is >= DType.Int8 and <= DType.UInt64;
    public static bool IsSigned(this DType t) => t is >= DType.Int8 and <= DType.Int64;
    public static bool IsFloat(this DType t) => t is DType.Single or DType.Double;
    public static string Name<T>(T value) where T : struct, Enum => value.ToString().ToLowerInvariant();

    public static bool TryParseDType(string text, out DType type)
    {
        if (text == "float")
            text = "single";
        return TryParse(text, out type);
    }

    public static bool TryParse<T>(string text, out T value) where T : struct, Enum
    {
        foreach (T v in Enum.GetValues<T>())
        {
            if (Name(v) == text)
            {
                value = v;
                return true;
            }
        }
        value = default;
        return false;
    }

    public static bool IsLegal(Math2Op op, DType t) => op switch
    {
        Math2Op.Add or Math2Op.Sub => t is >= DType.Int8 and <= DType.MemPtr,
        Math2Op.Atan2 => t.IsFloat(),
        >= Math2Op.Mul and <= Math2Op.Min => t.IsInteger() || t.IsFloat(),
        >= Math2Op.And and <= Math2Op.Shr => t.IsInteger(),
        _ => false
    };

    public static bool IsLegal(Math1Op op, DType t) => op switch
    {
        Math1Op.Neg or Math1Op.Abs => t.IsInteger() || t.IsFloat(),
        Math1Op.Not => t.IsInteger(),
        >= Math1Op.Sqrt and <= Math1Op.Round => t.IsFloat(),
        _ => false
    };

    /// <summary>Puts the low bytes of a value into the canonical register form.</summary>
    public static ulong Canonical(DType t, ulong v) => t switch
    {
        DType.Int8 => (ulong)(sbyte)v,
        DType.Int16 => (ulong)(short)v,
        DType.Int32 => (ulong)(int)v,
        DType.UInt8 => (byte)v,
        DType.UInt16 => (ushort)v,
        DType.UInt32 or DType.Single => (uint)v,
        _ => v
    };
}
