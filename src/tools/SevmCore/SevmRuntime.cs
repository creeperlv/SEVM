using sevmciltcore;

namespace System
{
    /// <summary>Called by generated code. The transpiler finds these methods by name.</summary>
    internal static partial class SevmRuntime
    {
        /* The only syscall of SevmCore. sevm-urt has it, and other hosts can provide it to get the
         * message. In a host without it, the syscall itself traps, so the call ends in any case. */
        [SevmSyscall(0x0001, 0x02)] private static extern long Panic(MemPtr text, long length);

        private static void Panic(string message) => Panic(Memory.DataOf(message), message.Length);

        internal static void FailFast(string message) => Panic(message ?? "");
        internal static void OutOfMemory() => Panic("System.OutOfMemoryException: Insufficient memory to continue the execution of the program.");
        /// <summary>At the start of a program that needs the collector inside the VM.</summary>
        internal static void NoCollector() => Panic("System.NotSupportedException: This program needs a host with the garbage collector of the VM.");
        internal static void IndexOutOfRange() => Panic("System.IndexOutOfRangeException: Index was outside the bounds of the array.");
        internal static void ArgumentNull(string name) => Panic("System.ArgumentNullException: Value cannot be null. (Parameter '" + name + "')");
        internal static void ArgumentOutOfRange(string name) => Panic("System.ArgumentOutOfRangeException: Specified argument was out of the range of valid values. (Parameter '" + name + "')");

        /// <summary>uint length, then the elements.</summary>
        internal static MemPtr NewArray(int length, uint elementSize)
        {
            if (length < 0)
                Panic("System.OverflowException: Arithmetic operation resulted in an overflow.");
            MemPtr a = Memory.Alloc((ulong)length * elementSize + 4);
            if (Memory.IsNull(a))
                OutOfMemory();
            Memory.Store(a, length);
            return a;
        }

        /// <summary>The same with the garbage collector.</summary>
        internal static MemPtr NewCollectedArray(int length, uint elementSize, MemPtr layout)
        {
            if (length < 0)
                Panic("System.OverflowException: Arithmetic operation resulted in an overflow.");
            MemPtr a = Memory.AllocArray((ulong)length * elementSize + 4, layout);
            if (Memory.IsNull(a))
                OutOfMemory();
            Memory.Store(a, length);
            return a;
        }

        /// <summary>The hash of a UTF-16 string that the C# compiler uses for `switch`.</summary>
        internal static uint ComputeStringHash(string s)
        {
            uint hash = 0;
            if (s == null)
                return hash;
            hash = 2166136261;
            for (int i = 0; i < s.Length;)
            {
                uint c = s[i++];
                int more = c < 0xC0 ? 0 : c < 0xE0 ? 1 : c < 0xF0 ? 2 : 3;
                if (more > 0)
                    c &= 0x3Fu >> more;
                for (; more > 0 && i < s.Length; more--)
                    c = c << 6 | (uint)(s[i++] & 0x3F);
                if (c >= 0x10000)
                {
                    hash = (hash ^ (0xD7C0 + (c >> 10))) * 16777619;
                    c = 0xDC00 | (c & 0x3FF);
                }
                hash = (hash ^ c) * 16777619;
            }
            return hash;
        }
    }
}
