using System.IO;
using sevmciltcore;
using Sevm.Net.Standard.Posix;

namespace System
{
    /* Without a buffer. A closed output is ignored, like in .NET. */
    internal sealed class ConsoleWriter : TextWriter
    {
        private readonly int fd;

        internal ConsoleWriter(int fd) { this.fd = fd; }

        public override void Write(string value)
        {
            if (value == null)
                return;
            MemPtr p = Memory.DataOf(value);
            long length = value.Length;
            while (length > 0)
            {
                long n = Io.Write(fd, p, length);
                if (n == -Errno.EINTR || n == -Errno.EAGAIN)
                    continue;
                if (n < 0)
                    return;
                p = p + n;
                length -= n;
            }
        }
    }

    /* The input ends at an error, for example if the host gave none. */
    internal sealed class ConsoleStream : FileStream
    {
        internal ConsoleStream() : base(0, FileAccess.Read, "standard input") { }

        internal override int ReadInto(byte[] target, int offset, int count)
        {
            long n;
            do
                n = Io.Read(0, Memory.DataOf(target) + offset, count);
            while (n == -Errno.EINTR);
            return n > 0 ? (int)n : 0;
        }
    }

    public static class Console
    {
        public static TextWriter Out { get; private set; } = new ConsoleWriter(1);
        public static TextWriter Error { get; private set; } = new ConsoleWriter(2);

        /* Made when it is needed, because of its buffer. */
        private static TextReader input;
        public static TextReader In => input ?? (input = new StreamReader(new ConsoleStream()));

        public static void SetOut(TextWriter newOut) => Out = newOut;
        public static void SetError(TextWriter newError) => Error = newError;
        public static void SetIn(TextReader newIn) => input = newIn;
        public static Stream OpenStandardInput() => new ConsoleStream();
        public static Stream OpenStandardOutput() => new FileStream(1, FileAccess.Write, "standard output");
        public static Stream OpenStandardError() => new FileStream(2, FileAccess.Write, "standard error");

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
        public static void Write(float value) => Out.Write(value);
        public static void WriteLine(float value) => Out.WriteLine(value);
        public static void Write(double value) => Out.Write(value);
        public static void WriteLine(double value) => Out.WriteLine(value);
        public static void Write(char[] buffer) => Out.Write(buffer);
        public static void WriteLine(char[] buffer) => Out.WriteLine(buffer);
        public static void Write(string format, params object[] arg) => Out.Write(format, arg);
        public static void WriteLine(string format, params object[] arg) => Out.WriteLine(format, arg);
        public static void Write(string format, object arg0) => Out.Write(format, arg0);
        public static void WriteLine(string format, object arg0) => Out.WriteLine(format, arg0);
        public static void Write(string format, object arg0, object arg1) => Out.Write(format, arg0, arg1);
        public static void WriteLine(string format, object arg0, object arg1) => Out.WriteLine(format, arg0, arg1);
        public static void WriteLine() => Out.WriteLine();

        /// <summary>The next byte of the input, or -1 at the end.</summary>
        public static int Read() => In.Read();
        /// <summary>A line without its end (CR, LF or both), or null at the end of the input.</summary>
        public static string ReadLine() => In.ReadLine();
    }
}
