using System.Threading.Tasks;
using System.Text;
using sevmciltcore;

namespace System.IO
{
    /// <summary>A class for another target overrides Write(string), and everything else uses it.</summary>
    public abstract class TextWriter : IDisposable, IAsyncDisposable
    {
        /// <summary>"\n" on every platform, because a module does not know its platform.</summary>
        public virtual string NewLine { get; set; } = "\n";

        public virtual void Write(string value) { }

        /* One call for text and line break, so that lines of several threads do not mix. */
        public virtual void WriteLine(string value)
        {
            string line = String.IsNullOrEmpty(value) ? NewLine : value + NewLine;
            Write(line);
            if (!String.IsNullOrEmpty(value) && !String.IsNullOrEmpty(NewLine))
                Memory.Free(line);
        }

        private void WriteTemporary(string s)
        {
            Write(s);
            Memory.Free(s);
        }

        private void WriteLineTemporary(string s)
        {
            WriteLine(s);
            Memory.Free(s);
        }

        public void WriteLine() => WriteLine((string)null);
        public void Write(object value) { if (value != null) Write(value.ToString()); }
        public void WriteLine(object value) => WriteLine(value == null ? null : value.ToString());
        public void Write(bool value) => Write(value ? "True" : "False");
        public void WriteLine(bool value) => WriteLine(value ? "True" : "False");
        public void Write(char value) => WriteTemporary(value.ToString());
        public void WriteLine(char value) => WriteLineTemporary(value.ToString());
        public void Write(int value) => WriteTemporary(value.ToString());
        public void WriteLine(int value) => WriteLineTemporary(value.ToString());
        public void Write(uint value) => WriteTemporary(value.ToString());
        public void WriteLine(uint value) => WriteLineTemporary(value.ToString());
        public void Write(long value) => WriteTemporary(value.ToString());
        public void WriteLine(long value) => WriteLineTemporary(value.ToString());
        public void Write(ulong value) => WriteTemporary(value.ToString());
        public void WriteLine(ulong value) => WriteLineTemporary(value.ToString());

        public void Write(float value) => WriteTemporary(value.ToString());
        public void WriteLine(float value) => WriteLineTemporary(value.ToString());
        public void Write(double value) => WriteTemporary(value.ToString());
        public void WriteLine(double value) => WriteLineTemporary(value.ToString());
        public void Write(char[] buffer) => Write(new string(buffer));
        public void WriteLine(char[] buffer) => WriteLine(new string(buffer));
        public void Write(string format, params object[] arg) => Write(String.Format(format, arg));
        public void WriteLine(string format, params object[] arg) => WriteLine(String.Format(format, arg));
        public void Write(string format, object arg0) => Write(String.Format(format, arg0));
        public void WriteLine(string format, object arg0) => WriteLine(String.Format(format, arg0));
        public void Write(string format, object arg0, object arg1) => Write(String.Format(format, arg0, arg1));
        public void WriteLine(string format, object arg0, object arg1) => WriteLine(String.Format(format, arg0, arg1));

        public virtual Task WriteAsync(string value) => Task.Run(() => Write(value));
        public virtual Task WriteLineAsync(string value) => Task.Run(() => WriteLine(value));
        public Task WriteLineAsync() => WriteLineAsync(null);
        public virtual Task FlushAsync() => Task.Run(() => Flush());
        public virtual ValueTask DisposeAsync() => new ValueTask(Task.Run(() => Dispose()));
        public virtual void Flush() { }
        public virtual void Close() => Dispose(true);
        public void Dispose() => Close();
        protected virtual void Dispose(bool disposing) { }
    }

    public class StringWriter : TextWriter
    {
        private readonly StringBuilder text;

        public StringWriter() : this(new StringBuilder()) { }

        public StringWriter(StringBuilder sb)
        {
            if (sb == null)
                UrtRuntime.ArgumentNull("sb");
            text = sb;
        }

        public override void Write(string value) => text.Append(value);
        public virtual StringBuilder GetStringBuilder() => text;
        public override string ToString() => text.ToString();
    }

    /// <summary>Writes UTF-8 without a byte order mark. What is in the buffer reaches the stream with
    /// Flush or Close, and is lost without them.</summary>
    public class StreamWriter : TextWriter
    {
        private readonly byte[] buffer = new byte[4096];
        private int length;
        private bool autoFlush, closed;

        public Stream BaseStream { get; }

        public StreamWriter(Stream stream)
        {
            if (stream == null)
                UrtRuntime.ArgumentNull("stream");
            BaseStream = stream;
        }

        public StreamWriter(string path) : this(path, false) { }

        public StreamWriter(string path, bool append)
            : this(new FileStream(path, append ? FileMode.Append : FileMode.Create, FileAccess.Write)) { }

        public virtual bool AutoFlush
        {
            get => autoFlush;
            set
            {
                autoFlush = value;
                if (value)
                    Flush();
            }
        }

        private void FlushBuffer()
        {
            int n = length;
            length = 0;
            if (n != 0)
                BaseStream.Write(buffer, 0, n);
        }

        public override void Write(string value)
        {
            if (closed)
                IOError.Closed("Cannot write to a closed TextWriter.");
            int rest = value == null ? 0 : value.Length, at = 0;
            while (rest > 0)
            {
                if (length == buffer.Length)
                    FlushBuffer();
                int n = rest < buffer.Length - length ? rest : buffer.Length - length;
                Memory.Copy(Memory.DataOf(value) + at, Memory.DataOf(buffer) + length, (ulong)n);
                length += n;
                at += n;
                rest -= n;
            }
            if (autoFlush)
                Flush();
        }

        public override void Flush()
        {
            if (closed)
                IOError.Closed("Cannot write to a closed TextWriter.");
            FlushBuffer();
            BaseStream.Flush();
        }

        protected override void Dispose(bool disposing)
        {
            if (closed)
                return;
            try
            {
                Flush();
            }
            finally
            {
                closed = true;
                BaseStream.Close();
            }
        }
    }
}
