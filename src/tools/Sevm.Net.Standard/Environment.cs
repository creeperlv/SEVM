using sevmciltcore;
using Sevm.Net.Standard.Posix;

namespace System
{
    public static class Environment
    {
        /// <summary>The same on every platform, because a module does not know its platform.</summary>
        public static string NewLine => "\n";
        public static int ProcessorCount => (int)Info.CpuCount();
        public static int ProcessId => (int)Process.Getpid();

        public static void Exit(int exitCode) => Core.Exit(exitCode);
        public static void FailFast(string message) => UrtRuntime.FailFast(message);

        public static string GetEnvironmentVariable(string variable)
        {
            if (variable == null)
                UrtRuntime.ArgumentNull("variable");
            long length = Process.Getenv(variable, default(MemPtr), 0);
            if (length < 0)
                return null;
            MemPtr s = UrtRuntime.AllocateString((int)length);
            Process.Getenv(variable, s + 4, length);
            return Memory.AsString(s);
        }

        /// <summary>The first one is empty, where .NET has the path of the program.</summary>
        public static string[] GetCommandLineArgs()
        {
            string[] args = UrtRuntime.Arguments(), result = new string[args.Length + 1];
            result[0] = "";
            for (int i = 0; i < args.Length; i++)
                result[i + 1] = args[i];
            Memory.Free(args);
            return result;
        }
    }
}
