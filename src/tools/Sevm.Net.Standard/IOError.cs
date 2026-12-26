using Sevm.Net.Standard.Posix;

namespace System.IO
{
    /// <summary>Makes exceptions of error numbers.</summary>
    internal static class IOError
    {
        internal static void Fail(string path, long error)
        {
            if (error == -Errno.ENOENT && !NoDirectory(path))
                throw new FileNotFoundException("Could not find file '" + path + "'.", path);
            FailDirectory(path, error);
        }

        internal static void FailDirectory(string path, long error)
        {
            string end = " '" + path + "'.";
            switch (-(int)error)
            {
                case Errno.ENOENT:
                case Errno.ENOTDIR: throw new DirectoryNotFoundException("Could not find a part of the path" + end);
                case Errno.EACCES:
                case Errno.EPERM:
                case Errno.EISDIR:
                case Errno.EROFS: throw new UnauthorizedAccessException("Access denied to the path" + end);
                case Errno.ENOMEM: throw new OutOfMemoryException();
                case Errno.EEXIST: throw new IOException("There is already a file or directory at" + end);
                case Errno.ENOTEMPTY: throw new IOException("Directory not empty:" + end);
                case Errno.ENOSPC: throw new IOException("No space left for" + end);
                case Errno.ENAMETOOLONG: throw new PathTooLongException("The path is too long:" + end);
                default: throw new IOException("Error " + (-error).ToString() + " with" + end);
            }
        }

        /// <summary>Not even the directory of this file exists.</summary>
        internal static bool NoDirectory(string path)
        {
            string directory = Path.GetDirectoryName(path);
            return !String.IsNullOrEmpty(directory) && !Directory.Exists(directory);
        }

        internal static void NotSupported(string what) => throw new NotSupportedException("Stream does not support " + what + ".");
        internal static void Closed(string message) => throw new ObjectDisposedException(null, message);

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
