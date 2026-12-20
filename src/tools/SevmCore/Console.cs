using sevmciltcore;
using sevmciltcore.Posix;

namespace System.IO
{
    /// <summary>Writes text to a descriptor, without a buffer.</summary>
    public class TextWriter
    {
        private readonly int fd;

        internal TextWriter(int fd) { this.fd = fd; }

        private void WriteBytes(MemPtr p, long length)
        {
            while (length > 0)
            {
                long n = Io.Write(fd, p, length);
                if (n == -Errno.EINTR || n == -Errno.EAGAIN)
                    continue;
                if (n < 0)
                    return; /* like .NET, which ignores a closed output */
                p = p + n;
                length -= n;
            }
        }

        public void Write(string value)
        {
            if (value != null)
                WriteBytes(Memory.DataOf(value), value.Length);
        }

        /* One call for text and line break, so that lines of several threads do not mix. */
        public void WriteLine(string value)
        {
            int length = value == null ? 0 : value.Length;
            MemPtr line = Memory.Alloc((ulong)length + 1);
            if (length != 0)
                Memory.Copy(Memory.DataOf(value), line, (ulong)length);
            Memory.Store(line + length, (byte)'\n');
            WriteBytes(line, length + 1);
            Memory.Free(line);
        }

        public void WriteLine() => WriteLine((string)null);
        public void Write(object value) { if (value != null) Write(value.ToString()); }
        public void WriteLine(object value) => WriteLine(value == null ? null : value.ToString());
        public void Write(bool value) => Write(value ? "True" : "False");
        public void WriteLine(bool value) => WriteLine(value ? "True" : "False");

        public void Write(char value)
        {
            string s = value.ToString();
            Write(s);
            Memory.Free(s);
        }

        public void WriteLine(char value)
        {
            string s = value.ToString();
            WriteLine(s);
            Memory.Free(s);
        }

        public void Write(int value)
        {
            string s = value.ToString();
            Write(s);
            Memory.Free(s);
        }

        public void WriteLine(int value)
        {
            string s = value.ToString();
            WriteLine(s);
            Memory.Free(s);
        }

        public void Write(uint value)
        {
            string s = value.ToString();
            Write(s);
            Memory.Free(s);
        }

        public void WriteLine(uint value)
        {
            string s = value.ToString();
            WriteLine(s);
            Memory.Free(s);
        }

        public void Write(long value)
        {
            string s = value.ToString();
            Write(s);
            Memory.Free(s);
        }

        public void WriteLine(long value)
        {
            string s = value.ToString();
            WriteLine(s);
            Memory.Free(s);
        }

        public void Write(ulong value)
        {
            string s = value.ToString();
            Write(s);
            Memory.Free(s);
        }

        public void WriteLine(ulong value)
        {
            string s = value.ToString();
            WriteLine(s);
            Memory.Free(s);
        }
    }
}

namespace System
{
    public static class Console
    {
        public static IO.TextWriter Out { get; } = new IO.TextWriter(1);
        public static IO.TextWriter Error { get; } = new IO.TextWriter(2);

        public static void Write(string value) => Out.Write(value);
        public static void WriteLine(string value) => Out.WriteLine(value);
        public static void Write(object value) => Out.Write(value);
        public static void WriteLine(object value) => Out.WriteLine(value);
        public static void Write(bool value) => Out.Write(value);
        public static void WriteLine(bool value) => Out.WriteLine(value);
        public static void Write(char value) => Out.Write(value);
        public static void WriteLine(char value) => Out.WriteLine(value);
        public static void Write(int value) => Out.Write(value);
        public static void WriteLine(int value) => Out.WriteLine(value);
        public static void Write(uint value) => Out.Write(value);
        public static void WriteLine(uint value) => Out.WriteLine(value);
        public static void Write(long value) => Out.Write(value);
        public static void WriteLine(long value) => Out.WriteLine(value);
        public static void Write(ulong value) => Out.Write(value);
        public static void WriteLine(ulong value) => Out.WriteLine(value);
        public static void WriteLine() => Out.WriteLine();

        private static MemPtr buffer;
        private static int position, available;
        private static bool afterReturn;

        /// <summary>The next byte of standard input, or -1 at the end.</summary>
        public static int Read()
        {
            int c = Next();
            if (afterReturn)
            {
                /* The rest of a line end that ReadLine found. */
                afterReturn = false;
                if (c == '\n')
                    c = Next();
            }
            return c;
        }

        private static int Next()
        {
            if (position == available)
            {
                if (Memory.IsNull(buffer))
                    buffer = Memory.Alloc(4096);
                long n;
                do
                    n = Io.Read(0, buffer, 4096);
                while (n == -Errno.EINTR);
                position = 0;
                available = n > 0 ? (int)n : 0;
                if (available == 0)
                    return -1;
            }
            return Memory.LoadByte(buffer + position++);
        }

        /// <summary>A line without its end (CR, LF or both), or null at the end of the input.</summary>
        public static string ReadLine()
        {
            int capacity = 64, length = 0, c = Read();
            if (c < 0)
                return null;
            MemPtr line = Memory.Alloc((ulong)capacity);
            for (; c >= 0 && c != '\n' && c != '\r'; c = Read())
            {
                if (length == capacity)
                {
                    capacity *= 2;
                    line = Memory.Realloc(line, (ulong)capacity);
                }
                Memory.Store(line + length++, (byte)c);
            }
            afterReturn = c == '\r';
            string result = SevmString.FromBytes(line, length);
            Memory.Free(line);
            return result;
        }
    }

    public static class Environment
    {
        /// <summary>The same on every platform, because a module does not know its platform.</summary>
        public static string NewLine => "\n";
        public static int ProcessorCount => (int)Info.CpuCount();
        public static int ProcessId => (int)Process.Getpid();

        public static void Exit(int exitCode) => Core.Exit(exitCode);
        public static void FailFast(string message) => SevmRuntime.FailFast(message);

        public static string GetEnvironmentVariable(string variable)
        {
            if (variable == null)
                SevmRuntime.ArgumentNull("variable");
            long length = Process.Getenv(variable, default(MemPtr), 0);
            if (length < 0)
                return null;
            MemPtr s = String.Allocate((int)length);
            Process.Getenv(variable, s + 4, length);
            return Memory.AsString(s);
        }

        /// <summary>The first one is empty, where .NET has the path of the program.</summary>
        public static string[] GetCommandLineArgs()
        {
            string[] args = SevmRuntime.Arguments(), result = new string[args.Length + 1];
            result[0] = "";
            for (int i = 0; i < args.Length; i++)
                result[i + 1] = args[i];
            Memory.Free(args);
            return result;
        }
    }

    public static class BitConverter
    {
        public static long DoubleToInt64Bits(double value) => (long)MathOps.BitsOf(value);
        public static double Int64BitsToDouble(long value) => MathOps.DoubleOf((ulong)value);
        public static int SingleToInt32Bits(float value) => (int)MathOps.BitsOf(value);
        public static float Int32BitsToSingle(int value) => MathOps.SingleOf((uint)value);
    }
}
