using System;

namespace Sevm;

/// <summary>
/// An argument or result: a number in the form of a 64-bit register. Every primitive type converts to it.
/// The guest expects the type of its parameter, so pass a <see cref="long"/> for an int64, and a
/// <see cref="ulong"/> for a pointer. Cast enums to their number.
/// </summary>
public readonly unsafe struct SevmValue
{
    internal readonly ulong Bits;

    private SevmValue(ulong bits) => Bits = bits;

    /* Signed types are sign-extended, all others zero-extended. */
    public static implicit operator SevmValue(sbyte value) => new((ulong)value);
    public static implicit operator SevmValue(short value) => new((ulong)value);
    public static implicit operator SevmValue(int value) => new((ulong)value);
    public static implicit operator SevmValue(long value) => new((ulong)value);
    public static implicit operator SevmValue(byte value) => new(value);
    public static implicit operator SevmValue(ushort value) => new(value);
    public static implicit operator SevmValue(uint value) => new(value);
    public static implicit operator SevmValue(ulong value) => new(value);
    public static implicit operator SevmValue(char value) => new(value);
    public static implicit operator SevmValue(bool value) => new(value ? 1u : 0u);
    public static implicit operator SevmValue(float value) => new(*(uint*)&value);
    public static implicit operator SevmValue(double value) => new(*(ulong*)&value);

    public T To<T>() where T : unmanaged => FromBits<T>(Bits);

    private static class Check<T> where T : unmanaged
    {
        public static readonly bool IsNumber = typeof(T).IsPrimitive || typeof(T).IsEnum;
    }

    internal static int SizeOf<T>() where T : unmanaged => Check<T>.IsNumber ? sizeof(T)
        : throw new NotSupportedException($"{typeof(T)} is not a primitive type.");

    internal static T FromBits<T>(ulong bits) where T : unmanaged
    {
        int size = SizeOf<T>();
        if (typeof(T) == typeof(bool))
            bits = (byte)bits != 0 ? 1u : 0u;
        if (!BitConverter.IsLittleEndian)
            bits <<= (8 - size) * 8;
        return *(T*)&bits;
    }

    /// <summary>The bytes of the value, without extending it.</summary>
    internal static ulong RawBits<T>(T value) where T : unmanaged
    {
        int size = SizeOf<T>();
        ulong bits = 0;
        *(T*)&bits = value;
        return BitConverter.IsLittleEndian ? bits : bits >> ((8 - size) * 8);
    }

    internal static ulong Reverse(ulong bits, int size)
    {
        ulong result = 0;
        for (int i = 0; i < size; i++, bits >>= 8)
            result = result << 8 | (byte)bits;
        return result;
    }
}

/// <summary>One call of a host function by the guest.</summary>
public readonly unsafe ref struct SevmCall
{
    private readonly ulong* args, ret;
    private readonly SevmStatus* status;

    internal SevmCall(SevmCpu cpu, ushort ns, ushort fn, ulong* args, byte count, ulong* ret, SevmStatus* status)
    {
        (Cpu, NamespaceId, FunctionId, Count) = (cpu, ns, fn, count);
        this.args = args;
        this.ret = ret;
        this.status = status;
    }

    /// <summary>The CPU that calls. Use it to access memory or to call back.</summary>
    public SevmCpu Cpu { get; }

    /// <summary>The numbers of the syscall; both are 0 for a native symbol.</summary>
    public ushort NamespaceId { get; }
    public ushort FunctionId { get; }

    /// <summary>The number of arguments. It is 16 if there are more, whatever their number.</summary>
    public int Count { get; }

    /// <summary>An argument, counted from 0.</summary>
    /// <param name="index">Its position.</param>
    /// <param name="total">How many arguments the function has, if there are more than 16.</param>
    public T Argument<T>(int index, int total = 16) where T : unmanaged
    {
        if (total > 16 && index >= 15 && index < total && Count == 16)
            return SevmValue.FromBits<T>(Cpu.Read<ulong>(args[15] + (ulong)(index - 15) * 8));
        return (uint)index < (uint)Count ? SevmValue.FromBits<T>(args[index])
            : throw new SevmException(SevmStatus.InvalidArgument, $"argument {index} is missing");
    }

    /// <summary>Sets the result. The function continues after this. Without it, the result is 0.</summary>
    public void Return(SevmValue value) => *ret = value.Bits;

    /// <summary>Suspends the guest once this function returns. Only in a coroutine.</summary>
    public void Yield() => *status = SevmStatus.Yielded;

    /// <summary>Ends the guest once this function returns. The result is its exit code.</summary>
    public void Halt() => *status = SevmStatus.Halted;

    /// <summary>
    /// Ends the whole program with this exit code, also from a thread of the guest: like <see cref="Halt"/>, but it removes
    /// all threads that the guest started and ends the call of the host.
    /// </summary>
    public void EndProgram(long exitCode)
    {
        Return(exitCode);
        *status = Cpu.EndThreads(exitCode);
    }
}
