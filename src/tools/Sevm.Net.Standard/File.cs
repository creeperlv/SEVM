using sevmciltcore;
using Sevm.Net.Standard.Posix;

namespace System.IO
{
    /// <summary>Whole files. Failures end the program; use Sevm.Net.Standard.Posix.Fs to handle them.</summary>
    public static class File
    {
        private static void Fail(string path, long error)
        {
            string type = error == -Errno.ENOENT ? "FileNotFoundException: Could not find file"
                : error == -Errno.EACCES || error == -Errno.EPERM || error == -Errno.EISDIR
                    ? "UnauthorizedAccessException: Access denied to the path"
                    : "IOException: Error " + (-error).ToString() + " with the file";
            Environment.FailFast("System.IO." + type + " '" + path + "'.");
        }

        private static int Open(string path, int flags)
        {
            if (path == null)
                UrtRuntime.ArgumentNull("path");
            long fd = Fs.Open(path, flags, 0x1B6 /* 0666 */);
            if (fd < 0)
                Fail(path, fd);
            return (int)fd;
        }

        public static bool Exists(string path)
        {
            if (String.IsNullOrEmpty(path))
                return false;
            MemPtr stat = Memory.Alloc(64);
            bool result = Fs.Stat(path, stat) == 0
                && (Memory.LoadInt32(stat + 16) & Sevm.Net.Standard.Posix.FileMode.TYPE_MASK) != Sevm.Net.Standard.Posix.FileMode.DIR;
            Memory.Free(stat);
            return result;
        }

        /* Content starts at offset 4 and is followed by zeros. */
        private static MemPtr Read(string path, out int length)
        {
            int fd = Open(path, OpenFlags.RDONLY);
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
                    Fail(path, n);
                size += n;
            }
            Io.Close(fd);
            if (size > Int32.MaxValue)
                Environment.FailFast("System.IO.IOException: The file is too long.");
            length = (int)size;
            return block;
        }

        private static void Write(string path, MemPtr p, long length)
        {
            int fd = Open(path, OpenFlags.WRONLY | OpenFlags.CREAT | OpenFlags.TRUNC);
            while (length > 0)
            {
                long n = Io.Write(fd, p, length);
                if (n < 0)
                    Fail(path, n);
                p = p + n;
                length -= n;
            }
            long result = Io.Close(fd);
            if (result < 0)
                Fail(path, result);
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

        public static void Delete(string path)
        {
            if (path == null)
                UrtRuntime.ArgumentNull("path");
            long result = Fs.Unlink(path);
            if (result < 0 && result != -Errno.ENOENT)
                Fail(path, result);
        }
    }
}
