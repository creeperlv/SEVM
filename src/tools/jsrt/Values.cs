// The form of values, as in docs/Tools/JSCompiler.md. Code keeps them in ulong variables:
// the collector finds references in registers by itself. In memory, they need [SevmTagged].
using System;
using sevmciltcore;

namespace Js
{
    /// <summary>A value in an array or a variable in memory.</summary>
    public struct Value { [SevmTagged] public ulong V; }

    public static partial class Rt
    {
        /* Numbers are below the first of these. */
        public const ulong Undefined = 0xFFF9000000000000, Null = Undefined | 1, False = Undefined | 2, True = Undefined | 3;
        public const ulong Exception = 0xFFFA000000000000, Uninit = Exception | 1, Hole = Exception | 2;
        /* The high 16 bits of references. */
        public const uint StringTag = 0xFFFC, ObjectTag = 0xFFFD, SymbolTag = 0xFFFE, BlockTag = 0xFFFF;
        public const ulong FirstReference = (ulong)StringTag << 48;
        public const ulong CanonicalNaN = 0x7FF8000000000000;

        [SevmReinterpret] public static extern Str AsStr(ulong pointer);
        [SevmReinterpret] public static extern Obj AsObj(ulong pointer);
        [SevmReinterpret] public static extern Sym AsSym(ulong pointer);
        [SevmReinterpret] public static extern Str ToStr(MemPtr pointer);
        [SevmReinterpret] private static extern ulong Bits(Str s);
        [SevmReinterpret] private static extern ulong Bits(Obj o);
        [SevmReinterpret] private static extern ulong Bits(Sym s);

        public static ulong Of(Str s) => (ulong)StringTag << 48 | Bits(s) >> 32;
        public static ulong Of(Obj o) => (ulong)ObjectTag << 48 | Bits(o) >> 32;
        public static ulong Of(Sym s) => (ulong)SymbolTag << 48 | Bits(s) >> 32;
        public static ulong Of(bool b) => b ? True : False;
        /// <summary>For a number that arithmetic or a conversion made, so that its NaN is a normal one.</summary>
        public static ulong Of(double d) => MathOps.BitsOf(d);
        public static ulong Of(int i) => MathOps.BitsOf((double)i);
        public static ulong Of(uint i) => MathOps.BitsOf((double)i);
        /// <summary>For a number from outside, whose NaN can have any bits.</summary>
        public static ulong Clean(double d) => Double.IsNaN(d) ? CanonicalNaN : MathOps.BitsOf(d);
        public static ulong Of(string s) => Of(FromText(s));

        public static bool IsNumber(ulong v) => v < Undefined;
        public static bool IsString(ulong v) => v >> 48 == StringTag;
        public static bool IsObject(ulong v) => v >> 48 == ObjectTag;
        public static bool IsSymbol(ulong v) => v >> 48 == SymbolTag;
        public static bool IsNullish(ulong v) => (v & ~1UL) == Undefined;

        /// <summary>The text of an error that has no name in JavaScript.</summary>
        public static void OutOfMemory() => Fail("out of memory");

        [SevmSyscall(0x0001, 0x02)] private static extern long Panic(MemPtr text, long length);
        /// <summary>Ends the program.</summary>
        public static void Fail(string message) => Panic(Memory.DataOf(message), message.Length);
    }

    /// <summary>A symbol. Private names of classes are symbols too.</summary>
    /* An object, so that compiled code can look at the fields of one without a test for symbols. */
    public class Sym : Obj
    {
        [SevmTagged] public ulong Description;
        public bool IsPrivate;
    }
}
