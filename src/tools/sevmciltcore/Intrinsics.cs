// Also compiled into SevmCore, as internal types. The transpiler generates the code.
namespace sevmciltcore
{
    /// <summary>An address in VM memory: the id of a block and an offset. Not a native pointer.</summary>
#if SEVMCORE
    internal
#else
    public
#endif
    struct MemPtr
    {
        [SevmIntrinsic] public static extern explicit operator ulong(MemPtr p);
        [SevmIntrinsic] public static extern explicit operator MemPtr(ulong value);
        [SevmIntrinsic] public static extern MemPtr operator +(MemPtr p, long offset);
        [SevmIntrinsic] public static extern MemPtr operator -(MemPtr p, long offset);
    }

    /// <summary>Raw memory. Accesses outside of a block trap.</summary>
#if SEVMCORE
    internal
#else
    public
#endif
    static class Memory
    {
        /// <summary>Zeroed memory, or null if there is none left.</summary>
        [SevmIntrinsic] public static extern MemPtr Alloc(ulong size);
        /// <summary>Like Alloc, for strings and other objects without references. The garbage collector
        /// releases it, if the program uses one.</summary>
        [SevmIntrinsic] public static extern MemPtr AllocData(ulong size);
        /// <summary>An object with a layout, see docs/Tools/GarbageCollector.md. Only for programs with the garbage collector.</summary>
        [SevmIntrinsic] public static extern MemPtr AllocArray(ulong size, MemPtr layout);
        [SevmIntrinsic] public static extern MemPtr Realloc(MemPtr p, ulong size);
        [SevmIntrinsic] public static extern void Free(MemPtr p);
        /// <summary>Releases an object, array or string now. Without the garbage collector, this is the only way.
        /// String literals cannot be released.</summary>
        [SevmIntrinsic] public static extern void Free(object o);
        /// <summary>The ranges may overlap.</summary>
        [SevmIntrinsic] public static extern void Copy(MemPtr from, MemPtr to, ulong length);
        [SevmIntrinsic] public static extern bool IsNull(MemPtr p);

        [SevmIntrinsic] public static extern MemPtr AddressOf(object o);
        /// <summary>Address of the first byte. A NUL follows the last one.</summary>
        [SevmIntrinsic] public static extern MemPtr DataOf(string s);
        /// <summary>Address of the first element.</summary>
        [SevmIntrinsic] public static extern MemPtr DataOf(System.Array a);
        /// <summary>Treats memory as a string: uint length in bytes, UTF-8, NUL.</summary>
        [SevmIntrinsic] public static extern string AsString(MemPtr p);

        /// <summary>Address of a method with [SevmExport], for syscalls that call back.
        /// The name must be a literal.</summary>
        [SevmIntrinsic] public static extern MemPtr FunctionAddress(string exportName);

        [SevmIntrinsic] public static extern sbyte LoadSByte(MemPtr p);
        [SevmIntrinsic] public static extern short LoadInt16(MemPtr p);
        [SevmIntrinsic] public static extern int LoadInt32(MemPtr p);
        [SevmIntrinsic] public static extern long LoadInt64(MemPtr p);
        [SevmIntrinsic] public static extern byte LoadByte(MemPtr p);
        [SevmIntrinsic] public static extern ushort LoadUInt16(MemPtr p);
        [SevmIntrinsic] public static extern uint LoadUInt32(MemPtr p);
        [SevmIntrinsic] public static extern ulong LoadUInt64(MemPtr p);
        [SevmIntrinsic] public static extern float LoadSingle(MemPtr p);
        [SevmIntrinsic] public static extern double LoadDouble(MemPtr p);
        [SevmIntrinsic] public static extern MemPtr LoadMemPtr(MemPtr p);

        [SevmIntrinsic] public static extern void Store(MemPtr p, sbyte value);
        [SevmIntrinsic] public static extern void Store(MemPtr p, short value);
        [SevmIntrinsic] public static extern void Store(MemPtr p, int value);
        [SevmIntrinsic] public static extern void Store(MemPtr p, long value);
        [SevmIntrinsic] public static extern void Store(MemPtr p, byte value);
        [SevmIntrinsic] public static extern void Store(MemPtr p, ushort value);
        [SevmIntrinsic] public static extern void Store(MemPtr p, uint value);
        [SevmIntrinsic] public static extern void Store(MemPtr p, ulong value);
        [SevmIntrinsic] public static extern void Store(MemPtr p, float value);
        [SevmIntrinsic] public static extern void Store(MemPtr p, double value);
        [SevmIntrinsic] public static extern void Store(MemPtr p, MemPtr value);
    }

    /// <summary>Math instructions of the VM.</summary>
#if SEVMCORE
    internal
#else
    public
#endif
    static class MathOps
    {
        [SevmIntrinsic] public static extern double Abs(double x);
        [SevmIntrinsic] public static extern double Sqrt(double x);
        [SevmIntrinsic] public static extern double Sin(double x);
        [SevmIntrinsic] public static extern double Cos(double x);
        [SevmIntrinsic] public static extern double Tan(double x);
        [SevmIntrinsic] public static extern double Floor(double x);
        [SevmIntrinsic] public static extern double Ceiling(double x);
        [SevmIntrinsic] public static extern double Round(double x);
        [SevmIntrinsic] public static extern double Pow(double x, double y);
        [SevmIntrinsic] public static extern double Atan2(double y, double x);
        [SevmIntrinsic] public static extern float Abs(float x);
        [SevmIntrinsic] public static extern float Sqrt(float x);
        [SevmIntrinsic] public static extern float Sin(float x);
        [SevmIntrinsic] public static extern float Cos(float x);
        [SevmIntrinsic] public static extern float Tan(float x);
        [SevmIntrinsic] public static extern float Floor(float x);
        [SevmIntrinsic] public static extern float Ceiling(float x);
        [SevmIntrinsic] public static extern float Round(float x);
        [SevmIntrinsic] public static extern float Pow(float x, float y);
        [SevmIntrinsic] public static extern float Atan2(float y, float x);
        [SevmIntrinsic] public static extern ulong BitsOf(double x);
        [SevmIntrinsic] public static extern uint BitsOf(float x);
        [SevmIntrinsic] public static extern double DoubleOf(ulong bits);
        [SevmIntrinsic] public static extern float SingleOf(uint bits);
    }

    /// <summary>Text between SEVM and C conventions.</summary>
#if SEVMCORE
    internal
#else
    public
#endif
    static class SevmString
    {
        /// <summary>Copies NUL-terminated UTF-8 text.</summary>
        public static string FromCStr(MemPtr cstr)
        {
            if (Memory.IsNull(cstr))
                return null;
            int length = 0;
            while (Memory.LoadByte(cstr + length) != 0)
                length++;
            return FromBytes(cstr, length);
        }

        /// <summary>Copies UTF-8 text.</summary>
        public static string FromBytes(MemPtr p, int length)
        {
            MemPtr s = Memory.AllocData((ulong)length + 5);
            Memory.Store(s, length);
            Memory.Copy(p, s + 4, (ulong)length);
            return Memory.AsString(s);
        }

        /// <summary>The NUL-terminated text of a string, without a copy.</summary>
        public static MemPtr AsCStr(string s)
        {
            return s == null ? default(MemPtr) : Memory.DataOf(s);
        }
    }
}
