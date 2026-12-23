using System.Buffers.Binary;

namespace Sevm.Format;

/// <summary>One encoded instruction: 8 bytes, or 16 for SET.</summary>
public readonly record struct Instruction(ulong Word, ulong Payload = 0)
{
    public Opcode Op => (Opcode)(byte)Word;
    public byte this[int index] => (byte)(Word >> (8 * index));
    public short Offset16 => (short)(Word >> 32);
    public int Imm32 => (int)(Word >> 32);
    public uint SymbolIndex => (uint)(Word >> 32);
    public ushort Namespace => (ushort)(Word >> 32);
    public ushort Function => (ushort)(Word >> 48);
    public int Size => Op == Opcode.Set ? 16 : 8;
    /// <summary>Whether <see cref="Imm32"/> is the distance to another instruction.</summary>
    public bool HasTarget => Op is Opcode.Jmp or Opcode.JmpIf || Op == Opcode.Exc && this[1] == (byte)ExcOp.Handler && Imm32 != 0;
    public bool HasSymbol => Op is Opcode.LoadSym or Opcode.CallSym;

    private static Instruction Make(Opcode op, byte a = 0, byte b = 0, byte c = 0, byte d = 0, byte e = 0) =>
        new((ulong)op | (ulong)a << 8 | (ulong)b << 16 | (ulong)c << 24 | (ulong)d << 32 | (ulong)e << 40);

    private static Instruction Make(Opcode op, byte a, byte b, byte c, uint imm) =>
        new((ulong)op | (ulong)a << 8 | (ulong)b << 16 | (ulong)c << 24 | (ulong)imm << 32);

    public static Instruction Nop() => Make(Opcode.Nop);
    public static Instruction Halt() => Make(Opcode.Halt);
    public static Instruction Math2(Math2Op op, DType t, byte l, byte r, byte v) => Make(Opcode.Math2, (byte)op, (byte)t, l, r, v);
    public static Instruction Math1(Math1Op op, DType t, byte src, byte dst) => Make(Opcode.Math1, (byte)op, (byte)t, src, dst);
    public static Instruction Cvt(DType from, DType to, byte src, byte dst) => Make(Opcode.Cvt, (byte)from, (byte)to, src, dst);
    public static Instruction Mov(byte src, byte dst) => Make(Opcode.Mov, src, dst);
    public static Instruction Set(byte dst, ulong value) => Make(Opcode.Set, dst, 8) with { Payload = value };
    public static Instruction LoadSym(byte dst, uint symbol) => Make(Opcode.LoadSym, dst, 0, 0, symbol);
    public static Instruction Load(DType t, byte ptr, byte dst, short offset = 0) => Make(Opcode.Load, (byte)t, ptr, dst, (ushort)offset);
    public static Instruction Store(DType t, byte ptr, byte src, short offset = 0) => Make(Opcode.Store, (byte)t, ptr, src, (ushort)offset);
    public static Instruction Alloc(byte size, byte dst) => Make(Opcode.Alloc, size, dst);
    public static Instruction Free(byte ptr) => Make(Opcode.Free, ptr);
    public static Instruction MemCpy(byte src, byte dst, byte length) => Make(Opcode.MemCpy, src, dst, length);
    public static Instruction Realloc(byte src, byte size, byte dst) => Make(Opcode.Realloc, src, size, dst);
    public static Instruction Cmp(CmpOp op, DType t, byte l, byte r, byte dst) => Make(Opcode.Cmp, (byte)op, (byte)t, l, r, dst);
    public static Instruction Jmp(int offset) => Make(Opcode.Jmp, 0, 0, 0, (uint)offset);
    public static Instruction JmpIf(byte condition, bool ifZero, int offset) => Make(Opcode.JmpIf, condition, ifZero ? (byte)1 : (byte)0, 0, (uint)offset);
    public static Instruction CallSym(byte argc, byte ret, uint symbol) => Make(Opcode.CallSym, argc, ret, 0, symbol);
    public static Instruction CallPtr(byte argc, byte ret, byte fn) => Make(Opcode.CallPtr, argc, ret, fn);
    public static Instruction Ret(byte value) => Make(Opcode.Ret, value);
    public static Instruction Syscall(byte argc, byte ret, ushort ns, ushort fn) => Make(Opcode.Syscall, argc, ret, 0, ns | (uint)fn << 16);
    public static Instruction SyscallT(byte dst, ushort ns, ushort fn) => Make(Opcode.SyscallT, dst, 0, 0, ns | (uint)fn << 16);
    public static Instruction SyscallR(byte argc, byte ret, byte ns, byte fn) => Make(Opcode.SyscallR, argc, ret, ns, fn);
    public static Instruction SyscallRT(byte dst, byte ns, byte fn) => Make(Opcode.SyscallRT, dst, ns, fn);

    /// <summary>Exceptions of this frame continue at the offset, with the exception in the register.</summary>
    public static Instruction Handler(byte register, int offset) => Make(Opcode.Exc, (byte)ExcOp.Handler, register, 0, (uint)offset);
    public static Instruction NoHandler() => Handler(0, 0);
    public static Instruction Throw(byte register) => Make(Opcode.Exc, (byte)ExcOp.Throw, register, 0, 0u);

    public Instruction WithImm32(int value) => this with { Word = (uint)Word | (ulong)(uint)value << 32 };

    public void AppendTo(List<byte> code)
    {
        Span<byte> b = stackalloc byte[16];
        BinaryPrimitives.WriteUInt64LittleEndian(b, Word);
        BinaryPrimitives.WriteUInt64LittleEndian(b[8..], Payload);
        code.AddRange(b[..Size]);
    }

    /// <summary>Reads the instruction at <paramref name="at"/>. False if the bytes do not suffice.</summary>
    public static bool TryRead(ReadOnlySpan<byte> code, int at, out Instruction result)
    {
        result = default;
        if (at < 0 || code.Length - at < 8)
            return false;
        result = new Instruction(BinaryPrimitives.ReadUInt64LittleEndian(code[at..]));
        if (result.Op != Opcode.Set)
            return true;
        if (code.Length - at < 16)
            return false;
        result = result with { Payload = BinaryPrimitives.ReadUInt64LittleEndian(code[(at + 8)..]) };
        return true;
    }

    /// <summary>Null if the VM would execute this instruction, otherwise the reason why not.</summary>
    public string? Problem()
    {
        Instruction self = this;
        bool T(int i) => self[i] is >= 1 and <= 11;
        string? Padding(params ReadOnlySpan<int> bytes)
        {
            foreach (int i in bytes)
                if (self[i] != 0)
                    return "non-zero padding";
            return null;
        }
        switch (Op)
        {
            case Opcode.Nop or Opcode.Halt: return Padding(1, 2, 3, 4, 5, 6, 7);
            case Opcode.Math2: return Isa.IsLegal((Math2Op)this[1], (DType)this[2]) ? Padding(6, 7) : "illegal operation for the data type";
            case Opcode.Math1: return Isa.IsLegal((Math1Op)this[1], (DType)this[2]) ? Padding(5, 6, 7) : "illegal operation for the data type";
            case Opcode.Cvt: return T(1) && T(2) ? Padding(5, 6, 7) : "illegal conversion";
            case Opcode.Cmp: return this[1] is >= 1 and <= 6 && T(2) ? Padding(6, 7) : "illegal comparison";
            case Opcode.Mov or Opcode.Alloc: return Padding(3, 4, 5, 6, 7);
            case Opcode.Set: return this[2] > 8 ? "immediate length above 8" : this[2] < 8 && Payload >> (8 * this[2]) != 0 ? "non-zero padding" : Padding(3, 4, 5, 6, 7);
            case Opcode.LoadSym: return Padding(2, 3);
            case Opcode.Load or Opcode.Store: return T(1) ? Padding(6, 7) : "invalid data type";
            case Opcode.Free or Opcode.Ret: return Padding(2, 3, 4, 5, 6, 7);
            case Opcode.MemCpy or Opcode.Realloc: return Padding(4, 5, 6, 7);
            case Opcode.Jmp: return Padding(1, 2, 3);
            case Opcode.JmpIf: return this[2] > 1 ? "invert is neither 0 nor 1" : Padding(3);
            case Opcode.CallSym: return this[1] > 16 ? "more than 16 direct arguments" : Padding(3);
            case Opcode.CallPtr: return this[1] > 16 ? "more than 16 direct arguments" : Padding(4, 5, 6, 7);
            case Opcode.Syscall: return this[1] > 16 ? "more than 16 direct arguments" : Namespace == 0 ? "syscall namespace 0" : Padding(3);
            case Opcode.SyscallT: return Padding(2, 3);
            case Opcode.SyscallR: return this[1] > 16 ? "more than 16 direct arguments" : Padding(5, 6, 7);
            case Opcode.SyscallRT: return Padding(4, 5, 6, 7);
            case Opcode.Exc:
                return (ExcOp)this[1] switch
                {
                    ExcOp.Handler => Imm32 != 0 ? Padding(3) : Padding(2, 3),
                    ExcOp.Throw => Padding(3, 4, 5, 6, 7),
                    _ => "unknown exception operation"
                };
            default: return $"unknown opcode 0x{(byte)Op:X2}";
        }
    }
}
