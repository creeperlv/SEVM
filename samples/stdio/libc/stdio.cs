using sevmciltcore;

namespace libc
{
    /// <summary>An open file. The host knows it by its number.</summary>
    public sealed class FILE
    {
        internal readonly ulong handle;

        internal FILE(ulong handle) { this.handle = handle; }
    }

    /// <summary>A part of C's stdio.h, for hosts that have the four syscalls below.</summary>
    public static class stdio
    {
        private const ushort Namespace = 0x0100;

        [SevmSyscall(Namespace, 3)] private static extern ulong sys_fread(MemPtr ptr, ulong size, ulong nmemb, ulong stream);
        [SevmSyscall(Namespace, 4)] private static extern ulong sys_fwrite(MemPtr ptr, ulong size, ulong nmemb, ulong stream);
        [SevmSyscall(Namespace, 5)] private static extern ulong sys_fopen(MemPtr path, MemPtr mode);
        [SevmSyscall(Namespace, 6)] private static extern int sys_fclose(ulong stream);

        public const int EOF = -1;

        public static readonly FILE stdin = fopen("/dev/stdin", "r");
        public static readonly FILE stdout = fopen("/dev/stdout", "w");
        public static readonly FILE stderr = fopen("/dev/stderr", "w");

        /// <summary>Opens a file with mode r, w, a, r+, w+ or a+. Returns null after an error.</summary>
        public static FILE fopen(string path, string mode)
        {
            /* Strings end with NUL in memory, as C expects. */
            ulong handle = sys_fopen(Memory.DataOf(path), Memory.DataOf(mode));
            return handle == 0 ? null : new FILE(handle);
        }

        /// <summary>Waits for nmemb elements. Returns fewer at the end of the file or after an error.</summary>
        public static ulong fread(byte[] ptr, ulong size, ulong nmemb, FILE stream) =>
            sys_fread(Memory.DataOf(ptr), size, nmemb, stream.handle);

        /// <summary>Returns the number of written elements, fewer than nmemb after an error.</summary>
        public static ulong fwrite(byte[] ptr, ulong size, ulong nmemb, FILE stream) =>
            sys_fwrite(Memory.DataOf(ptr), size, nmemb, stream.handle);

        /// <summary>Returns 0, or EOF after an error. Do not use the stream after this.</summary>
        public static int fclose(FILE stream)
        {
            int result = sys_fclose(stream.handle);
            Memory.Free(stream); /* there is no garbage collector */
            return result;
        }

        /* The functions below need no syscalls of their own. */

        private static readonly byte[] single = new byte[1];

        /// <summary>The next byte, or EOF.</summary>
        public static int fgetc(FILE stream) => fread(single, 1, 1, stream) == 1 ? single[0] : EOF;

        /// <summary>Writes text. Returns EOF after an error.</summary>
        public static int fputs(string s, FILE stream)
        {
            ulong length = (ulong)s.Length;
            return sys_fwrite(Memory.DataOf(s), 1, length, stream.handle) == length ? 0 : EOF;
        }

        /// <summary>Writes a line to stdout. Returns EOF after an error.</summary>
        public static int puts(string s) => fputs(s, stdout) == EOF ? EOF : fputs("\n", stdout);
    }
}
