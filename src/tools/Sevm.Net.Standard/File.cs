using sevmciltcore;
using Sevm.Net.Standard.Posix;

namespace System.IO
{
    /// <summary>Failures end the program; use Sevm.Net.Standard.Posix.Fs to handle them.</summary>
    public static class File
    {
        private static int OpenDescriptor(string path, int flags)
        {
            if (path == null)
                UrtRuntime.ArgumentNull("path");
            long fd = Fs.Open(path, flags, 0x1B6 /* 0666 */);
            if (fd < 0)
                IOError.Fail(path, fd);
            return (int)fd;
        }

        public static bool Exists(string path)
        {
            if (String.IsNullOrEmpty(path))
                return false;
            int type = TypeOf(path);
            return type != 0 && type != Sevm.Net.Standard.Posix.FileMode.DIR;
        }

        /// <summary>A constant of Posix.FileMode, or 0 if there is no such file.</summary>
        internal static int TypeOf(string path, bool follow = true)
        {
            MemPtr stat = Memory.Alloc(64);
            long result = follow ? Fs.Stat(path, stat) : Fs.Lstat(path, stat);
            int type = result == 0 ? Memory.LoadInt32(stat + 16) & Sevm.Net.Standard.Posix.FileMode.TYPE_MASK : 0;
            Memory.Free(stat);
            return type;
        }

        /* Content starts at offset 4 and is followed by zeros. */
        private static MemPtr Read(string path, out int length)
        {
            int fd = OpenDescriptor(path, OpenFlags.RDONLY);
            ulong capacity = 4096;
            MemPtr block = Memory.Alloc(capacity);
            long size = 0;
            for (;;)
            {
                if ((ulong)size + 5 >= capacity)
                {
                    capacity *= 2;
                    block = Memory.Realloc(block, capacity);
                    if (Memory.IsNull(block))
                        UrtRuntime.OutOfMemory();
                }
                long n = Io.Read(fd, block + 4 + size, (long)capacity - size - 5);
                if (n == 0)
                    break;
                if (n < 0)
                    IOError.Fail(path, n);
                size += n;
            }
            Io.Close(fd);
            if (size > Int32.MaxValue)
                Environment.FailFast("System.IO.IOException: The file is too long.");
            length = (int)size;
            return block;
        }

        private static void Write(string path, MemPtr p, long length, int how = OpenFlags.TRUNC)
        {
            int fd = OpenDescriptor(path, OpenFlags.WRONLY | OpenFlags.CREAT | how);
            while (length > 0)
            {
                long n = Io.Write(fd, p, length);
                if (n < 0)
                    IOError.Fail(path, n);
                p = p + n;
                length -= n;
            }
            long result = Io.Close(fd);
            if (result < 0)
                IOError.Fail(path, result);
        }

        public static byte[] ReadAllBytes(string path)
        {
            MemPtr block = Read(path, out int length);
            byte[] result = new byte[length];
            Memory.Copy(block + 4, Memory.DataOf(result), (ulong)length);
            Memory.Free(block);
            return result;
        }

        public static void WriteAllBytes(string path, byte[] bytes)
        {
            if (bytes == null)
                UrtRuntime.ArgumentNull("bytes");
            Write(path, Memory.DataOf(bytes), bytes.Length);
        }

        /// <summary>Expects UTF-8, with or without a byte order mark.</summary>
        public static string ReadAllText(string path)
        {
            MemPtr block = Read(path, out int length);
            int skip = length >= 3 && Memory.LoadByte(block + 4) == 0xEF && Memory.LoadByte(block + 5) == 0xBB
                && Memory.LoadByte(block + 6) == 0xBF ? 3 : 0;
            string result = SevmString.FromBytes(block + 4 + skip, length - skip);
            Memory.Free(block);
            return result;
        }

        public static void WriteAllText(string path, string contents)
        {
            contents = contents ?? "";
            Write(path, Memory.DataOf(contents), contents.Length);
        }

        public static void AppendAllText(string path, string contents)
        {
            contents = contents ?? "";
            Write(path, Memory.DataOf(contents), contents.Length, OpenFlags.APPEND);
        }

        public static string[] ReadAllLines(string path)
        {
            StreamReader reader = OpenText(path);
            string[] lines = new string[16];
            int count = 0;
            for (string line = reader.ReadLine(); line != null; line = reader.ReadLine())
            {
                if (count == lines.Length)
                    lines = Resize(lines, count * 2);
                lines[count++] = line;
            }
            reader.Close();
            return Resize(lines, count);
        }

        internal static string[] Resize(string[] a, int length)
        {
            string[] result = new string[length];
            for (int i = 0; i < length && i < a.Length; i++)
                result[i] = a[i];
            Memory.Free(a);
            return result;
        }

        public static void WriteAllLines(string path, string[] contents)
        {
            if (contents == null)
                UrtRuntime.ArgumentNull("contents");
            StreamWriter writer = CreateText(path);
            for (int i = 0; i < contents.Length; i++)
                writer.WriteLine(contents[i]);
            writer.Close();
        }

        public static FileStream Open(string path, FileMode mode) => new FileStream(path, mode);
        public static FileStream Open(string path, FileMode mode, FileAccess access) => new FileStream(path, mode, access);
        public static FileStream OpenRead(string path) => new FileStream(path, FileMode.Open, FileAccess.Read);
        public static FileStream OpenWrite(string path) => new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write);
        public static FileStream Create(string path) => new FileStream(path, FileMode.Create);
        public static StreamReader OpenText(string path) => new StreamReader(path);
        public static StreamWriter CreateText(string path) => new StreamWriter(path);
        public static StreamWriter AppendText(string path) => new StreamWriter(path, true);

        public static void Copy(string sourceFileName, string destFileName) => Copy(sourceFileName, destFileName, false);

        public static void Copy(string sourceFileName, string destFileName, bool overwrite)
        {
            FileStream from = OpenRead(sourceFileName);
            FileStream to = new FileStream(destFileName, overwrite ? FileMode.Create : FileMode.CreateNew, FileAccess.Write);
            from.CopyTo(to);
            to.Close();
            from.Close();
        }

        public static void Move(string sourceFileName, string destFileName) => Move(sourceFileName, destFileName, false);

        public static void Move(string sourceFileName, string destFileName, bool overwrite)
        {
            if (sourceFileName == null)
                UrtRuntime.ArgumentNull("sourceFileName");
            if (destFileName == null)
                UrtRuntime.ArgumentNull("destFileName");
            if (!Exists(sourceFileName))
                IOError.Fail(sourceFileName, -Errno.ENOENT);
            if (!overwrite && TypeOf(destFileName) != 0)
                IOError.Fail(destFileName, -Errno.EEXIST);
            long result = Fs.Rename(sourceFileName, destFileName);
            if (result == -Errno.EXDEV) /* between file systems */
            {
                Copy(sourceFileName, destFileName, overwrite);
                Delete(sourceFileName);
            }
            else if (result < 0)
            {
                IOError.Fail(sourceFileName, result);
            }
        }

        /// <summary>1601-01-01 if there is no such file, like in .NET.</summary>
        public static DateTime GetLastWriteTimeUtc(string path)
        {
            if (path == null)
                UrtRuntime.ArgumentNull("path");
            MemPtr stat = Memory.Alloc(64);
            DateTime result = Fs.Stat(path, stat) == 0 ? DateTime.FromUnix(Memory.LoadInt64(stat + 48))
                : new DateTime(1601, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            Memory.Free(stat);
            return result;
        }

        public static DateTime GetLastWriteTime(string path) => GetLastWriteTimeUtc(path).ToLocalTime();

        /// <summary>Also sets the time of the last access.</summary>
        public static void SetLastWriteTimeUtc(string path, DateTime lastWriteTimeUtc)
        {
            if (path == null)
                UrtRuntime.ArgumentNull("path");
            if (lastWriteTimeUtc.Kind == DateTimeKind.Unspecified)
                lastWriteTimeUtc = DateTime.SpecifyKind(lastWriteTimeUtc, DateTimeKind.Utc);
            MemPtr times = Memory.Alloc(16);
            Memory.Store(times, lastWriteTimeUtc.ToUnix());
            Memory.Store(times + 8, lastWriteTimeUtc.ToUnix());
            long result = Fs.Utimens(path, times);
            Memory.Free(times);
            if (result < 0)
                IOError.Fail(path, result);
        }

        public static void SetLastWriteTime(string path, DateTime lastWriteTime) => SetLastWriteTimeUtc(path, lastWriteTime.ToUniversalTime());

        public static void Delete(string path)
        {
            if (path == null)
                UrtRuntime.ArgumentNull("path");
            long result = Fs.Unlink(path);
            if (result < 0 && result != -Errno.ENOENT)
                IOError.Fail(path, result);
        }
    }
}
