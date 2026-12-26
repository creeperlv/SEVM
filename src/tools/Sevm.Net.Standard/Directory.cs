using System.Text;
using sevmciltcore;
using Sevm.Net.Standard.Posix;

namespace System.IO
{
    public static class Directory
    {
        internal static string Current()
        {
            for (int capacity = 256;; capacity *= 2)
            {
                MemPtr buffer = UrtRuntime.Allocate((ulong)capacity);
                long n = Process.Getcwd(buffer, capacity);
                string result = n >= 0 && n <= capacity ? SevmString.FromBytes(buffer, (int)n) : null;
                Memory.Free(buffer);
                if (result != null)
                    return result;
                if (n < 0 && n != -Errno.ERANGE)
                    return "/";
            }
        }

        public static string GetCurrentDirectory() => Current();

        public static void SetCurrentDirectory(string path)
        {
            if (path == null)
                UrtRuntime.ArgumentNull("path");
            long result = Process.Chdir(path);
            if (result < 0)
                IOError.FailDirectory(path, result);
        }

        public static bool Exists(string path) => !String.IsNullOrEmpty(path) && File.TypeOf(path) == Sevm.Net.Standard.Posix.FileMode.DIR;

        /// <summary>Also creates the directories above it. An existing directory is no failure.</summary>
        public static void CreateDirectory(string path)
        {
            if (path == null)
                UrtRuntime.ArgumentNull("path");
            long result = Fs.Mkdir(path, 0x1FF /* 0777 */);
            if (result == -Errno.ENOENT)
            {
                string parent = Path.GetDirectoryName(path);
                if (!String.IsNullOrEmpty(parent) && !Exists(parent))
                {
                    CreateDirectory(parent);
                    result = Fs.Mkdir(path, 0x1FF);
                }
            }
            if (result < 0 && !Exists(path))
                IOError.FailDirectory(path, result);
        }

        public static void Delete(string path) => Delete(path, false);

        public static void Delete(string path, bool recursive)
        {
            if (path == null)
                UrtRuntime.ArgumentNull("path");
            if (recursive)
            {
                string[] names = Names(path);
                for (int i = 0; i < names.Length; i++)
                {
                    string entry = Path.Combine(path, names[i]);
                    /* A link to a directory is removed, not followed. */
                    if (File.TypeOf(entry, false) == Sevm.Net.Standard.Posix.FileMode.DIR)
                    {
                        Delete(entry, true);
                    }
                    else
                    {
                        long removed = Fs.Unlink(entry);
                        if (removed < 0)
                            IOError.Fail(entry, removed);
                    }
                }
            }
            long result = Fs.Rmdir(path);
            if (result < 0)
                IOError.FailDirectory(path, result);
        }

        public static void Move(string sourceDirName, string destDirName)
        {
            if (sourceDirName == null)
                UrtRuntime.ArgumentNull("sourceDirName");
            if (destDirName == null)
                UrtRuntime.ArgumentNull("destDirName");
            if (File.TypeOf(destDirName) != 0)
                IOError.FailDirectory(destDirName, -Errno.EEXIST);
            long result = Fs.Rename(sourceDirName, destDirName);
            if (result < 0)
                IOError.FailDirectory(sourceDirName, result);
        }

        /// <summary>The order depends on the file system.</summary>
        public static string[] GetFileSystemEntries(string path) => Entries(path, "*", true, true);
        public static string[] GetFileSystemEntries(string path, string searchPattern) => Entries(path, searchPattern, true, true);
        public static string[] GetFiles(string path) => Entries(path, "*", true, false);
        public static string[] GetFiles(string path, string searchPattern) => Entries(path, searchPattern, true, false);
        public static string[] GetDirectories(string path) => Entries(path, "*", false, true);
        public static string[] GetDirectories(string path, string searchPattern) => Entries(path, searchPattern, false, true);

        private static string[] Names(string path)
        {
            long directory = Fs.Opendir(path);
            if (directory < 0)
                IOError.FailDirectory(path, directory);
            MemPtr buffer = default;
            try
            {
                string[] names = new string[8];
                int count = 0, capacity = 256;
                buffer = UrtRuntime.Allocate((ulong)capacity);
                for (;;)
                {
                    long n = Fs.Readdir((int)directory, buffer, capacity);
                    if (n == 0)
                        return File.Resize(names, count);
                    if (n < 0)
                        IOError.FailDirectory(path, n);
                    if (n > capacity) /* the same name comes again */
                    {
                        MemPtr larger = Memory.Realloc(buffer, (ulong)n);
                        if (Memory.IsNull(larger))
                            UrtRuntime.OutOfMemory();
                        buffer = larger;
                        capacity = (int)n;
                        continue;
                    }
                    if (count == names.Length)
                        names = File.Resize(names, count * 2);
                    names[count++] = SevmString.FromBytes(buffer, (int)n);
                }
            }
            finally
            {
                Memory.Free(buffer);
                Fs.Closedir((int)directory);
            }
        }

        private static string[] Entries(string path, string pattern, bool files, bool directories)
        {
            if (path == null)
                UrtRuntime.ArgumentNull("path");
            if (pattern == null)
                UrtRuntime.ArgumentNull("searchPattern");
            string[] names = Names(path);
            int count = 0;
            for (int i = 0; i < names.Length; i++)
            {
                if (!Matches(names[i], 0, pattern, 0))
                    continue;
                string entry = Path.Combine(path, names[i]);
                bool isDirectory = Exists(entry);
                if (isDirectory ? directories : files)
                    names[count++] = entry;
            }
            return File.Resize(names, count);
        }

        /* `*` stands for any text and `?` for one byte. */
        private static bool Matches(string name, int i, string pattern, int k)
        {
            int star = -1, retry = 0;
            while (i < name.Length)
            {
                if (k < pattern.Length && pattern[k] == '*')
                {
                    star = k++;
                    retry = i;
                }
                else if (k < pattern.Length && (pattern[k] == '?' || pattern[k] == name[i]))
                {
                    i++;
                    k++;
                }
                else if (star >= 0)
                {
                    k = star + 1;
                    i = ++retry;
                }
                else
                {
                    return false;
                }
            }
            while (k < pattern.Length && pattern[k] == '*')
                k++;
            return k == pattern.Length;
        }
    }
}
