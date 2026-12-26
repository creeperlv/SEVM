using System.Threading;
using System.Threading.Tasks;
using sevmciltcore;
using Sevm.Net.Standard.Posix;

namespace System.IO
{
    public enum FileMode { CreateNew = 1, Create = 2, Open = 3, OpenOrCreate = 4, Truncate = 5, Append = 6 }

    [Flags]
    public enum FileAccess { Read = 1, Write = 2, ReadWrite = 3 }

    public enum SeekOrigin { Begin = 0, Current = 1, End = 2 }

    /// <summary>Close it when it is no longer needed, for example with `using`.</summary>
    /// <summary>The asynchronous methods run the others in the thread pool.</summary>
    public abstract class Stream : IDisposable, IAsyncDisposable
    {
        public abstract bool CanRead { get; }
        public abstract bool CanSeek { get; }
        public abstract bool CanWrite { get; }
        public abstract long Length { get; }
        public abstract long Position { get; set; }
        public abstract void Flush();
        /// <summary>The number of bytes, which can be less than count. 0 only at the end.</summary>
        public abstract int Read(byte[] buffer, int offset, int count);
        public abstract long Seek(long offset, SeekOrigin origin);
        public abstract void SetLength(long value);
        public abstract void Write(byte[] buffer, int offset, int count);

        public virtual int ReadByte()
        {
            byte[] one = new byte[1];
            int result = Read(one, 0, 1) == 0 ? -1 : one[0];
            Memory.Free(one);
            return result;
        }

        public virtual void WriteByte(byte value)
        {
            byte[] one = new byte[1];
            one[0] = value;
            Write(one, 0, 1);
            Memory.Free(one);
        }

        public void CopyTo(Stream destination) => CopyTo(destination, 16384);

        public virtual void CopyTo(Stream destination, int bufferSize)
        {
            if (destination == null)
                UrtRuntime.ArgumentNull("destination");
            if (bufferSize <= 0)
                UrtRuntime.ArgumentOutOfRange("bufferSize");
            byte[] buffer = new byte[bufferSize];
            try
            {
                for (int n = Read(buffer, 0, bufferSize); n != 0; n = Read(buffer, 0, bufferSize))
                    destination.Write(buffer, 0, n);
            }
            finally
            {
                Memory.Free(buffer);
            }
        }

        public Task<int> ReadAsync(byte[] buffer, int offset, int count) => ReadAsync(buffer, offset, count, CancellationToken.None);
        public virtual Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => Task.Run(() => Read(buffer, offset, count), cancellationToken);
        public Task WriteAsync(byte[] buffer, int offset, int count) => WriteAsync(buffer, offset, count, CancellationToken.None);
        public virtual Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => Task.Run(() => Write(buffer, offset, count), cancellationToken);
        public Task FlushAsync() => FlushAsync(CancellationToken.None);
        public virtual Task FlushAsync(CancellationToken cancellationToken) => Task.Run(() => Flush(), cancellationToken);
        public Task CopyToAsync(Stream destination) => CopyToAsync(destination, 16384, CancellationToken.None);
        public Task CopyToAsync(Stream destination, int bufferSize) => CopyToAsync(destination, bufferSize, CancellationToken.None);

        public virtual async Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken)
        {
            if (destination == null)
                UrtRuntime.ArgumentNull("destination");
            byte[] buffer = new byte[bufferSize];
            int n;
            while ((n = await ReadAsync(buffer, 0, buffer.Length, cancellationToken)) != 0)
                await destination.WriteAsync(buffer, 0, n, cancellationToken);
        }

        public virtual ValueTask DisposeAsync() => new ValueTask(Task.Run(() => Dispose()));
        public virtual void Close() => Dispose(true);
        public void Dispose() => Close();
        protected virtual void Dispose(bool disposing) { }
    }

    /// <summary>Reading has a buffer. Every Write reaches the file at once: use a StreamWriter for many small ones.</summary>
    public class FileStream : Stream
    {
        private int fd;
        private readonly FileAccess access;
        private const int BufferSize = 4096;
        private byte[] buffer; /* from the first small read on */
        private int position, available;

        public string Name { get; }

        internal FileStream(int fd, FileAccess access, string name)
        {
            this.fd = fd;
            this.access = access;
            Name = name;
        }

        public FileStream(string path, FileMode mode)
            : this(path, mode, mode == FileMode.Append ? FileAccess.Write : FileAccess.ReadWrite) { }

        public FileStream(string path, FileMode mode, FileAccess access)
        {
            if (path == null)
                UrtRuntime.ArgumentNull("path");
            if (mode < FileMode.CreateNew || mode > FileMode.Append)
                UrtRuntime.ArgumentOutOfRange("mode");
            if (access < FileAccess.Read || access > FileAccess.ReadWrite)
                UrtRuntime.ArgumentOutOfRange("access");
            if ((mode == FileMode.Append && access != FileAccess.Write)
                || (access == FileAccess.Read && (mode == FileMode.CreateNew || mode == FileMode.Create || mode == FileMode.Truncate)))
                throw new ArgumentException("This FileMode is invalid with this FileAccess.", "access");
            int flags = access == FileAccess.Read ? OpenFlags.RDONLY : access == FileAccess.Write ? OpenFlags.WRONLY : OpenFlags.RDWR;
            switch (mode)
            {
                case FileMode.CreateNew: flags |= OpenFlags.CREAT | OpenFlags.EXCL; break;
                case FileMode.Create: flags |= OpenFlags.CREAT | OpenFlags.TRUNC; break;
                case FileMode.OpenOrCreate: flags |= OpenFlags.CREAT; break;
                case FileMode.Truncate: flags |= OpenFlags.TRUNC; break;
                case FileMode.Append: flags |= OpenFlags.CREAT | OpenFlags.APPEND; break;
            }
            long result = Fs.Open(path, flags, 0x1B6 /* 0666 */);
            if (result < 0)
                IOError.Fail(path, result);
            fd = (int)result;
            this.access = access;
            Name = path;
            if (mode == FileMode.Append)
                Io.Lseek(fd, 0, Sevm.Net.Standard.Posix.Seek.END);
        }

        public override bool CanRead => fd >= 0 && (access & FileAccess.Read) != 0;
        public override bool CanWrite => fd >= 0 && (access & FileAccess.Write) != 0;
        public override bool CanSeek => fd >= 0 && Io.Lseek(fd, 0, Sevm.Net.Standard.Posix.Seek.CUR) >= 0;

        private long Check(long result)
        {
            if (result < 0)
                IOError.Fail(Name, result);
            return result;
        }

        private void CheckOpen()
        {
            if (fd < 0)
                IOError.Closed("Cannot access a closed file.");
        }

        public override long Length
        {
            get
            {
                CheckOpen();
                long here = Check(Io.Lseek(fd, 0, Sevm.Net.Standard.Posix.Seek.CUR));
                long end = Check(Io.Lseek(fd, 0, Sevm.Net.Standard.Posix.Seek.END));
                Check(Io.Lseek(fd, here, Sevm.Net.Standard.Posix.Seek.SET));
                return end;
            }
        }

        public override long Position
        {
            get
            {
                CheckOpen();
                return Check(Io.Lseek(fd, 0, Sevm.Net.Standard.Posix.Seek.CUR)) - (available - position);
            }
            set => Seek(value, SeekOrigin.Begin);
        }

        /* Gives up what was read ahead. */
        private void Synchronise()
        {
            CheckOpen();
            if (position != available)
                Check(Io.Lseek(fd, position - available, Sevm.Net.Standard.Posix.Seek.CUR));
            position = available = 0;
        }

        internal virtual int ReadInto(byte[] target, int offset, int count)
        {
            long n;
            do
                n = Io.Read(fd, Memory.DataOf(target) + offset, count);
            while (n == -Errno.EINTR);
            return (int)Check(n);
        }

        private bool Fill()
        {
            CheckOpen();
            if ((access & FileAccess.Read) == 0)
                IOError.NotSupported("reading");
            if (position == available)
            {
                if (buffer == null)
                    buffer = new byte[BufferSize];
                position = 0;
                available = 0; /* also if the next line throws */
                available = ReadInto(buffer, 0, buffer.Length);
            }
            return available != 0;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            IOError.CheckRange(buffer, offset, count);
            if (count == 0 || (position == available && count < BufferSize && !Fill()))
                return 0;
            if (position == available)
            {
                CheckOpen();
                if ((access & FileAccess.Read) == 0)
                    IOError.NotSupported("reading");
                return ReadInto(buffer, offset, count);
            }
            if (count > available - position)
                count = available - position;
            Memory.Copy(Memory.DataOf(this.buffer) + position, Memory.DataOf(buffer) + offset, (ulong)count);
            position += count;
            return count;
        }

        public override int ReadByte() => position != available || Fill() ? buffer[position++] : -1;

        internal void Write(MemPtr p, long count)
        {
            Synchronise();
            if ((access & FileAccess.Write) == 0)
                IOError.NotSupported("writing");
            while (count > 0)
            {
                long n = Io.Write(fd, p, count);
                if (n == -Errno.EINTR || n == -Errno.EAGAIN)
                    continue;
                Check(n);
                p = p + n;
                count -= n;
            }
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            IOError.CheckRange(buffer, offset, count);
            Write(Memory.DataOf(buffer) + offset, count);
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            Synchronise();
            return Check(Io.Lseek(fd, offset, (int)origin));
        }

        /// <summary>The position moves back to the new end if it was behind it.</summary>
        public override void SetLength(long value)
        {
            if (value < 0)
                UrtRuntime.ArgumentOutOfRange("value");
            long here = Seek(0, SeekOrigin.Current);
            Check(Io.Ftruncate(fd, value));
            if (here > value)
                Seek(0, SeekOrigin.End);
        }

        public override void Flush() => CheckOpen();

        /// <summary>With true, also waits until the content is on the disk.</summary>
        public virtual void Flush(bool flushToDisk)
        {
            Flush();
            if (flushToDisk)
                Check(Io.Fsync(fd));
        }

        protected override void Dispose(bool disposing)
        {
            if (fd < 0)
                return;
            int old = fd;
            fd = -1;
            position = available = 0;
            Check(Io.Close(old));
        }
    }

    public class MemoryStream : Stream
    {
        private byte[] buffer;
        private int position, length;
        private readonly bool expandable, writable;
        private bool closed;

        public MemoryStream() : this(0) { }

        public MemoryStream(int capacity)
        {
            if (capacity < 0)
                UrtRuntime.ArgumentOutOfRange("capacity");
            buffer = new byte[capacity];
            expandable = writable = true;
        }

        /// <summary>The stream uses this array and cannot become longer.</summary>
        public MemoryStream(byte[] buffer) : this(buffer, true) { }

        public MemoryStream(byte[] buffer, bool writable)
        {
            if (buffer == null)
                UrtRuntime.ArgumentNull("buffer");
            this.buffer = buffer;
            this.writable = writable;
            length = buffer.Length;
        }

        public override bool CanRead => !closed;
        public override bool CanSeek => !closed;
        public override bool CanWrite => !closed && writable;

        private void Check(bool write)
        {
            if (closed)
                IOError.Closed("Cannot access a closed Stream.");
            if (write && !writable)
                IOError.NotSupported("writing");
        }

        public override long Length
        {
            get
            {
                Check(false);
                return length;
            }
        }

        public override long Position
        {
            get
            {
                Check(false);
                return position;
            }
            set
            {
                Check(false);
                if (value < 0 || value > Int32.MaxValue)
                    UrtRuntime.ArgumentOutOfRange("value");
                position = (int)value;
            }
        }

        public virtual int Capacity => buffer.Length;
        public override void Flush() { }

        private void Reserve(int end)
        {
            if (end <= buffer.Length)
                return;
            if (!expandable)
                throw new NotSupportedException("Memory stream is not expandable.");
            int size = buffer.Length < 128 ? 256 : buffer.Length > Int32.MaxValue / 2 ? Int32.MaxValue : buffer.Length * 2;
            byte[] old = buffer, larger = new byte[size < end ? end : size];
            Memory.Copy(Memory.DataOf(old), Memory.DataOf(larger), (ulong)length);
            buffer = larger;
            Memory.Free(old);
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            IOError.CheckRange(buffer, offset, count);
            Check(false);
            if (position >= length)
                return 0;
            if (count > length - position)
                count = length - position;
            Memory.Copy(Memory.DataOf(this.buffer) + position, Memory.DataOf(buffer) + offset, (ulong)count);
            position += count;
            return count;
        }

        public override int ReadByte()
        {
            Check(false);
            return position < length ? buffer[position++] : -1;
        }

        /* Bytes behind the old end may be left from before SetLength. */
        private void Extend(int end)
        {
            Reserve(end);
            for (int i = length; i < end; i++)
                buffer[i] = 0;
            if (end > length)
                length = end;
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            IOError.CheckRange(buffer, offset, count);
            Check(true);
            if (count > Int32.MaxValue - position)
                throw new IOException("Stream was too long.");
            if (position > length)
                Extend(position);
            Reserve(position + count);
            Memory.Copy(Memory.DataOf(buffer) + offset, Memory.DataOf(this.buffer) + position, (ulong)count);
            position += count;
            if (position > length)
                length = position;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            Check(false);
            long from = origin == SeekOrigin.Begin ? 0 : origin == SeekOrigin.Current ? position : length;
            if (offset > Int32.MaxValue - from)
                UrtRuntime.ArgumentOutOfRange("offset");
            if (offset < -from)
                throw new IOException("An attempt was made to move the position before the beginning of the stream.");
            position = (int)(from + offset);
            return position;
        }

        public override void SetLength(long value)
        {
            if (value < 0 || value > Int32.MaxValue)
                UrtRuntime.ArgumentOutOfRange("value");
            Check(true);
            Extend((int)value);
            length = (int)value;
            if (position > length)
                position = length;
        }

        public virtual byte[] ToArray()
        {
            byte[] result = new byte[length];
            Memory.Copy(Memory.DataOf(buffer), Memory.DataOf(result), (ulong)length);
            return result;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            cancellationToken.IsCancellationRequested ? Task.FromCanceled<int>(cancellationToken) : Task.FromResult(Read(buffer, offset, count));

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
                return Task.FromCanceled(cancellationToken);
            Write(buffer, offset, count);
            return Task.CompletedTask;
        }

        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public virtual byte[] GetBuffer() => buffer;

        public virtual void WriteTo(Stream stream)
        {
            if (stream == null)
                UrtRuntime.ArgumentNull("stream");
            Check(false);
            stream.Write(buffer, 0, length);
        }

        protected override void Dispose(bool disposing) => closed = true;
    }
}
