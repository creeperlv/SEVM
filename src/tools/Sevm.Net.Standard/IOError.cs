using Sevm.Net.Standard.Posix;

namespace System.IO
{
    /// <summary>There are no exceptions yet, so failures end the program with the name of the exception of .NET.</summary>
    internal static class IOError
    {
        internal static void Fail(string path, long error) => Fail(path, error, "System.IO.FileNotFoundException: Could not find file");

        internal static void FailDirectory(string path, long error) =>
            Fail(path, error, "System.IO.DirectoryNotFoundException: Could not find a part of the path");

        private static void Fail(string path, long error, string notFound)
        {
            string text = error == -Errno.ENOENT ? notFound
                : error == -Errno.EACCES || error == -Errno.EPERM || error == -Errno.EISDIR || error == -Errno.EROFS
                    ? "System.UnauthorizedAccessException: Access denied to the path"
                : error == -Errno.EEXIST ? "System.IO.IOException: There is already a file or directory at"
                : error == -Errno.ENOTEMPTY ? "System.IO.IOException: Directory not empty:"
                : error == -Errno.ENOSPC ? "System.IO.IOException: No space left for"
                : error == -Errno.ENAMETOOLONG ? "System.IO.PathTooLongException: The path is too long:"
                : "System.IO.IOException: Error " + (-error).ToString() + " with";
            Environment.FailFast(text + " '" + path + "'.");
        }

        internal static void NotSupported(string what) => Environment.FailFast("System.NotSupportedException: Stream does not support " + what + ".");
        internal static void Closed() => Environment.FailFast("System.ObjectDisposedException: Cannot access a closed file.");

        internal static void CheckRange(byte[] buffer, int offset, int count)
        {
            if (buffer == null)
                UrtRuntime.ArgumentNull("buffer");
            if (offset < 0)
                UrtRuntime.ArgumentOutOfRange("offset");
            if (count < 0 || count > buffer.Length - offset)
                UrtRuntime.ArgumentOutOfRange("count");
        }
    }
}
