using System.Text;
using sevmciltcore;
using Sevm.Net.Standard.Posix;

namespace System.IO
{
    /// <summary>
    /// A module does not know its platform, and an embedded program gets paths of its host. So the syntax follows the
    /// current directory: if that starts with '/', only '/' separates. Otherwise, sevm-urt uses the files of
    /// Windows directly, and '\' and drives count too.
    /// </summary>
    public static class Path
    {
        public static readonly char DirectorySeparatorChar = '/';
        public static readonly char AltDirectorySeparatorChar = '/';

        private static readonly bool windows = !Directory.Current().StartsWith('/');

        private static bool IsSeparator(char c) => c == '/' || (windows && c == '\\');
        private static bool HasDrive(string path) => windows && path.Length >= 2 && path[1] == ':';

        private static int RootLength(string path)
        {
            int drive = HasDrive(path) ? 2 : 0;
            return path.Length > drive && IsSeparator(path[drive]) ? drive + 1 : drive;
        }

        public static bool IsPathRooted(string path) => path != null && RootLength(path) != 0;

        private static int NameStart(string path)
        {
            int i = path.Length, root = RootLength(path);
            while (i > root && !IsSeparator(path[i - 1]))
                i--;
            return i;
        }

        public static string GetFileName(string path) => path == null ? null : path.Substring(NameStart(path));

        /// <summary>The position of the last dot in the name, or the length of the path.</summary>
        private static int ExtensionStart(string path)
        {
            for (int i = path.Length - 1, name = NameStart(path); i >= name; i--)
                if (path[i] == '.')
                    return i;
            return path.Length;
        }

        public static string GetExtension(string path)
        {
            if (path == null)
                return null;
            int dot = ExtensionStart(path);
            return dot >= path.Length - 1 ? "" : path.Substring(dot);
        }

        public static bool HasExtension(string path) => !String.IsNullOrEmpty(GetExtension(path));

        public static string GetFileNameWithoutExtension(string path)
        {
            if (path == null)
                return null;
            int name = NameStart(path);
            return path.Substring(name, ExtensionStart(path) - name);
        }

        public static string ChangeExtension(string path, string extension)
        {
            if (String.IsNullOrEmpty(path))
                return path;
            string start = path.Substring(0, ExtensionStart(path));
            return extension == null ? start : start + (extension.StartsWith('.') ? "" : ".") + extension;
        }

        /// <summary>null for a root.</summary>
        public static string GetDirectoryName(string path)
        {
            if (String.IsNullOrEmpty(path))
                return null;
            int root = RootLength(path), end = NameStart(path);
            if (path.Length == root)
                return null;
            while (end > root && IsSeparator(path[end - 1]))
                end--;
            return path.Substring(0, end);
        }

        public static string Combine(string path1, string path2)
        {
            if (path1 == null)
                UrtRuntime.ArgumentNull("path1");
            if (path2 == null)
                UrtRuntime.ArgumentNull("path2");
            if (path1.Length == 0 || IsPathRooted(path2))
                return path2;
            if (path2.Length == 0)
                return path1;
            return IsSeparator(path1[path1.Length - 1]) ? path1 + path2 : path1 + "/" + path2;
        }

        public static string Combine(string path1, string path2, string path3) => Combine(Combine(path1, path2), path3);
        public static string Combine(string path1, string path2, string path3, string path4) =>
            Combine(Combine(path1, path2, path3), path4);

        public static string Combine(params string[] paths)
        {
            string result = "";
            if (paths == null)
                UrtRuntime.ArgumentNull("paths");
            for (int i = 0; i < paths.Length; i++)
                result = Combine(result, paths[i]);
            return result;
        }

        /// <summary>Absolute and without `.`, `..` and repeated separators. The path need not exist.</summary>
        public static string GetFullPath(string path)
        {
            if (path == null)
                UrtRuntime.ArgumentNull("path");
            if (path.Length == 0)
                Environment.FailFast("System.ArgumentException: The path is empty. (Parameter 'path')");
            string current = Directory.Current();
            if (RootLength(path) == 0)
                path = Combine(current, path);
            else if (windows && !HasDrive(path))
                path = current.Substring(0, 2) + path;
            int root = RootLength(path), i = root;
            StringBuilder b = new StringBuilder(path.Length + 1);
            b.Append(path, 0, root);
            while (i < path.Length)
            {
                int start = i;
                while (i < path.Length && !IsSeparator(path[i]))
                    i++;
                int length = i - start;
                bool last = i == path.Length;
                i++;
                bool here = length == 1 && path[start] == '.', up = length == 2 && path[start] == '.' && path[start + 1] == '.';
                if (up)
                {
                    if (b.Length > root)
                        b.Length--; /* the separator after the last name */
                    while (b.Length > root && !IsSeparator(b[b.Length - 1]))
                        b.Length--;
                }
                if (here || up)
                {
                    if (last && b.Length > root)
                        b.Length--;
                }
                else if (length != 0)
                {
                    b.Append(path, start, length);
                    if (!last)
                        b.Append('/');
                }
            }
            return b.ToString();
        }
    }
}
