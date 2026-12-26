using System.Threading.Tasks;
using sevmciltcore;

namespace System.IO
{
    internal sealed class ByteBuffer
    {
        private byte[] bytes = new byte[128];
        private int length;

        internal void Add(int value)
        {
            if (length == bytes.Length)
            {
                byte[] old = bytes;
                bytes = new byte[length * 2];
                Memory.Copy(Memory.DataOf(old), Memory.DataOf(bytes), (ulong)length);
                Memory.Free(old);
            }
            bytes[length++] = (byte)value;
        }

        /// <summary>The text. The buffer cannot be used after this.</summary>
        internal string Take()
        {
            string result = SevmString.FromBytes(Memory.DataOf(bytes), length);
            Memory.Free(bytes);
            Memory.Free(this);
            return result;
        }
    }

    /// <summary>Read and Peek give bytes of UTF-8 text, which equals .NET for ASCII text only.</summary>
    public abstract class TextReader : IDisposable
    {
        /// <summary>-1 at the end.</summary>
        public virtual int Read() => -1;
        public virtual int Peek() => -1;

        /// <summary>A line without its end (CR, LF or both), or null at the end of the text.</summary>
        public virtual string ReadLine()
        {
            int c = Read();
            if (c < 0)
                return null;
            ByteBuffer line = new ByteBuffer();
            for (; c >= 0 && c != '\n' && c != '\r'; c = Read())
                line.Add(c);
            if (c == '\r')
                SkipLineFeed();
            return line.Take();
        }

        /* Terminals must not wait for a second character after a return, so StreamReader does this later. */
        internal virtual void SkipLineFeed()
        {
            if (Peek() == '\n')
                Read();
        }

        public virtual string ReadToEnd()
        {
            ByteBuffer text = new ByteBuffer();
            for (int c = Read(); c >= 0; c = Read())
                text.Add(c);
            return text.Take();
        }

        public virtual Task<string> ReadLineAsync() => Task.Run(() => ReadLine());
        public virtual Task<string> ReadToEndAsync() => Task.Run(() => ReadToEnd());
        public virtual void Close() => Dispose(true);
        public void Dispose() => Close();
        protected virtual void Dispose(bool disposing) { }
    }

    public class StringReader : TextReader
    {
        private readonly string text;
        private int position;

        public StringReader(string s)
        {
            if (s == null)
                UrtRuntime.ArgumentNull("s");
            text = s;
        }

        public override int Read() => position < text.Length ? text[position++] : -1;
        public override int Peek() => position < text.Length ? text[position] : -1;
    }

    /// <summary>UTF-8 text, with or without a byte order mark.</summary>
    public class StreamReader : TextReader
    {
        private readonly byte[] buffer = new byte[4096];
        private int position, available;
        private bool started, afterReturn;

        public Stream BaseStream { get; }

        public StreamReader(Stream stream)
        {
            if (stream == null)
                UrtRuntime.ArgumentNull("stream");
            BaseStream = stream;
        }

        public StreamReader(string path) : this(new FileStream(path, FileMode.Open, FileAccess.Read)) { }

        private bool Fill()
        {
            if (position != available)
                return true;
            position = 0;
            available = 0;
            available = BaseStream.Read(buffer, 0, buffer.Length);
            if (!started && available != 0)
            {
                started = true;
                if (buffer[0] == 0xEF)
                {
                    while (available < 3)
                    {
                        int n = BaseStream.Read(buffer, available, buffer.Length - available);
                        if (n == 0)
                            break;
                        available += n;
                    }
                    if (available >= 3 && buffer[1] == 0xBB && buffer[2] == 0xBF)
                    {
                        position = 3;
                        return Fill();
                    }
                }
            }
            return available != 0;
        }

        /* The rest of a line end that ReadLine found. */
        private bool Next()
        {
            if (afterReturn)
            {
                if (!Fill())
                    return false;
                afterReturn = false;
                if (buffer[position] == '\n')
                    position++;
            }
            return Fill();
        }

        internal override void SkipLineFeed() => afterReturn = true;
        public override int Read() => Next() ? buffer[position++] : -1;
        public override int Peek() => Next() ? buffer[position] : -1;
        public bool EndOfStream => !Next();

        protected override void Dispose(bool disposing) => BaseStream.Close();
    }
}
