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

        /// <summary>null or an empty value removes the variable.</summary>
        public static void SetEnvironmentVariable(string variable, string value)
        {
            if (variable == null)
                UrtRuntime.ArgumentNull("variable");
            long result = String.IsNullOrEmpty(value) ? Process.Unsetenv(variable) : Process.Setenv(variable, value);
            if (result < 0)
                FailFast("System.ArgumentException: The name of the variable is not valid. (Parameter 'variable')");
        }

        public static string CurrentDirectory
        {
            get => IO.Directory.GetCurrentDirectory();
            set => IO.Directory.SetCurrentDirectory(value);
        }

        /// <summary>Milliseconds of a clock that never goes back.</summary>
        public static long TickCount64 => Diagnostics.Stopwatch.GetTimestamp() / 1000000;
        public static int TickCount => (int)TickCount64;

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
