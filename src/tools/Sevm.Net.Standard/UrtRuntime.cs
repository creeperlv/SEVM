using sevmciltcore;
using Sevm.Net.Standard.Posix;

namespace System
{
    /// <summary>Called by generated code. The transpiler finds these methods by name.</summary>
    internal static class UrtRuntime
    {
        internal static void FailFast(string message)
        {
            message = message ?? "";
            Core.Panic(Memory.DataOf(message), message.Length);
        }

        internal static void ArgumentNull(string name) => throw new ArgumentNullException(name);
        internal static void ArgumentOutOfRange(string name) => throw new ArgumentOutOfRangeException(name);
        internal static void OutOfMemory() => throw new OutOfMemoryException();

        /// <summary>The address that stands for an object. The transpiler takes the method of SevmRuntime.</summary>
        [SevmIntrinsic] internal static extern ulong Identity(MemPtr o);

        /// <summary>A block that the caller releases.</summary>
        internal static MemPtr Allocate(ulong size)
        {
            MemPtr p = Memory.Alloc(size);
            if (Memory.IsNull(p))
                OutOfMemory();
            return p;
        }

        /// <summary>A string with room for this many bytes. Its text starts at offset 4.</summary>
        internal static MemPtr AllocateString(int length)
        {
            MemPtr s = Memory.AllocData((ulong)length + 5);
            if (Memory.IsNull(s))
                OutOfMemory();
            Memory.Store(s, length);
            return s;
        }

        /// <summary>The arguments of Main.</summary>
        internal static string[] Arguments()
        {
            string[] result = new string[(int)Core.ArgsCount()];
            for (int i = 0; i < result.Length; i++)
            {
                int length = (int)Core.ArgGet(i, default(MemPtr), 0);
                MemPtr s = AllocateString(length);
                Core.ArgGet(i, s + 4, length);
                result[i] = Memory.AsString(s);
            }
            return result;
        }

        internal static void WaitForMain(Threading.Tasks.Task main) => main.GetAwaiter().GetResult();
        internal static int WaitForMainCode(Threading.Tasks.Task<int> main) => main.GetAwaiter().GetResult();

        /// <summary>Called after Main, if the program can start threads: only those in the background end with it.</summary>
        internal static long WaitForThreads(long exitCode)
        {
            Threading.Thread.WaitForOthers();
            return exitCode;
        }

        /// <summary>Handle of a native library.</summary>
        internal static ulong LoadLibrary(MemPtr name)
        {
            ulong library = Ffi.LoadLib(name);
            if (library == 0)
                throw new DllNotFoundException("Unable to load shared library '" + SevmString.FromCStr(name) + "'.");
            return library;
        }

        /// <summary>Handle of a function in it.</summary>
        internal static ulong BindFunction(ulong library, MemPtr name, int result, MemPtr parameters)
        {
            ulong function = Ffi.BindFn(library, name, result, parameters);
            if (function == 0)
                throw new EntryPointNotFoundException("Unable to find an entry point named '" + SevmString.FromCStr(name) + "' in a shared library.");
            return function;
        }
    }

    internal static class Ffi
    {
        [SevmSyscall(0x0010, 0x01)] public static extern ulong LoadLib(MemPtr name);
        [SevmSyscall(0x0010, 0x02)] public static extern ulong BindFn(ulong library, MemPtr name, int result, MemPtr parameters);
    }
}
