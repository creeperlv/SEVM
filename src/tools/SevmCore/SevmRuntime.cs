using sevmciltcore;

namespace System
{
    /// <summary>Called by generated code. The transpiler finds these methods by name.</summary>
    internal static class SevmRuntime
    {
        private static void Panic(string message)
        {
            sevmciltcore.Posix.Core.Panic(Memory.DataOf(message), message.Length);
        }

        internal static void FailFast(string message) => Panic(message ?? "");
        internal static void OutOfMemory() => Panic("System.OutOfMemoryException: Insufficient memory to continue the execution of the program.");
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

        /// <summary>The arguments of Main.</summary>
        internal static string[] Arguments()
        {
            string[] result = new string[(int)sevmciltcore.Posix.Core.ArgsCount()];
            for (int i = 0; i < result.Length; i++)
            {
                int length = (int)sevmciltcore.Posix.Core.ArgGet(i, default(MemPtr), 0);
                MemPtr s = String.Allocate(length);
                sevmciltcore.Posix.Core.ArgGet(i, s + 4, length);
                result[i] = Memory.AsString(s);
            }
            return result;
        }

        /// <summary>Handle of a native library.</summary>
        internal static ulong LoadLibrary(MemPtr name)
        {
            ulong library = Ffi.LoadLib(name);
            if (library == 0)
                Panic("System.DllNotFoundException: Unable to load shared library '" + SevmString.FromCStr(name) + "'.");
            return library;
        }

        /// <summary>Handle of a function in it.</summary>
        internal static ulong BindFunction(ulong library, MemPtr name, int result, MemPtr parameters)
        {
            ulong function = Ffi.BindFn(library, name, result, parameters);
            if (function == 0)
                Panic("System.EntryPointNotFoundException: Unable to find an entry point named '" + SevmString.FromCStr(name) + "' in a shared library.");
            return function;
        }
    }

    internal static class Ffi
    {
        [SevmSyscall(0x0010, 0x01)] public static extern ulong LoadLib(MemPtr name);
        [SevmSyscall(0x0010, 0x02)] public static extern ulong BindFn(ulong library, MemPtr name, int result, MemPtr parameters);
    }
}
